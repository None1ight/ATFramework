# 系统架构说明

本文梳理 ATFramework 当前代码的整体框架逻辑：各层怎么划分、程序集之间如何依赖、从点击 Play 到一场战斗结算的完整调用链是什么，以及不同状态分别归谁管理。

## 1. 设计目标与核心边界

整套框架围绕四条硬约束构建：

1. **规则核心不碰引擎**：`ATFramework.Battle.Core` 和 `ATFramework.Actors.Core` 是纯 C#，不引用 `UnityEngine`、`QFramework`、`Spine` 或任何表现代码。所有伤害、移动代价、Buff、抽象时间线调度和胜负判定都可以脱离 Unity 独立运行和测试。
2. **表现只消费事实，不反写规则**：动画事件、特效回调、UI 点击和 Spine 骨骼位移都不能直接改血量、位置或行动权。战斗过程只通过“提交意图 → 核心结算并输出只读事件批次 → 表现播放 → 解除门禁”单向流动。
3. **配置与运行时状态分离**：Excel 导出的内容在开战或开 Run 时冻结成不可变对象（`BattleFrozenContent`、`BattleDefinition`），运行时的可变事实集中在 `BattleWorldData` 中，失败重试始终基于同一份冻结初态。
4. **单次行动具备事务性**：`Submit` 和 `Advance` 先把 `BattleWorldData` 深拷贝一份，在副本上跑完校验、效果、反应和死亡清理，确认无误后再整体替换当前数据；普通拒绝或内部异常不会留下“扣了蓝但没打伤害”的半成品状态。

## 2. 程序集依赖图

仓库的运行时代码被拆成 10 个 `.asmdef` 程序集，依赖方向严格单向，没有循环引用：

```mermaid
flowchart TB
    subgraph Core["纯 C# 领域层（无 Unity 依赖）"]
        BC["ATFramework.Battle.Core"]
        AC["ATFramework.Actors.Core"]
    end

    subgraph Content["内容与导表层"]
        LR["ATFramework.Battle.Content.LubanRuntime"]
        LG["ATFramework.Battle.Content.LubanGenerated"]
        BL["ATFramework.Battle.Content.Luban"]
        BCont["ATFramework.Battle.Content<br/>（C# 样例与固定测试局面）"]
        LG --> LR
        BL --> LG
        BL --> LR
        BL --> BC
        BL --> AC
        BCont --> BC
    end

    subgraph App["应用与热更层"]
        APP["ATFramework.Application<br/>（QF 契约 / RunState / PartyState）"]
        HOT["ATFramework.HotUpdate<br/>（GameEntry / BattleSessionSystem）"]
        APP --> BC
        HOT --> APP
        HOT --> BC
    end

    subgraph Engine["Unity 表现与装配层"]
        PRES["ATFramework.Presentation<br/>（Animancer + Spine + 探索 3C）"]
        UNI["ATFramework.Unity<br/>（启动 / 导航 / ActorHost / Demo / UI）"]
        UNI --> APP
        UNI --> AC
        UNI --> BC
        UNI --> PRES
        UNI --> BCont
        UNI --> BL
    end

    UNI -.反射调用 GameEntry.Start.-> HOT
```

有两条编译边界值得特别注意：

- `ATFramework.Unity` **不直接引用** `ATFramework.HotUpdate`，而是通过 `HotUpdateEntryPoint` 按程序集名反射调用 `GameEntry.Start()`。这是为了给后续启用 HybridCLR 热更新预留清晰的 AOT / HotUpdate 分界线。
- `ATFramework.Presentation` 只依赖 `Animancer`、`Spine36` 和 Unity 渲染/输入包，**不依赖战斗核心和 QFramework**，因此角色动画与场景表现组件可以独立在预览场景中使用。

## 3. 应用启动与会话注册流程

从任意场景点击 Play，启动链路都是自动触发的，不需要手动在场景里挂初始化对象：

```mermaid
sequenceDiagram
    participant Unity
    participant Boot as ApplicationBootstrap (Unity)
    participant Arch as GameArchitecture (Application)
    participant Hot as GameEntry (HotUpdate)
    participant Demo as BattleDemoController (Unity)

    Unity->>Boot: BeforeSceneLoad 自动创建 DontDestroyOnLoad 对象
    Unity->>Boot: Start()
    Boot->>Arch: InitArchitecture() 注册 ApplicationModel
    Boot->>Boot: ResKit.Init() 初始化资源模块
    Boot->>Hot: HotUpdateEntryPoint.Run() 反射调用 GameEntry.Start()
    Hot->>Arch: 注册 IBattleSessionSystem (BattleSessionSystem)
    Hot->>Arch: SendCommand(CompleteApplicationStartupCommand)
    Arch-->>Demo: 发布 ApplicationReadyEvent
    Demo->>Arch: 获取 IBattleSessionSystem 并 Bind(space, playback, planner, effects)
```

