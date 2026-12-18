# 连续空间 AT 战术战斗框架设计稿

> 版本：0.1（初版）
>
> 日期：2026-10-08
>
> 状态：方向设计，尚未进入实现验证

## 1. 文档目的

本文整理一个面向 Unity 的“连续空间、AT 时间轴驱动的回合制战术战斗框架”。框架参考《空之轨迹 the 1st》指令战斗中自由移动、行动顺序、技能驱动和行动硬直等机制，但不以复刻某一款游戏为目标。

当前阶段的目标是明确：

- 框架服务哪一类战斗；
- 框架掌握哪些稳定流程；
- 具体游戏可以替换哪些规则；
- 规则核心如何与 Unity 场景、导航和表现连接；
- 第一版用什么最小玩法验证这些设计。

本文中的“提案”是第一版实现的默认选择，需经过原型验证后才能成为稳定约束。

## 2. 目标与边界

### 2.1 框架定位

框架服务以下玩法组合：

- 战场使用连续坐标，而非固定格子；
- 角色在可移动区域内选择落点；
- 行动顺序由 AT 时间轴决定；
- 移动、攻击、防御和技能具有不同的时间代价；
- 技能可以有吟唱、打断、范围、方向和状态效果；
- Unity 负责交互和表现，战斗规则可以独立测试。

框架的价值不在于提供大量通用模块，而在于固定一条可靠的战斗主流程，让不同战斗规则和技能内容能够接入这条流程。

### 2.2 第一版不负责

- 大地图探索、任务、剧情、背包和养成；
- 通用 Unity 游戏框架；
- 完整 GAS 复刻；
- 多人联网、客户端预测和服务器权威；
- ECS 或大规模单位性能优化；
- 完整的无 Unity 导航模拟；
- 可直接发布的 Unity Package。

这些能力只有在垂直切片证明核心模型有效后，才按实际需求评估。

## 3. 核心设计原则

### 3.1 框架掌握战斗流程

框架负责决定什么时候：

1. 接收行动意图；
2. 校验行动；
3. 开始或完成吟唱；
4. 查询实际目标；
5. 应用效果；
6. 计算行动硬直；
7. 选择下一名行动者；
8. 判断战斗是否结束。

具体游戏提供技能配置、伤害公式、目标规则、时间代价和胜负条件。框架在规定的生命周期调用这些规则。这是本框架中的控制反转。

### 3.2 状态只记录事实

`BattleState` 记录当前战斗事实，例如角色位置、HP、资源、状态和时间轴条目。它不负责执行技能，也不持有 Unity 对象。

规则配置和运行状态必须分开：

- `SkillDefinition` 描述火球的射程、消耗和效果；
- `BattleState` 记录角色当前 EP、是否正在吟唱以及吟唱完成时刻。

### 3.3 指令表达意图，事件描述结果

- `BattleCommand` 表达玩家或 AI 想做什么；
- `BattleEffect` 表达规则准备怎样修改状态；
- `BattleEvent` 描述已经发生的事实，供 Unity 表现和日志消费。

例如，玩家提交“在位置 P 释放火球”，命令不应直接把最终受伤者作为可信结果提交。实际目标由结算时的状态和范围规则确定。

### 3.4 逻辑结果先于表现

伤害是否成立由战斗核心决定。动画、粒子和 UI 用于表达结果，不反向决定规则结果。

第一版可以等待移动表现完成后再允许下一次输入，但这种等待属于 Unity 编排策略，不应改变已经确认的战斗状态。

## 4. 总体架构

