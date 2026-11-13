# Buff、属性与 Run 开发指南

## 概述

通过 LuBan 多表描述角色、能力、Buff、属性贡献和遗物；导出后冻结为纯 C# 定义。`BattleRuntime` 拥有本场状态，`RunState` 和 `PartyState` 拥有跨战斗成长与资源。

本文描述当前实现的使用入口。实际验收结果见工作区执行记录，不能将接口已存在视为目标平台已通过。

## 架构

```mermaid
flowchart LR
    A[Actor / Encounter / Spawn] --> L[LuBan 导出与引用校验]
    B[Ability → Buff → Modifier] --> L
    C[Relic → Modifier / ReactionRule / ContextRule] --> L
    L --> F[校验字节摘要并冻结目录]
    F --> R[RunState 装配持续来源]
    R --> W[BattleRuntime 本场状态]
    W --> E[同一候选执行器]
    E --> P[Evaluate 返回副本结果]
    E --> S[Submit 重算并原子接纳]
    S --> V[胜利移除临时贡献并夹取资源]
    V --> R
```

| 数据 | 所有者与生命周期 |
| --- | --- |
| 定义与内容哈希 | `BattleFrozenContent`；本 Run 冻结 |
| 基础属性 | 不可变 `ActorDefinition` |
| 有效属性、层快照、次数、冷却、排程、RNG | 本场 `BattleWorldData`；Fork 隔离 |
| 遗物、等级、成长去重、场次 | `RunState` |
| 持久角色身份和当前 HP／EP | `PartyState` |
| 动画、面板、飘字 | Unity 表现；消费已接纳事实 |

## 配置属性 Buff

### Step 1: 新增或复用属性贡献

在 `Content/Battle/Data/Modifier属性修改器配置表.xlsx` 中建立记录。整数平加与比率使用 `value`，米制属性的平加／覆盖使用 `unit` 和 `metresValue`；派生项使用 `sourceAttribute` 与 `coefficientBp`。

| 需求 | 属性／操作／数值 |
| --- | --- |
| 攻击增加 10 | `Attack`／`Flat`／`10` |
| 同乘区攻击增加 30% | `Attack`／`AddRateBp`／`3000` |
| 独立攻击乘以 1.2 | `Attack`／`MultiplyBp`／`12000` |
| 生命上限增加 50 | 复用 `maxhp.flat.50` |
| 防御增加自身有效攻击的 50% | `Defense`／派生 Flat，`sourceAttribute=Attack`、`coefficientBp=5000` |

整数属性保留精确中间值，统一在最终输出处向下取整。生产使用 checked Int64 快路和 BigInteger 精确回退。实时依赖必须无环；首版按整个内容目录保守检查。

### Step 2: 让 Buff 引用贡献与规则

在 `Buff配置表.xlsx` 的 `mods` 中填 Modifier ID；多项用逗号分隔。需要条件倍率或事件触发时分别引用 `contextRules` 和 `reactions`，需要临时技能时填 `grantAbilities`。

| 字段 | 选择与含义 |
| --- | --- |
| `durationKind` | `FixedAt`、`Infinite`、`SourceHeld`、`EventUses` |
| `stackPolicy` | `Independent`、`Refresh`、`StackAndRefresh`、`Replace` |
| `sourceRead` | `SnapshotOnApply`、`LiveAtTick` |
| `durationAt`／`intervalAt` | 持续时长、跳间隔，单位 AT |
| `tickCount` | 周期跳次数，不是时长或层数 |
| `maxStacks`／`eventUses` | 最大层数／反应使用次数，各自独立 |
| `onApply`／`tick` | 多态 Effect 列表；效果用竖线分隔，Bean 参数用逗号分隔 |

`sample.fury` 展示叠层加攻和临时技能，`sample.burn` 展示周期伤害，`sample.vigor` 展示临时增加生命上限。不同来源保留独立归属，首版不共享跨来源层池。

### Step 3: 从能力施加 Buff

在 `Ability技能配置表.xlsx` 的 `effects` 中使用 `ApplyBuff,sample.vigor,1`，并在 `Actor角色配置表.xlsx` 的 `abilities` 中授予该能力。仅定义能力记录不会自动授予角色。

临时增加 MaxHp 不会补血；真实 `vigor` 后使用治疗，才能将 HP 提高到原上限以上。降低上限会在同一效果中夹取 HP；普通治疗和上限变化不会复活死亡角色。

### Step 4: 导出并验证真实字节

在工程根执行：

```sh
Tools/BattleContent/export.sh
Tools/BattleContent/verify.sh
dotnet run --configuration Release --project Tests/Standalone/Battle.Integration.Tests/Battle.Integration.Tests.csproj
```

权威输入是 Excel、Schema 和导出工具。生成目录保存 C#、二进制、内容摘要及源坐标；Unity 从 `Assets/unPack/Script/BattleContent/Generated/Resources/BattleContent` 读取同批字节。导出或加载失败必须阻止新内容入场；不要手改生成物或启用旧样例回退来掩盖错误。