几个关键实现点：

- `ApplicationBootstrap` 在 `SubsystemRegistration` 和 `OnDestroy / OnApplicationQuit` 时都会调用 `GameArchitecture.ShutdownIfInitialized()`，保证多次进出 Play 时状态干净。
- `ApplicationReadyEvent` 只会触发一次；晚于启动创建的场景组件（如 `BattleDemoController`）采取“先订阅事件，再发 `IsApplicationReadyQuery` 检查是否已就绪”的方式，避免错过启动时机。

## 4. 战斗核心内部结构（`ATFramework.Battle.Core`）

对外暴露的入口是 `BattleRuntime`，它本身是一层很薄的外观类，真正的组装和事务边界在 `BattleWorld` 里。

### 4.1 World、Data、调度策略与六个领域组件

一场战斗对应一个 `BattleWorld` 实例。它在构造时固定注册六个无状态领域组件，并绑定一个可替换的调度策略（`IBattleSchedulePolicy`，默认为 `AtSchedulePolicy`，也可注入 `RoundSchedulePolicy` 或自定义策略）；所有可变数据全部集中在 `BattleWorldData` 中：

| 模块 / 组件 | 职责 |
|---|---|
| `BattleWorld` | 持有冻结依赖（`Initial`、`IBattleSpace`、`BattleEffectRegistry`、`IBattleSchedulePolicy`）、六个组件和当前已接纳的 `BattleWorldData`，负责 `Evaluate` / `Submit` / `Advance` / `EndWindow` 的事务边界 |
| `BattleWorldData` | 保存本场全部可变事实：角色列表及索引、统一有序事件队列（`Entries`）、当前主刻度 `At`、开放决策窗口（`ActiveWindow`）、策略私有的可深拷贝状态（`ScheduleState`）、自增序列号、PCG32 随机流与待交付批次。提供 `Fork()` 深拷贝 |
| `IBattleSchedulePolicy` | 抽象时间线调度策略（`Battle/Timeline/`）：负责开场排程、行动后重排、窗口模式（单人 / 阵营连续 / 同步批量）、双轨周期驱动（主刻度与生命周期信号）及策略状态克隆 |
| `BattleActorComponent` | 角色初始化、属性重算、HP/EP 变更、位置/朝向更新、防御姿态与吟唱状态维护 |
| `BattleTargetingComponent` | 阵营关系、射程、AOE 半径、视线（委托给 `IBattleSpace`）与目标排序，只读 |
| `BattleActionComponent` | 校验行动意图、规划路径、扣除移动/行动/EP 代价、开启即时执行或吟唱排程，并支持同步批量窗口暂存意图 |
| `BattleTimelineComponent` | 维护五元组有序时间线队列（`Tick / SortKey / Priority / ActorId / CreationSequence`）、条目有效性校验、排序与逻辑推进 |
| `BattleEffectComponent` | 构建携带宿主数值参数（`BattleEffectParameters`）的只读 `BattleEffectContext`，调度纯行为 Effect Processor、效果后处理器与上下文伤害倍率 |
| `BattleResolutionComponent` | 统一把候选结果（Outcome）写入角色状态、生成 `BattleCombatFact`、推进事件反应链、维护 Buff 生命周期、做死亡清理与胜负判定 |

组件本身**不缓存**任何角色引用或事务上下文，每次方法调用都显式传入本次事务的 `BattleReadContext` 或 `BattleExecutionContext`。这样 `Fork()` 时只需拷贝 `BattleWorldData`，不需要重建整套组件。

### 4.2 一次玩家行动的生命周期

```mermaid
flowchart TD
    A["玩家输入 / AI 规划 → BattleActionIntent"] --> B["Evaluate（在 Fork 副本上只读预演）"]
    B -->|预览反馈给 UI| C["Submit（会话校验 SessionId / Token / 门禁）"]
    C --> D["BattleWorld.Fork() 复制 BattleWorldData"]
    D --> E["ActionComponent 重新校验移动、费用与目标"]
    E -->|非法| F["丢弃副本，返回拒绝原因（原状态不变）"]
    E -->|合法| G["执行移动与扣费；若需吟唱则入队等待，否则立即结算效果"]
    G --> H["EffectComponent：默认公式 → 后处理器 → 上下文倍率 → 暴击"]
    H --> I["ResolutionComponent：批量落地 → 生成 CombatFact → 触发 Reaction 下一波"]
    I --> J["统一死亡清理 → 胜负判定 → 排程下次 ActorReady"]
    J --> K["Adopt 替换 _data，输出不可变 BattleEventBatch 与快照"]
```

