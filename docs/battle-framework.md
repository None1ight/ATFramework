# AT 战斗框架开发指南

## 概述

`BattleRuntime` 是纯 C# 战斗规则入口；QF 的 `IBattleSessionSystem` 托管一场战斗和播放门禁；Unity Demo 提供真实导航、Spine、UGUI 与探索入场。

核心实现依据为《AT 战斗框架实现 Spec v0.1》和 Demo CR 修订 1；玩家交互按 2026-10-23《交互改版方案 v0.2》替换。当前代码是学习原型，数值延续 Demo 暂定规则。

自有 C# 的排版、中文说明与命名遵守[代码规范](csharp-code-style.md)；本轮生产脚本和新增回归的检查入口见 `Tools/CodeStyle/README.md`。

## 架构

```text
GameEntry 注册 IBattleSessionSystem
        │
QF Command / Query → 会话 → BattleRuntime → 只读结果批次
                        │                      │
                        │                 Unity Playback
                        │                      │
                        └── 下一次显式Pump ← 完成/超时

BattleRuntime → IBattleSpace ← UnityBattleSpace/NavMesh
```

| 代码 | 职责 |
|---|---|
| `Assets/unPack/Script/Battle` | 冻结定义、状态、预览/提交、AT、技能、胜负、AI |
| `Script/Application/Battle` | 会话接口、播放端口、QF操作入口 |
| `Script/HotUpdate/Battle` | 会话生命周期、实例/绑定/批次隔离 |
| `Script/Unity/Battle/Space` | 独立运行时NavMesh、规则地面/墙体、范围与视线查询 |
| `Script/Unity/Battle/Demo` | 独立样例的探索、入场、选择、表现和恢复 |
| `Script/Unity/Battle/UI` | UIKit面板、UGUI绑定与限定范围的加载器 |

表中 `Script/` 相对于 `Assets/unPack/`。核心无Unity/QF引用；基础程序集不编译依赖HotUpdate。

### 组件与事务实现

`BattleRuntime` 保留公开入口，内部由每场独立的 `BattleWorld` 承接。World 在构造时显式注册七个组件；事务替换状态数据，组件实例保持稳定。

| 位置 | 阅读重点 |
| --- | --- |
| `Battle/World/BattleWorld.cs` | 组装、准备、只读预览及 Submit / Advance 的事务边界 |
| `Battle/World/BattleWorldData.cs` | 本场可变事实和唯一复制入口，角色列表与索引共享同一份复制对象 |
| `Battle/World/BattleContext.cs` | 当前调用的只读快照与仅限事务内使用的可写上下文 |
| `Battle/Components` | Actor、Targeting、Action、Timeline、Effect、Status、Resolution 的领域操作 |
| `Battle/Effects` | 类型化 Spec、Processor 和旧效果入口适配，接入方式见[效果扩展指南](battle-extension-guide.md) |

按“数据表达事实、组件操作领域数据、处理器表达变化逻辑”的方式扩展。组件不保存 Actor、可变集合或当前上下文引用；跨步骤行动计划使用角色 ID 和修订标识。冻结定义可以共享，事务数据必须独立复制。

`Submit` 在副本重新规划，执行移动、扣费、效果和后续排程，完成快照及事实构造后整体接纳。`Advance` 同样在副本处理一个有效时间轴条目。普通拒绝不提交；内部异常丢弃局部玩法变化，再按既有契约记录故障。处理器只取得 `BattleEffectContext`，没有可写上下文或 World 入口。

效果按同批快照计算，再依次落地，最后统一清理死亡；时间轴仍按 `CastComplete → StatusTick → ActorReady` 排序，延迟技能落地重查目标。播放完成只解会话门禁，后续由显式 `Pump` 推进。实施范围和验收约定见[组件化重构计划](battle-world-refactor-plan.md)。

Demo 场景的 `BattleDemoController` 保留 UI、Debug 和 Unity 生命周期入口，通过 `BattleTurnInteraction` 管理选择、试走草稿、输入锁和提交，通过 `BattleEncounterFlow` 管理探索接敌、入场恢复、Party 绑定、Retry 和胜利交接。两个对象持有各自状态并有独立 `Dispose`；场景只提供协程调度、角色重建、镜头跟随等明确的表现操作。销毁时先撤销订阅，再按当前 binding 所有权解绑，旧入场枚举器不能写入替换后的会话。


## 打开和运行样例

### Step 1: 生成独立内容

使用项目指定的 Unity `6000.6.6f1`，执行菜单：

