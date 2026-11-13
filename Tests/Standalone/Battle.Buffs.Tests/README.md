# Buff / Reaction 场景回归

场景入口：`ATFramework.Battle.Tests.BattleBuffScenarios`。每个 `public static void` 无参方法都是一个独立场景；失败抛出 `InvalidOperationException` 或保留实际异常。场景仅通过公开 `BattleRuntime.Create / Evaluate / Submit / Advance / ReadSnapshot` 执行真实共同候选，不依赖 NUnit、UnityEngine、Luban 或 BattleContent。

## 实际执行结果

2026-11-11 01:32:08（Asia/Singapore）全量 Release 执行完成，**64 / 64 通过，0 失败**，进程退出码为 0。其中原 `BattleBuffScenarios.cs` 为 **53 / 53**，NUM 独占的 `BattleBuffAcceptanceScenarios.cs` 为 **11 / 11**。SDK 为 10.0.300，目标框架为 net9.0，语言版本为 C# 9，开启 warnings-as-errors。

本轮新增四个入口，并加强既有 F03 的结构化故障载荷断言；定向运行 **5 / 5** 通过。C13 来源父链、C08 强制每根绑定门禁、合法不同 binding 深度链、MAX 边界 Refresh 及五个容量场景也在上述全量中重新执行通过。

`latest-run.log` 保存逐场景结果及失败堆栈；`latest-run.json` 保存 UTC 起止时间、命令、SDK、结果计数、执行前后共同 Core 的54个 C# 文件、四个测试输入及契约文件的 SHA-256。`coreUnchangedDuringRun` 和 `testInputsUnchangedDuringRun` 均为 true。候选还包含共享工作区未提交源码，复核应以 JSON 中的源码摘要为准。该结果只覆盖本 Buff/Reaction 套件，最终共同候选验收由主会话执行。

```sh
dotnet run --project /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Buffs.Tests/Battle.Buffs.Tests.csproj --configuration Release
```

指定一个或多个名称子串可以筛选入口；多个子串采用 OR。没有匹配场景时退出码为 2。

```sh
dotnet run --project /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Buffs.Tests/Battle.Buffs.Tests.csproj --configuration Release -- B01_ E02_ F02_
dotnet run --project /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Buffs.Tests/Battle.Buffs.Tests.csproj --configuration Release -- D04_AdmittedOrdinaryTask
dotnet run --project /Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Buffs.Tests/Battle.Buffs.Tests.csproj --configuration Release -- R02_ R03_ E02_Reversing F03_
```

## Unity NUnit 共用入口

源码位于 `/Users/wepie/UnityProjects/ATFramework/Assets/unPack/Tests/Buffs/BattleBuffScenarios.cs`。本目录 csproj 直接递归编译当前 `/Users/wepie/UnityProjects/ATFramework/Assets/unPack/Script/Battle/**/*.cs`。Unity runner 可以直接调用单个方法，也可以与 Program 一样，枚举该类型的 public static 无参 void 方法，为每个方法生成单独 TestCase。

```csharp
ATFramework.Battle.Tests.BattleBuffScenarios.B02_PerLayerSourceSnapshotsAggregateTwentyFour();
ATFramework.Battle.Tests.BattleBuffScenarios.E02_ContextRulesMultiplyExactlyBeforeCritical();
ATFramework.Battle.Tests.BattleBuffScenarios.F02_DepthBudgetRollsBackEvaluateAndSubmit();
ATFramework.Battle.Tests.BattleBuffScenarios.B01_InfiniteRefreshNearMaxAtPreservesLegalFirstTick();
ATFramework.Battle.Tests.BattleBuffScenarios.E07_OncePerRootFalseCannotBypassBindingRootGate();
ATFramework.Battle.Tests.BattleBuffScenarios.C13_BudgetDiagnosticRetainsFailedRootProvenanceAndCausalChain();
```