```mermaid
flowchart TB
    subgraph Unity["Battle.Unity"]
        Input["输入与选点"]
        Nav["NavMesh 导航适配器"]
        Config["ScriptableObject 配置"]
        Presenter["角色、动画、特效、UI"]
    end

    subgraph Core["Battle.Core（不依赖 UnityEngine）"]
        Runtime["BattleRuntime / 主流程"]
        State["BattleState / 当前事实"]
        Timeline["Timeline / AT 调度"]
        Action["Action Resolver / 行动解析"]
        Spatial["Spatial Rules / 空间规则"]
        Effects["Effect Resolver / 效果结算"]
        Victory["Victory Rules / 胜负规则"]
    end

    Input -->|BattleCommand| Runtime
    Config -->|运行时定义| Runtime
    Runtime --> State
    Runtime --> Timeline
    Runtime --> Action
    Action --> Spatial
    Spatial -->|路径请求| Nav
    Nav -->|PathResult| Spatial
    Action --> Effects
    Runtime --> Victory
    Runtime -->|BattleEvent| Presenter
```

建议的程序集依赖方向：

```text
Battle.Core.Tests  ──> Battle.Core
Battle.Unity       ──> Battle.Core
Battle.Unity.Tests ──> Battle.Unity + Battle.Core
Game.Content       ──> Battle.Unity + Battle.Core
```

`Battle.Core` 不引用 `UnityEngine`。Unity 相关的 `Vector3`、`Transform`、`NavMeshPath` 和 `MonoBehaviour` 留在 `Battle.Unity`。

## 5. 一次行动的标准流程

```mermaid
flowchart TD
    A["玩家或 AI 选择意图"] --> B["创建 BattleCommand"]
    B --> C["BattleRuntime.Submit"]
    C --> D{"Validate"}
    D -- 失败 --> E["返回拒绝原因，不修改状态"]
    D -- 通过 --> F["Resolve：路径、目标、时间代价"]
    F --> G["生成 BattleEffect"]
    G --> H["按确定顺序应用到 BattleState"]
    H --> I["生成 BattleEvent"]
    I --> J["更新 Timeline 与 VictoryRules"]
    J --> K["Unity 消费事件并播放表现"]
```

建议统一入口：

```csharp
public interface IBattleRuntime
{
    CommandResult Submit(BattleCommand command);
    IReadOnlyList<BattleEvent> AdvanceUntilDecision();
}
```

`Submit` 处理一个外部意图。`AdvanceUntilDecision` 处理无需玩家选择的内部进程，例如吟唱完成、持续伤害和时间轴推进，直到下一名角色需要决策或战斗结束。

## 6. 核心模型

### 6.1 BattleState

```text
BattleState
├── CurrentTime
├── Actors
├── PendingActions
├── TimelineEntries
├── BattlefieldState
├── RandomState
└── BattleOutcome
```

`BattleState` 是一场战斗在某一时刻的完整规则快照。第一版可采用受控可变状态；所有修改必须经过 `BattleRuntime`，避免任意系统直接写状态。

### 6.2 ActorState

至少包含：

- `ActorId`、阵营和存活状态；
- 逻辑位置与朝向；
- HP、EP/CP 等属性；
- 当前状态标签或状态实例；
- 已获得的技能；
- 正在进行的行动；
- 下一次可行动时刻。

### 6.3 BattleCommand

第一版建议使用明确的命令类型：

```csharp
public abstract record BattleCommand(ActorId Actor);

public sealed record MoveCommand(
    ActorId Actor,
    Position Destination) : BattleCommand(Actor);

public sealed record UseSkillCommand(
    ActorId Actor,
    SkillId Skill,
    TargetSelection Selection) : BattleCommand(Actor);

public sealed record DefendCommand(
    ActorId Actor) : BattleCommand(Actor);
```

`TargetSelection` 可以表达角色、落点、方向或路径等玩家选择。它不是最终命中结果。

### 6.4 CommandResult

```csharp
public sealed record CommandResult(
    bool Accepted,
    RejectReason? RejectReason,
    IReadOnlyList<BattleEvent> Events);
```

失败必须返回结构化原因，例如：

- 不是当前行动者；
- 角色无法行动；
- 资源不足；
- 目标类型错误；
- 位置不可达；
- 超出射程；
- 视线被阻挡。

同一套校验规则应同时服务 UI 预览和最终提交，避免界面显示可用但提交失败。

### 6.5 BattleEffect

`BattleEffect` 是核心内部的状态变更描述，不直接负责表现：

