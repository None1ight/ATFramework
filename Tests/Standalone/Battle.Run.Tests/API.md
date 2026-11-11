# Run 两场闭环开发指南

## 概述

`RunState` 保存永久遗物和遭遇进度，`PartyState` 保存持久资源，`RunEncounter.Runtime` 是本场唯一战斗事实来源。
本目录的独立项目编译当前真实 Core 与 Application，T-U01..06 直接推进 `BattleRuntime` 完成两场与失败重试。

## 架构

| 对象 | 所有权与职责 |
| --- | --- |
| `RunContentCatalog` | 冻结内容身份、遗物各等级、遭遇初态模板；整个 Run 不接收重导更新 |
| `RunRelicInstance` | 持久持有者、实例 ID、等级、稳定来源；升级替换整档贡献 |
| `RunSnapshot` | RunId、Seed、Revision、EncounterOrdinal、遗物和成功记录 |
| `PartyState` | 持久身份、HP/EP、持续上限、PartyRevision、一次交接绑定 |
| `RunEncounter` | 冻结双方修订、初态、内容、种子以及一次尝试的 session/credential/Runtime |
| `RunVictoryPreparation` | 双方待接纳快照；prepare 完成时仍未写入，也未消费凭证 |

永久属性统一调用 `BattleFeatureAttributes.Calculate`，战斗属性、Buff、伤害、排程和随机状态由 Core 处理。
所有公开定义与快照均只读；构造时复制输入集合。空间端口由应用提供，同一遭遇及重试应保持几何规则稳定。

## 创建 Run 与两场目录

### Step 1: 显式建立持久身份与本场编号映射

下面的完整工厂接收两个已冻结初态。第一场玩家编号为 1，第二场为 11；两者基础属性必须与 `hero` 相同。
敌方编号可以变化，映射必须恰好覆盖完整 Party。多名相同模板队员也应使用各自独立的持久身份。

```csharp
using ATFramework.Application;
using ATFramework.Battle;

static RunState CreateRun(
    ActorDefinition hero,
    BattleInitialSnapshot firstInitial,
    BattleInitialSnapshot secondInitial)
{
    var party = PartyState.Create(new[] { new PartyActorIdentity("hero", hero) });
    var sword = new RunRelicDefinition("sword", new[]
    {
        new RunRelicLevelDefinition(1, new[]
        {
            new BattleAttributeModifier(BattleAttributeId.Attack, BattleModifierOperation.Flat,
                10, "sword/attack/1", "definition")
        }),
        new RunRelicLevelDefinition(2, new[]
        {
            new BattleAttributeModifier(BattleAttributeId.Attack, BattleModifierOperation.Flat,
                15, "sword/attack/2", "definition")
        })
    });
    var catalog = new RunContentCatalog("content-v1", new[] { sword }, new[]
    {
        new RunEncounterDefinition("first", firstInitial,
            new[] { new RunPartyActorBinding("hero", 1) }),
        new RunEncounterDefinition("second", secondInitial,
            new[] { new RunPartyActorBinding("hero", 11) })
    });
    return new RunState("run-001", 0x1234UL, catalog, party);
}
```

遗物来源由 `BattleSourceIdentity.Relic(persistentActorId, instanceId)` 生成。
入场把当前等级贡献映射到当场 ActorId，修饰统一改用实例来源，保留修饰原有定义 ID 与来源坐标。
遭遇模板不可提前预装 Relic 来源，以防重复装配。基础攻 20、遗物 +10 后，两场都为 30，基础定义仍为 20。

### Step 2: 以完整命令输入授予、升级和移除

```csharp
var command = new RunGrowthCommand(
    "reward:first:sword", run.ReadSnapshot().Revision, run.Party.ReadSnapshot().Revision,
    RunGrowthKind.GrantRelic, "hero", "sword-1", "sword", level: 1);
var granted = run.ApplyGrowth(command);
if (!granted.Accepted)
{
    throw new System.InvalidOperationException(granted.Reason);
}
var replay = run.ApplyGrowth(command);
```

`replay` 与 `granted` 是同一结果对象，携带首次处理时的双方快照。
同命令 ID 的所有字段均参与比较，包括双方修订与移除命令的 Level；任一字段不同返回 `CommandInputMismatch`。
接受与拒绝都缓存。一次被拒绝的命令不会在放弃遭遇后变成成功；新决策应生成新命令 ID 并读取新修订。

升级选择 `UpgradeRelic` 和已发布的更高 Level；移除选择 `RemoveRelic`。三者均要求精确的持有者、定义及实例身份。
等级 2 的 +15 是替换，因此攻为 35；移除后为 20。

### Step 3: 使用 Run 返回的唯一 Runtime

