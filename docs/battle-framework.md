# AT 战斗框架指南

本文介绍战斗核心（`ATFramework.Battle.Core`）、会话门禁（`BattleSessionSystem`）、空间查询接口（`IBattleSpace`）以及独立测试入口。

- 想先看全项目各层之间的关系，请看 [系统架构说明](architecture.md)。
- 想了解技能/效果扩展和后处理管线，请看 [技能、效果与后处理扩展](battle-extension-guide.md)。
- 想了解属性修改器、Buff、条件反应与跨战斗 Run，请看 [Buff、属性、反应与 Run 指南](battle-buff-guide.md)。
- 想了解可玩 Demo 的操作、连通三图与配置调校，请看 [连通 Demo 与地图说明](demo-regions.md)。

## 职责分层

一场战斗的推进由四个相对独立的模块协作完成：

| 模块 | 目录 | 职责 |
|---|---|---|
| 战斗核心 | `Assets/unPack/Script/Battle/` | 纯 C# 规则计算：`BattleRuntime`、`BattleWorld`、AT 时间轴、属性、Buff、效果、AI |
| 应用契约 | `Assets/unPack/Script/Application/Battle/` | 会话接口、QF 命令/查询、`PartyState`、`RunState`、AI 规划接口 |
| 会话实现 | `Assets/unPack/Script/HotUpdate/Battle/` | `BattleSessionSystem`：托管一场战斗，处理绑定代次、暂停与播放门禁 |
| 空间适配 | `Assets/unPack/Script/Unity/Battle/Space/` | `UnityBattleSpace`：独立运行时 NavMesh、路径长度、可达区域与视线遮挡查询 |

核心层不引用 Unity 或 QFramework；`ATFramework.Unity` 也不直接编译依赖 `ATFramework.HotUpdate`。

## `BattleWorld` 组件化与事务模型

对外暴露的 `BattleRuntime` 只负责转发公开入口，每场战斗内部由独立的 `BattleWorld` 驱动：

- **组件保持无状态**：`BattleWorld` 在构造时固定注册六个领域组件——`BattleActorComponent`、`BattleTargetingComponent`、`BattleActionComponent`、`BattleTimelineComponent`、`BattleEffectComponent`、`BattleResolutionComponent`，并持有不可变的调度策略 `IBattleSchedulePolicy`（默认 `AtSchedulePolicy`）。组件不缓存角色引用或上下文，跨事务复用。
- **可变状态集中存放**：本场所有可变事实都在 `BattleWorldData` 中（角色列表与 ID 索引、有序时间线队列 `Entries`、当前主刻度 `At`、开放决策窗口 `ActiveWindow`、策略私有状态 `ScheduleState`、序列号、PCG32 随机流与待交付批次）。
- **副本执行、整体提交**：`Submit` 与 `Advance` 先调用 `BattleWorldData.Fork()` 深拷贝可变状态，在副本上执行移动、扣费、效果结算、反应链与死亡清理，全部完成后再整体替换当前数据。
  - 普通非法意图（如超距、缺蓝、旧令牌）会直接返回拒绝，原数据不受影响。
  - 若执行中抛出内部异常，半成品副本会被丢弃，原场进入 `Faulted` 状态并输出故障诊断。
- **预演与提交同源**：`Evaluate` 复用同一条规划与效果解析链在副本上试算，不修改正式状态，也不消耗正式随机流。

核心路径索引：

- `Battle/World/BattleWorld.cs`：组件注册、准备校验、`Evaluate / Submit / Advance / EndWindow` 事务边界
- `Battle/World/BattleWorldData.cs`：可变事实与唯一 `Fork()` 入口
- `Battle/World/BattleContext.cs`：只读上下文与事务内可写上下文
- `Battle/Timeline/`：抽象时间线五元组条目、双轨寿命（`BattleDuration`）、三模式决策窗口与内置策略（`AtSchedulePolicy` / `RoundSchedulePolicy`）
- `Battle/Components/`：六个领域组件实现
- `Battle/Effects/`：宿主参数包（`BattleEffectParameters`）、纯行为 Spec、默认 Processor 与后处理器管线

## 抽象时间线与调度策略（`Battle/Timeline/`）

战斗推进完全按抽象逻辑时间线驱动，与 Unity 动画秒数无关，并通过 `IBattleSchedulePolicy` 把“时间如何流逝、何时开放决策”从 `BattleWorld` 主循环中解耦出来：

