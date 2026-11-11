# 战斗内容扩展开发指南

## 概述

通过不可变 Effect Spec 和类型化 Processor 增加玩法内容；核心在本场事务内落地受控结果并发布事实，QF 会话控制生命周期和表现门禁。

本轮以连续空间 AT 为领域边界，支持伤害、治疗、防御及 Buff 属性和受控反应。LuBan 多表、来源贡献、完整候选和跨战斗 Run 的使用方式见 [Buff、属性与 Run 开发指南](battle-buff-guide.md)。旧有限周期状态继续保留兼容入口；通用复活和存档不在本版范围。

设计原因与改前/改后示例，见 [重构对照说明](battle-refactor-before-after.md)。

## 架构

```text
内容程序集：技能/状态定义、sealed Effect Spec、无状态 Processor
                  ↓ 按稳定 ID＋精确 Spec 类型注册并冻结
BattleRuntime / BattleWorld：准备校验 → 只读公式 → 副本落地 → 快照与类型化事实
                  ↓
QF Session：输入代际、暂停、故障通知、待播放批次
                  ↓
Unity：技能发现、交互草稿、事实投影与注册的表现步骤
```

| 层 | 状态归属 |
|---|---|
| PartyState | 跨战斗玩家 HP/EP；开战显式捕获、胜利显式一次写回 |
| BattleRuntime / BattleWorld | 本场角色资源、位置、状态实例、吟唱和 AT；按领域组件在当前事务内写入 |
| Effect Spec / Processor | 不可变配置和只读公式；没有 World、ActorState 或可写上下文入口 |
| BattleSessionSystem | 会话/绑定编号、暂停、待播放批次、诊断 |
| 交互草稿 | 选中技能、目标、试走位置；绑定 session/token/revision/mapVersion |
| 表现投影 | 已显示的资源、状态、动画和位置；不能决定伤害 |

## 新增技能

### Step 1: 定义内容

```csharp
// 文件：Assets/unPack/Script/BattleContent/BattleSampleContent.cs
var heal = new BattleAbilityDefinition("game.heal", "治疗术",
    new BattleTargetingDefinition(BattleTargetKind.SingleActor,
        BattleTargetRelation.Self | BattleTargetRelation.Ally, range: 6),
    new BattleTimingDefinition(recoveryAt: 80),
    new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec(35)) },
    epCost: 6, presentationKey: "heal");
```

`Ally` 不包含自身；允许治疗自己时显式组合 `Self`。本版只选择存活目标，治疗不是复活。

### Step 2: 组成目录并授予角色

`BattleDefinition` 接受完整 `abilities` 和 `statuses` 目录。传入目录时不会暗中合并默认项，需要保留基础行为时先复制 `BattleBuiltInAbilities.Create(rules)`。

角色 `ActorDefinition.Abilities` 保存技能 ID。目录存在不代表角色拥有；缺失和重复授权在准备阶段拒绝。

所有定义在构造时复制集合，开战后不读取 Inspector 或原始可变列表。Demo 的固定阵容、F 局面和额外样例位于独立 `ATFramework.Battle.Content` 程序集。

### Step 3: 使用通用意图

```csharp
// 已绑定并开始的会话；调用前先检查当前角色、暂停和决策状态。
var state = session.Snapshot;
var intent = BattleActionIntent.UseAbility(
    state.DecisionActorId.Value, state.DecisionToken.Value,
    "game.heal", targetActorId: allyId);
var preview = session.Evaluate(session.SessionId, intent);
if (preview.Accepted) session.Submit(session.SessionId, intent);
```

正常预览不写玩法状态；正式提交重新校验。同一条解析链产生预览和提交结果，延迟技能在完成时按实际局面重查目标。

## 注册类型化效果

### Step 1: 定义不可变 Spec