尚未执行 Unity NUnit、Player 或 IL2CPP。本轮 dotnet 结果用于验证共同纯 C# 候选。

本轮新增入口均由现有反射 runner 自动发现，无需新增注册：

| 契约 | public static 无参入口 | 关键对照 |
| --- | --- | --- |
| T-E02 / G07 | `E02_ReversingLegalProcessorRegistrationKeepsWaveResults` | 反射取得共同 Core 实际内置处理器，经公开 registry 正序/反序合法注册；真实预览与提交核对同波100、后续波200、HP700及完整状态和事实 |
| T-R02 / G07 | `R02_WaitDefendIllegalAndActiveReserveFourWords` | 同一 Runtime 依次 Wait / Defend / 主动伤害；每轮插入四种非法输入和三次预览，正式合法根恰好预留4 word，非法与预览不改权威 |
| T-R03 / G07 | `R03_MultiTargetProbabilityAndReversedInputsKeepCausalTrace` | 角色输入正反 × 规则输入正反；8条5000BP规则、4个根、两个敌方目标，对照每规则一次参考概率与全部真实伤害、次序和根链 |
| T-F03 | `F03_FullAiPlannerSkipsBudgetFailuresAndAuthorityContinues` | 无预算故障对照选 Attack；Attack超限时完整 AI 选合法 Defend；Attack/Defend同超限时应急 Wait；正式接纳后继续下一决策 |

R03 的逐样本值、上下文、逻辑序号及 word 轨迹来自同种子的独立参考随机流；Runtime 侧核对每条规则的全部事实、损血、顺序和主流状态。公开 Runtime 没有逐原始样本日志，本例不声称直接读取了内部抽样日志。BindingId 在各 Runtime 内核对复用与独立性；跨输入组合比较含完整来源身份的语义事实轨迹，不要求按安装顺序生成的 BindingId 数字相同。

Unity 可达区入口为 `ATFramework.Battle.Tests.BattleBuffUnityPresentationTests.RuntimeMovementBuffExpandsReachableMeshBeyondBaseBudget()`，源码位于 `/Users/wepie/UnityProjects/ATFramework/Assets/unPack/Tests/Buffs/BattleBuffUnityPresentationTests.cs`。真实 Runtime 将基础3米增至6米后，用新快照重建同一 mesh，断言旧3米外有可绘制三角形、单轴延伸超过5.5米且所有角点仍在6米内。测试通过反射调用内部 ReachableArea / TurnDraft，并在 Dispose 后清理 EditMode 临时资源；仅完成 C# 静态编译和局部样式检查，Unity 实际执行由主会话负责。

`unity-presentation-static.log` / `unity-presentation-static.json` 保存静态验证命令、结果和输入摘要：当前54个 Core 源码、两份表现源码与该显示测试共同编译通过；显示测试再按现有 Unity 引用程序集边界单独编译通过，显示测试完整样式检查为0问题。原 Scenarios 的 layout-only 返回3项既存 LAY007，均与本轮修改前稿的嵌套三元式逐行相同，本轮新增部分未引入这些问题，未顺手重排旧代码。

## 覆盖矩阵

依据 `/Users/wepie/Documents/ChatGPT/framework/work/buff-attribute-roguelike-v0.2/CONTRACTS.md` 和 `VALIDATION.md`。下表的入口前缀均只对应本场景类中的实际方法，可用前缀运行。当前验收文档只定义 T-B01—T-B07，未定义 T-B08—T-B10；额外生命周期和快照用例分别归入 BExtra 与 E02，未自行新增验收编号。

