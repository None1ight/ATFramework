# 技能、效果与后处理扩展指南

本文说明如何在不改动战斗核心主流程的前提下，通过配置、类型化效果处理器（Processor）、效果后处理器（PostProcessor）以及自定义 AI/表现来扩展战斗玩法。

- 需要配置 Buff、属性修改器、条件倍率、事件反应或遗物时，请看 [Buff、属性、反应与 Run 指南](battle-buff-guide.md)。
- 希望策划直接在 Excel 中维护技能与效果时，请看 [LuBan 导表工具说明](../Tools/BattleContent/README.md)。

## 扩展边界：什么放内容层，什么改核心

扩展前可以先按下面这张表判断改哪里：

| 需求类型 | 做法 | 是否需改 `Battle.Core` |
|---|---|---|
| 新伤害/治疗/Buff 技能（组合已有目标和效果） | 新增 `BattleAbilityDefinition`（或配 Excel）并授予角色 | 不需要 |
| 新数值公式（如“固定值 + 魔攻 × 倍率”治疗） | 在内容程序集实现 `BattleEffectSpec` + `IBattleEffectProcessor<TSpec>` | 不需要 |
| 针对某类效果或特定 BuffId 加工候选结果 | 注册 `IBattleEffectPostProcessor<TSpec>`（支持按 Key 过滤） | 不需要 |
| 条件增减伤、受击反伤、击杀触发效果 | 配 `ContextRule` / `ReactionRule`（见 Buff 指南） | 不需要 |
| 新技能动画、音效、伤害飘字 | 在表现层按 `PresentationKey` 或事件载荷类型注册步骤 | 不需要 |
| 替换敌人决策逻辑或技能评分 | 实现 `IBattleDecisionPlanner` 或 `IBattleAbilityScorer` | 不需要 |
| 新增全新目标几何（如扇形）或新权威原语（如护盾、复活） | 扩展目标查询或 Outcome/事件/落地契约 | 需要 |
| 切换为大回合制、阵营回合制或同步盲选制 | 实现 `IBattleSchedulePolicy`（或直接使用内置 `RoundSchedulePolicy`）并在开战时注入 | 不需要 |

整体执行链路如下：

```text
内容层：技能/Buff 定义、不可变 Effect Spec、无状态 Processor / PostProcessor
        │  开战前按 ID + 精确 Spec 类型注册并 Freeze()
        ▼
BattleWorld：准备校验 → 默认公式 → 后处理器 → 上下文倍率 → 暴击 → 副本落地 → 快照与事件
        │
        ▼
BattleSessionSystem：会话门禁、暂停、故障通知、待播放批次
        │
        ▼
Unity 表现层：技能列表发现、试走草稿、按事件载荷执行注册的表现步骤
```

## 1. 用代码新增一个技能

当已有效果原语足以表达需求时，直接组装 `BattleAbilityDefinition` 即可（样例见 `Assets/unPack/Script/BattleContent/BattleSampleContent.cs`）：

```csharp
var heal = new BattleAbilityDefinition(
    abilityId: "game.heal",
    displayName: "治疗术",
    targeting: new BattleTargetingDefinition(
        BattleTargetKind.SingleActor,
        BattleTargetRelation.Self | BattleTargetRelation.Ally,
        range: 6
    ),
    timing: new BattleTimingDefinition(recoveryAt: 80),
    effects: new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
    epCost: 6,
    presentationKey: "heal",
    parameters: new BattleEffectParameters(baseValue: 35)
);
```

内置效果采用**“行为与数值解耦”**设计：`BattleHealSpec`、`BattleMagicDamageSpec`、`BattleApplyBuffSpec` 等只表达纯行为模板，实际数值（`BaseValue`、`ScaleBp`、`Stacks` 以及多效果具名槽位 `Extra`）全部归属宿主（`Ability`、`Buff` 或 `ReactionRule`），由 `BattleEffectContext.Parameters` 注入。多个效果需要各自独立数值时，可在 Spec 中指定 `valueKey` / `scaleKey` / `stacksKey`，并在宿主的 `Extra` 字典中填入对应键值；开战准备阶段会自动校验键名存在且数值在合法区间内。

几个细节容易踩坑：