## 配置条件与触发

`ContextRule上下文规则配置表.xlsx` 当前修饰入站／出站伤害倍率，条件只观察 `Before`；`healBp` 必须为 `10000`。`ReactionRule反应规则配置表.xlsx` 描述事实发生后的效果，其条件明确选择 `Source`、`Target`、`Owner` 及 `Before`、`After`。波次结束时另做存活、绑定和准入资格检查；不要将资格检查与事实条件的观察时刻混用。

当前冻结适配器支持 `Always`、`HasTag`、HP `ResourceThreshold` 和 `All` 组合。Schema 能表达的 Bean 不代表当前内核都支持；`Any`、`Not` 等暂不支持的组合会明确拒绝。

触发顺序固定为资格、条件、同根去重、次数／冷却、合法目标和概率。准入才消费次数并启动冷却；随后零实际伤害、免疫或目标已死不退款。首版同一绑定在同一根链最多准入一次，`oncePerRoot=false` 不能关闭此限制。

死亡时先捕获死亡规则与来源数值，再移除贡献，最后执行死亡账本。普通反应落地前重新确认持有者存活；死亡反应和已施加 DOT 按各自契约执行。

旧 `Status` 周期保留原有基础公式、减防和 `Stacks` 运算，再与新 Buff 周期共用最终上下文伤害倍率入口；两种周期均不新增暴击抽样。

## 追踪公开效果事件

读取 `BattleEvent.EffectOrigin` 获取实际效果归属。旧 `BattleEvent.AbilityId` 保持原有根技能投影，例如 `hit` 触发吸血 `steal` 时，治疗事件的 `AbilityId` 为 `hit`，`EffectOrigin.AbilityId` 与 `RuleId` 为 `steal`。

| 字段 | 用法 |
| --- | --- |
| `EffectOrigin.SourceActorId`／`RuleOwnerActorId` | 区分效果归属角色与反应持有者 |
| `EffectOrigin.SourceIdentity`／`SourceHandle` | 与对应 `CombatFact` 核对来源和本场装配句柄 |
| `EffectOrigin.RuleId`／`BindingId` | 追踪实际规则及其本场绑定；非反应效果分别为空字符串和空值 |
| `EffectOrigin.BuffInstanceId` | 追踪来源 Buff 实例；Tick 直接填写，永久贡献为空，不用目标 Buff 冒充来源 |
| `EffectOrigin.EffectPath`／`ContentOrigin` | 定位效果和内容定义，不通过解析路径推断实例 ID |

`EffectOrigin` 在事件创建时冻结。伤害、治疗、防御及施加／移除／释放效果传递实际归属；自然到期、死亡清理等未由效果直接产生的生命周期事件保留空值。Buff 变更的目标实例仍读取 `BattleBuffChangedPayload.Buff`，其既有 `AbilityId` 投影保持原样。

## 使用 Run 与重试

1. 通过 `BattleRunContentAdapter.Create` 将冻结内容映射为 `RunContentCatalog`，显式提供持久角色身份。
2. 创建 `PartyState` 和 `RunState`，通过带修订及命令 ID 的 `RunGrowthCommand` 装配遗物。
3. `BeginEncounter` 返回 `RunEncounter`，会话直接使用它的 `Runtime`。
4. 胜利使用 `PrepareVictory`／`AdoptVictory` 或 `ApplyVictory` 一次交接。临时属性先清理，资源夹取到持续上限，遗物保留到下一场。
5. 失败调用 `ReportFailure`，再 `Retry`；重试保留本场内容、初态和随机，不读取最新表。不再继续时调用 `Abandon` 释放绑定。

贡献来源句柄按 `(ActorId, SourceHandle)` 判重，与 Core 一致。不同角色可以各自装配 `party-aura`；同一角色重复句柄仍拒绝，遭遇模板仍禁止预装 Run 遗物。

## 在 Demo 中演示正面与负面 Buff

打开 `Assets/BasePack/Scene/ATBattleDemo.unity`，保持 `ATBattleDemo.asset` 的 `UseLubanContent` 开启。开战后在当前角色的「技能」列表选择技能，按目标规则瞄准并确认。角色 HUD 显示 Buff ID 和叠层，时间轴显示周期与到期事件。

### 前排：叠层、减伤、反伤与破甲

| 技能 ID／名称 | 目标与代价 | 演示能力 |
| --- | --- | --- |
| `demo.battlecry`／战意 | 自身，0 EP | 每层攻击同乘区 +30%，最多3层；叠层并刷新360 AT；同时授予「战意重击」 |
| `demo.guard`／铁壁 | 自身，0 EP | 240 AT 内承伤乘50%；再次施加刷新持续时间 |
| `demo.thorns`／荆棘 | 自身，0 EP | 240 AT 内受到实际伤害后向攻击者反伤6点；反伤不继续触发反应链 |
| `demo.armorbreak`／破甲 | 敌方单体，0 EP，射程6米 | 240 AT 内防御 -50% |
| `demo.berserk`／狂暴 | 自身，0 EP | 同时获得一层战意与240 AT 破甲；展示一项技能组合增益与负面代价 |
| `demo.empowered.strike`／战意重击 | 敌方单体，0 EP，使用近战射程 | 战意期间临时出现，造成150%物理伤害；战意消失后自动撤销 |