```text
ATFramework → Battle → Create Or Update Demo
ATFramework → Battle → Open Demo
```

生成位置：

| 产物 | 路径 |
|---|---|
| 场景 | `Assets/BasePack/Scene/ATBattleDemo.unity` |
| 配置 | `Assets/Load/Configs/Battle/ATBattleDemo.asset` |
| 面板 | `Assets/Load/Prefabs/Battle/BattleDemoPanel.prefab` |
| 材质 | `Assets/Load/Configs/Battle/Materials/`，配置显式引用以保留Player所需Shader |

writer只生成这些新内容，不改已有森林预览。重复运行保留配置调校值；场景和面板结构由writer重建，修改它们的结构应修改 `BattleDemoAssets.cs` 再生成。

2026-10-23 场景美术接入：可玩 Demo 复用森林预览的 `ForestClearingScenery`、自然配色、角色受光／投影和 Bokeh。仅更新场景美术时使用 `ATFramework → Battle → Update Forest Scene Art Only`，保留玩法配置和 UI Prefab。完整 writer 会同步共享布景与材质，但不重建森林预览场景。布景尺寸与配色见[森林素材接入指南](forest-environment-integration.md)，镜头与景深见[探索 3C 调校指南](exploration-3c.md)。

### Step 2: 进入Play

Console出现以下日志，且面板可见时，才表示必需绑定准备完成：

```text
[ATFramework] Battle Demo gameplay ready.
```

基础应用的 `QFramework application ready` 不代表角色、导航与面板已经就绪。

### Step 3: 操作

| 状态 | 操作 |
|---|---|
| 探索 | WASD行走、Shift跑步、E调查、J原野先制 |
| 自由走位 | WASD 直接移动当前角色；松开停止；范围固定在回合起点 |
| 普攻目标 | 自动优选可攻击敌人；左键选择，Tab / Shift＋Tab 按固定屏幕顺序切换；移动不自动换目标 |
| 普攻 | J / Enter / 普攻按钮，一次执行当前站位＋普攻；超距／遮挡只提示，不自动追击 |
| 魔法列表 | G / 魔法按钮打开；只有火球一项，W/S 选该项；J / Enter / 火球按钮进入瞄准 |
| 火球瞄准 | WASD / 左键移动圆心，角色冻结；J / Enter / 施放按钮一次执行 |
| 防御／待机 | 自由态 Q / R 或对应按钮，一次执行并结束行动 |
| 返回 | 瞄准 → 魔法列表 → 自由走位；每层均保留站位，取消不扣资源 |
| 调试 | F1显示事件日志，F5二次确认后重开 |
| 胜负 | 胜利继续探索；失败重试本场或重开Demo |

原野攻击不扣敌人HP。试走只更新当前角色的显示位置，Core Position、AT、HP、EP 与令牌保持不变；终结指令才一次原子提交。点击空地在自由态不改变角色位置或目标。

### Step 4: 理解试走与播放交接

```text
玩家令牌 → TurnDraft 固定起点 → WASD 短段校验＋本体试走
                                  │
                     Evaluate(起点→最终位置，最多20Hz)
                                  │
                     J / Enter / 指令按钮同步重算并提交
                                  │
       Session 认证呈现回执 → Play 前绑定批次 → 本次 Moved 不回拉
                                  │
                After / observed / Damage / ACK 仍按序执行
```

- 往返不累计路程；移动 AT 为 `ceil(起点到最终点的权威导航路径长度 × MovementAtPerMetre)`。
- 单位允许路径穿插，终点占用时脚底红色，全部终结指令拒绝；继续移动可离开。
- 蓝色填色按当前导航与预算缓存；红色为占用位置；白点为固定回合起点；金圈为射程，橙圈为火球爆炸范围。
- `BattlePresentedMovement` 在 Submit 前冻结 Session／Token／Revision／Actor／起点／终点；接受后绑定 `(Session, Action, Batch, EventSequence, Actor, Endpoint)`。播放器与时长预算只略去匹配的位移，AI／重试／其他批次照常播放。
- 取消、拒绝保留有效试走；换令牌、会话、修订或地图版本后旧草稿失效。暂停与失焦冻结显示，恢复要求新的确认按下。

## 调整配置

选中 `ATBattleDemo.asset` 修改属性、移动/射程、火球倍率与恢复、探索速度、试走速度 `TacticalMoveSpeed`（默认4米/秒）和表现速度。准备阶段会拒绝非法值，并指出字段路径。

