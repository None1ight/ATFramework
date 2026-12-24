# 抽象时间线（方案 B）与 Effect 数值上移重构实施计划

- **目标仓库**：`ATFramework`（分支 `main`，基线 Commit `7e11286`）
- **状态**：**已完成并归档**（Phase 0 `bc92c5e` → Phase 1 `12dbee9` → Phase 2 `f437eba` → Phase 3 `658847e` → Phase 4 `faefdbc` → Phase 5 见提交历史）
- **配套图解**：`Reports/abstract-timeline-plan-b.html`（通用回合制时间线方案 B 图解说明，本地参考文件未纳入仓库）
- **工作区保护**：基线工作区中已存在无关修改（`Assets/BasePack/Configs/Rendering/UniversalRenderPipelineGlobalSettings.asset` 及 `Assets/unPack/ThirdParty/UnityTemplate/` 删除）和 `Reports/` 目录；执行过程中严禁 `git add .`，不得重置或混入无关文件。

---

## 一、重构目标与已确认决策

本次重构解决两个架构耦合点，最终达到**“后续接入不同回合制游戏无需侵入式修改战斗核心”**且**“技能/Buff 数值配置单一来源、无冗余重复”**：

1. **通用抽象时间线（定稿：方案 B）**
   - 保留现有单调有序时间轴底座与 `Generation` 惰性失效、`BattleWorldData.Fork() → Execute → Adopt` 事务回滚，不推倒重造多套队列引擎。
   - 抽离 **3 个可插拔接缝**：排程与重排策略（`IBattleSchedulePolicy`）、三模式决策窗口（`BattleDecisionWindow`）、以及 Buff/吟唱/冷却的双轨寿命（轴刻度 + 生命周期信号）。
   - 覆盖 6 类主流回合制：AT 制（空之轨迹）、跑条拉推条（崩铁/阴阳师）、经典大回合（八方/P5）、阵营战棋+多 AP（火纹/XCOM）、卡牌连打（杀戮尖塔）、同步盲选（宝可梦/梦幻西游）。
   - 首期完整迁移现有 AT 玩法为默认策略 `AtSchedulePolicy`（100% 零回归），新增大回合参考实现 `RoundSchedulePolicy`，并为模式 B（持续多动窗口）与模式 C（`CollectBatch` 同步集齐）补齐核心契约测试。
2. **Effect 剥离具体数值，上移到 Skill / Buff / Reaction / Relic**
   - Effect 退回纯“行为/公式模板”，不再在多态 Effect 字符串或 Spec 里写死伤害、倍率、治疗量、层数。
   - 宿主（Skill / Buff / Reaction / Relic）持有清晰的常用数值列 + 可选命名参数槽（`BattleEffectParameters`），执行时通过 `BattleEffectContext.Parameters` 喂给 Processor / PostProcessor。
   - Buff / Relic 支持直接内联简单属性修饰（`inlineMods`），消除 `Modifier` 表的碎片化条目；复杂派生属性按需保留引用能力。
3. **同步清理历史包袱**
   - 移除 `BattleRules`（C# 与 Excel）中的旧火球与普攻重复字段（全部由 `Ability` 唯一定义）。
   - 将旧 `BattleStatus`（`BattleStatusComponent` / `BattleStatusState` / `BattleTimelineKind.StatusTick` / `TbStatus`）收拢进统一 Buff 与双轨时间线体系，避免双套状态周期维护成本。
   - 清理 `BattleEffectDefinition` 旧标量投影冗余，仅在外层保留必要平滑边界（如四指令到 `AbilityId` 的轻量映射，不影响现有 Demo 快捷键与 Session 入口）。

---

## 二、不可破坏的核心不变量（Invariants）

所有阶段必须满足以下约束，任何一步不得违背：