1. **统一五元组有序队列**：队列中的每个调度条目都按 `(Tick, SortKey, Priority, ActorId, CreationSequence)` 确定性排序。`Tick` 表达主时间轴（AT 制为逻辑 AT，大回合制为回合序号），`SortKey` 用于同主刻度内的动态重排（如按 `-Speed` 降序或戏法空间反转），`Priority` 区分同刻事件种类。
2. **双轨寿命与冷却（`BattleDuration`）**：Buff 持续时间、周期触发、技能吟唱和反应冷却同时支持两种轨道：
   - **轨道 A（`TimelineTicks`）**：按主刻度数推进，适配 AT / CTB 制。
   - **轨道 B（`LifecycleSignals`）**：按策略发出的离散生命周期信号（`TurnStart` / `TurnEnd` / `RoundStart` / `RoundEnd`）倒计数，适配大回合制、阵营回合制与同步制；且再动（1 More）期间不会误扣 `TurnEnd` / `RoundEnd` 寿命。
3. **三种决策窗口模式（`BattleDecisionWindowMode`）**：
   - `SingleActor`：单人轮动（默认 AT 制与标准大回合制），单次提交后立即关闭窗口。
   - `ImmediateContinuous`：阵营回合制（如战棋我方全员自由选序行动），多人共享窗口、提交即执行，支持 `EndWindow` 提前结束本方阶段。
   - `CollectBatch`：同步盲选制（如宝可梦式双方先提交意图），窗口暂存所有合法意图，收齐后按策略重新计算 `SortKey` 依次结算，前者击杀后者时自动取消其待执行行动。
4. **内置策略与切换方式**：
   - **`AtSchedulePolicy`（默认）**：实现移动代价 `ceil(路径长度 × MovementAtPerMetre)`、速度折算向上取整（至少 `1 AT`），同刻度按 `CastComplete → BuffTick → BuffExpire → ActorReady` 排序。
   - **`RoundSchedulePolicy`**：开箱即用的大回合策略，支持 `SortKey = -Speed` 排序、回合中改速通过递增 `Generation` 实时重排、生命周期信号驱动 Buff 与蓄力、以及 `TryInsertImmediate` 再动插队。
   - 创建战斗或绑定会话时，可通过可选参数注入任意策略：`BattleRuntime.Create(initial, space, effects, schedulePolicy)` 或 `session.Bind(space, playback, planner, effects, schedulePolicy)`。
5. **整批结算与延迟重查**：同一波效果先基于当前快照算出所有候选结果再依次落地；前序伤害致死则跳过后续治疗与施加 Buff；吟唱期间目标可能移出或倒下，因此在 `CastComplete` 时按当时战场站位重新计算命中目标。

## 接入自己的界面或表现层

如果想在自定义场景中驱动战斗，只需通过 QFramework 获取 `IBattleSessionSystem`，遵循“绑定 → 开战 → 预览/提交 → 显式 Pump → 清理”的顺序。

### 1. 获取会话并绑定端口

在 `ApplicationReadyEvent` 触发之后获取会话，注入自定义的空间查询（`IBattleSpace`）和表现播放器（`IBattlePlayback`）：

```csharp
var session = GameArchitecture.Interface.GetSystem<IBattleSessionSystem>();
session.Bind(space, playback, decisionPlanner, effectRegistry);
long bindingId = session.BindingId;

var startReply = session.Begin(initialSnapshot);
long sessionId = session.SessionId;
```

每次调用 `Bind`、`End` 或 `Unbind` 都会递增代次编号，使旧的 `SessionId` 和 `BindingId` 立即失效，防止上一个场景或旧场次的迟到回调污染新战斗。

### 2. 预览、提交意图与推进

```csharp
var state = session.Snapshot;
var intent = new BattleActionIntent(
    state.DecisionActorId.Value,
    state.DecisionToken.Value,
    BattleCommandKind.Wait
);

var preview = GameArchitecture.Interface.SendQuery(
    new EvaluateBattleActionQuery(sessionId, intent)
);

if (preview.Accepted)
{
    GameArchitecture.Interface.SendCommand(
        new SubmitBattleActionCommand(sessionId, intent)
    );
}

// 在外部帧更新循环中显式推进；禁止在播放完成回调里递归调用 Pump。
session.Pump(sessionId);
```

几点需要注意的约束：

