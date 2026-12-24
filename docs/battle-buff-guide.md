# Buff、属性、反应与 Run 指南

本文介绍项目中的数值属性系统、正式 Buff 机制、条件倍率（ContextRule）、事件反应链（ReactionRule），以及跨战斗的 `RunState` / `PartyState` 交接方式。

- 导表命令、11 张 Excel 表结构和故障排查，请看 [LuBan 导表工具说明](../Tools/BattleContent/README.md)。
- 想了解底层效果管线和自定义 C# 处理器，请看 [技能、效果与后处理扩展](battle-extension-guide.md)。

## 整体数据流

```mermaid
flowchart LR
    Excel["Excel 多表<br/>Actor / Ability / Buff / Modifier<br/>ContextRule / ReactionRule / Relic"] --> Export["LuBan 导出 + 引用校验"]
    Export --> Frozen["BattleFrozenContent<br/>校验哈希并冻结只读目录"]
    Frozen --> Run["RunState + PartyState<br/>管理遗物、持久 HP/EP 与场次"]
    Run --> Runtime["BattleRuntime / BattleWorld<br/>本场有效属性、Buff、反应与随机流"]
    Runtime -->|胜利| Victory["清理临时 Buff → 夹取 HP/EP → 一次写回"]
    Victory --> Run
    Runtime -->|失败| Retry["保留原冻结初态与随机种子重试"]
```

不同数据的所有权划分很清晰：

- `BattleFrozenContent`：配置定义与内容 SHA-256 摘要，整轮 Run 期间冻结只读。
- `ActorDefinition`：角色基础属性模板，不可变。
- `BattleWorldData`：单场运行时的有效属性、每层 Buff 快照、反应次数/冷却、时间轴与 PCG32 随机流。
- `RunState`：整轮游戏的遗物列表、成长命令去重历史、已通过场次和当前遭遇凭证。
- `PartyState`：跨战斗的持久队伍角色与当前 HP/EP。

## 1. 精确属性与修改器（Modifier / InlineModifier）

属性修改支持两种配表入口：

- **简单属性修改（`inlineMods`）**：常见的单值平加、同乘区比率或独立倍率可以直接写在 `Buff配置表.xlsx` 或 `Relic遗物配置表.xlsx` 的 `inlineMods` 列中（格式为 `attribute,operation,value,unit`，如 `Attack,Flat,10,Integer` 或 `Attack,AddRateBp,3000,Bp`），无需再跨表新建一次性 `Modifier` 记录。
- **共享 / 米制 / 派生修改器（`Modifier属性修改器配置表.xlsx`）**：跨 Buff 复用的修改器、米制距离修改（`Metres`）以及派生属性（`sourceAttribute` + `coefficientBp`，如把有效攻击的 50% 加到防御）继续在 `Modifier` 表维护，由 `mods` 列按 ID 引用。

常见配置写法：

| 效果 | 属性 / 操作 / 参数 |
|---|---|
| 攻击 +10 | `Attack` / `Flat` / `10` |
| 攻击同乘区 +30% | `Attack` / `AddRateBp` / `3000` |
| 攻击独立乘 1.2 倍 | `Attack` / `MultiplyBp` / `12000` |
| 生命上限 +50 | `MaxHp` / `Flat` / `50`（可直接复用 `maxhp.flat.50`） |
| 防御增加自身有效攻击的 50% | `Defense` / 派生 Flat，`sourceAttribute=Attack`、`coefficientBp=5000` |

计算规则：

- 整数属性在 `Flat → AddRateBp → MultiplyBp` 的计算过程中保留精确有理数中间值（`checked Int64` 快路 + `BigInteger` 精确回退），**只在最终输出时统一向下取整**，避免浮点误差或分步截断漂移。
- 派生属性的依赖关系必须无环，导表与加载阶段会对整个内容目录做保守环路检测。
- 临时提高 `MaxHp` **不会自动补血**；降低 `MaxHp` 或临时上限 Buff 消失时，会把超出新上限的当前 HP 夹回上限。上限变化不会复活死亡角色。

## 2. Buff 生命周期与配置字段

在 `Content/Battle/Data/Buff配置表.xlsx` 中，一条 Buff 可以同时组合内联/外联属性修改（`inlineMods` / `mods`）、条件倍率（`contextRules`）、事件反应（`reactions`）、临时技能授予（`grantAbilities`）以及施加/周期效果（`onApply` / `tick`）及其宿主数值参数。

关键字段说明：