1. **纯 C# 边界**：`ATFramework.Battle.Core` 不得引入 `UnityEngine`、`QFramework`、`Spine` 或任何表现实现。
2. **事务原子性**：`Evaluate` 不改动正式状态、不消耗正式随机流；`Submit` 与 `Advance` 必须在 `BattleWorldData.Fork()` 副本上完成全部计算后整体 `Adopt`，拒绝或异常时丢弃副本。
3. **时间轴主刻度严格单调**：有序轴弹出的有效条目必须满足 `entry.Tick >= currentTick`；同刻度动态重排（如大回合内加速、戏法空间）通过 `SortKey` + `Generation` 失效完成，绝不允许 `Tick` 倒退。
4. **AT 玩法零回归**：挂载 `AtSchedulePolicy` 时，现有 AT 速度折算（向上取整至少 1）、同刻优先级、先制开局、延迟吟唱重查目标、反应链、Buff 叠层、自由试走凭证与三图 Demo 流程行为保持一致。
5. **表现与会话解耦**：播放完成回调仍只解除 `BattleSessionSystem` 门禁，由外部显式 `Pump()` 推进；`SessionId / BindingId / DecisionToken` 隔离不减弱。
6. **代码规范与提交纪律**：遵守 [AGENTS.md](../../AGENTS.md) 与 [docs/csharp-code-style.md](../csharp-code-style.md)（4 空格、LF、Allman 大括号、中文 XML 注释）；每个 Phase 完成后做独立本地提交，**绝不主动 `git push`**。

---

## 三、核心架构与接口契约设计

### 3.1 广义有序时间轴底座（`Assets/unPack/Script/Battle/Timeline/`）

1. **五元组时间轴条目（`BattleTimelineEntry`）**
   ```csharp
   // 排序优先级：Tick 升序 → Priority 升序 → SortKey 升序 → OwnerId 升序 → CreationSequence 升序
   public sealed class BattleTimelineEntry
   {
       public long Tick { get; }               // 严格单调主刻度
       public int Priority { get; }            // 插队(Immediate) < 延迟落地(CastComplete) < 周期(Tick) < 到期(Expire) < 决策(Decision) < 阶段边界(Signal)
       public long SortKey { get; }            // 同刻度同优先级动态排序键（AT 制为 0；大回合为 -Speed；宝可梦为 -MovePriority*100000 ± Speed）
       public BattleTimelineEntryKind Kind { get; }
       public int OwnerId { get; }             // 角色 ID 或阵营编码
       public long CreationSequence { get; }
       public long Generation { get; }         // 惰性失效代数，用于变速重排 / 刷新 / 破防取消
       public long? ActionId { get; }
       public long? InstanceId { get; }        // Buff 实例 ID 或队列作业 ID
       public string SignalKey { get; }        // 阶段信号条目专用（如 RoundStart / RoundEnd / PhaseStart / PhaseEnd）
   }
   ```

2. **三模式决策窗口（`BattleDecisionWindow`）**
   ```csharp
   public enum BattleWindowCommitMode
   {
       ImmediateSingle,      // 模式 A：单人单动，Submit 后立刻结算并由策略关窗（轨迹 / 崩铁 / 八方）
       ImmediateContinuous,  // 模式 B：单人多动或全阵营任选，Submit 立刻结算但可保持窗口开放直到主动 EndWindow（战棋 / XCOM / 杀戮尖塔）
       CollectBatch          // 模式 C：全员盲选，Submit 仅校验并暂存进 PendingIntents，全员交齐后统一排序入轴执行（宝可梦 / 梦幻西游）
   }

   public sealed class BattleDecisionWindow
   {
       public long DecisionToken { get; }
       public BattleWindowCommitMode CommitMode { get; }
       public IReadOnlyList<int> AllowedActorIds { get; }   // 单人模式下长度为 1
       public bool AllowEndWindow { get; }                  // 允许提交显式 EndWindow 意图
       public int? PrimaryActorId => AllowedActorIds.Count == 1 ? AllowedActorIds[0] : (int?)null;
   }
   ```
   - 为平滑过渡，现有 `BattleViewSnapshot.DecisionActorId` 映射为 `DecisionWindow?.PrimaryActorId`。
   - `BattleActionIntent` 新增轻量控制意图：`BattleActionIntent.EndWindow(actorId, decisionToken)`（仅当 `AllowEndWindow == true` 时合法）。