用前排连续施放战意，可观察攻击从30变为39、48、57；第四次仍为3层，同时刷新到期时间。临时重击在前排下一次决策的技能列表中出现。铁壁、荆棘在敌人攻击时分别展示上下文减伤和受击反应。

### 法师：周期治疗、减攻、减速与净化

| 技能 ID／名称 | 目标与代价 | 演示能力 |
| --- | --- | --- |
| `demo.regeneration`／回春 | 自身或友军，4 EP，射程6米 | 每40 AT 治疗8点，共4跳，持续200 AT；施加时不立即回血 |
| `demo.weakness`／衰弱 | 敌方单体，4 EP，射程6米 | 240 AT 内攻击 -30% |
| `demo.slow`／迟缓 | 敌方单体，4 EP，射程6米 | 240 AT 内速度 -30%，影响随后新建行动的恢复时间 |
| `demo.cleanse`／净化 | 自身或友军，3 EP，射程6米 | 移除 `demo.debuff` 标签 Buff，保留 `demo.buff` 增益 |

让受伤队友接受回春，再推进 AT 观察四次治疗。对敌人施加迟缓后，已建立的就绪时间保持原样；在其下一次行动后观察新的恢复排程。前排使用狂暴后，法师可用净化移除其破甲：防御从4恢复为8，攻击39与临时重击继续保留；先施加铁壁时它也会保留。

原有「燃烧」`sample.burn` 已加入 `demo.debuff` 标签，也可被该净化移除。原有「毒刺」使用旧 `Status` 接口，仍通过旧状态生命周期结算；这项净化只移除新 Buff。没有减益时净化仍可提交并消耗3 EP。

### 配表扩展链路

```mermaid
flowchart LR
    A[Actor.abilities 授予入口技能] --> B[Ability.effects 施加或移除 Buff]
    B --> C[Buff 生命周期与叠层]
    C --> D[Modifier 属性贡献]
    C --> E[ContextRule 上下文倍率]
    C --> F[ReactionRule 受击反伤]
    C --> G[periodicEffects 周期治疗]
    C --> H[grantAbilities 临时重击]
    H --> I[动态技能列表]
```

以上内容由 `Content/Battle/Data` 的 Actor、Ability、Buff、Modifier、ContextRule、ReactionRule 六张表组合；不在 Demo 控制器中硬编码 Buff 数值。修改后运行 `Tools/BattleContent/export.sh`，一并更新真实字节、Resources、审阅 JSON 和来源坐标。`seed_workbooks.mjs` 同步保留样例种子。

## 验证入口速查

| 入口 | 覆盖 |
| --- | --- |
| `Battle.Numerics.Tests` | 精确公式、依赖、PCG 向量和差分测量 |
| `Battle.Candidate.Tests` | Fork、预览／提交、随机、拒绝／故障回滚 |
| `Battle.Buffs.Tests` | 生命周期、来源、死亡、触发、预算 |
| `Battle.Content.Tests`＋导出 verify | 真 LuBan、坐标诊断、失败不覆盖和配表任务 |
| `Battle.Run.Tests`／`Battle.RunSession.Tests` | 遗物、两场、失败重试、会话资源归属 |
| `Battle.Integration.Tests` | 真实导表＋Run 三场景＋Demo 七项 Buff 场景，含预览／提交一致、到期和净化 |
| Unity `ATFramework.Battle.Buffs.Tests` | 共用 Buff 场景与真实内容集成，复用 Demo 七项场景 |
| Unity `BattleDemoBuffSkillTests` | 正式 LuBan 场景按钮、增益／减益、临时技能与表现不重复结算 |
| Development Player `-battle-smoke -battle-buff-smoke` | 真实字节集成＋Demo 胜负与重试烟测 |

## 最佳实践

1. 将稳定属性贡献、计算条件、事件反应分表引用，避免在 Effect 中直接改基础模板。
2. 保留每层施加时快照；刷新不重建旧层，不补周期、Charges 或 uses，不重排下一跳。
3. 显示读取快照的 `Attributes` 和 `Buffs`。旧 `Statuses` 只代表旧状态接口。
4. 预览使用 `Evaluate`，提交使用 `Submit` 重算；不要接纳旧预览对象。
5. 查错时同时保留内容哈希、表／记录／字段／单元格、根链和预算诊断。预算耗尽使整个候选失败，不能截掉后半条链继续。
6. 用同一候选重跑 Standalone、Unity 和目标 Player。移动和射程仍使用米制 double；Android／iOS／IL2CPP 需要各自验收。