核心结算有几条固定规则：

- **抽象时间线与五元组排序**：时间线条目统一按 `(Tick, SortKey, Priority, ActorId, CreationSequence)` 排序。默认 `AtSchedulePolicy` 下同刻度优先级固定为 `CastComplete`（吟唱完成）→ `BuffTick`（周期触发）→ `BuffExpire`（Buff 到期）→ `ActorReady`（角色就绪）；切换为 `RoundSchedulePolicy` 等大回合/阵营/同步策略时，无需改动 `BattleWorld` 主流程。
- **宿主参数化效果**：内置 Effect Spec 只声明行为逻辑（不再携带伤害/倍率/层数），具体数值由宿主（`Ability`、`Buff`、`ReactionRule`）通过不可变的 `BattleEffectParameters` 注入，并在开战准备期完成键名与数值区间校验。
- **延迟技能重查目标**：吟唱期间目标可能移出或死亡，因此 `CastComplete` 落地时会按当时的战场站位重新计算命中目标。
- **属性精确计算**：属性系统（`Battle/Attributes/`）区分整数属性、基点比率（BP，`10000 = 100%`）和米制距离。整数属性按 `Flat → AddRateBp → MultiplyBp` 保留精确中间值，使用 `Int64` 快路径加 `BigInteger` 精确回退，仅在最终输出时向下取整；派生属性通过依赖图在加载期检测环路。
- **确定性随机**：每场战斗由 `RunSeed + EncounterOrdinal + EncounterId` 派生独立的 `BattlePcg32` 随机流，`Fork()` 时同步克隆，保证预览不消耗正式随机状态，重试时可复现。

## 5. 会话门禁与播放解耦（`BattleSessionSystem`）

核心 `BattleRuntime` 是纯同步推进的，但游戏画面里的移动、出招、受击和飘字需要时间播完。中间的缓冲层就是注册在 QFramework 里的 `BattleSessionSystem`：

- **端口绑定**：场景启动时调用 `session.Bind(space, playback, planner, effects)` 注入导航空间、表现播放器、AI 规划器和效果注册表。每次绑定分配递增的 `BindingId`，每次开战分配递增的 `SessionId`。
- **播放门禁（PendingBatch）**：每当 `Begin`、`Submit` 或 `Advance` 产生一批事件（`BattleEventBatch`），会话会把这批事件交给 `IBattlePlayback.Play(...)` 并挂起 `PendingBatch`。在播放完成回调到达之前，会话拒绝一切新的 `Submit` 和 `Advance`。
- **显式 Pump 推进**：播放完成回调**只负责解除门禁**，不会在回调里递归推进下一回合；推进动作必须由外部帧循环显式调用 `session.Pump(sessionId)` 来触发（如果轮到 AI，就先规划并提交；如果处于 `CanAdvance`，就调用 `Advance` 推进时间轴）。这样彻底消除了回调重入导致的堆栈混乱。
- **防迟到与防重入**：任何带着旧 `SessionId`、`BindingId` 或 `DecisionToken` 的请求和完成回调都会被直接丢弃；暂停时会把暂停状态同步给播放器并冻结活动时间看门狗。

## 6. 内容管线、Actor 系统与跨战斗状态

### 6.1 LuBan 内容管线

配置数据走“权威表格 → 校验导出 → 冻结目录”的单向流：

1. 策划在 `Content/Battle/Data/` 下维护 11 张 Excel（角色档案、战斗角色模板、技能、Buff、属性修改器、条件规则、反应规则、遗物、出场、遭遇、规则）。其中技能、Buff、反应规则直接持有宿主数值参数列，简单属性修改可直接内联在 `Buff` / `Relic` 表的 `inlineMods` 列中；原独立 `Status` 表已合并入统一 `Buff` 体系。
2. 执行 `Tools/BattleContent/export.sh`（macOS/Linux）或 `Tools/BattleContent/export.ps1`（Windows），调用锁定版本的 LuBan 4.5.0 生成 C# 代码、二进制 `.bytes`、`contentidentity` 哈希文件、审阅 JSON 以及 Excel 单元格坐标映射表，并编译验证独立程序集。
3. 运行时由 `BattleContentLoader.Load(...)` 读取字节，核对 `contentidentity` 摘要和所有表结构/引用完整性后，冻结为不可变的 `BattleFrozenContent`。加载失败会直接报错阻断，不会静默回退到旧数据。