3. **排程与重排策略（`IBattleSchedulePolicy` & `IBattleScheduleState`）**
   - `IBattleScheduleState` 存放策略专属可变状态（例如大回合当前 `Round` 号、战棋每角色剩余 AP、宝可梦 `CollectBatch` 暂存意图列表、跑条制剩余路程），必须实现 `IBattleScheduleState Clone()` 并挂在 `BattleWorldData.ScheduleState` 上随 `Fork()` 深拷贝。
   - `IBattleSchedulePolicy` 为无状态策略对象，持有在 `BattleWorld` 中（与 7 个组件同生命周期）：
     - `IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial)`
     - `void Initialize(BattleExecutionContext context)`：开局排入首轮时间轴条目。
     - `BattleSchedulePreview PreviewAction(BattleReadContext context, ActorViewSnapshot actor, BattleAbilityDefinition ability, double pathLengthMetres)`：返回预演落点刻度、下次就绪刻度及可选展示标签。
     - `void OnActionCommitted(BattleExecutionContext context, int actorId, BattleAbilityDefinition ability, long actionId, double pathLengthMetres)`：行动结算后决定关窗重排或刷新窗口继续。
     - `void OnWindowEnded(BattleExecutionContext context, int actorId)`：处理模式 B 玩家主动结束回合/阶段，广播对应 `TurnEnd / PhaseEnd` 并关窗。
     - `void OnBatchIntentCollected(BattleExecutionContext context, BattleActionPlan validatedPlan)`：处理模式 C（`CollectBatch`）暂存，集齐后按策略 `SortKey` 一次性排入有序轴执行。
     - `void OnSignalEmitted(BattleExecutionContext context, BattleLifecycleSignal signal)`：收到 `RoundStart/End`、`PhaseStart/End` 等条目时推进策略内部阶段与下一轮排程。
     - `void OnActorAttributeChanged(BattleExecutionContext context, int actorId)`：属性（如速度）变动时决定是否作废旧 `Generation` 并重排。
     - `void OnActorDied(BattleExecutionContext context, int actorId)`：死亡清理策略侧私有待办（如撤回未执行的 `CollectBatch` 意图或待动标记）。
     - `bool TryInsertImmediate(BattleExecutionContext context, int actorId, long? actionId, string tag)`：在 `Tick = context.Tick, Priority = Immediate` 插入紧急行动（S-Break / 大招插队 / 1 More / 追击）。
     - `bool TryAdjustProgress(BattleExecutionContext context, int actorId, long deltaOrBp)`：供拉条/推条/加速效果调整进度。
     - `IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(BattleReadContext context, int maxEntries)`：输出通用 UI 预览条目（含 `ActorId / Kind / DisplayLabel / GroupIndex`）。

4. **双轨生命周期（`BattleDuration` & `BattleLifecycleSignal`）**
   ```csharp
   public enum BattleLifecycleSignalKind
   {
       RoundStart,
       RoundEnd,
       PhaseStart,   // 携带 Team
       PhaseEnd,     // 携带 Team
       TurnStart,    // 携带 ActorId
       TurnEnd       // 携带 ActorId
   }

   public enum BattleDurationMode
   {
       TimelineTicks,    // 轨道 A：按有序轴主刻度流逝（AT / AV 刻度）
       LifecycleSignal,  // 轨道 B：订阅标准信号（匹配 SignalKind + Owner/Team），收到 1 次计数 -1
       EventUses,        // 战斗事实触发次数（反应准入消耗）
       SourceHeld,       // 跟随来源句柄存续
       Infinite          // 永久直到显式移除或死亡
   }
   ```
   - `BattleBuffDefinition`、`BattleTimingDefinition`（吟唱延迟）和 `BattleReactionRule`（冷却）均使用统一的 `BattleDuration`（含 `Mode`、`Amount`、`SignalKind`），不再各自硬编码 `At` 算术。
   - 当有序轴弹出信号条目或角色行动结束时，`BattleTimelineComponent` 调用统一入口 `EmitSignal(context, signal, events)`，自动驱动所有订阅该信号的 Buff 周期跳/到期、蓄力落地与冷却递减。