- `BattleTargetRelation.Ally` **不包含自身**，允许奶自己必须显式写成 `Self | Ally`。当前只选择存活目标，治疗不能复活倒下单位。
- 向 `BattleDefinition` 传入自定义技能目录时，不会暗中合并内置普攻/防御/待机，需要保留基础指令时先从 `BattleBuiltInAbilities.Create()` 复制。
- 技能加入目录不等于角色会用，必须在 `ActorDefinition.Abilities` 中显式授予该技能 ID；缺失定义或重复授权会在开战准备阶段被拒绝。
- 提交自定义技能统一使用通用意图 `BattleActionIntent.UseAbility(actorId, decisionToken, "game.heal", targetActorId: allyId)`。

## 2. 注册自定义类型化效果（Spec + Processor）

需要新的数值公式时，分三步在内容程序集接入（完整外部程序集样例见 `Assets/unPack/Tests/BattleExtensions/BattleExtensionScenarios.cs`）：

### 第一步：定义不可变 Spec

Spec 必须是 `sealed`、不可变的数据对象，只存放标量配置和稳定 ID，不持有 World、角色实例或可变集合：

```csharp
public sealed class RecoverByMagicSpec : BattleEffectSpec
{
    public const string Id = "game.recover-by-magic";

    public int FlatRecovery { get; }
    public int MagicMultiplier { get; }

    public RecoverByMagicSpec(int flatRecovery, int magicMultiplier)
        : base(Id)
    {
        FlatRecovery = flatRecovery;
        MagicMultiplier = magicMultiplier;
    }
}
```

### 第二步：编写无状态 Processor

`Validate` 在开战准备阶段检查字段合法性；`Resolve` 读取只读的 `BattleEffectContext`（包含 `Source / Target / Rules / At / Trigger / Parameters` 快照）并返回受控的 `BattleEffectOutcome` 列表：

```csharp
public sealed class RecoverByMagicProcessor : IBattleEffectProcessor<RecoverByMagicSpec>
{
    public void Validate(RecoverByMagicSpec effect)
    {
        if (effect.FlatRecovery < 0 || effect.MagicMultiplier < 0)
        {
            throw new BattlePreparationException("FlatRecovery / MagicMultiplier: 必须非负");
        }
    }

    public IReadOnlyList<BattleEffectOutcome> Resolve(
        BattleEffectContext context,
        RecoverByMagicSpec effect)
    {
        var amount = checked(
            effect.FlatRecovery + context.Source.Definition.MagicAttack * effect.MagicMultiplier
        );

        return new BattleEffectOutcome[]
        {
            new BattleHealOutcome(context.Target.ActorId, amount)
        };
    }
}
```

`Resolve` 会被预览、正式提交和重试重复调用，因此必须**无状态、确定性、无外部副作用**（不要读写静态变量、系统时间或外部随机数）。处理器没有修改角色状态的权限，也不能直接扣 EP 或触发死亡。

### 第三步：注册并传给核心或会话

```csharp
var registry = BattleEffectRegistry.CreateWithProcessors(new[]
{
    BattleEffectProcessorRegistration.Create(
        RecoverByMagicSpec.Id,
        new RecoverByMagicProcessor()
    )
});

// 纯核心调用：
var runtime = BattleRuntime.Create(initialSnapshot, battleSpace, registry);

// 或通过会话绑定：
session.Bind(battleSpace, playback, decisionPlanner, registry);
```

`CreateWithProcessors` 默认包含全部内置效果处理器；注册表在开战时会被 `Freeze()`，重复 ID、重复 Spec 类型或缺少对应处理器会在注册/准备阶段直接失败。

### 兼容旧标量定义与 `IBattleEffectHandler`

旧版的 `BattleEffectDefinition(string, ...)` 工厂方法和 `IBattleEffectHandler` 接口依然可用：

- 内置旧工厂方法会在内部自动转成对应的内置 Spec，走同一份内置公式。
- 旧自定义标量定义 + 旧 `IBattleEffectHandler` 可与新 Processor 一起放进同一个 `BattleEffectRegistry`；但新写的类型化 Spec 必须配新 Processor，防止专用配置字段静默丢失。

## 3. 效果后处理管线（PostProcessor）