```csharp
// 示例：游戏内容程序集中的 RecoverByMagicSpec.cs
// 可参考 Assets/unPack/Tests/BattleExtensions/BattleExtensionScenarios.cs 的真实外部程序集样例。
public sealed class RecoverByMagicSpec : BattleEffectSpec
{
    public const string Id = "game.recover-by-magic";
    public int FlatRecovery { get; }
    public int MagicMultiplier { get; }
    public RecoverByMagicSpec(int flatRecovery, int magicMultiplier) : base(Id)
    { FlatRecovery = flatRecovery; MagicMultiplier = magicMultiplier; }
}
```

Spec 必须是 sealed、不可变的数据对象，只保存标量和稳定 ID。内置 Spec 已满足此约定；外部实现不要带入 World、Actor、服务或可变集合，核心不会深复制任意自定义对象。

### Step 2: 编写无状态 Processor

```csharp
// 与 RecoverByMagicSpec 放在同一内容程序集；using System.Collections.Generic; using ATFramework.Battle;
public sealed class RecoverByMagicProcessor : IBattleEffectProcessor<RecoverByMagicSpec>
{
    public void Validate(RecoverByMagicSpec effect)
    {
        if (effect.FlatRecovery < 0 || effect.MagicMultiplier < 0)
            throw new BattlePreparationException("FlatRecovery / MagicMultiplier: 必须非负");
    }
    public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, RecoverByMagicSpec effect)
    {
        return new BattleEffectOutcome[]
        {
            new BattleHealOutcome(context.Target.ActorId,
                checked(effect.FlatRecovery + context.Source.Definition.MagicAttack * effect.MagicMultiplier))
        };
    }
}
```

`Validate` 在准备阶段校验专用字段。`Resolve` 可被预览、提交和重试重复调用，只读当前 `Source / Target / Rules / At / Status` 快照；不要保存上下文、读取外部时钟或使用外部随机数。

### Step 3: 注册并使用

```csharp
// 稳定 ID 和精确类型共同绑定；默认同时包含六种内置 Processor。
var registry = BattleEffectRegistry.CreateWithProcessors(new[]
{
    BattleEffectProcessorRegistration.Create(RecoverByMagicSpec.Id, new RecoverByMagicProcessor())
});
var effect = BattleEffectDefinition.FromSpec(new RecoverByMagicSpec(2, 2));
var ability = new BattleAbilityDefinition("game.magic-heal", "魔力治疗",
    new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 6),
    new BattleTimingDefinition(80), new[] { effect }, epCost: 6, presentationKey: "heal");
// 将 ability 加入 BattleDefinition.abilities，并向角色显式授予 "game.magic-heal"。
// 最后传给 BattleRuntime.Create(initial, space, registry)，或会话 Bind 的效果注册参数。
```

注册表复制输入集合，`Freeze()` 后没有新增/替换入口。重复 ID、重复 Spec 类型和内置 ID/类型错配在注册时拒绝；目录缺少 Processor、实际 Spec 类型不符或专用字段非法，在开战准备时拒绝。映射冻结不能替调用方阻止 Processor 访问静态状态或外部服务。

## 兼容旧定义和 handler

现有 `BattleEffectDefinition(string, ...)`、六个静态工厂、`IBattleEffectHandler` 和 `new BattleEffectRegistry(handlers)` 保持可用。没有新增竞争的公开构造器重载，既有 `null` / `null effects` 调用仍按原签名解析。

| 旧入口 | 当前执行路径 | 迁移方式 |
|---|---|---|
| 内置字符串定义、旧工厂 | 规范化为对应 Spec，调用同一内置 Processor | 新内容改用 `FromSpec` |
| 自定义标量定义＋旧 handler | handler 适配器，经统一目标与结果校验落地 | 可先保持原代码，再迁到专用 Spec / Processor |
| 类型化 Spec＋新 Processor | 按 ID 取绑定，再校验精确类型 | 推荐入口 |
| 自定义 Spec＋旧 handler | 准备失败，避免专用字段静默变成默认标量 | 为该 Spec 注册 Processor |

六种内置 Spec 有精确的旧字段投影；既有 `includeBuiltIns: false`＋旧 handler 显式替换内置公式的用法继续可用。

旧 handler 与新 Processor 可放入同一注册表：