| 验收编号 | 可调用方法前缀 | 实际执行与断言 | 结果 |
| --- | --- | --- | --- |
| T-B01 | `B01_`（5 个） | Independent 独立身份/首跳；Refresh 保留旧层与 Tick 预算；Infinite 在 MAX-10 施加、MAX-9 刷新，预览及提交保留 MAX 首跳，并推进到 MAX 实际扣7HP、只消费旧周期一次；StackAndRefresh 满层仅刷新；Replace 新身份、旧 Tick 失效且不额外预留 RNG | 5/5 通过 |
| T-B02 | `B02_`（1 个） | 来源攻击实际从 100 改为 200 后逐层捕获，再满层刷新；逐层减防 3，Tick 请求和实际损血均为 24，只有一个聚合伤害事实 | 1/1 通过 |
| T-B03 | `B03_`（1 个） | AT10/20 Tick；AT20 吟唱先使用旧防御，最后 Tick 再到期清理，Ready 前属性撤销，后续不补跳 | 1/1 通过 |
| T-B04 | `B04_`（2 个） | Refresh / StackAndRefresh 不补 uses / Charges / ICD，周期和事件预算分开；Replace 重建事件预算，周期重建另由 B01 断言 | 2/2 通过 |
| T-B05 | `B05_`（1 个） | 来源死亡前后真实属性变化，目标防御 Tick 时读取；SnapshotOnApply 请求 17、LiveAtTick 请求 7，来源死亡保留 DOT 归属 | 1/1 通过 |
| T-B06 | `B06_`（2 个） | 两角色和同角色不同能力来源独立，同能力才合并；指定来源移除；另场景验证过量后续请求不抢首致死归属及 Kill 反应 | 2/2 通过 |
| T-B07 | `B07_`（3 个） | 低优先级互斥拒绝/同优先级替换；Modifier 容量不足保留旧实例、属性和 Tick；共享标签/能力移除一个来源后继续有效，删除最后来源后能力拒绝 | 3/3 通过 |
| T-E01 | `E01_`（1 个） | HP60 受伤20，Before<50 不命中、After<50 命中，同波后续治疗不改写原事实 | 1/1 通过 |
| T-E02 | `E02_`（5 个） | 同波加攻后伤害读旧值、OnApply 后续波读新值；100×1.5×1.5=225，再暴击为450；来源/目标/能力过滤及末尾统一取整；反转 ContextRules 插入顺序结果一致；Buff ContextRules 冻结、刷新代数和撤销均参与实际伤害；真实内置处理器正反合法注册的候选、正式快照及事实一致 | 5/5 通过 |
| T-E03 | `E03_`（2 个），`E04_AdmittedRejectedApplicationsConsumeLastUse` | 新绑定不监听自身施加，监听之后事实；免疫/互斥/容量拒绝不产生 BuffApplied 成功事实 | 通过 |
| T-E04 | `E04_`（4 个） | 条件/目标失败和 0%/100% 不抽样；5000BP 失败保留抽样顺序且不扣最后 Charge/启动 ICD；准入后零伤害、免疫、互斥及容量拒绝仍消费最后 uses | 4/4 通过 |
| T-E05 | `E05_`（1 个） | AT100 双原始命中独立 Root，ICD 阻第二条；AT101 仍阻、AT110/120 恢复、Charges3 用尽后 AT130 不触发 | 1/1 通过 |
| T-E06 | `E06_`（1 个） | 请求100、实际损血7，50%吸血请求3；零实际损血不触发；保留旧 Amount 请求语义 | 1/1 通过 |
| T-E07 / C08 | `E07_`（3 个） | uses1 两规则仅第一条准入，耗尽先清属性但已准入任务执行；双向反伤同根止环，另一个原始根仍可触发；OncePerRoot=false 也受强制每根每绑定一次门禁约束 | 3/3 通过 |
| T-R02 / G07 | `R02_`（1 个） | Wait / Defend / 正式主动均固定4 word；非法命令、旧token、错误actor、非法目标的 Evaluate / Submit 均保留明确拒绝分类和完整权威；三次预览只改副本；真实防御与主动损血确认执行 | 1/1 通过 |
| T-R03 / G07 | `R03_`（1 个），`E04_ConditionTargetAndCertainProbabilityDoNotDraw` | 角色与规则输入四组合、四个根下逐条对照5000BP一次概率覆盖整个双目标集合；命中全体、失败全空，真实HP/有序事实/来源父链一致；0% / 100%不抽样由既有 E04 覆盖 | R03 1/1 通过；既有 E04 通过 |
| T-D01 | `D01_`（1 个） | 死亡前捕获170攻击/位置/标签，清理后属性回100；爆炸用捕获值和位置，仅命中范围内目标，事实归属与父链正确 | 1/1 通过 |
| T-D02 | `D02_`（1 个） | 同波两个死亡者各有最后一次 uses，双死亡规则仅第一条消费；账本独立、死亡 ActorId 排序稳定 | 1/1 通过 |
| T-D03 | `D03_`（1 个） | 爆炸杀死另一个带爆炸者，显式开/关 AllowChain 对照；正常 OncePerRoot 门禁另由 E07 验证，深度预算由 F02 验证 | 1/1 通过 |
| T-D04 | `D04_`（2 个） | 死亡反应结束后才判双方全灭 Defeat；普通已准入任务持有者先死亡后应跳过 | 2/2 通过 |
| T-F01 | `F01_`（5 个），`B07_CapacityRejectionPreservesOldInstanceAndSchedule`，`E04_AdmittedRejectedApplicationsConsumeLastUse` | 实例32后第33个、总层128后第129层、Modifier128后第129份、绑定64后第65个均真实 CapacityRejected；直接及已准入反应申请均保留旧实例/贡献/排程，最后uses和根EP正常付费、随机主流只进行合法根预留，随后旧Tick真实执行；单实例32层满额按C04只刷新，33层单次申请在Runtime准备阶段拒绝 | F01 5/5 通过；相关 B07/E04 通过 |
| T-F02 | `F02_`（4 个） | 九个不同 binding 通过 BuffApplied 阶段标签组成合法深度链；另验证 Admissions64 / EffectResults256 / RuleInspections4096；Evaluate 与 Submit 完整回滚全部公开状态，保留原决策可 Wait；诊断验证种类、根、路径、Used/Limit | 4/4 通过；诊断完整字段另列 C13 |
| C13 / T-F02（诊断） | `C13_`（1 个） | 真实双根8层成功对照和9层预算拒绝；强类型验证内容/工作/事件根、Owner/Source/Target、Rule/Binding/SourceIdentity、Wave/Depth、完整Origin坐标、Trigger/Parent事实、精确Facts9/Chain8、各根及候选累计消耗、普通跳过有界采样及截断标记 | 1/1 通过 |
| T-F03（本套件） | `F03_`（2 个）及 `F02_` | 完整 AI 排除真实 EffectResults 超限行动，正常替代 Defend / 应急 Wait 双分支均可正式接纳并继续；必须执行 Tick 超限回滚玩法，只发布一次 Faulted，强类型 BudgetDiagnostic 精确指向257/256、来源/绑定/目标/波次/根链与各根计数，后续5次 Advance 不重试；Evaluate/Submit 出口由 F02 验证 | F03 2/2 通过；F02 4/4 通过 |
| T-K01/T-K04（本套件） | `K01_`（1 个）及 `F02_` | 30次完整预览隔离 Buff/属性/RNG/排程/身份；紧接提交重执行的完整快照与有序事实一致；后续叠层不改旧快照，层容器只读；预算失败全回滚 | 通过；处理器异常的已有测试见跨套件映射 |
| 额外生命周期 | `BExtra_`（1 个），`E02_BuffContextSnapshotsFreezeAndOldExpiryCannotRemoveRefresh` | SourceHeld 显式释放保留 Infinite；刷新使旧到期失效，旧 ContextRules 和 ExpiryGeneration 快照保持冻结 | 通过 |