```text
MoveActorEffect
SpendResourceEffect
DamageEffect
HealEffect
ApplyStatusEffect
RemoveStatusEffect
DisplaceEffect
ScheduleActionEffect
DelayTimelineEffect
```

技能由约束、目标查询、效果列表和时间代价组合。复杂技能可以提供专用解析器，但不应让每个普通技能都成为一个巨大类。

### 6.6 BattleEvent

事件描述已经发生的事实，例如：

```text
ActorMoved
CastStarted
CastInterrupted
SkillResolved
ActorDamaged
StatusApplied
ActorDefeated
TurnBecameReady
BattleEnded
```

事件至少服务三个消费者：

- Unity 表现；
- 战斗日志和调试工具；
- 回放记录。

第一版可同步返回事件列表，暂不引入全局事件总线。

## 7. AT 时间轴

### 7.1 时间模型

提案：核心使用整数逻辑时间 `BattleTime`，不直接读取 `Time.time`。

每个可调度对象拥有下一次发生时间：

```text
TimelineEntry
├── ExecuteAt
├── Kind          ActorReady / CastComplete / PeriodicEffect
├── OwnerId
└── Sequence      同时刻稳定排序号
```

时间轴每次取出最早条目。当多个条目拥有相同 `ExecuteAt` 时，必须使用稳定、可记录的排序规则，不能依赖集合遍历顺序。

### 7.2 行动生命周期

```mermaid
stateDiagram-v2
    [*] --> Ready
    Ready --> Acting: 接受行动指令
    Acting --> Casting: 技能需要吟唱
    Acting --> Recovery: 立即技能完成结算
    Casting --> Resolving: 吟唱完成
    Casting --> Interrupted: 被打断
    Resolving --> Recovery: 应用效果
    Interrupted --> Recovery: 应用打断规则
    Recovery --> Ready: AT 再次到达
```

移动、吟唱开始、吟唱完成、效果结算和恢复属于不同阶段。技能可以跳过某些阶段，但不能把它们默认压成一个瞬时函数。

### 7.3 第一版时间规则提案

- 普通攻击：立即结算，产生标准硬直；
- 防御：立即生效，硬直短于普通攻击；
- 火球：开始时进入吟唱，完成时重新查询圆形范围并结算；
- 打断：第一版仅处理“死亡导致吟唱取消”，主动打断技能留到第二阶段；
- AT Bonus、S-Break、立即插队和延迟敌人留到时间轴基础稳定之后。

## 8. 连续空间与导航

核心使用自己的空间类型：

```csharp
public readonly record struct Position(int X, int Y, int Z);
public readonly record struct Direction(int X, int Y, int Z);

public sealed record PathResult(
    bool IsComplete,
    int Cost,
    IReadOnlyList<Position> Corners);
```

导航接口：

```csharp
public interface IBattleNavigation
{
    PathResult FindPath(
        Position from,
        Position to,
        NavigationProfile profile,
        BattlefieldState battlefield);
}
```

第一版提案：

- Unity 适配器使用 NavMesh 计算路径；
- 只有完整路径可作为合法移动；
- 移动预算比较 `PathResult.Cost`，不比较直线距离；
- 地形区域代价进入路径成本；
- UI 预览与命令校验调用相同的导航和成本规则；
- 动态单位占位先采用简单终点排斥，不在第一版实现复杂避让。

范围形状独立建模：

```text
SingleTarget
Circle
Sector
Line
Ring
PathArea
```

范围查询与路径查询是两个概念：角色可以隔着障碍位于圆形几何范围内，但仍可能因视线规则而不能被命中。

## 9. 技能与效果

### 9.1 SkillDefinition

```text
SkillDefinition
├── SkillId
├── ActivationRequirements
├── Cost
├── CastTime
├── RecoveryTime
├── TargetingRule
├── RangeRule
├── LineOfSightRule
├── EffectDefinitions
└── Tags
```

Unity 中可使用 `ScriptableObject` 编辑技能资产；开战前将其转换成核心使用的只读运行时定义。运行时状态不能写回资产。

