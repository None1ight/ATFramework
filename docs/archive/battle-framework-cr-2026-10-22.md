# AT 战斗框架 CR：缺陷、魔法数字与优化顺序

## 修复与复审结果

**CR-01～CR-08 已完成代码修复；下文保留初次评审时的触发条件和证据。**

| 问题 | 最终处理 |
|---|---|
| CR-01 暂停重开挂起 | Bind 强制同步播放器暂停状态；同步失败明确 Faulted |
| CR-02 旧 AI 回退故障 | 当前角色与决策令牌匹配后，才允许升级兜底失败 |
| CR-03 旧场景镜头引用 | 实际运行 writer 更新场景；新增缺失组件与独立镜头资产检查 |
| CR-04 准备校验不足 | 共享核心定义校验、字段路径、派生伤害/组合 AT 上界、Demo 时间/速度/窗口校验 |
| CR-05 窗口漏判 | 在 Tick 与有效窗口的交集中求最早扇形/可见性交点，按事件时刻协调接触 |
| CR-06 配置版本分歧 | 每次新开局复制配置；统一重建消费者；当前场与失败重试冻结 |
| CR-07 正常移动误超时 | 路径/速度与串行动作先计正常预算，再追加异常余量；暂停不计时 |
| CR-08 降级诊断丢失 | AI 指标和批次完成状态写入有界队列，导出保留截断计数 |

同时完成：显式 AI 策略、可配置移动/伤害系数、语义化常量、共享地图/体积来源、缓存不可变快照及中文注释。

### 独立复审补修

两位执行者交叉只读检查其他模块，主线程回读并统一运行测试。复审发现并修复：

- **组合 AT 溢出**：吟唱与恢复分别合法仍可能在相加时溢出；准备阶段按角色速度验证实际分段公式，保留合法极值。
- **微小速度不前进**：极小正数在 float 位移中下溢或舍入；播放策略统一最低 `0.1` 米/活动秒，并明确拒绝不支持的值。
- **真实接入回归**：Unity PlayMode 捕获 float 半径扩宽后被严格 double 导航接口拒绝；新增 `NavigationRadius` 保留原始精度，真实空间回归覆盖点/路径/整段路径。
- **writer 编译缺口**：补齐独立镜头版本遗漏的 `SpineCharacterView` 命名空间引用，再实际运行资产生成。

Controller 的进一步按职责拆分留作后续维护，不在修复阶段同时搬移全部输入、入场和恢复代码。确定性回放、联机与反击链也未纳入本次交付。

最新测试、证据目录和验证限制见 [验证记录](battle-framework-validation.md)。本轮只创建本地提交，不推送。

### 本地提交索引

| 提交 | 范围 |
|---|---|
| `2fe0c13` | 核心定义、AI 策略、派生数值校验与核心回归 |
| `14b04d5` | 会话暂停同步、快照缓存与诊断历史 |
| `07d6a2c` | 表现时长预算、活动时间与播放回归 |
| `9c37172` | Demo 配置/连续命中/导航精度及生成资产 |

开发指南、验证记录和本报告另列一笔文档提交，便于按模块查阅。

## 初次评审结论

**核心方向可以保留，下一步先修生命周期与交付缺口，再集中数值语义和配置来源。**

纯 C# 核心、QF 会话和 Unity 空间接口已经形成清楚边界。默认 Demo 的 AT 公式、同刻吟唱优先、整批伤害和死亡条目失效，在本次源码核对中未发现明显算错。

当前不足主要集中在四处：会话与表现的状态同步、配置的校验/生效时机、Demo 里重复的规则数据，以及生成资产与源代码没有一起更新。

### 范围与证据

- 基线：`main` / `8ccc3cc`，包含本次框架的 7 个本地提交。
- 审查：并行检查核心规则、QF 生命周期、Unity/Demo/空间适配，主线程回读关键调用链和文件行号。
- 初次评审只做静态 CR；当时没有修改运行代码、生成资产、运行测试或创建提交。后续修复结果以本文开头和验证记录为准。
- 本次写入：本报告，以及根目录 `AGENTS.md` 的中文注释和数值管理约定。
- 工作区已有探索、森林、渲染等未提交变化，不作为本次框架实现一起评判或清理。