预算压力夹具均满足准备阶段单定义最多16个效果：效果预算通过多次 OnApply 后续波达到，考察预算通过真实不匹配监听达到，Advance 通过 Tick 及17条各含16效果且 Charges1 的合法反应达到。深度压力及 C13 使用九个同 RuleId、不同 SourceHandle 的绑定，默认 OncePerRoot=true，经 After 标签条件每波只匹配对应阶段，交替施加下一个标记 Buff。OncePerRoot=false 仅保留在专门验证强制 C08 门禁的独立场景中，不再用于构造预算循环。

## C13 真实 API 与来源

`C13_BudgetDiagnosticRetainsFailedRootProvenanceAndCausalChain` 使用公开 `BattleBudgetDiagnostic` 强类型断言。成功对照中，同 RuleId 的八个不同绑定真实执行；失败对照加入第九绑定，两个原始根各经过八层后，在第一个根的第九次准入处拒绝。Evaluate 和 Submit 的完整失败对象一致，权威快照保持原值。

`F03_MandatoryTickBudgetFaultsOnceAndKeepsGameplay` 还直接读取 `BattleFaultedPayload.BudgetDiagnostic`：第257次结果落地尝试超过256，Wave / Depth 均为1，Owner / Source / Target 均为3，SourceHandle为真实 `tick-overflow`，失败规则按Ordinal排序为 `overflow-8`，EffectPath精确到首效果及目标。该失败根只保留一条原始 Tick 伤害父事实，Chain仅含失败规则自身，不混入其他根或并列治疗；失败根 Outcomes / Admissions 为242 / 17，候选 Outcomes 为257，16个原始 Tick 根各自有账本。载荷在后续推进中保持冻结。