| 字段 | 可选值与含义 |
|---|---|
| `durationKind` | `FixedAt`（固定持续时长）、`Infinite`（永久）、`SourceHeld`（跟随来源句柄存续）、`EventUses`（按反应触发次数消耗） |
| `durationMode` / `durationSignal` | 双轨计时：`TimelineTicks` 按逻辑刻度计；`LifecycleSignals` 按 `TurnStart` / `TurnEnd` / `RoundStart` / `RoundEnd` 离散信号倒计数 |
| `stackPolicy` | `Independent`（独立共存，如独立中毒层）、`Refresh`（刷新时长）、`StackAndRefresh`（叠层并刷新）、`Replace`（替换旧实例） |
| `sourceRead` | `SnapshotOnApply`（施加时快照来源属性）、`LiveAtTick`（周期触发时实时读取来源属性） |
| `durationAt` / `intervalAt` | 持续时长、周期跳间隔（刻度模式单位 AT，信号模式为信号次数） |
| `tickCount` | 周期触发总次数（不是时长也不是层数） |
| `maxStacks` / `eventUses` | 最大叠层数 / 反应可用次数，互相独立 |
| `onApply` / `tick` | 纯行为多态 Effect 列表（不含数值，如 `DirectDamage`、`Heal`），多个效果用 `|` 分隔 |
| `onApplyBaseValue` / `onApplyScaleBp` / `onApplyStacks` | `onApply` 效果的宿主数值参数（基础值、万分比倍率、施加层数） |
| `tickBaseValue` / `tickScaleBp` | `tick` 周期效果的宿主数值参数 |
| `inlineMods` | 内联属性修改列表（如 `Attack,Flat,10,Integer`），与 `mods` 引用表可同时使用 |

几条需要牢记的行为规则：

- **来源归属隔离**：不同来源施加的同名 Buff 各自保留独立归属（当前不支持跨来源共享层池）。
- **刷新不重置旧层细节**：`Refresh` / `StackAndRefresh` 刷新到期时间时，不会重建已有层快照，也不会重置已消耗的 `tickCount`、`eventUses` 或重排下一次周期跳时刻。
- **技能显式引用**：在 `Ability技能配置表.xlsx` 的 `effects` 中写纯行为 `ApplyBuff,<buffId>` 或 `RemoveBuff,<buffId>,<requiredTag>,<sourceKey>`（层数填在技能表的 `stacks` 列），并把技能 ID 填进角色表的 `abilities` 列才会生效。
- **统一 Buff 体系**：原独立 `Status` 表已移除，周期持续伤害（如 `sample.poison`）统一由 `Buff` 表的 `Independent` 策略表达。

## 3. 条件倍率（ContextRule）与事件反应（ReactionRule）

### 条件表达支持范围

目前冻结加载器支持四种条件组合：`Always`、`HasTag`、HP 的 `ResourceThreshold` 以及 `All` 递归合取。虽然 Schema 中存在 `Any`、`Not`、`AttributeThreshold` 等定义，但当前内核尚未适配，加载时会明确拒绝，避免静默跑偏。

### ContextRule（伤害上下文倍率）

用于修饰入站或出站伤害倍率（如“铁壁减伤 50%”）：

- 条件只允许观察本波落地前的 `Before` 状态。
- 当前仅修饰伤害，`healBp` 必须保持 `10000`。
- Buff 周期伤害同样经过统一的上下文倍率入口，且不做暴击抽样。

### ReactionRule（事件反应链）

用于在真实 `BattleCombatFact` 落地之后触发追加效果（如“荆棘受击反伤”或“攻击吸血”）：

- 条件可显式选择观察主体（`Source` / `Target` / `Owner`）以及观察时刻（`Before` / `After`）。
- 触发判定按固定顺序执行：**资格检查 → 条件判定 → 同根链去重 → 次数与冷却 → 合法目标 → 概率**。
- 一旦准入就会消耗次数并进入冷却，即使后续实际伤害为 0 或目标免疫也不退还。当前版本同一条反应绑定在同一个根行动链中最多触发一次（防止无限互弹死循环）。
- 角色死亡时，先捕获死亡反应规则与来源数值，再清理来源贡献，最后执行死亡结算；普通反应在落地前会重新确认持有者存活。

### 追踪事件真实归属（`BattleEvent.EffectOrigin`）

当技能触发反应效果时（例如技能 `hit` 触发吸血反应 `steal`）：

- `BattleEvent.AbilityId` 保留根技能标识（`hit`），保持向后兼容。
- `BattleEvent.EffectOrigin` 记录实际产生该效果的精确归属：
  - `SourceActorId` / `RuleOwnerActorId`：区分效果发起者与反应持有者。
  - `SourceIdentity` / `SourceHandle`：与 `BattleCombatFact` 对齐来源与本场装配句柄。
  - `RuleId` / `BindingId`：指向实际触发的反应规则及其本场绑定。
  - `BuffInstanceId`：若是 Buff 周期触发则指向来源 Buff 实例。
  - `EffectPath` / `ContentOrigin`：定位到配置表里的字段与 Excel 坐标。

自然到期和死亡清理这类非效果直接触发的生命周期事件，`EffectOrigin` 为空；Buff 变更事件的目标实例继续读取 `BattleBuffChangedPayload.Buff`。

## 4. 跨战斗 Run 与失败重试

接入多场连续战斗和遗物成长时，按以下顺序串联 `RunState`、`PartyState` 和 `BattleSessionSystem`：