- **调用前检查状态**：正式代码提交前应确认当前模式、是否暂停、是否处于等待决策阶段以及当前行动角色是否由玩家控制。
- **播放门禁**：存在未确认的 `PendingBatch` 时，会话会拒绝新的 `Submit` 和 `Pump`。播放器播完事件批次后通知会话解除门禁，下一次帧循环的 `Pump` 才会推进到下一个时间轴节点或触发 AI 决策。
- **快照缓存**：`session.Snapshot` 返回缓存的不可变快照，仅在状态迁移或故障时刷新，UI 可以安全地反复读取。
- **已呈现位移凭证**：若玩家在提交前已经在画面里试走到目标点（如 Demo 的 WASD 自由试走），可在提交前冻结 `BattlePresentedMovement`，提交被接纳后会精确绑定到本次批次的对应位移事件；播放器据此跳过重复移动，避免角色被拉回起点重走一遍。

### 3. 暂停与释放

```csharp
session.SetPaused(bindingId, true);   // 旧 bindingId 无法暂停新绑定的场景
session.SetPaused(bindingId, false);
session.End(sessionId);               // 结束会话并解绑，下次开战需重新 Bind
```

释放顺序应遵循“先停止表现并撤销订阅 → 释放会话绑定 → 释放 `UnityBattleSpace` 等场景资源”。`UnityBattleSpace` 拥有独立的运行时 NavMesh 数据，调用 `Dispose()` 时只清理自身实例，不影响其他场景的导航数据。

## 空间适配与数值约束

- **导航角色半径**：当前 `UnityBattleSpace` 仅支持 `0.35m` 角色半径（`radius = 0` 用于技能地面选点）。若未来需要调整角色体积，必须同步更新 NavMesh 烘焙参数、体积查询与空间测试，不能只改模型缩放。
- **配置准备校验**：`BattleDefinitionValidator` 会在开战前校验所有数值为有限值、区间合法且速度折算/毫米换算不溢出，出错时立即抛出带字段路径的 `BattlePreparationException`。
- **诊断轨迹**：`session.ExportDiagnostics()` 记录 AI 决策耗时、候选数、回退原因以及每个事件批次的完成/超时/取消状态，内部维护最多 2048 条的有界队列，超出时在导出头部注明丢弃数量。

## 测试入口

### 纯 C# 独立测试（无需启动 Unity）

在仓库根目录执行（`Tests/Standalone/Directory.Build.props` 会自动适配本机 .NET 6/8/9/10 SDK）：

```bash
dotnet run --configuration Release --project Tests/Standalone/Battle.Core.Tests/Battle.Core.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Extension.Tests/Battle.Extension.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Integration.Tests/Battle.Integration.Tests.csproj
```

独立测试工程全部不依赖第三方测试框架，失败时返回非零退出码。其中 `Battle.Session.Tests` 直接编译项目内的 QFramework BCL 源码，用于验证真实的会话生命周期和门禁行为。

### Unity 自动化测试

在 Unity 菜单打开 `Window > General > Test Runner`，覆盖以下程序集：

| 程序集 | 覆盖内容 |
|---|---|
| `ATFramework.Battle.Core.Tests` | 与独立工程共用的核心规则场景 |
| `ATFramework.Battle.Space.Tests` | 真实 NavMesh/Collider 绕墙、断岛、边界、视线与生命周期 |
| `ATFramework.Battle.Session.Tests` | 反射注册、绑定/会话/ACK 隔离、暂停同步 |
| `ATFramework.Battle.Extension.Tests` | 外部类型化 Spec/Processor 与效果后处理器 |
| `ATFramework.Battle.Buffs.Tests` | Buff 生命周期、属性重算与真实导表集成 |
| `ATFramework.BattleDemo.EditMode.Tests` | 接触判定、配置冻结与连通区域资产检查 |
| `ATFramework.BattleDemo.PlayMode.Tests` | 探索、切图、菜单、回滚、超时、Buff 技能与完整胜负流程 |

### 独立 Player 烟测模式

使用 `ATFramework.Editor.Battle.BattleDemoBuild.BuildMacOS()` 构建的 Development Player 支持命令行自动烟测（未传参数时正常游玩）：

```text
-battle-smoke -battle-smoke-output <结果输出目录> -screen-width 1280 -screen-height 720
```

可按需追加 `-battle-extension-smoke`（验证扩展技能与治疗）或 `-battle-buff-smoke`（验证 LuBan 真实字节与 Buff/重试链路）。烟测模式会在独立窗口中走完公开会话流程，写出 `result.txt`、诊断日志与关键帧截图后自动退出。