如果不想重写默认公式，只是想对默认处理器算出的候选结果做加工（例如“特定中毒 Buff 叠层额外 +1”“某类伤害按条件削减或取消”），可以注册效果后处理器。

执行位置在默认公式之后、最终上下文倍率与实际落地之前：

```mermaid
flowchart TD
    A["技能 / Buff OnApply / Buff Tick / 反应"] --> B["默认 Processor 读取宿主 Parameters 计算候选 Outcome"]
    B --> C["校验并冻结为只读列表"]
    C --> D{"是否有匹配类型与 Key 的后处理器？"}
    D -->|有| E["按 Priority 降序、ProcessorId 升序依次加工"]
    E --> F["每阶段立即校验目标、类型、数量与引用合法性"]
    F --> D
    D -->|无| G["上下文伤害倍率（ContextRule）"]
    G --> H["按既有规则判暴击"]
    H --> I["事务内实际落地并生成 BattleCombatFact"]
    I --> J["触发事件反应（ReactionRule）下一波"]
    J --> B
```

> 区分“后处理器”和“反应规则”：后处理器在**落地前**加工候选结果，读到的是本波输入快照，拿不到扣血后的最终 HP 或击杀事实；需要依据“实际扣血/击杀后追加反伤或吸血”的逻辑，请使用 `ReactionRule`。

### 编写并按 Key 注册后处理器

下面示例仅对 `BuffId == "poison"` 的 `BattleApplyBuffSpec` 生效，把施加层数从 1 改为 2（要求目标 Buff 的 `MaxLayers >= 2`）：

```csharp
public sealed class PoisonLayerBonus : IBattleEffectPostProcessor<BattleApplyBuffSpec>
{
    public void Validate(BattleApplyBuffSpec effect)
    {
    }

    public IReadOnlyList<BattleEffectOutcome> Process(
        BattleEffectContext context,
        BattleApplyBuffSpec effect,
        IReadOnlyList<BattleEffectOutcome> outcomes)
    {
        var stacks = context.Parameters.ResolveStacks(effect.StacksKey);
        return new BattleEffectOutcome[]
        {
            new BattleApplyBuffOutcome(context.Target.ActorId, effect.BuffId, stacks + 1)
        };
    }
}
```

注册时用现有 Spec 字段作为筛选 Key，不需要修改 Excel 表结构，也不必把 C# 类型名写进配置表：

```csharp
var poisonBonus = BattleEffectPostProcessorRegistration.CreateForKey(
    processorId: "game.poison-layer-bonus",
    effectId: BattleBuffEffectIds.Apply,
    key: "poison",
    keySelector: spec => spec.BuffId,
    processor: new PoisonLayerBonus(),
    priority: 100
);

var registry = new BattleEffectRegistry(postProcessors: new[] { poisonBonus });
```

后处理管线的关键约定：

- **通用与专用共存**：处理某 Spec 的全部配置时改用 `BattleEffectPostProcessorRegistration.Create(...)`（不传 Key）；通用和 Key 绑定混在一起按 `Priority` 降序、`ProcessorId` 序数升序执行，每条至多执行一次。
- **大小写精确匹配**：Key 使用序数精确比较（`"poison"` 不匹配 `"Poison"`）；`keySelector` 返回空字符串则跳过，返回 `null` 视为非法配置。
- **取消效果与失败**：返回空集合表示取消本次效果输出（不退还已接纳的技能 EP 或反应次数）；返回 `null` 或输出越界/跨目标结果会丢弃候选并让本场进入 `Faulted`（诊断中附带 `ProcessorId`）。
- **逐阶段校验**：每跑完一个后处理器都会立刻校验输出，不允许靠后一个处理器掩盖前一个处理器的非法输出。
- **覆盖范围**：`BattleRemoveBuffSpec` 等显式移除请求也走后处理管线；自然到期和死亡清理属于生命周期行为，不走后处理。

## 4. 内置纯行为 Spec 与受控结果原语

内置 Spec 不再内嵌具体数值，统一从宿主 `BattleEffectParameters` 读取参数（支持可选具名键）：