**之前的 57/57 EditMode、26/26 PlayMode 和 Player 证据不能直接证明 `8ccc3cc` 的新增改动。** 最后的 Demo 自包含修复发生在那些验证之后；测试通过也没有覆盖下文的全部操作序列。

以下“确认缺陷”及链接记录初次评审基线，不代表修复后仍存在；旧行号只用于查阅历史。当前实现和实际回归以本文开头及验证记录为准。

## 1. 优先修复的行为与交付问题

### CR-01 / P1：F5 确认重置后，播放器可能一直暂停

**触发：F5 打开重置确认 → 确认重置 → 再进入战斗。**

F5 将会话和播放器暂停。重置时 `Unbind()` 把会话的 `IsPaused` 清成 false，但 `BattleDemoPlayback.Cancel()` 保留自己的 `paused=true`。重新绑定后请求 false，又被会话的“值相同则返回”跳过，没有同步到播放器。

下一批结果开始播放后，播放协程和看门狗都因 paused 不计时，可能永久停在 Playing。这是默认操作可触发的缺陷，优先级最高。

建议：Bind 后强制把当前暂停状态同步给新端口；明确复用播放器在绑定、取消、解绑后的状态。不能仅让两个对象分别维护一个默认 false。

后续验证：从探索、决策和播放三个阶段分别 F5 确认重置，再开下一场，检查首批播放完成且逻辑时间能继续。

证据：[F5 与重置](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:245)、[重置入口](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:693)、[会话暂停早退](../Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:185)、[播放器取消](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs:46)、[看门狗暂停](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs:181)。

### CR-02 / P2：AI 旧回退计划被拒绝，会被升级为整个战斗故障

**触发：生成预算/超时回退计划，提交成功后重复提交同一计划；或者保存旧计划，在决策变化后再次提交。**

核心本来会返回 NotAwaitingDecision、WrongActor 或 StaleDecisionToken。`BattleAiPlanner.Submit()` 却把 fallback 的所有拒绝都升级为 Faulted，导致正常局面因为一个过期请求而停止。

当前会话缓存的正常调用顺序降低了触发概率，但纯核心公开辅助入口仍可被独立使用者调用，不能依赖调用者绝不重复。

建议：先验证计划归属的 ActorId/DecisionToken。过期拒绝照常返回；只有当前有效决策的兜底待机因空间/规则不变量破坏而失败，才停机。

后续验证：重复 fallback 和跨 token fallback 均不能改变合法的新局面；当前决策下真实不可走的兜底仍按错误处理。

证据：[AI 回退提交](../Assets/unPack/Script/Battle/BattleAiPlanner.cs:208)。

### CR-03 / P2：提交的场景仍绑定未提交的旧镜头脚本

**触发：干净检出当前提交后直接打开 ATBattleDemo 场景。**

`8ccc3cc` 已将 writer 改为创建 `BattleDemoCameraRig`，但已提交场景的 camera 组件仍引用旧 GUID `fb6c756c11da4820915d5e31119e3ec8`。它对应工作区未跟踪的 `ExplorationCameraRig.cs.meta`，不是新组件的 GUID `29a06eaaef694d51a4e24741ba6a6138`。

因此场景会出现 Missing Script。Controller 在运行中补一个新组件，不能替代生成资产完整、干净检出可用的要求。

建议：通过 `BattleDemoAssets.CreateOrUpdate()` 更新场景并连同 `.meta` 提交；检查场景无缺失组件、camera 明确绑定新 rig。不要手改场景 YAML 来掩盖 writer 与产物差异。

证据：[旧场景组件](../Assets/BasePack/Scene/ATBattleDemo.unity:344)、[writer 的新组件](../Assets/unPack/Editor/Battle/BattleDemoAssets.cs:110)、[新脚本 GUID](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoCameraRig.cs.meta:2)。

### CR-04 / P2：准备阶段没有完整校验可调参数

**触发：调入非法属性、无效攻击窗口或非有限的表现时长。**

Prepare 主要检查资源引用，CaptureDefinition 只是构造数据。SPD≤0 可以先进入探索，直到开战才拒绝；`AttackDuration < AttackWindowStart` 会使原野攻击永远没有有效命中；`EntryDuration=Infinity` 会令入场循环一直等待。