| 操作 | 生效时机 |
|---|---|
| Inspector 修改源配置 | 下次重开 Demo；当前开局使用独立副本 |
| `Configure(config, camera)`，尚未准备 | 准备时统一捕获 |
| 已准备，处于探索或结算 | 校验后立即重开，刷新探索、播放速度和核心规则 |
| 正在调查、入场或战斗 | 暂存到下次重开；当前场和失败重试保持原规则 |
| 已准备后替换资源或相机 | 拒绝；重新加载场景后设置 |

重开顺序为：校验新配置 → 取消旧播放 → 更新播放策略 → 重建探索 → 绑定会话。绑定会主动同步暂停状态，避免复用播放器残留暂停。

播放速度最低为 `0.1` 米/活动秒。超小正数也会被拒绝，避免浮点运算无法推进位置。

配置的 `SchemaVersion` 由 writer 迁移；旧 E02 只在首次迁移时补 `StationaryFirst` 策略，之后保留设计者调参。

固定 F 局面始终使用需求中的原始数值，避免配置调校破坏验收前置状态。

空间适配当前只支持半径0.35米，radius0仅表示技能地面点。修改角色体积时先更新导航烘焙/查询与测试，不能只改显示缩放。

## 数值与诊断速查

| 来源 | 管理内容 |
|---|---|
| `BattleRules` | 移动每米 AT、火球基础伤害/分数倍率、防御除数；本场冻结 |
| `ActorDefinition.AiStrategy` | 显式 AI 策略，射程变化不会切换策略 |
| `BattleRuleConstants` | 速度基准、毫米换算、占位容差 |
| `BattleDemoGeometry` | 地图派生边界、规则层、站立体积；导航半径保留 double 精度 |
| `BattleDemoPlaybackPolicy` | 表现阶段时长、活动步长、额外等待余量 |

播放看门狗预算为：**未认证为已呈现的路径长度 ÷ 播放速度 + 串行表现时长 + 帧取整余量 + 异常等待余量**。普通批次额外 3 秒，火球批次额外 5 秒；暂停不计入活动时间。这些秒数不参与逻辑 AT。

`ExportDiagnostics()` 保留 AI 回退原因、候选数、查询数、耗时，以及批次完成/超时/取消记录。最多保留 2048 条，导出头部显示丢弃条数；这是排障记录，不保证确定性回放。

会话的 `Snapshot` 返回缓存的不可变对象。核心状态变化后才刷新；预览触发核心 Faulted 也会更新，UI 可反复读取。

## 接入自己的界面或表现

### Step 1: 取得会话

```csharp
// ApplicationReady之后查找；自己的场景还需要完成Bind和Begin。
var session = GameArchitecture.Interface.GetSystem<IBattleSessionSystem>();
```

### Step 2: 绑定和开战

```csharp
// space实现IBattleSpace；playback实现IBattlePlayback。
session.Bind(space, playback);
long binding = session.BindingId;
var start = session.Begin(BattleDemoDefinitions.CreateInitial());
long sessionId = session.SessionId;
```

`Bind`/`End`/`Unbind`会使旧会话失效。场景解绑前保存的编号不能用于新实例。

### Step 3: 预览、提交和推进

```csharp
var state = session.Snapshot;
var intent = new BattleActionIntent(state.DecisionActorId.Value,
    state.DecisionToken.Value, BattleCommandKind.Wait);
var preview = GameArchitecture.Interface.SendQuery(
    new EvaluateBattleActionQuery(sessionId, intent));
if (preview.Accepted)
    GameArchitecture.Interface.SendCommand(new SubmitBattleActionCommand(sessionId, intent));

// 在独立更新/流程中调用，不能从播放完成回调中递归推进。
session.Pump(sessionId);
```

生产代码须先判断当前模式、玩家/敌人、暂停和是否等待决策。`PendingBatch`存在时会话拒绝新提交和推进，核心测试则可以直接调用运行器而无需表现。

### Step 4: 暂停和清理

```csharp
session.SetPaused(binding, true);  // 旧绑定不能暂停新场景
session.SetPaused(binding, false);
session.End(sessionId);          // 撤销端口，下次进入需要重新Bind
```

先停止/清理表现和实例，再释放仍被它们使用的资源。运行时NavMesh拥有独立settings/data，调用 `Dispose()` 回收，不删除其他场景的导航。

### Step 5: 只更新交互面板

```text
ATFramework → Battle → Update Demo Panel Only
```