| 内置 Spec | 结构参数 / 可选参数键 | 说明 |
|---|---|---|
| `BattlePhysicalDamageSpec` | `ValueKey`、`ScaleKey` | 读取宿主基础值与万分比倍率（默认 10000），按物攻倍率减物防（至少 1）并叠防御姿态 |
| `BattleMagicDamageSpec` | `ValueKey`、`ScaleKey` | 读取宿主基础值与万分比倍率（默认 10000），按魔攻倍率减魔防（至少 1）并叠防御姿态 |
| `BattleDirectDamageSpec` | `ValueKey` | 固定直接伤害，无视双防与防御姿态 |
| `BattleHealSpec` | `ValueKey` | 请求治疗量，落地时夹取至有效 `MaxHp`，事件记录实际恢复量 |
| `BattleDefendSpec` | 无 | 开启防御姿态 |
| `BattleApplyBuffSpec` | `BuffId`、`StacksKey` | 申请施加、叠层、刷新或替换 Buff（层数读取宿主 `Stacks`） |
| `BattleRemoveBuffSpec` | `BuffId`、`RequiredTag`、`SourceKey` | 按组合条件显式移除 Buff 实例 |
| `BattleReleaseSourceSpec` | `SourceHandle` | 释放当前目标上指定来源的贡献与 `SourceHeld` Buff |
| `BattleEventAmountSpec` | `Heal`、`ScaleKey` | 仅用于反应规则，按触发事实实际损血量与宿主万分比倍率换算下一波伤害或治疗 |

所有默认 Processor 和 PostProcessor 都只能产出以下六种受控结果原语，且目标必须指向当前 `context.Target`：

- `BattleDamageOutcome`
- `BattleHealOutcome`
- `BattleDefenseOutcome`
- `BattleApplyBuffOutcome`
- `BattleRemoveBuffOutcome`
- `BattleReleaseSourceOutcome`

## 5. 事件、表现注册与自定义 AI

- **事件载荷**：`BattleEvent.Payload` 是不可变的类型化事实（如 `BattleDamageAppliedPayload`、`BattleHealedPayload`、`BattleBuffChangedPayload` 等）。表现层通过 `BattleDemoPresentationRegistry` 按具体载荷类型或 `PresentationKey` 注册播放步骤，每个步骤同时声明播放逻辑和时长预算，保证普通播放和看门狗超时预算来自同一份定义。
- **统一周期 Buff**：原独立 `Status` 体系已合并入正式 `BattleBuffDefinition`（例如样例 `sample.poison` 通过 `BattleBuffStackPolicy.Independent` + 固定周期配置表达独立中毒层）。
- **自定义 AI 规划器**：`session.Bind(...)` 可传入自定义的 `IBattleDecisionPlanner`。规划器只能读取只读决策上下文和候选预览，无法绕过会话直接改状态；内置的 `CatalogBattleDecisionPlanner` 会自动读取角色已授予的技能目录生成候选（含对纯周期伤害类减益 Buff 的正估值识别），并支持替换 `IBattleAbilityScorer` 调整评分逻辑。

## 关键文件索引

| 文件 | 说明 |
|---|---|
| `Assets/unPack/Script/Battle/Effects/BattleEffectParameters.cs` | 宿主数值参数包（`BaseValue` / `ScaleBp` / `Stacks` / `Extra`）与内联属性修改器工厂 |
| `Assets/unPack/Script/Battle/Effects/BattleEffectSpecs.cs` | 纯行为内置 Spec 定义与旧标量兼容投影 |
| `Assets/unPack/Script/Battle/Effects/BattleEffectProcessorRegistration.cs` | 类型化 Processor 协议与旧 handler 适配 |
| `Assets/unPack/Script/Battle/Effects/BattleEffectPostProcessorRegistration.cs` | 后处理器协议与类型/Key 分派 |
| `Assets/unPack/Script/Battle/Effects/BattleBuiltInEffectProcessors.cs` | 内置伤害/治疗/防御/Buff 公式与宿主参数校验 |
| `Assets/unPack/Script/Battle/BattleAbilities.cs` | 技能定义、注册表与内容准备校验 |
| `Assets/unPack/Script/BattleContent/BattleSampleContent.cs` | 代码定义技能与周期 Buff 示例 |
| `Assets/unPack/Tests/BattleExtensions/` | 外部程序集扩展、宿主参数化与后处理器完整测试集 |