### 6.2 统一 Actor 系统

`ATFramework.Actors.Core` 把“场景里的实体”从“战斗里的参战单位”中抽象出来：

- `ActorTemplate` 独立描述角色种类（`Character / Npc / Enemy / Boss`）、阵营、默认控制方式（`None / Player / Follow / AI`）、能力开关（`Movement / Combat / Interaction`）、探索移速、战斗模板引用和 `PresentationId`。
- `ActorRegistry` 维护活跃实例和控制权租约（`ActorControlLease`）。同一控制端同时只允许一个角色处于 `Player` 控制；切换控制权会作废旧租约，防止排队输入误操作新角色。
- `ActorUnityHost` 负责根据 `ActorPresentations.asset` 实例化和销毁 Prefab，并提供带租约校验的 `TryMove` / `TryInteract`。当一个带有 `Combat` 能力的 Actor 进入战斗时，通过 `BattleFrozenContent.CreateBattleActor(...)` 生成该场战斗的 `ActorDefinition`，战斗状态仍归 `BattleWorld` 管。

### 6.3 跨战斗与跨地图状态

项目里一共有六类状态，各自有明确的所有者，互不越界：

| 状态类型 | 所有者 | 生命周期 |
|---|---|---|
| 静态配置与内容哈希 | `BattleFrozenContent` | 整轮 Run 期间只读冻结 |
| 遗物、场次记录、成长去重 | `RunState` | 整轮 Run（支持多场战斗与重试） |
| 跨战斗队伍 HP / EP | `PartyState` | 跨战斗持久化；开战捕获，胜利校验修订号后一次写回 |
| 跨地图旅程进度（清敌/调查） | `BattleDemoJourney` | 单次 Play 内切图传递（森林 ↔ 小镇 ↔ 遗迹） |
| 单场战斗事实（HP/EP/位置/Buff/AT） | `BattleWorldData`（`BattleRuntime`） | 单场战斗；失败重试用原初态重建新实例 |
| 探索试走草稿、动画与 HUD | `BattleTurnInteraction` / `BattleDemoPlayback` / `BattleDemoPanel` | 仅限当前场景交互与画面表现 |

## 7. Unity 表现层与可玩 Demo 组装

在 Unity 侧，可玩 Demo 以 `BattleDemoController` 为场景入口，但把不同变化原因拆给了专用协作者：

- **`BattleEncounterFlow`**：负责探索态管理、遇敌/先制触发、原地站位展开（`BattleDemoDeployment`）、创建或重试战斗会话、入场失败回滚，以及胜利后把结果写回 `PartyState` / `RunState`。
- **`BattleTurnInteraction` + `BattleDemoTurnDraft`**：负责玩家回合的 WASD 自由试走、20Hz 节流预演、目标切换、技能菜单与范围瞄准。试走只改显示位置，确认提交时通过一次性移动凭证（`BattlePresentedMovement`）告诉播放器“这段位移已经走过了，别再拉回起点重播”。
- **`BattleDemoPlayback` + `BattleDemoPresentation`**：按事件载荷类型查找注册的表现步骤，统一驱动角色移动、攻击、受击、Buff 变化和伤害飘字，并按步骤时长自动计算活动时间看门狗预算。
- **`UnityBattleSpace`**：为当前地图烘焙独立的运行时 NavMesh，提供路径长度、可达区域、碰撞体积与视线遮挡查询，在场景销毁时独立释放。
- **`SpineCharacterView` + `SpineAnimancerDriver`**：每个角色使用一个独立的 `AnimancerPlayable` 图管理时间与淡变权重，驱动 Spine 3.6 采样骨骼并更新网格。

## 下一步阅读

- 想看具体文件和目录都在哪：看 [工程目录与资源分层](project-structure.md)
- 想深入了解战斗核心规则和接入自己的 UI/表现：看 [AT 战斗框架指南](battle-framework.md)
- 想给游戏加新技能、效果公式或后处理规则：看 [技能、效果与后处理扩展](battle-extension-guide.md)
- 想配表加 Buff、遗物或了解 Run 流程：看 [Buff、属性、反应与 Run 指南](battle-buff-guide.md)