建议：准备前统一验证核心数据和 Demo 参数，返回字段路径及原因。至少校验数值有限、时长/速度合法，以及 `0 ≤ WindowStart ≤ WindowEnd ≤ AttackDuration`。防御与伤害的派生数值也应有明确上限：目前 `MagicAttack=int.MaxValue` 可通过准备，但派生伤害转 int 时会溢出并使预览 Faulted。

后续验证：上述配置在 DemoReady 前被明确拒绝；不能进入探索或等待用户开战后才暴露问题。

证据：[Prepare](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:145)、[入场循环](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:548)、[核心准备校验](../Assets/unPack/Script/Battle/BattleRuntime.cs:114)、[派生伤害](../Assets/unPack/Script/Battle/BattleRuntime.cs:469)。

### CR-05 / P2：原野攻击的窗口检测依赖 Tick 步长

**触发：敌人在同一 Tick 的后半段进入扇形，且已接近有效窗口结束。**

代码只在本 Tick 的一个 hitFraction 取样，不能覆盖整个有效时间区间。例如 elapsed=0.28、dt=0.05，敌人在取样点距领队1.81米、以2米/秒向内移动：0.285时已经进入1.8米且尚未超过0.30窗口，但本帧只检查0.28，下一帧已超窗；较小步长却可能命中。

建议：求本 Tick 与攻击窗口的交集，在该区间检查相对运动的最早扇形命中，再与接触开战按现有优先级协调。该例为静态数值推导，后续需要实际回归验证。

证据：[攻击单点取样](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoExploration.cs:122)。

### CR-06 / P2：替换配置后，消费者持有不同版本

**触发：GameplayReady 后调用 Configure(newConfig)，再重新开始 Demo。**

Configure 只替换 Controller 字段。Exploration 保留创建时的旧 config 引用，PlaybackSpeed 又在播放器构造时按值捕获。Reset 重新捕获核心定义，却不更新这两个消费者。

结果是：核心技能值采用新配置，探索速度/攻击窗口等可能仍用旧对象，播放速度也不会随 Reset 更新。现有测试在 Ready 后 clone 配置再 Configure，能证明核心规则冻结，却不能证明整份 Demo 配置都正确生效。

建议：区分“准备前配置”“本场冻结规则”“表现策略”三种生命周期。Configure 若只允许准备前使用，应明确拒绝运行中替换；若支持重配，必须由统一重建/绑定入口更新所有消费者。

证据：[Configure](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:115)、[消费者创建](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoController.cs:169)、[速度捕获](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs:31)、[测试中的配置替换](../Assets/unPack/Tests/BattleDemo/PlayMode/BattleDemoAcceptanceTests.cs:29)。

### CR-07 / P2：正常低速移动会被看门狗误判超时

**触发：将 PlaybackSpeed 调低，例如5米路径使用1米/秒播放。**

普通批次固定3秒超时，移动本身就需要5秒；看门狗会中止正常播放并直接把视图同步到批次终态，跳过剩余反馈。问题不是3/5秒有无需求依据，而是它被用于整批总时长，与可调移动时长没有协调。

建议：分开“正常路径播放预算”与“异常回调等待上限”，或用路径长度/速度及本批动作段计算合理总预算。保留取消和暂停时钟语义。

证据：[播放器速度](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs:31)、[固定超时及跳转终态](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoPlayback.cs:174)。

### CR-08 / P2：AI 回退和播放降级没有保留完整诊断历史

PlanAi 只取 Diagnostic，候选数、查询数、耗时和 IsFallback 未写入持久诊断；完成回调同样只覆盖单条 Diagnostic。下一次规划会覆盖旧原因，F1 的事件日志也不能完整解释为何出现回退待机或超时跳转。

建议：记录结构化规划/播放结果，至少带 SessionId、BatchId、fallback、候选数、查询次数、活动耗时、状态。面向开发者记录降级，玩家界面继续使用可理解提示。

证据：[规划结果消费](../Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:131)、[完成回调](../Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:226)、[已有但未消费的指标](../Assets/unPack/Script/Battle/BattleAiPlanner.cs:23)。

## 2. 魔法数字应怎样整理

**目标是让数字的意义和来源明确，而不是把每个数字改成常量名。**

