# RunSession 接线开发指南

## 概述

生产 Demo 在 `UseLubanContent=true` 时由 Unity 组合根建立 `RunState`，Session 推进 `RunEncounter.Runtime`，胜利由 Run 原子接纳 Party 与 Run 候选。`UseLubanContent=false` 保留原独立战斗路径。

## 架构

| 层 | 入口 | 责任 |
| --- | --- | --- |
| Unity 内容组合 | `BattleContentResources.Load` → `BattleRunContentAdapter.CreateRun` | 一次捕获导表内容、持久身份、根种子与新 Party |
| Unity 遭遇流程 | `CaptureDeployment` → `session.Begin(run, encounterId, deployment)` | 冻结现场部署、朝向、Opening、领队与目录初态 |
| Application / HotUpdate | `IBattleSessionSystem.RunEncounter` | 采用 Run 返回的同一 Runtime，不再创建第二份战斗或重复装配来源 |
| Continue | `run.PrepareVictory` → `run.AdoptVictory` | 校验完整凭证与修订，通过后一起发布 Run / Party |
| Retry / 清理 | `session.Retry` / `run.Abandon` | 失败沿用冻结输入；重置、回滚、解绑与 Dispose 废弃当前精确凭证 |

`Battle.RunSession.Application.csproj` 只引用独立 Core 项目并编译真实 Application 与 QFramework；不引用 Content。导表 adapter 位于 Unity。

## 接入生产 Demo

### Step 1: 准备冻结 Run

```csharp
// Unity 组合根；content 为本次 Resources 加载后验证完成的 BattleFrozenContent。
var run = BattleRunContentAdapter.CreateRun(content, "demo.2v2", runId, seed);
var party = run.Party;
```

Demo 持久队员 ID 使用 `demo.party/<ActorId>`，表示固定的独立队员槽位。通用宿主使用现有 `Create(content, persistentActorId)` 显式提供身份映射。

### Step 2: 冻结现场并打开同一 Runtime

```csharp
// actualActors 包含现场站位、朝向和 ReadyAt；玩家资源由 Run 从 Party 捕获。
var deployment = BattleRunContentAdapter.CaptureDeployment(
    run, "demo.2v2", actualActors, opening, leaderActorId);
session.Bind(space, playback, new CatalogBattleDecisionPlanner());
var opened = session.Begin(run, "demo.2v2", deployment);
```

检查 `opened.Accepted` 后读取 `session.RunEncounter`。`InitialSnapshot` 是该尝试的冻结初态，`Evaluate` / `Submit` / `Pump` 均推进该尝试持有的 Runtime。

### Step 3: 交接胜利或重试失败

```csharp
// 胜利 Continue：先检查 preparation.Accepted，再 Adopt；播放完成本身不写持久状态。
var preparation = run.PrepareVictory(session.RunEncounter, session.Snapshot.Result);
var adopted = preparation.Accepted ? run.AdoptVictory(preparation) : null;

// 失败 Retry：正式 Flow 先 ReportFailure；Session 也支持补记尚未上报的真实败局。
var retried = session.Retry(session.SessionId);
```

Retry 更换会话与凭证，并创建新的 Runtime；`InitialSnapshot`、Run seed、内容目录和遭遇序号均沿用首次捕获，不重读 Inspector 或 Resources。失败及重试不发布 Party 资源或 Run 成长。

### Step 4: 清理精确尝试

Reset、入场回滚与 Dispose 先 Abandon 自己持有的精确 `RunEncounter`。Session 的 `End` / `Unbind` 同样释放其持有的尝试；已成功消费的胜利不会再次 Abandon。Abandon 通知重绑后，旧调用不取消新绑定。

## API 速查

| API | 兼容与约束 |
| --- | --- |
| `IBattleSessionSystem.Begin(BattleInitialSnapshot)` | 保留原独立战斗行为 |
| `Begin(RunState, string, BattleInitialSnapshot = null)` | 新 Run 入口；省略 deployment 时使用目录初态 |
| `IBattleSessionSystem.RunEncounter` | 新只读属性；旧独立战斗为空 |
| `RunState.BeginEncounter(long, string, BattleInitialSnapshot, IBattleSpace, BattleEffectRegistry = null)` | 最小共享补充：只接受目录中同一 Definition 引用的现场初态 |
| `BattleEncounterFlow.Reset(configuration, nextRun = null, nextEncounterId = null)` | 导表路径完整重置需显式提供新 Run；旧单参数夹具仍可用 |
| `BattleDemoController.Run` | 当前生产 Run；旧路径为空 |

## 验证

从工程根目录执行：

```sh
dotnet run --configuration Release --project Tests/Standalone/Battle.RunSession.Tests/Battle.RunSession.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Run.Tests/Battle.Run.Tests.csproj
dotnet run --project Tools/CodeStyle/CodeStyle.csproj -- check . --scope Tests/Standalone/Battle.RunSession.Tests/style-scope.json
dotnet run --project Tools/CodeStyle/CodeStyle.csproj -- check . --scope Tests/Standalone/Battle.RunSession.Tests/test-style-scope.json
```

2026-11-10 上一轮实跑：RunSession **12/12**、旧 Session **22/22**、Run **12/12**。

整合中曾因内容身份成员命名不一致而在 Core 编译阶段失败；当前实现统一读取 `BattleDefinition.Version`。历史失败日志保留，最终结果以共同候选的功能验收记录为准。

本次重新执行五个独占生产文件及两个新夹具文件的规范检查，均为 **0 项问题**；独占 tracked 生产文件的 `git diff --check` 通过。

新接线夹具覆盖两次真实战斗、同 Runtime 推进、三次败局重试、部署和 Opening 冻结、旧 ACK 隔离、准备与重试通知重入、通知抛异常后的凭证回收、解绑后 Party 可再次入场。该夹具编译真实 Core / Application / HotUpdate / QFramework，不模拟 HP。

本目录日志为忽略产物：`run-output.txt` 记录本次共享 Core 编译阻塞；`legacy-output.txt`、`run-regression-output.txt` 保留上一轮通过结果；`style-output.txt`、`test-style-output.txt` 记录本次规范检查。旧 Session 与 Run 测试文件未修改。

Unity 文件目前只完成源码审查与规范检查；真实导表 loader 集成、Unity 编译、PlayMode、生产 Resources、Player 与 IL2CPP 由主线程独立验收。

`BattleDemoActor` 的 Party 快照入口读取持久 MaxHp/MaxEp，战斗快照入口读取有效属性上限；Continue 后的探索 HUD 与临时 Buff 上限分别使用各自快照。实际 Player 的两场连续战斗、临时 MaxHp 与探索 HUD 仍须通过共同候选烟测确认。

## 最佳实践

1. 保持内容装配在 Unity，Application 只接受冻结的 Core / Run 对象。
2. 使用真实 Runtime 的终局结果进行 prepare/adopt，勿在表现回调写持久资源。
3. 在失败可重试期间保留冻结状态；只有显式 Abandon 后才进行新成长和新入场。
4. 在外部端口或通知返回后复核绑定和会话身份，保留重入中建立的新状态。
5. 保留并行 agent 的 dirty；本任务不提交或推送，未写 `BattleDemoExploration.cs` 与 `BattleDemoFollowerTests.cs`。