```csharp
var opened = run.BeginEncounter(sessionId, "first", space, effects);
if (!opened.Accepted)
{
    throw new System.InvalidOperationException(opened.Reason);
}
var active = opened.Encounter;
var runtime = active.Runtime;
```

`sessionId` 必须为正且在本 Run 内从未成功使用过。准备失败不会占用该 ID 或绑定 Party。
`space` 为 `IBattleSpace`，`effects` 是可选 `BattleEffectRegistry`；首次入场冻结其注册表。
通过这个 `runtime` 的 Submit/Step 路径执行行动，终局结果从 `runtime.ReadSnapshot().Result` 取得。
可运行的完整决策/行动/两场循环见本目录 `Program.cs` 的 `T_U01_TwoRealBattlesAndStableSources`、`Win`、`Act`。

### Step 4: 先准备双方快照，再共同接纳

```csharp
var result = active.Runtime.ReadSnapshot().Result;
var prepared = run.PrepareVictory(active, result);
if (!prepared.Accepted)
{
    throw new System.InvalidOperationException(prepared.Reason);
}
var handoff = run.AdoptVictory(prepared);
if (!handoff.Accepted)
{
    throw new System.InvalidOperationException(handoff.Reason);
}
var next = run.BeginEncounter(nextSessionId, "second", space, effects);
```

仅接纳同一 `RunEncounter`、当前 Run/Party 修订、当前凭证和该 Runtime 的真实胜利结果。
同初态重新创建另一份 Runtime 所得到的结果也会被拒绝。
`ApplyVictory(active, result)` 是立即 prepare/adopt 的便利入口；需要应用侧分阶段检查时使用上面的显式 API。

先检查所有终态资源未超过战斗最终有效上限，再夹到移除战斗临时贡献后的 Run 持续上限。
临时 MaxHp +50 后战斗上限 150、胜利 HP 140，Party 回写 100；下一场重新装配永久来源，临时 Buff 不存在。
任一后续队员校验失败时双方均不变；接纳时再次核对快照与绑定，过期候选不能覆盖新资源。

## 失败重试与显式放弃

```csharp
var failed = run.ReportFailure(active, active.Runtime.ReadSnapshot().Result);
if (!failed.Accepted)
{
    throw new System.InvalidOperationException(failed.Reason);
}
var retry = run.Retry(active, retrySessionId);
```

失败报告要求真实 Defeat，将阶段改为 `Retryable`，Party/Run 快照与修订保持原样。
重试必须提供新 session，创建全新 Runtime 与 credential，复用原来的同一个 Initial 对象。
冻结目录、双方修订、初始 HP/EP、贡献、站位、排程、种子及遭遇序号均不重采样。
Core 按相同根输入重建初始 RNG；相同合法行动复现随机主流和上下文分配序列。

如需失败后成长，先调用 `run.Abandon(active)`，成功后再以新命令 ID 和新修订提交成长。
放弃可用于 Active 或 Retryable，会取消精确旧绑定、清除旧重试资格并推进 RunRevision；不恢复资源，也不推进遭遇序号。
之后重新 Begin 是新捕获，旧 Retry/Failure/Victory/Abandon 回调均不能消费新尝试。

## API 与修订速查

| API / 操作 | 生命周期与修订变化 |
| --- | --- |
| `ApplyGrowth(command)` | 只允许 None；成功 RunRevision、PartyRevision 各 +1 |
| `BeginEncounter(sessionId, encounterId, space, effects)` | None → Active；双方持久修订不变 |
| `ReportFailure(encounter, result)` | Active → Retryable；双方快照与修订不变 |
| `Retry(encounter, newSessionId)` | Retryable → Active；新 Runtime/credential，双方持久修订不变 |
| `Abandon(encounter)` | Active/Retryable → None；RunRevision +1，Party 快照不变 |
| `PrepareVictory(encounter, result)` | 只准备候选，不改当前状态、不消费凭证 |
| `AdoptVictory(prepared)` / `ApplyVictory(encounter, result)` | Active → None；双方修订与 EncounterOrdinal 各 +1，记录一次完成 |
| `Changed` | 接纳后释放共同门禁再同步通知；拒绝和命令重放不通知 |
| `PartyState.Create(identities)` | 显式新建持久队伍，从基础满资源开始 |
| `Party.SetResources(persistentId, hp, ep, expectedRevision)` | 新资源入口按持续上限严格验证；成功 PartyRevision +1 并使原战斗绑定失效 |