---

### 3.2 Effect 剥离具体数值与宿主参数化

1. **不可变宿主数值包（`BattleEffectParameters`）**
   ```csharp
   public sealed class BattleEffectParameters
   {
       public int BaseValue { get; }                          // 主固定值（直伤 10、治疗 35、火球基础 10、反伤 6）
       public int ScaleBp { get; }                            // 主属性缩放基点，10000 = 100%（普攻 10000、火球 12000、战意重击 15000）
       public int Stacks { get; }                             // 主施加层数（默认 1）
       public IReadOnlyDictionary<string, long> Extra { get; } // 多效果技能的可选命名参数槽（如 heal=20, buff2Stacks=2）

       public int ResolveBaseValue(string valueKey = null);
       public int ResolveScaleBp(string scaleKey = null);
       public int ResolveStacks(string stacksKey = null);
   }
   ```
   - 宿主挂载点：
     - `BattleAbilityDefinition.Parameters`（技能主数值与扩展槽）
     - `BattleBuffDefinition.OnApplyParameters` & `BattleBuffDefinition.TickParameters`（施加与周期各自独立数值）
     - `BattleReactionRule.Parameters`（反应数值，如荆棘反伤 `BaseValue = 6`）
   - `BattleEffectContext` 增加只读属性 `BattleEffectParameters Parameters`；准备阶段统一校验“技能/Buff/反应使用的每个 Effect 所需参数键存在且数值在合法区间”。

2. **内置纯行为 `BattleEffectSpec`（剥离硬编码数字）**
   - `BattlePhysicalDamageSpec(string valueKey = null, string scaleKey = null)`
   - `BattleMagicDamageSpec(string valueKey = null, string scaleKey = null)`
   - `BattleDirectDamageSpec(string valueKey = null)`
   - `BattleHealSpec(string valueKey = null)`
   - `BattleDefendSpec()`
   - `BattleApplyBuffSpec(string buffId, string stacksKey = null)`（只留目标 `buffId` 引用和可选层数键，层数归宿主）
   - `BattleRemoveBuffSpec(string buffId = "", string requiredTag = "", string sourceKey = "")`（结构选择器不变）
   - `BattleEventAmountSpec(string scaleKey = null, bool heal = false)`（比例移至 `ReactionRule.Parameters.ScaleBp`）
   - 伤害公式统一以 `ScaleBp / 10000`（整数精确运算，保持与原 `Numerator / Denominator` 对已有样例 100% 等价：`12/10 = 12000 bp`、`3/2 = 15000 bp`、`1/1 = 10000 bp`）。

3. **Buff / Relic 内联简单属性修饰**
   - 在 `Content/Battle/Schemas/battle.xml` 新增轻量 Bean `InlineModifier(attribute, operation, value, unit)`，挂在 `BuffRecord.inlineMods` 和 `RelicRecord.inlineMods`。
   - 原 `TbModifier` 里的简单数值碎片（如 `attack.flat.10`、`demo.attack.rate.30pct`、`demo.defense.rate.minus50pct`、`maxhp.flat.50`）全部内联回对应 Buff/Relic 行；`TbModifier` 仅保留给需要跨表复用或派生依赖的复杂修改器（如 `defense.from.attack`）。

---

### 3.3 历史包袱清理清单

1. **`BattleRules` 瘦身**
   - 移除 11 个旧技能字段：`AttackRecovery`、`DefendRecovery`、`WaitRecovery`、`FireballCast`、`FireballRecovery`、`FireballEp`、`FireballRange`、`FireballRadius`、`FireballBaseDamage`、`FireballMagicNumerator`、`FireballMagicDenominator`。
   - `BattleRules` 保留真正全局规则：`TimelineMode`、`AtScheduleConfig`（`InitialReadyBase`、`MovementAtPerMetre`）、`DefenseDamageDivisor`、`MaxWaves`、`MaxWorkItems`、`MaxReactionDepth`。