| 信息 | 实际公开字段及断言 | 权威数据来源 |
| --- | --- | --- |
| 内容与工作身份 | ContentId 为显式输入 buff-diagnostic-content-v1；WorkId 与事件 RootId 不同 | Definition.Version；真实 ContentLoader 已把内容摘要放在 Version，测试没有添加新 Core 属性 |
| 角色身份 | OwnerActorId=3、SourceActorId=3、TargetActorId=1、TargetActorIds=[1]；TriggerFact.SourceActorId=1、TargetActorId=3 | 失败绑定持有者与准入输出目标；触发事实分别保留原来源与目标 |
| 绑定及来源 | RuleId=diagnostic-counter；SourceHandle=diagnostic-binding-9；正 BindingId；SourceIdentity 为真实 Reaction 身份；BuffInstanceId 为空 | 失败的是持续来源绑定，本例不伪造 Buff 实例 |
| 失败位置 | FailureSite=ReactionAdmission，Wave=Depth=9，Used=Attempted=9，Limit=8；FactSequence为空 | 准入失败尚无新事实；ParentSequence和ParentFact指向第八层TriggerFact |
| 根链 | Facts包含depth0—8共9条；Chain仅含成功准入的8条；FactsTruncated=false | 真实 RootId 和 ParentSequence 回溯，不能混入另一根、旁支或被拒绝节点 |
| 根消耗与候选总计 | 失败根Admissions/Outcomes/MaxDepth=8/9/9；候选为16/18/9；另一根Admissions=8、MaxDepth=8 | 两根独立 RootUsages；各根考察、准入、落地数之和等于 CandidateUsage |
| 普通跳过 | 原因计数之和覆盖样本，样本数有界且根身份有效；截断标记与实际保留数一致 | SkipCounts / SkipSamples / SkipSamplesTruncated |
| 表来源 | Origin精确保留 ReactionRule/diagnostic-stage-9/effects [ReactionRule反应规则配置表.xlsx/Rules/J10]，祖先各保留自身坐标 | rule.Origin；真实 adapter 格式为 Table/RecordId/FieldPath [Workbook/Worksheet/Cell] |

Origin 是按真实 adapter 格式传入的固定坐标输入，用于验证来源保留。本套件未运行 LuBan 导出与字节加载，不能记为真实内容链验收。

## 跨套件只读覆盖映射