旧 `PartyState(BattleDefinition)`、`Reset`、`CaptureInitial`、双参数 `BindBattle`、按 int 的 `SetResources`、旧 `ApplyVictory` 保持原调用语义。
旧 Reset 恢复基础满 HP/EP 并保留胜利消费历史；创建新 Run 应显式创建新 Party 与 Run。
Run 绑定期间旧 `Party.ApplyVictory` 返回 `RunHandoffRequired`，避免绕过双方交接。
新增三参数 `BindBattle(session, revision, credential)` 要求空绑定；正常 Run 入场已自行绑定，无需再次调用。

## 接入生产 Demo

### 冻结内容适配

Content 已提供 `BattleFrozenContent.ContentHash/Relics/EncounterIds/CreateInitial`，以及各档遗物的完整冻结贡献。
主会话可在内容适配层按 `RelicId` 分组，逐档映射为 `RunRelicLevelDefinition`：

```csharp
var relics = content.Relics.GroupBy(level => level.RelicId).Select(group =>
    new RunRelicDefinition(group.Key, group.Select(level =>
        new RunRelicLevelDefinition(level.Level, level.Modifiers, level.Tags,
            level.GrantedAbilities, level.Reactions, level.ContextRules))));
var encounters = content.EncounterIds.Select(encounterId =>
    new RunEncounterDefinition(encounterId, content.CreateInitial(encounterId), bindingsByEncounter[encounterId]));
var catalog = new RunContentCatalog(content.ContentHash, relics, encounters);
```

此片段需 `System.Linq`；`content` 为 `BattleFrozenContent`，`bindingsByEncounter` 由持久队伍身份映射到各场玩家编号。
该适配放在具有 Content 与 Application 引用的宿主层；本 Run 模块只引用 Core。
目录初态可来自冻结内容或应用提前冻结的站位，部署表现应使用返回的 `RunEncounter.Initial`。

### Session 复用入口交接

当前生产 `BattleSessionSystem.Begin(BattleInitialSnapshot)` 内部创建 Runtime，`Retry(long)` 也再次走旧 Begin。
主会话需增加复用 `RunEncounter.Runtime` 的入口，保留旧重载。建议新增：

```csharp
BattleSessionReply Begin(RunState run, string encounterId);
BattleSessionReply Retry(long expectedSessionId, RunState run);
```

由 Session 分配新 session ID，在现有 Bind 的 space/effects 上调用 `run.BeginEncounter` 或 `run.Retry`，
随后接纳返回的同一个 Runtime/Initial/SessionId 并初始化缓存、表现批次门禁与通知。
准备和通知可能同步重入，必须复核绑定、端口与精确 RunEncounter；会话接纳失败时显式放弃本次 Run 尝试。
不要再调用旧 `session.Begin(active.Initial)` 或旧 `session.Retry` 创建另一份 Runtime；其终局结果不能交给 Run。

| 生产接线点 | 主会话需要的接入 |
| --- | --- |
| `BattleDemoController` 创建 Party 并构造 EncounterFlow | 显式持久身份、冻结目录、RunState；将同一个 Run 传给流程 |
| `BattleEncounterFlow.StartEncounter` | 用 Run 入场返回的初态与 Runtime 驱动部署和 Session |
| `BattleEncounterFlow.BindPartyBattle` | Run 路径已绑定一次凭证，跳过旧双参数重新绑定 |
| `BattleEncounterFlow.RetryBattle` | 真实 Defeat 先 ReportFailure，再走 Run 重试与 Session 复用入口 |
| `BattleEncounterFlow.ContinueAfterVictory` | 用 Run Prepare/Adopt 替换旧 Party 单方回写，成功后同步 Party 资源并继续探索 |
| `BattleEncounterFlow.RollbackEntry` / 退出 | 明确需要废弃时用精确当前对象 Abandon；清除失败重试后才允许成长 |

这些 Session/Demo 入口属于主会话接线范围。本次没有修改其现有源码或共享 csproj/asmdef。

## 验证

2026-11-10 的当前源码验证：Run 12/12 场景通过；旧 Session 22/22 通过；生产范围规范检查 7 个文件、0 项问题。
测试入口布局检查 1 个文件、0 项问题；生产 7 个文件的 `dotnet format whitespace --verify-no-changes` 通过。
独立场景覆盖如下：

| 规格 | 已执行断言 |
| --- | --- |
| T-U01 | 两场真实伤害按攻 30 执行，第二场 ActorId 改为 11，稳定遗物来源恰好一份，基础攻仍 20 |
| T-U02 | 升级为 35、移除为 20，接受/拒绝幂等重放，同 ID 异输入拒绝 |
| T-U03 | 实际 ApplyBuff +50 MaxHp 和 Heal40，战斗 HP 140 → Party100，下场无临时 Buff |
| T-U04 | 失败不写回、可重试期间拒绝成长，重导/UI 草稿隔离，初态及真实 RNG State/Increment/Words/Contexts 复现 |
| T-U05 | prepare 不写、过期修订和旧凭证拒绝、后续队员越界全量不写；Abandon 后成长再入场 |
| T-U06 | 上限升降、不补资源、不复活；持续 HP140/EP12 高于基础时合法入场；显式新 Run/Party；旧 Reset 兼容 |
| 补充 | 外部空间同步重入、通知中开第二场、多 Run 绑定隔离、异 Runtime 结果与异 Run 候选拒绝 |