```csharp
var registry = BattleEffectRegistry.CreateWithProcessors(
    new[] { BattleEffectProcessorRegistration.Create(RecoverByMagicSpec.Id, new RecoverByMagicProcessor()) },
    handlers: new IBattleEffectHandler[] { legacyHandler });
// 旧 handler 的技能定义继续使用 new BattleEffectDefinition(legacyHandler.EffectId, amount: 7)。
```

`BattleEffectDefinition.Spec` 为内置旧定义和新类型化定义提供只读 Spec；旧自定义标量定义的 Spec 为 null。旧 `Amount / Numerator / Denominator / StatusId / Stacks` 字段只保证内置 Spec 的精确兼容投影，不承载外部 Spec 的专用配置。

## 效果与结果速查

| Spec | 专用字段 | 受控结果 |
|---|---|---|
| `BattlePhysicalDamageSpec` | Amount、Numerator、Denominator | 物攻倍率减物防，至少 1，再处理状态层数和防御 |
| `BattleMagicDamageSpec` | Amount、Numerator、Denominator | 魔攻倍率减魔防，至少 1，再处理状态层数和防御 |
| `BattleDirectDamageSpec` | Amount | 固定直接伤害，忽略双防和防御姿态 |
| `BattleHealSpec` | Amount | 请求治疗量；落地时截到 MaxHp，事实记录实际恢复量 |
| `BattleDefendSpec` | 无 | 开启防御姿态 |
| `BattleApplyStatusSpec` | StatusId、Stacks | 创建已注册有限状态的独立实例 |

现有落地原语仅为 `BattleDamageOutcome / BattleHealOutcome / BattleDefenseOutcome / BattleApplyStatusOutcome`，结果必须指向当前 `context.Target`。新增公式可以组合这四类结果；新增护盾、复活等原语须同步核心校验、领域落地与事件契约。

同一批先使用只读上下文计算全部结果，再依次落地。前序“开启防御”不会改变同批已算出的伤害；前序伤害致死后，后续治疗和施加状态均跳过，整批结束统一死亡清理，再判胜负。延迟技能落地时重新选择目标、计算结果。

处理器不负责死亡、状态调度或事件发布。扩展异常会丢弃当前事务的 HP/EP、位移和调度变更，本场进入 Faulted；不会把前半批结果发布成事实。

## 有限周期验证样例

以下中毒保留旧 `BattleStatusDefinition` 接口与调度的兼容用法。需要来源、叠层、刷新、属性修饰或事件反应时，使用 [Buff 开发指南](battle-buff-guide.md) 中的 `BattleBuffDefinition`，两套生命周期分别管理。

```csharp
var poison = new BattleStatusDefinition("game.poison", "中毒",
    intervalAt: 30, tickCount: 3,
    tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec(6)) },
    maxStacks: 2);
var apply = BattleEffectDefinition.FromSpec(new BattleApplyStatusSpec("game.poison", stacks: 1));
```

每次施加创建独立实例，记录来源、目标、层数、下一次触发、剩余次数和到期 AT。层数上限限制本次实例，不隐含同名合并、刷新时长或替换旧实例。

周期任务按逻辑 AT 运行，目标死亡时实例与旧任务失效。周期效果禁止再递归施加状态；效果数量、单步结果和实例数量均有上限，防止无界工作。

## 事件与表现

`BattleEvent.Payload` 是已提交的不可变事实。使用具体载荷类型注册投影/表现，区分伤害、治疗、状态生命周期等信息。

旧 `Kind`、通用字段和四指令构造器保留为迁移投影；新内容使用 `AbilityId` 与具体载荷。资源事实本期明确声明 `ep`，没有任意资源/属性字典，新增护盾等权威原语仍需扩展契约。事件批次服务观察与表现，不是覆盖所有调度变更的事件溯源日志；最终事实来自 `BattleViewSnapshot`。

普通播放和超时预算使用同一批表现步骤。可选表现缺失可以跳过并诊断；必要投影缺失必须明确恢复或故障，不能默默让显示状态永久漂移。完成回调只解除会话门禁，下一次显式 Pump 才推进。