2. **收拢旧 `BattleStatus` 到统一 Buff**
   - 删除 `BattleStatusComponent.cs`、`BattleStatusState.cs`、`BattleStatusDefinition`、`BattleApplyStatusSpec`、`BattleApplyStatusOutcome`、`BattleTimelineKind.StatusTick` 以及 LuBan `TbStatus`（`Status状态配置表.xlsx`）。
   - 将现有样例技能 `poison`（毒刺）与 `sample.poison` 迁为正式 `Buff` 记录（使用 `StackPolicy = Independent` 保留“每次施加独立实例”语义，或显式标注演示标签），同步迁移相关单元测试。
3. **收敛旧标量 Effect 兼容层**
   - 删除 `BattleBuiltInEffectSpecs.FromLegacy / Project` 的标量字段投影冗余；保留 `BattleAbilityIds`（四指令到 `attack/defend/wait/fireball` 的映射）供 Demo 快捷键与现有 Session 命令平滑工作。

---

## 四、分阶段执行计划（6 个小步 Phase）

主会话按以下顺序依次执行；**每完成一个 Phase，立即跑对应验证并创建独立本地提交**，再进入下一阶段。

### Phase 0：Windows 导表工具链前置补齐（仅改工具脚本，不动业务代码）
- **背景**：当前本机为 Windows + Python 3.12 + .NET 8/10 Runtime，而 `Tools/BattleContent/export.py` 第 384 行仅写了 `darwin` / `linux` 的目录替换分支。
- **改动范围**：
  - `Tools/BattleContent/export.py`：新增 `win32` 目录替换策略（先验证新目录完整，再通过同卷临时备份目录重命名切换，失败回滚恢复旧目录，保留 `.meta` 与 GUID 契约）。
  - 核查 `Tools/BattleContent/actor_authoring.py` 是否需要同步兼容或标注范围。
- **完成标准**：在 Windows PowerShell 中直接执行 `python Tools/BattleContent/export.py` 能零修改表完整重导并退出码为 0，且生成物语义与现有一致。

### Phase 1：抽象时间线底座 + `AtSchedulePolicy` 零回归迁移
- **改动范围**（集中在 `Assets/unPack/Script/Battle/`）：
  - 新增 `Assets/unPack/Script/Battle/Timeline/`：
    - `BattleTimelineEntry.cs`（五元组条目与稳定比较器）
    - `BattleDecisionWindow.cs`（三模式窗口 + `EndWindow` 意图）
    - `BattleDuration.cs` & `BattleLifecycleSignal.cs`（双轨寿命与标准信号）
    - `IBattleSchedulePolicy.cs` & `IBattleScheduleState.cs`
    - `AtSchedulePolicy.cs` & `AtScheduleState.cs`（100% 承接现有 AT 行为）
  - 重构 `BattleWorld.cs`、`BattleWorldData.cs`、`BattleContext.cs`、`BattleTimelineComponent.cs`、`BattleActionComponent.cs`：
    - 去除核心内直接硬编码的 `BattleMath.SpeedAdjusted` 与 `DecisionActorId` 单人假设；
    - 行动提交后委托给 `Policy.OnActionCommitted(...)`；
    - `BattleTimelineComponent` 支持五元组排序、信号广播与通用 `BuildTurnOrderPreview`。
  - 重构 `BattleFeatureRuntime.cs`、`BattleBuffDefinitions.cs`、`BattleBuffState.cs`、`BattleReactionRuntime.cs`：
    - 接入 `BattleDuration`（双轨：轴刻度 + 信号计数），默认 AT 配置走 `TimelineTicks`。
  - 适配 `BattleSessionSystem.cs` 与 `BattleDemo*` 读取新窗口/预览接口（行为保持不变）。