| 类别 | 现有实例 | 建议归属 |
|---|---|---|
| 可调玩法 | 每米移动AT=10、火球基础伤害10和倍率1.2 | BattleRules/技能参数；开战冻结并验证合法范围 |
| 策略选择 | `AttackRange > 2` 决定远程AI | 显式 `AiStrategy`/原地优先策略；不能只给2取个常量名 |
| 地图事实 | ±11.65/±7.65、规则层31 | 从地图边界、角色半径与规则碰撞配置推导 |
| 当前能力限制 | 导航半径0.35 | 统一受支持半径定义；角色体积、占位、烘焙和查询一起校验 |
| 派生距离 | 0.699 | 从双方半径之和减去占位容差得出；不要多处手工抄值 |
| 规则/单位定义 | 基准速度100、毫米换算1000、最少1AT | 按所属规则命名，中文注明单位/取整方式 |
| 不同语义阈值 | AI多个0.01 | 分别命名射程内缩、候选去重和最小接近收益 |
| 表现策略 | 普通3秒/技能5秒、插值步长0.05秒、动作短延时 | 表现策略/模块常量，解释活动时间与低帧率行为 |
| 样例内容 | H01～E02默认属性、F局面坐标、占位特效颜色 | Demo内容定义；不用强行推广成核心全局常量 |

### 优先改的四处

1. **AI策略阈值**：[BattleAiPlanner.cs:126](../Assets/unPack/Script/Battle/BattleAiPlanner.cs:126)。调E01射程到2.1米就会隐式变成原地优先策略，伤害/射程调参不应顺带改策略。
2. **地图/碰撞来源**：[BattleDemoExploration.cs:242](../Assets/unPack/Script/Unity/Battle/Demo/BattleDemoExploration.cs:242)。边界、层31和半径已在空间配置中存在，探索却另写一套；地图变化后容易分歧。
3. **移动/伤害配置缺口**：[BattleRuntime.cs:307](../Assets/unPack/Script/Battle/BattleRuntime.cs:307)、[BattleRuntime.cs:469](../Assets/unPack/Script/Battle/BattleRuntime.cs:469)。当前改这类技能/移动数值仍需改核心，旧冻结定义也保存不了旧系数。
4. **查询预算预留4次**：[BattleAiPlanner.cs:85](../Assets/unPack/Script/Battle/BattleAiPlanner.cs:85)。应命名并解释最终校验包含的查询；以后多加一项校验时要同步预算断言。

建议名称示例：`MovementAtPerMetre`、`CandidateMergeDistanceMetres`、`AttackRangeInsetMetres`、`MinimumApproachGainMetres`、`ReservedSubmitQueryCount`、`NormalPlaybackTimeoutSeconds`。命名必须与实际单位一致，配置化后也要保持单一来源。

## 3. 架构优化点

### 保留的设计

- 核心不持有Transform、QF容器或Spine对象；空间接口允许替换适配器和测试替身。
- 意图不携带最终伤害/命中列表；Evaluate与Submit共用规则，正式提交重新校验。
- 当前角色决策权、延迟吟唱与角色就绪分离；ActionId和ReadyGeneration负责旧条目失效。
- 结果事件带前后状态；会话拥有表现门禁，核心可独立推进。
- 快照不可变，重试复用初始定义；不需要为本版引入ECS或完整GAS式能力系统。

### 先减重复工作，再考虑大规模拆分

`Session.Snapshot` 每次访问都创建完整快照。Panel每帧Refresh和Controller条件判断会反复取同一个版本，触发Actor集合复制及Timeline排序。4人Demo未量测出性能瓶颈，但重复工作在源码中明确存在。

先在一次UI刷新内复用局部快照；再考虑会话在成功迁移/故障时缓存不可变快照。Evaluate可能把核心置Faulted，因此缓存更新不能只看Submit和Advance。不要直接把所有集合改成共享可写引用来省分配。

证据：[Session.Snapshot](../Assets/unPack/Script/HotUpdate/Battle/BattleSessionSystem.cs:29)、[核心快照构造](../Assets/unPack/Script/Battle/BattleRuntime.cs:414)、[UI刷新](../Assets/unPack/Script/Unity/Battle/UI/BattleDemoPanel.cs:54)。本次没有做性能采样，不给收益百分比。

### 按变化原因拆 Controller

`BattleDemoController` 约860行，同时负责准备、地图显示、输入草稿、选目标、展开、世界恢复和调试。CR-06的配置版本分歧就是这些生命周期挤在同一入口后的实际后果。

建议逐步提取：