## 替换 AI 与持久资源

会话绑定时可传 `IBattleDecisionPlanner`。策略只拿只读决策上下文及候选预览，最终意图仍走 Submit；规划结束后上下文失效，不能保留端口绕过会话。

`CatalogBattleDecisionPlanner` 读取已授予能力及目标定义生成候选，可注入 `IBattleAbilityScorer`。原有基础敌人策略通过适配器保留；给敌人授予新技能后才评估新增候选。

`PartyState` 的资源变更和胜利交接先完整校验再发布。Begin/Retry 成功后，协调器调用 `BindBattle(sessionId, capturedPartyRevision)` 登记本场；胜利只接受当前登记及资源修订，同一结果不能重复消费。探索资源写入、Reset 或 CancelBattle 使旧交接资格失效。它是本地可信协调契约，不认证外部网络结果来源。失败重试仍用原始战斗快照，不读取当前 PartyState 或新配置。View 销毁不应影响队伍资源。

## 验证与速查

```bash
dotnet run --project Tests/Standalone/Battle.Core.Tests/Battle.Core.Tests.csproj --configuration Release
dotnet run --project Tests/Standalone/Battle.Session.Tests/Battle.Session.Tests.csproj --configuration Release
dotnet run --project Tests/Standalone/Battle.Extension.Tests/Battle.Extension.Tests.csproj --configuration Release
```

外部扩展 runner 将核心、内容、测试分别编译成独立程序集。真实外部 Spec 与 Processor 不依赖核心内部类型；回归覆盖专用字段、旧 handler、冻结注册、准备失败、同批计算顺序、有限中毒和异常原子性。Unity 中另有真实导航、UI 发现、播放和资源交接回归；独立 runner 不替代这些验收。

Development Player 同时传入 `-battle-smoke -battle-extension-smoke` 可验证动态四技能列表和治疗，再继续运行原胜负烟测。该开关会临时克隆配置并在结束后恢复，不改变正常游玩入口。

2026-10-24 的历史结果为核心 16/16、会话 22/22、外部扩展 7/7、EditMode 108/108、图形 PlayMode 68/68，两个分辨率 Player 均通过，见 [历史重构验证记录](battle-domain-refactor-2026-10-24.md)。当前组件化候选须独立运行验证，不能沿用历史通过数；本轮范围见 [实施计划](battle-world-refactor-plan.md)。

## 最佳实践

1. 将新技能配置放在内容层；已有部件能够表达时，不增加核心指令枚举。
2. 让 Spec 保持不可变、Processor 保持无状态；不要缓存当前上下文或绕过所属领域组件写状态。
3. 为新内容检查定义、授权、注册、UI/AI 意图、提交和表现的完整链路。
4. 保留会话、决策、状态和地图版本校验；试走草稿不能直接成为权威位置。
5. 只对已确定的新基础机制扩展核心；通用世界、反击复活和网络协议另定范围。

## 关键文件索引

| 文件 | 内容 |
|---|---|
| `Assets/unPack/Script/Battle/Effects/BattleEffectSpecs.cs` | 六种内置 Spec、旧标量转换与内置类型约束 |
| `Assets/unPack/Script/Battle/Effects/BattleEffectProcessorRegistration.cs` | 类型化协议、精确类型适配和旧 handler 适配 |
| `Assets/unPack/Script/Battle/Effects/BattleBuiltInEffectProcessors.cs` | 唯一内置公式与准备阶段上界校验 |
| `Assets/unPack/Script/Battle/BattleAbilities.cs` | 兼容包装、注册表、内容准备校验 |
| `Assets/unPack/Script/BattleContent/BattleSampleContent.cs` | 类型化技能与有限状态样例 |
| `Assets/unPack/Tests/BattleExtensions/BattleExtensionScenarios.cs` | 真实外部程序集和兼容黑盒回归 |
| `Tests/Standalone/Battle.Extension.Tests/Program.cs` | 核心、内容、测试分程序集的独立 runner |