1. 用 `BattleRunContentAdapter.Create(...)` 把 `BattleFrozenContent` 转为 `RunContentCatalog`，显式绑定每个队伍成员的持久身份 ID。
2. 创建 `PartyState` 与 `RunState`，通过带修订号和幂等 `CommandId` 的 `RunGrowthCommand` 装配遗物。贡献来源句柄按 `(ActorId, SourceHandle)` 判重——不同角色可各自装配同名光环，但同一角色不能重复装配同一句柄。
3. 调用 `RunState.BeginEncounter(...)` 获得 `RunEncounter`，把其中的 `Runtime` 交给 `BattleSessionSystem` 驱动。
4. **胜利交接**：调用 `PrepareVictory / AdoptVictory`（或 `ApplyVictory`）。流程会先剥离所有本场临时 Buff 贡献，把 HP/EP 夹取到持续上限内，再一次性写回 `PartyState`；持久遗物保留到下一场。
5. **失败与重试**：调用 `ReportFailure` 后再调用 `Retry`。重试会复用开战时冻结的内容目录、初始站位/资源快照和随机种子，不会去读最新的配置表或当前的 `PartyState`；放弃继续时调用 `Abandon` 释放绑定。

## 5. Demo 内置的正负面 Buff 技能清单

打开 `Assets/BasePack/Scene/ATBattleDemo.unity`，确保 `ATBattleDemo.asset` 勾选了 `UseLubanContent`。开战后按 `G` 打开技能列表即可体验以下由 LuBan 六张表组合出的演示技能（角色 HUD 显示 Buff 与层数，时间轴显示周期跳与到期节点）：

### 前排角色技能

| 技能 ID / 名称 | 目标与代价 | 效果说明 |
|---|---|---|
| `demo.battlecry` / 战意 | 自身，0 EP | 每层攻击同乘区 +30%（最多 3 层），叠层并刷新 360 AT；期间临时授予「战意重击」 |
| `demo.guard` / 铁壁 | 自身，0 EP | 240 AT 内承伤乘 50%，重复施加刷新时长 |
| `demo.thorns` / 荆棘 | 自身，0 EP | 240 AT 内受到实际伤害后向攻击者反伤 6 点（反伤不再触发下一轮反应） |
| `demo.armorbreak` / 破甲 | 敌方单体，0 EP，6m | 240 AT 内目标防御 -50% |
| `demo.berserk` / 狂暴 | 自身，0 EP | 同时获得 1 层「战意」与 240 AT「破甲」，演示单技能组合正负面效果 |
| `demo.empowered.strike` / 战意重击 | 敌方单体，0 EP，近战 | 仅在持有「战意」期间动态出现在技能列表中，造成 150% 物理伤害；战意消失后自动撤销 |

### 法师角色技能

| 技能 ID / 名称 | 目标与代价 | 效果说明 |
|---|---|---|
| `demo.regeneration` / 回春 | 自身或友军，4 EP，6m | 每 40 AT 治疗 8 点，共 4 跳（持续 200 AT）；施加时不立即回血 |
| `demo.weakness` / 衰弱 | 敌方单体，4 EP，6m | 240 AT 内目标攻击 -30% |
| `demo.slow` / 迟缓 | 敌方单体，4 EP，6m | 240 AT 内目标速度 -30%（仅影响后续新建行动的恢复排程，不改已有就绪时刻） |
| `demo.cleanse` / 净化 | 自身或友军，3 EP，6m | 移除带有 `demo.debuff` 标签的 Buff（含破甲、衰弱、迟缓、燃烧），保留 `demo.buff` 增益 |

> 注：原样例技能「毒刺」已迁入统一 Buff 体系（`sample.poison`，`Independent` 独立叠层），与「燃烧」`sample.burn` 同样带有 `demo.debuff` 标签，均可被「净化」移除。

修改上述任何配置后，在仓库根目录执行导出与验证：

```bash
# macOS / Linux
Tools/BattleContent/export.sh
Tools/BattleContent/verify.sh

# Windows PowerShell
powershell -ExecutionPolicy Bypass -File Tools/BattleContent/export.ps1
powershell -ExecutionPolicy Bypass -File Tools/BattleContent/verify.ps1

dotnet run --configuration Release --project Tests/Standalone/Battle.Integration.Tests/Battle.Integration.Tests.csproj
```

## 相关测试工程

| 测试入口 | 覆盖范围 |
|---|---|
| `Tests/Standalone/Battle.Numerics.Tests` | 精确属性公式、依赖环路、PCG32 随机向量 |
| `Tests/Standalone/Battle.Candidate.Tests` | Fork 隔离、预览/提交一致性、回滚与故障边界 |
| `Tests/Standalone/Battle.Buffs.Tests` | Buff 生命周期、来源归属、死亡顺序、反应链与预算上限 |
| `Tests/Standalone/Battle.Content.Tests` | LuBan 导出验证、Excel 坐标诊断与冻结隔离 |
| `Tests/Standalone/Battle.Run.Tests` & `Battle.RunSession.Tests` | 遗物成长、跨场交接、失败重试与会话绑定 |
| `Tests/Standalone/Battle.Integration.Tests` | 真实导表 + Run 三场景 + Demo 七项 Buff 场景 |
| Unity `ATFramework.Battle.Buffs.Tests` & `BattleDemoBuffSkillTests` | Unity 内真实内容集成与 Demo 技能交互回归 |