T-U05 的后续队员越界负例仅在测试中通过反射暂时破坏真实终局的资源，验证完全拒绝后在 finally 中恢复原结果。

在工程根目录执行：

```sh
dotnet run --configuration Release --project Tests/Standalone/Battle.Run.Tests/Battle.Run.Tests.csproj
dotnet run --configuration Release --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj
dotnet run --project Tools/CodeStyle/CodeStyle.csproj -- check . \
  --scope Tests/Standalone/Battle.Run.Tests/style-scope.json
dotnet run --project Tools/CodeStyle/CodeStyle.csproj -- check . \
  --scope Tests/Standalone/Battle.Run.Tests/test-scope.json --layout-only
```

Run 验证使用三个独立项目：真实 Core、Party/Run Application、场景入口，均为 net9.0、C# 9、警告即错误。
不同项目的 obj 独立；不依赖 Unity、NuGet 测试框架，也不模拟另一份 HP 数学。
旧 Session 工程由主会话维护，兼容回归使用当前实际 QFramework 与 HotUpdate 源码。
Unity Editor、实际 Demo 接线、Player、设备和 IL2CPP 尚未验收。

## 最佳实践

1. 将 Run、Party 和当前 RunEncounter 保存在同一应用生命周期，UI 只发命令、读回执。
2. 为新业务决策生成独立命令 ID，重放时原样复用完整输入；不要用 UI 回调直接累计等级。
3. 失败先保留冻结尝试；需要成长时显式 Abandon，再以新修订、新会话重新捕获。
4. 持续上限增加不补血、不补能量、不复活；显式资源修改调用带持久身份与预期修订的新入口。
5. 只交接 Run 返回的那个 Runtime 的真实终局结果，表现完成回调不构造战斗事实。
6. 在 Changed 和任何外部端口返回后核对当前绑定，避免旧调用覆盖通知中建立的新场次。

## 关键文件索引

| 文件（工程根下） | 职责 / 接线入口 |
| --- | --- |
| `Assets/unPack/Script/Application/Battle/Run/RunState.cs` | 成长、捕获、重试、放弃和共同交接 |
| `Assets/unPack/Script/Application/Battle/PartyState.cs` | 旧 API 兼容、持久身份、持续上限、内部候选接纳 |
| `Assets/unPack/Script/Application/Battle/Run/RunRelicDefinition.cs` | 不可变定义、等级与实例来源 |
| `Assets/unPack/Script/Application/Battle/Run/RunContentCatalog.cs` | 冻结目录、遭遇和角色映射 |
| `Assets/unPack/Script/Application/Battle/Run/RunEncounter.cs` | 本场 Runtime、凭证与胜利候选 |
| `Assets/unPack/Script/Application/Battle/Run/RunGrowthCommand.cs` | 完整命令与原始幂等回执 |
| `Assets/unPack/Script/Application/Battle/Run/RunSnapshot.cs` | 持久 Run 状态和完成记录 |
| `Assets/unPack/Script/Application/Battle/IBattleSessionSystem.cs:44` | 目前只有旧 Begin 重载，待主会话增补 |
| `Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:69` | 旧 Begin 创建 Runtime，待加入复用分支 |
| `Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:249` | 旧 Retry，Run 路径需复用其新尝试 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:521` | Party 与 EncounterFlow 宿主创建 |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleEncounterFlow.cs:610` | StartEncounter |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleEncounterFlow.cs:1111` | RetryBattle |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleEncounterFlow.cs:1161` | ContinueAfterVictory |
| `Assets/unPack/Script/Unity/Battle/Demo/BattleEncounterFlow.cs:1259` | BindPartyBattle |
| `Assets/unPack/Script/BattleContent/Luban/BattleFrozenContent.cs` | Content 适配输入 |
| `Tests/Standalone/Battle.Run.Tests/Program.cs` | 可直接运行的两场、失败重试及原子性测试 |
| `Tests/Standalone/Battle.Run.Tests/Battle.Run.Tests.csproj` | Run 场景执行入口 |

Run 目录内已附带新增脚本的 `.cs.meta`；目录外的 `Run.meta` 随主会话的 Unity 导入接线生成。
源码坐标按 2026-11-10 核对；并行接线后以方法名定位最新位置。