| 变化来源 | 可提取职责 | 保留的协作入口 |
|---|---|---|
| 菜单与选点变化 | ActionDraft/SelectionController | 生成意图，调用统一Evaluate/Submit |
| 入场与恢复变化 | EncounterPreparation/WorldRecovery | 生产探索恢复快照与战斗初始快照 |
| 场景准备变化 | DemoComposition/Bindings | 绑定资源、空间、角色、会话 |

先修行为与参数生命周期，再按这些边界搬代码；不同时引入多套Manager、全局事件链或每技能一层继承。

### 明确样例限制与可复用核心

Demo里 `1/2=我方、3/4=敌方`、固定4人、actorId-1索引Prefab可以作为样例约定，但应集中到阵容定义/角色映射。若要换成3v3或非连续编号，需要先拆除这些约定；不能把当前Demo配置资产当成通用编队编辑器。

角色半径0.35是当前导航实现支持限制，不应直接开放任意Inspector值，直到烘焙与体积查询支持同步变化。

### 日志容量与诊断接口

会话用 `2048` 作为trace截断上限，满后RemoveAt(0)，会静默丢失早期记录。建议命名 `MaxTraceEntries`、环形/队列存储并记录丢弃数量；是否保留完整指令历史需单独定义。会话回复的Reason目前混合错误码与说明，后续可提供明确枚举与独立Diagnostic。

纯回放、反击链和联机权威继续留作后续需求，不作为本轮优化前提。

## 4. 中文注释约定

**已将项目约定写入根目录 [AGENTS.md](../AGENTS.md)。**

优先解释：为何这样分层、谁拥有资源、何时允许写状态、数值使用什么单位、同刻怎样排序、何时作废旧条目。

```csharp
// 射程内缩只用于生成AI候选点，单位米；它不是范围判定的全局误差。
private const double AttackRangeInsetMetres = 0.01;

// 绑定后主动同步播放器状态，避免复用端口保留上一场的暂停标记。
// 每次只处理一个有效阶段，防止表现尚未消费就提前结算未来结果。
```

上述约定已用于本轮修改。第三方、许可证和生成产物不批量翻译；自有模块逐步改善本次触及的注释，不机械地逐行加注释。

## 5. 建议的优化批次

| 批次 | 改动范围 | 完成条件 |
|---|---|---|
| R1 生命周期修复 | CR-01、CR-02及对应回归 | 暂停重置不挂起；旧AI计划普通拒绝不故障 |
| R2 资产与证据闭合 | CR-03、重生成场景、修订验证记录 | 干净检出无Missing Script；当前源码版本有明确证据 |
| R3 配置与数值语义 | CR-04、CR-06、显式AI策略、地图/伤害/移动参数来源 | 准备即拒坏配置；新开局与重试生效范围一致 |
| R4 输入窗口与表现 | CR-05、CR-07、CR-08 | 不同步长命中一致；合法慢速播放不误超时；降级可追踪 |
| R5 可维护性 | 局部快照复用、Controller按职责拆分、中文注释 | 行为不变且模块生产/消费链清楚，无新增全局管理器 |

每个批次独立提交，先验证目标操作链，再决定是否需要更广回归。本轮已落实 R1～R4 及 R5 中的快照缓存、队列和中文注释；Controller 全面拆分留待后续。

## 6. 初次评审的限制与文档缺口（历史）

- 本轮结论基于源码和静态数值推导；P1/P2尚须在修复阶段形成可复现测试证据。
- 既有自动测试覆盖默认流程，未覆盖“F5暂停后确认重置”“旧fallback再提交”等重要序列；通过数量不能代表状态组合完整。
- `8ccc3cc` 将Demo改为独立移动/镜头后，旧验证记录仍称Demo复用3C组件；需要改为准确的代码版本与覆盖范围。
- README仍有“战斗核心尚未实现”旧说明；验证记录末尾“未做Git提交”也已过时。建议随R2更新，保留真实历史时间而不追改旧测试结论。
- 多处英文注释和压缩成一行的状态迁移使学习成本偏高。中文注释优先解释原因；复杂条件和关键迁移应正常展开，不靠堆注释弥补难读代码。
- 未执行性能采样，不将Snapshot分配直接定性为已发生的卡顿。

后续阅读：[开发指南](battle-framework.md)、[历史验证记录](battle-framework-validation.md)。