以下映射根据当前 Candidate / Numerics 源码核对。本 Buff 测试 writer 没有修改或代跑这些套件；通过数和最终同候选验收仍由主会话与对应 writer 提供。

| 验收项 | 已有入口与源码 | 已有断言与边界 |
| --- | --- | --- |
| T-F01 活动容量 | Candidate、Numerics 无等价 Runtime 满额申请场景；本次新增 F01_ 五个入口 | 真实覆盖32实例、32单实例层、128总层、128Modifier、64绑定，直接拒绝及已准入反应拒绝的旧状态、排程、随机和消费 |
| T-F03 AI候选预算出口 | Candidate FeatureScenarios.cs 的 ReactionDepthBudgetDiscardsPartialFactsAndRng、PartialBuffBudgetFailureDiscardsCandidate；Program.cs 的 BudgetRejectionKeepsDecisionAndDiagnostics；本套件 F03_FullAiPlannerSkipsBudgetFailuresAndAuthorityContinues | Candidate验证 EvaluateForPlanning 的预算不可用出口及权威回滚；本套件补充完整 BattleAiPlanner，固定clock和零移动预算排除其他回退原因，正常替代 Defend / 应急 Wait 双分支均验证正式接纳与后续权威可继续 |
| T-K04 处理器部分落地异常 | Candidate FeatureScenarios.cs 的 PartialBuffProcessorFailureKeepsLegacyFaultContract | 实际 Buff 和伤害落地后处理器抛出异常；InternalFailure分类、Actors/Timeline/来源账本/RNG全部回滚，只交付一次故障通知 |
| 随机完整候选与正常AI | Candidate FeatureScenarios.cs 的 RandomizedFeaturePreviewsAndAiKeepAuthorityUnchanged；Program.cs 的 RepeatedPreviewAndAiKeepAuthorityUnchanged | 完整预览及正常 BattleAiPlanner 规划不消耗权威随机、次数或冷却；不等同于超预算规划回退 |
| 数值溢出分类 | Candidate Program.cs 的 EvaluateOverflowDiscardsPartialWritesAndDeliversFaultOnce、SubmitOverflowDiscardsPartialWrites | 完整候选中溢出丢弃部分落地，保持既有故障契约；Numerics 的 ExactBoundaries、ContextAndCriticalStages 提供精确运算边界补充 |
| 数值与随机原语 | Numerics AttributeScenarios.cs 的 RunFixed/RunDifferential；RandomScenarios.cs 的 ReservationAndIsolation/BoundsAndProbability | 数值差分、Context精确乘法和随机流复制/预留/概率；不替代 Buff Runtime 容量、故障出口或处理器回滚验收 |

Candidate源码：`/Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Candidate.Tests/Program.cs`、`/Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Candidate.Tests/FeatureScenarios.cs`。Numerics源码：`/Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Numerics.Tests/AttributeScenarios.cs`、`/Users/wepie/UnityProjects/ATFramework/Tests/Standalone/Battle.Numerics.Tests/RandomScenarios.cs`。

## 状态与未验证边界

先前实测发现的 C13 父链混根、OncePerRoot=false 绕过 C08、T-D04 死亡持有者任务继续执行及 Infinite Refresh 首跳溢出，均在其他生产 writer 修复后通过当前公开 Runtime 回归。本 writer 只修改原 Scenarios、本 Standalone 目录和获授权的 UnityPresentation 测试及其 meta；NUM 的独立 partial 保持其 writer 独占。

当前64场景无失败，本轮未发现新增共享 Core 缺陷。Advance 的 Faulted 载荷已公开并传递结构化 BudgetDiagnostic，上述现场断言已真实运行通过。

T-E02 注册顺序互换、Wait / Defend / 非法命令预留矩阵、多目标一次概率与反序轨迹、完整 AI 预算回退均已补入上述入口。真正内容加载、Unity NUnit / Player / IL2CPP 以及性能门槛未由本套件验收；64场景通过不代表完整项目或最终共同候选已放行。