- **完成标准**：
  - Unity Test Runner 中原有 `Battle.Core`、`Battle.Session`、`Battle.Extension`、`Battle.Buffs`、`Battle.Space`、`BattleDemo` EditMode & PlayMode 全部通过（零回归）。

### Phase 2：`RoundSchedulePolicy` 参考实现 + 模式 B / 模式 C 核心契约验证
- **改动范围**：
  - 新增 `Assets/unPack/Script/Battle/Timeline/RoundSchedulePolicy.cs`（大回合速度序、`SortKey = -Speed`、同回合变速原地重排、`OwnerTurns / GlobalRounds` 信号驱动、延迟蓄力、1 More `TryInsertImmediate` 插队）。
  - 在 `Assets/unPack/Tests/Battle/`（及同步到 `Tests/Standalone/Battle.Core.Tests/`）新增专项测试套件：
    1. **大回合制完整 2v2**：验证同一套 `BattleWorld` + 技能 + Buff + 反应 + AI 换装 `RoundSchedulePolicy` 即可跑通；验证同回合中途加速/减速靠 `SortKey` 立即重排且 `Tick` 不倒退；验证按 `TurnEnd / RoundEnd` 扣减的 Buff 在再动时不误扣。
    2. **模式 B（持续窗口）契约测试**：写极简测试用策略，验证单阶段多角色自由选人 + 连续多次提交不关窗 + 主动 `EndWindow` 后广播 `PhaseEnd` 切阶段（覆盖战棋 / 杀戮尖塔节奏）。
    3. **模式 C（`CollectBatch` 同步集齐）契约测试**：写极简测试用策略，验证 2v2 全员盲选暂存不扣血 → 集齐后按 `先制权重 + Speed` 入轴 → 先手击杀自动作废后手 + 戏法空间反转 `SortKey`（覆盖宝可梦节奏）。
- **完成标准**：上述 3 组新架构测试全部通过，且证明扩展以上玩法时 **`BattleWorld` 核心代码 0 修改**。

### Phase 3：Effect 剥离具体数值，上移到宿主（Skill / Buff / Reaction / Relic）
- **改动范围**：
  - 新增 `Assets/unPack/Script/Battle/Effects/BattleEffectParameters.cs`。
  - 重构 `BattleEffectSpecs.cs`、`BattleBuffEffects.cs`、`BattleBuiltInEffectProcessors.cs`、`BattleEffectComponent.cs`：
    - 内置 Spec 剥离硬编码数值，改为可选参数键；
    - `BattleEffectContext` 注入宿主 `Parameters`；
    - 伤害缩放统一为 `ScaleBp`（BP 10000 基点），保持与原数值结果完全一致；
    - 准备阶段增加参数完整性与上界校验。
  - 更新 `BattleAbilityDefinition`、`BattleBuffDefinition`、`BattleReactionRule` 构造器以承载数值参数包；支持 Buff/Relic 直接携带内联属性修饰。
  - 同步更新 `BattleSampleContent.cs`、`BattleDemoDefinitions.cs` 与外部扩展/后处理器测试（`BattleExtensionScenarios.cs`、`BattlePostProcessorScenarios.cs`）。
- **完成标准**：所有内置效果、自定义外部 Processor、效果后处理器（PostProcessor）和 Buff 数值测试全部通过，验证同一 Effect 模板跨不同数值技能零重复定义。