### 9.2 与 GAS 的关系

本框架可以借鉴 GAS 的职责划分，但不会照搬 API：

| 本框架 | GAS 中的近似概念 | 说明 |
|---|---|---|
| `ActorState` 的属性和状态 | AttributeSet、Gameplay Tags | 保存角色可被规则查询的状态 |
| `SkillDefinition` / 技能解析 | Gameplay Ability | 描述激活条件和执行生命周期 |
| `BattleEffect` | Gameplay Effect / Effect Spec | 表达属性与状态变化 |
| `BattleEvent` 的表现部分 | Gameplay Cue | 用于动画、声音和特效 |
| `PendingAction` | Ability 执行实例 / Ability Task | 跨时间保存吟唱或等待状态 |
| `Timeline` | 无直接对应 | 本框架的玩法核心 |
| `SpatialSystem` | 无统一直接对应 | 本框架统一管理移动和技能空间规则 |

GAS 的中心是角色拥有和执行能力。本框架的中心是整场战斗的状态迁移、连续空间和 AT 调度。

### 9.3 火球示例

```mermaid
sequenceDiagram
    participant U as Unity 输入层
    participant B as BattleRuntime
    participant T as Timeline
    participant S as Skill Resolver
    participant P as Unity 表现层

    U->>B: UseSkillCommand(A, Fireball, 落点 P)
    B->>B: 校验行动权、EP、射程、视线
    B->>T: 安排 CastComplete(A, t + castTime)
    B-->>P: CastStarted
    T->>B: 吟唱完成
    B->>S: 根据当前状态重新查询圆形范围
    S-->>B: DamageEffect × N
    B->>B: 修改 HP，安排 Recovery
    B-->>P: SkillResolved + ActorDamaged
```

需要在实现前决定：EP 在吟唱开始还是结算时扣除；被打断后是否返还；吟唱完成时是否重新检查射程和视线。

## 10. Unity 接入

### 10.1 BattleBootstrap

Unity 场景中的启动器负责：

1. 加载规则和技能资产；
2. 将 Unity 配置转换成核心定义；
3. 从场景出生点创建初始 `BattleState`；
4. 注入 `IBattleNavigation` 和随机源；
5. 创建 `BattleRuntime`；
6. 建立 `ActorId` 到场景表现对象的映射。

### 10.2 输入层

输入层只负责形成意图：

```text
选择角色 -> 选择指令 -> 预览合法区域 -> 选择目标/落点 -> 提交命令
```

输入层不能直接修改角色 HP、AT 或状态。

### 10.3 表现层

`BattlePresenter` 消费事件：

- `ActorMoved`：沿已确认路径播放移动；
- `CastStarted`：播放吟唱动作与特效；
- `ActorDamaged`：刷新血条并播放受击；
- `TurnBecameReady`：刷新 AT UI 和指令菜单；
- `BattleEnded`：播放结算流程。

表现层需要明确队列策略。第一版建议事件按批次顺序播放；对规则已经同时发生的多个事件，表现可以串行展示，但不得重新计算结果。

## 11. 确定性、测试与回放

### 11.1 第一版目标

第一版要求：

- 除导航外，相同状态、命令和随机种子得到相同规则结果；
- 伤害、目标选择和时间轴排序可在 EditMode 测试中运行；
- 记录已接受的命令、权威路径、随机状态和关键事件；
- 可以使用记录驱动 Unity 重新播放表现。

### 11.2 当前限制

当 Unity NavMesh 是权威路径来源时，“只用初始状态、随机种子和命令，在无 Unity 环境中完整重算同一场战斗”暂不成立。

后续有两种路线：

1. 继续记录权威路径与空间查询结果，核心重放这些结果；
2. 把导航数据和寻路算法纳入可复现核心，实现完整规则重算。

第一版采用路线 1，待 AI 批量模拟或服务器权威成为真实需求后再评估路线 2。

### 11.3 重点测试

