# 战斗内容扩展开发指南

## 概述

通过能力定义和效果处理器增加玩法内容；核心统一提交状态并发布事实，QF 会话控制生命周期和表现门禁。

本轮以连续空间 AT 为领域边界，支持伤害、治疗和防御。已有有限周期中毒代码用于扩展接口验证；正式 Buff 系统尚未开始，后续单独设计。新世界实体、反击/复活链和通用存档不在本版范围。

设计原因与改前/改后示例，见 [重构对照说明](battle-refactor-before-after.md)。

## 架构

```text
内容程序集：技能/状态定义、扩展效果公式
                  ↓ 注册并冻结
BattleRuntime：校验 → 只读解析 → 副本提交 → 发布快照与类型化事实
                  ↓
QF Session：输入代际、暂停、故障通知、待播放批次
                  ↓
Unity：技能发现、交互草稿、事实投影与注册的表现步骤
```

| 层 | 状态归属 |
|---|---|
| PartyState | 跨战斗玩家 HP/EP；开战显式捕获、胜利显式一次写回 |
| BattleRuntime | 本场角色资源、位置、状态实例、吟唱和 AT；唯一玩法写入口 |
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
    new[] { BattleEffectDefinition.Heal(35) },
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

## 注册自定义效果

```csharp
// 放在游戏内容程序集；不引用 UnityEngine 或 BattleRuntime 内部状态。
public sealed class RecoverByMagic : IBattleEffectHandler
{
    public string EffectId => "game.recover-by-magic";
    public void Validate(BattleEffectDefinition effect)
    {
        if (effect.Amount < 0)
            throw new BattlePreparationException("Amount: 必须非负");
    }
    public IReadOnlyList<BattleEffectOutcome> Resolve(
        BattleEffectContext context, BattleEffectDefinition effect)
    {
        return new BattleEffectOutcome[]
        {
            new BattleHealOutcome(context.Target.ActorId,
                checked(effect.Amount + context.Source.Definition.MagicAttack))
        };
    }
}
```

将处理器传给 `new BattleEffectRegistry(new[] { new RecoverByMagic() })`，再经 `BattleRuntime.Create(initial, space, registry)` 或会话 `Bind` 的效果注册参数接入。技能效果配置使用同一个 `EffectId`。

处理器必须无状态、无副作用，只能返回指向当前目标的受控结果。注册表冻结的是映射，无法替调用方阻止处理器访问静态变量、时间或外部随机数。

核心在隔离副本中应用全部效果、调度和死亡处理，成功后统一发布。扩展异常不会提交半套 HP/EP、位移或调度；本场进入明确的 Faulted，不能继续推进。

## 有限周期验证样例

以下中毒仅用于验证接口与调度，不作为正式 Buff 系统的接入承诺。Buff 需求与完整规则留待后续。

```csharp
var poison = new BattleStatusDefinition("game.poison", "中毒",
    intervalAt: 30, tickCount: 3,
    tickEffects: new[] { BattleEffectDefinition.DirectDamage(6) },
    maxStacks: 2);
var apply = BattleEffectDefinition.ApplyStatus("game.poison", stacks: 1);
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

外部扩展 runner 将核心、内容、测试分别编译成独立程序集，验证注册的处理器、治疗、有限中毒、冻结与异常原子性。Unity 中还有真实导航、UI 发现、播放和资源交接回归。

Development Player 同时传入 `-battle-smoke -battle-extension-smoke` 可验证动态四技能列表和治疗，再继续运行原胜负烟测。该开关会临时克隆配置并在结束后恢复，不改变正常游玩入口。

本轮实际结果为核心 16/16、会话 22/22、外部扩展 7/7、EditMode 108/108、图形 PlayMode 68/68，两个分辨率 Player 均通过。隔离范围、复审补修和平台限制见 [重构验证记录](battle-domain-refactor-2026-10-24.md)。

## 最佳实践

1. 将新技能配置放在内容层；已有部件能够表达时，不增加核心指令枚举。
2. 只让核心应用玩法结果，UI 和事件监听者不能改共享战斗状态。
3. 为新内容检查定义、授权、注册、UI/AI 意图、提交和表现的完整链路。
4. 保留会话、决策、状态和地图版本校验；试走草稿不能直接成为权威位置。
5. 只对已确定的新基础机制扩展核心；通用世界、反击复活和网络协议另定范围。