### Phase 4：清理历史包袱 + LuBan Schema/Excel 升级与全量重导 + Unity Demo 适配
- **改动范围**：
  - 清理 `BattleRules` 中 11 个旧火球/普攻重复字段；移除旧 `BattleStatusComponent` / `BattleStatusState` / `TbStatus`，把 `sample.poison` 迁入 `Buff配置表.xlsx`。
  - 升级 `Content/Battle/Schemas/battle.xml` 与 `Content/Battle/Data/*.xlsx`：
    - `BattleRules战斗规则配置表.xlsx`：删旧火球/普攻列，新增 `timelineMode` 等调度配置列；
    - `Ability技能配置表.xlsx`：新增 `baseValue`、`scaleBp`、`stacks`、`extraParams` 及通用时机列，`effects` 改为无数值纯行为写法（如 `MagicDamage`、`ApplyBuff,demo.battlecry`）；
    - `Buff配置表.xlsx`：新增 `durationMode`、`durationSignal`、`onApplyBaseValue`、`tickBaseValue`、`inlineMods` 等列，把简单属性修改从 `Modifier` 表迁回内联；
    - `ReactionRule反应规则配置表.xlsx`：新增 `baseValue`、`scaleBp`、`stacks`、`cooldownMode` 等列；
    - `Relic遗物配置表.xlsx`：新增 `inlineMods`；
    - 移除 `Status状态配置表.xlsx` 及 `TbStatus` 注册。
  - 同步更新 `Assets/unPack/Script/BattleContent/Luban/`（`BattleContentLoader.cs`、`BattleContentFeatures.cs`、`BattleContentValidation.cs`、`BattleContentFeatureValidation.cs`）与 `Tools/BattleContent/Fixtures/` 负例夹具。
  - 执行 `python Tools/BattleContent/export.py` 重新生成 `Generated/{Code, Bin, Review, Resources/BattleContent}`、来源坐标与哈希清单。
  - 同步更新 `Assets/unPack/Script/Unity/Battle/Demo/` 与 `UI/` 中对旧 `Status`、旧 `BattleRules` 字段或旧 `BattleTimelineItem` 的引用。
- **完成标准**：
  - 真实 LuBan 导出与加载哈希校验通过；
  - Unity Test Runner 全量 EditMode & PlayMode 通过；
  - 打开 `ATBattleDemo.unity` 进入 Play，验证探索、遇敌、普攻、火球、正负面 Buff 技能（含迁移后的毒刺）、AT 队列显示、胜负与三图切图正常。

### Phase 5：代码规范核查与文档同步
- **改动范围**：
  - 按 `docs/csharp-code-style.md` 复核所有新增/修改 C# 文件的排版与中文 XML 注释，并更新 `Tools/CodeStyle/scope.json` 以覆盖新增的 `Timeline/` 目录。
  - 同步更新现行文档：`docs/architecture.md`、`docs/battle-framework.md`、`docs/battle-extension-guide.md`、`docs/battle-buff-guide.md`、`Tools/BattleContent/README.md`、`README.md`。
  - 将本计划标记已完成或按需归档至 `docs/archive/`。
- **完成标准**：文档链接 0 断链，代码注释、配置表与文档三方一致。

---

## 五、验证环境与验收口径

- **主验证入口（本机立即可用）**：Unity `6000.6.6f1` Test Runner 全量 EditMode + PlayMode，以及 `ATBattleDemo.unity` 真实 Play 运行核对。
- **LuBan 导表验证（本机立即可用，Phase 0 后）**：`Python 3.12` + `.NET 8 Runtime` 直接运行 `Tools/BattleContent/export.py` 与 `verify.py`。
- **纯 C# 独立测试与 CodeStyle（环境依赖提醒）**：当前本机仅安装 `.NET SDK 6.0.201`（缺 `.NET 9 SDK` 与 `.NET 10 SDK`）。若未安装对应 SDK，主会话不得谎称 `Tests/Standalone/*.csproj` 或 `Tools/CodeStyle` 已执行通过，须如实列为“因本机缺 SDK 未运行，待补装 SDK 后复跑”，同时确保所有 `Tests/Standalone/` 工程引用与源码修改同步保持一致。

---

## 六、主会话启动执行口令

回到主会话后，可以直接发下面这句话让它按计划开工：

> 请阅读 `docs/timeline-and-effect-refactor-plan.md`，严格按其中的架构契约、不变量和 Phase 0 → Phase 5 顺序逐阶段执行；每个 Phase 完成并跑完本机可用验证后做一次独立本地提交（不推送），每步向我汇报实际变更、通过项与未验证项。