- 非当前行动者不能提交行动；
- 同刻时间轴条目的执行顺序稳定；
- 资源不足不会产生部分状态修改；
- 路径不可达和超预算返回明确原因；
- 火球在吟唱完成时使用约定的目标重查规则；
- 角色死亡后待执行行动按规则取消；
- 同一批效果的应用顺序不会因集合遍历顺序变化；
- 战斗结束后不再接受普通命令。

## 12. 第一版垂直切片

### 12.1 内容

- 场景：一个带静态障碍的平面；
- 阵容：2 名玩家角色、2 名敌人；
- 指令：移动、普通攻击、防御、火球；
- 范围：单体和圆形；
- 时间：行动就绪、吟唱和恢复；
- 资源：HP、EP；
- 结果：一方全部失去战斗能力时结束；
- 表现：胶囊体、基础路径移动、简单粒子和 AT UI。

### 12.2 验收标准

- 玩家能在连续区域选择合法落点；
- 移动范围按实际路径成本校验；
- 移动、攻击和防御产生不同时间代价；
- 火球经过吟唱后对圆形范围目标结算；
- 障碍影响移动，视线规则按设计生效；
- 纯核心测试可以模拟完整战斗；
- 一场战斗可以记录并重播其表现；
- 把火球的吟唱/恢复规则换成第二套实现时，不需要改动 `BattleState` 和命令入口。

最后一条用于验证扩展性是否真实存在，而不是仅有接口数量。

## 13. 实施阶段

### 阶段 0：规则契约

先确定以下问题：

- 一次行动是否允许“移动后再攻击”；
- 移动是否独立产生 AT 代价；
- EP 在吟唱开始还是完成时扣除；
- 吟唱完成时怎样重查目标；
- 同刻事件怎样排序；
- 防御持续到什么时候；
- 角色死亡如何处理待执行行动。

产物：规则表和 5 至 10 个示例时序。

### 阶段 1：纯核心纵切

实现 `BattleState`、`Timeline`、三种命令、火球解析、胜负判断和 EditMode 测试。空间先使用简单测试导航器。

### 阶段 2：Unity 适配

接入场景输入、NavMesh、ScriptableObject 配置、表现对象和 AT UI。

### 阶段 3：回放与诊断

记录命令、路径、随机状态和事件；加入战斗日志与状态快照对比。

### 阶段 4：扩展性验证

加入第二套时间规则，例如主动打断或立即插队。根据修改范围决定哪些接口需要保留、收缩或删除。

## 14. 待决策问题

以下问题尚未定案，并会显著影响实现：

1. 一次行动中，移动和技能是一个组合命令还是两个连续命令？
2. 移动后改变朝向是否产生额外规则成本？
3. 吟唱期间角色是否还能被位移，位移是否打断技能？
4. 技能结算使用锁定目标、锁定位置，还是结算时重新查询？
5. 同刻“角色死亡”和“吟唱完成”哪个先执行？
6. 随机结果在命令接受时还是效果结算时抽取？
7. 第一版回放只要求表现重播，还是要求状态重算和逐步校验？
8. AI 查询合法行动时，需要枚举所有落点，还是通过候选生成器提供有限集合？

这些问题应通过具体技能和战斗例子回答，不宜只根据抽象偏好决定。

## 15. 参考资料

- Martin Fowler, Inversion of Control: <https://martinfowler.com/bliki/InversionOfControl.html>
- Microsoft, Framework Design Guidelines: <https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/>
- OpenSpiel Concepts: <https://github.com/google-deepmind/open_spiel/blob/master/docs/concepts.md?plain=1>
- Epic Games, Gameplay Ability System Overview: <https://dev.epicgames.com/documentation/en-us/unreal-engine/understanding-the-unreal-engine-gameplay-ability-system>
- Game Programming Patterns: <https://gameprogrammingpatterns.com/contents.html>
- Red Blob Games Pathfinding: <https://www.redblobgames.com/pathfinding/>
- Unity NavMesh.CalculatePath: <https://docs.unity3d.com/6000.0/Documentation/ScriptReference/AI.NavMesh.CalculatePath.html>