该入口保留原 Prefab GUID 和既有组件 fileID，仅由权威 writer 更新按钮语义、布局与魔法子层。场景／森林材质不由这个入口重建。

## 验证入口

### 独立C#测试

工程根目录执行：

```bash
dotnet run --project Tests/Standalone/Battle.Core.Tests/Battle.Core.Tests.csproj --configuration Release
dotnet run --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj --configuration Release
```

核心runner为无NuGet测试依赖的断言程序，失败返回非零退出码。会话runner使用实际QF源码的BCL部分；仅为空间名导入提供空锚点，没有伪造Unity行为。

### Unity测试

| 程序集/类 | 内容 |
|---|---|
| `ATFramework.Battle.Core.Tests` | 与独立runner共用的核心场景 |
| `ATFramework.Battle.Space.Tests` | 真实NavMesh/Collider、绕墙/断岛/边界/生命周期 |
| `ATFramework.Battle.Session.Tests` | 反射入口注册、实例/绑定/ACK隔离 |
| `ATFramework.BattleDemo.EditMode.Tests` | 轨迹接触及配置冻结 |
| `ATFramework.BattleDemo.PlayMode.Tests` | 菜单、回滚、超时、F局面及完整胜负恢复 |

### 独立Player

构建入口 `ATFramework.Editor.Battle.BattleDemoBuild.BuildMacOS()`，输出 `Builds/ATBattleDemo/ATBattleDemo.app`。该构建直接传场景列表，不修改用户的Build Settings。

Development Player支持显式验证参数：

```text
-battle-smoke -battle-smoke-output /绝对路径/证据目录 -screen-width 1280 -screen-height 720
```

验证模式在实际Player中通过公共会话入口执行胜负流程，写 `result.txt`、截图和诊断后退出。未传参数时正常游玩，不自动执行验证。

截图验证使用带图形的普通Player启动。该显式验证模式允许后台运行并保持测试流程未暂停；正常玩法仍按失焦暂停，失焦行为由PlayMode测试单独验证。

## 调试速查

| API | 用途 |
|---|---|
| `DebugStartBattle(bool)` | 建立合法接触布局，再走普通/先制入场 |
| `DebugLoadFixture(F18A/F18B/F19/F20/F21)` | 固定火球局面；关闭自动敌方决策 |
| `AutomaticPump / AutomaticEnemyTurns` | 手工驱动固定验收顺序 |
| `DebugFailNextExpansion()` | 验证整次入场失败回滚 |
| `DebugMissingNextEntryView()` | 验证必需入场表现丢失时恢复探索，动画中也守护对象有效性 |
| `DebugSuppressNextPlaybackCompletion()` | 验证缺回调超时 |
| `DebugDeliverLateCallback(oldSessionId)` | 精确重送旧会话回调 |
| `DebugSetPaused(bool)` | 验证失焦语义及暂停计时 |
| `Session.ExportDiagnostics()` | 输出初始资源/意图/路径/结果批次与诊断 |

## 最佳实践

1. 通过公共入口提交意图，禁止直接改HP、位置或AT。
2. 保存SessionId与DecisionToken，旧面板请求必须被拒绝。
3. 按事件结果更新显示状态，不能提前读取未来伤害。
4. 将ActionKit秒数与逻辑AT分开；普通动作3秒、火球5秒为表现兜底。
5. 使用真实地图验证导航；fake空间通过不代表NavMesh通过。
6. 保留已有探索与森林调校，不用重建样例替换用户场景。

实际验证结果与证据见 [battle-framework-validation.md](battle-framework-validation.md)。

当前架构不足、魔法数字整理与优化顺序见 [2026-10-22 框架 CR](battle-framework-cr-2026-10-22.md)；项目中文注释与数值管理约定见 [AGENTS.md](../AGENTS.md)。

## 内容扩展与状态维护

新增能力通过 `AbilityId`、不可变技能/状态定义及效果注册接入，详见 [战斗内容扩展开发指南](battle-extension-guide.md)。

`BattleRuntime` 统一解析、在副本提交并发布类型化事实；旧四指令及 `Kind` 字段保留迁移适配。Demo 固定定义已移入独立 `ATFramework.Battle.Content` 程序集。探索 HP/EP 来自 `PartyState`，角色 View 仅显示。

当前目录支持圆形/单体/自身目标、伤害/治疗/防御和有限周期状态。反击/复活链、任意属性修饰、通用世界实体及完整事件溯源不在本版范围。
