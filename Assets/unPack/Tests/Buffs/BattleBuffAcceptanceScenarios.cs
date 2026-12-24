using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ATFramework.Battle;

namespace ATFramework.Battle.Tests
{
    /// <summary>
    /// 补充 G05／G06 的真实运行态验收，复用主场景的角色、空间与有界推进夹具。
    /// 测试分别观察消费者结果、既有排程和资源／缓存边界，不以直接数学求值代替落地行为。
    /// </summary>
    public static partial class BattleBuffScenarios
    {
        /// <summary>旧状态与新 Buff 的单层周期共同消费上下文承伤倍率，包含零伤害与增伤。</summary>
        public static void E02_LegacyStatusAndBuffTicksShareContextMultipliers()
        {
            var status = new BattleStatusDefinition("legacy-poison", "旧中毒", 10, 1, new[] { Direct(10) });
            var buff = new BattleBuffDefinition("buff-poison", tickIntervalAt: 10, tickCount: 1,
                tickEffects: new[] { Direct(10) });
            foreach (var multiplier in new[] { 0, 5000, 15000 })
            {
                foreach (var legacy in new[] { false, true })
                {
                    var effect = legacy ? Effect(new BattleApplyStatusSpec(status.StatusId)) : Apply(buff.BuffId);
                    var rig = Create(new[] { buff }, new[] { Ability("poison", effect) }, statuses: new[] { status },
                        contributions: new[]
                        {
                            Contribution(3, "incoming", contextRules: new[]
                            {
                                new BattleContextRule("incoming", multiplier, incoming: true, abilityId: "poison")
                            })
                        });
                    rig.Use("poison", 3);
                    rig.Until(10);
                    var damage = rig.Facts.Single(fact => fact.Kind == BattleCombatFactKind.Damage);
                    Equal(multiplier / 1000, damage.RequestedAmount, "两种周期入口使用同一上下文倍率");
                    Equal(1000 - multiplier / 1000, rig.Actor(3).Hp, "上下文结果真实落地");
                    Require(!damage.IsCritical, "周期不会因为公共倍率入口引入暴击");
                }
            }
        }

        /// <summary>保留旧状态的减防和 Stacks 运算顺序，只在最终请求伤害应用一次上下文倍率。</summary>
        public static void E02_LegacyStatusKeepsStacksFormulaAndDoesNotCrit()
        {
            var status = new BattleStatusDefinition("legacy-stacks", "旧叠层", 10, 1,
                new[] { Direct(10), Physical(), Effect(new BattleMagicDamageSpec()) }, maxStacks: 3);
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("poison", Effect(new BattleApplyStatusSpec(status.StatusId, 3))),
                Ability("other", Direct(1))
            }, defense: 20, statuses: new[] { status }, contributions: new[]
            {
                Contribution(1, "outgoing", new[] { Flat(BattleAttributeId.CritRate, 10000) }, contextRules: new[]
                {
                    new BattleContextRule("outgoing", 15000, abilityId: "poison"),
                    new BattleContextRule("wrong-ability", 100000, abilityId: "other")
                }),
                Contribution(3, "incoming", contextRules: new[]
                {
                    new BattleContextRule("incoming", 5000, incoming: true)
                })
            });
            rig.Use("poison", 3);
            Equal(3, rig.Actor(3).Statuses.Single().Stacks, "旧状态仍以 Stacks 保存层数");
            rig.Until(10);
            var damage = rig.Facts.Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal("22,180,225", string.Join(",", damage.Select(fact => fact.RequestedAmount)),
                "先保留旧直接／物理／魔法公式和三层，再统一乘 1.5×0.5 并向下取整");
            Require(damage.All(fact => !fact.IsCritical), "即使来源满暴击，旧周期也不新增暴击和随机抽样");
            Equal(573, rig.Actor(3).Hp, "三项最终请求真实落地");
        }

        /// <summary>周期事实以结构化字段追踪实例，独立实例不依赖路径字符串区分。</summary>
        public static void E03_BuffTickFactsKeepInstanceIdentity()
        {
            var buff = new BattleBuffDefinition("tracked-poison", tickIntervalAt: 10, tickCount: 1,
                tickEffects: new[] { Direct(10) });
            var rig = Create(new[] { buff }, new[] { Ability("poison", Apply(buff.BuffId)) });
            rig.Use("poison", 3);
            rig.Use("poison", 3);
            var instances = rig.Actor(3).Buffs.Select(item => item.InstanceId).ToArray();
            rig.Until(11);
            var damage = rig.Facts.Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal(2, damage.Length, "两个独立实例各执行一跳");
            Equal(string.Join(",", instances), string.Join(",", damage.Select(fact => fact.BuffInstanceId)),
                "每跳事实直接携带对应实例编号");
            var events = rig.Batches.SelectMany(batch => batch.Events)
                .Where(item => item.Payload is BattleDamageAppliedPayload).ToArray();
            Equal(damage.Length, events.Length, "每跳均发布一个公开伤害事件");
            for (var index = 0; index < damage.Length; index++)
            {
                AssertEffectEventOrigin(events[index], damage[index], "poison", "poison");
            }
        }

        /// <summary>吸血与反伤事件保留根技能，同时按贡献或 Buff 绑定公开实际效果来源。</summary>
        public static void E04_PublicEffectEventsKeepRootAndActualOrigin()
        {
            foreach (var fromBuff in new[] { false, true })
            {
                var steal = Rule("steal", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                    Effect(new BattleEventAmountSpec(heal: true)), parameters: new BattleEffectParameters(scaleBp: 5000));
                var thorns = Rule("thorns", BattleReactionTrigger.DamageTaken, BattleReactionTarget.EventSource, Direct(20));
                var buffs = new[]
                {
                    new BattleBuffDefinition("steal-buff", reactions: new[] { steal }),
                    new BattleBuffDefinition("thorns-buff", reactions: new[] { thorns })
                };
                var contributions = fromBuff ? Array.Empty<BattleActorContribution>() : new[]
                {
                    Contribution(1, "steal-source", reactions: new[] { steal }),
                    Contribution(3, "thorns-source", reactions: new[] { thorns })
                };
                var rig = Create(buffs, new[]
                {
                    Ability("hit", Direct(100)), Ability("other", Direct(1)),
                    Ability("grant-steal", Apply("steal-buff")), Ability("grant-thorns", Apply("thorns-buff"))
                }, playerHp: 500, contributions: contributions);
                if (fromBuff)
                {
                    rig.Use("grant-steal", 1);
                    rig.Use("grant-thorns", 3);
                }

                var result = rig.Use("hit", 3);
                var root = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage && fact.Depth == 0);
                var rootEvent = result.Step.Batch.Events.Single(item => item.Payload is BattleDamageAppliedPayload
                    && item.TargetActorId == 3);
                AssertEffectEventOrigin(rootEvent, root, "hit", "hit");
                Equal(string.Empty, rootEvent.EffectOrigin.RuleId, "根伤害不误标反应规则");
                var legacyEvent = (BattleEvent)Activator.CreateInstance(typeof(BattleEvent),
                    BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { 1L, rootEvent.Payload }, null);
                Require(ReferenceEquals(rootEvent.Payload, legacyEvent.Payload) && legacyEvent.EffectOrigin == null,
                    "旧双参数事件构造器继续支持反射夹具且不伪造效果来源");
                foreach (var ruleId in new[] { "steal", "thorns" })
                {
                    var fact = result.Step.Batch.CombatFacts.Single(item => item.RuleId == ruleId);
                    var effectEvent = result.Step.Batch.Events.Single(item => ruleId == "steal"
                        ? item.Payload is BattleHealedPayload
                        : item.Payload is BattleDamageAppliedPayload && item.TargetActorId == 1);
                    AssertEffectEventOrigin(effectEvent, fact, "hit", ruleId);
                    Equal(fromBuff, fact.BuffInstanceId.HasValue, "Buff 与永久贡献保持各自实例归属");
                }

                var frozen = Fingerprint(result.Step.Batch.Events);
                rig.Use("other", 3);
                Equal(frozen, Fingerprint(result.Step.Batch.Events), "后续行动不改变已发布事件及其来源");
                Require(typeof(BattleEffectOrigin).GetProperties().All(property => !property.CanWrite),
                    "公开效果来源不暴露可写属性");
            }
        }

        /// <summary>控制效果事件也直接传递反应来源，移除和释放事件区分操作来源与目标实例。</summary>
        public static void E04_PublicControlEventsKeepReactionOrigin()
        {
            var status = new BattleStatusDefinition("tracked-status", "旧状态", 10, 1, new[] { Direct(1) });
            var rule = new BattleReactionRule("controls", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                new[]
                {
                    Effect(new BattleDefendSpec()), Effect(new BattleApplyStatusSpec(status.StatusId)), Apply("created"),
                    Effect(new BattleRemoveBuffSpec(buffId: "removed")), Effect(new BattleReleaseSourceSpec("control-source"))
                });
            var rig = Create(new[] { new BattleBuffDefinition("created"), new BattleBuffDefinition("removed") }, new[]
            {
                Ability("hit", Direct(10)), Ability("prepare", Apply("removed"))
            }, statuses: new[] { status }, contributions: new[]
            {
                Contribution(1, "control-source", reactions: new[] { rule })
            });
            rig.Use("prepare", 1);
            var result = rig.Use("hit", 3);
            var changes = result.Step.Batch.Events.Where(item => item.Payload is BattleDefenseChangedPayload
                || item.Payload is BattleStatusChangedPayload || item.Payload is BattleBuffChangedPayload).ToArray();
            Equal(5, changes.Length, "反应真实产生防御、旧状态、施加、移除与释放五种事件");
            var buffFact = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.BuffApplied);
            foreach (var item in changes)
            {
                Require(item.EffectOrigin != null, "每个控制效果事件都公开实际来源");
                Equal("controls", item.EffectOrigin.RuleId, "控制事件来自实际反应规则");
                Equal("controls", item.EffectOrigin.AbilityId, "实际效果 ID 不被外层 hit 覆盖");
                Equal(buffFact.BindingId, item.EffectOrigin.BindingId, "同规则控制事件共用真实绑定");
                Equal(buffFact.SourceIdentity, item.EffectOrigin.SourceIdentity, "同规则控制事件共用真实来源");
                Equal("control-source", item.EffectOrigin.SourceHandle, "释放后发布的事件仍保留来源句柄");
                Equal<long?>(null, item.EffectOrigin.BuffInstanceId, "被操作的目标 Buff 不冒充来源 Buff 实例");
            }
        }

        /// <summary>对照事件和已落地事实的实际归属，同时检查根技能兼容字段。</summary>
        private static void AssertEffectEventOrigin(BattleEvent item, BattleCombatFact fact,
            string rootAbilityId, string actualAbilityId)
        {
            Equal(rootAbilityId, item.AbilityId, "兼容 AbilityId 保留根技能");
            Require(item.EffectOrigin != null, "公开效果事件包含结构化实际来源");
            var origin = item.EffectOrigin;
            Equal(actualAbilityId, origin.AbilityId, "实际效果来源独立于根技能");
            Equal(fact.SourceActorId, origin.SourceActorId, "事件与事实来源角色一致");
            Equal(fact.RuleOwnerActorId, origin.RuleOwnerActorId, "事件与事实规则持有者一致");
            Equal(fact.SourceIdentity, origin.SourceIdentity, "事件与事实来源身份一致");
            Equal(fact.SourceHandle, origin.SourceHandle, "事件与事实来源句柄一致");
            Equal(fact.RuleId, origin.RuleId, "事件与事实规则一致");
            Equal(fact.BindingId, origin.BindingId, "事件与事实绑定一致");
            Equal(fact.BuffInstanceId, origin.BuffInstanceId, "事件与事实来源 Buff 实例一致");
            Equal(fact.EffectPath, origin.EffectPath, "事件与事实效果路径一致");
            Equal(fact.Origin, origin.ContentOrigin, "事件与事实内容位置一致");
            Equal(fact.IsCritical, origin.IsCritical, "事件与事实暴击标记一致");
        }

        /// <summary>逐步增加双攻与双防，要求物理和魔法实际损血分别读取当前有效属性。</summary>
        public static void G05_PhysicalAndMagicDamageReadEffectiveAttackAndDefense()
        {
            var attack = new BattleBuffDefinition("acceptance-attack", modifiers: new[]
            {
                Flat(BattleAttributeId.Attack, 40, "physical-attack"),
                Flat(BattleAttributeId.MagicAttack, 30, "magic-attack")
            });
            var defense = new BattleBuffDefinition("acceptance-defense", modifiers: new[]
            {
                Flat(BattleAttributeId.Defense, 10, "physical-defense"),
                Flat(BattleAttributeId.MagicDefense, 20, "magic-defense")
            });
            var hit = Ability("acceptance-hit", new[] { Physical(), Effect(new BattleMagicDamageSpec()) });
            var rig = Create(new[] { attack, defense }, new[]
            {
                hit,
                Ability("acceptance-raise-attack", Apply(attack.BuffId)),
                Ability("acceptance-raise-defense", Apply(defense.BuffId))
            }, defense: 20);

            var baseline = rig.Use(hit.AbilityId, 3).Step.Batch.CombatFacts
                .Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal("80,100", string.Join(",", baseline.Select(fact => fact.ActualHpLoss)),
                "基础物攻减物防与魔攻减魔防各自落地");

            rig.Use("acceptance-raise-attack", 1);
            var raisedAttack = rig.Use(hit.AbilityId, 3).Step.Batch.CombatFacts
                .Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal("120,130", string.Join(",", raisedAttack.Select(fact => fact.ActualHpLoss)),
                "两类伤害都消费施加后的攻击值");

            rig.Use("acceptance-raise-defense", 3);
            var raisedDefense = rig.Use(hit.AbilityId, 3).Step.Batch.CombatFacts
                .Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal("110,110", string.Join(",", raisedDefense.Select(fact => fact.ActualHpLoss)),
                "两类伤害都消费施加后的防御值");
            Equal(350, rig.Actor(3).Hp, "真实 HP 保留三轮六次伤害的累计结果");
            Equal(100, rig.Actor(1).Definition.Attack, "冻结基础物攻没有被 Buff 改写");
            Equal(20, rig.Actor(3).Definition.Defense, "冻结基础物防没有被 Buff 改写");
        }

        /// <summary>米制预算改变移动合法边界，有效速度参与下一次移动与恢复的合并排程。</summary>
        public static void G05_MovementBoundaryAndRecoveryReadEffectiveBudgetAndSpeed()
        {
            var mobility = new BattleBuffDefinition("acceptance-mobility", modifiers: new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget, BattleModifierOperation.Flat,
                    5, "movement-metres", "definition"),
                Flat(BattleAttributeId.Speed, 100, "movement-speed")
            });
            var rig = Create(new[] { mobility }, new[] { Ability("acceptance-mobility", Apply(mobility.BuffId)) });
            var destination = new BattlePoint(2, -15);
            var baseline = rig.Runtime.Evaluate(AcceptanceMovementIntent(rig, destination));
            Equal(BattleRejectCode.MovementBudgetExceeded, baseline.RejectCode,
                "基础十米预算不能移动十五米");

            rig.Use("acceptance-mobility", 1);
            rig.Ready();
            Equal(15d, rig.Actor(1).Attributes.MovementBudget, "有效移动预算为十五米");
            Equal(200, rig.Actor(1).Attributes.Speed, "有效速度为二百");
            var beyond = rig.Runtime.Evaluate(AcceptanceMovementIntent(rig, new BattlePoint(2, -15.01)));
            Equal(BattleRejectCode.MovementBudgetExceeded, beyond.RejectCode, "超过有效预算仍拒绝");
            var intent = AcceptanceMovementIntent(rig, destination);
            var preview = rig.Runtime.Evaluate(intent);
            Require(preview.IsValid, "有效预算边界十五米可以移动");
            Equal(15d, preview.PathLength, "路径长度继续使用米制");
            Equal(77L, preview.NextReadyAt.Value, "AT1 加上 ceil((150+1)×100/200) 得到 AT77");
            var submitted = rig.Runtime.Submit(intent);
            rig.Capture(submitted.Step);
            Require(submitted.Accepted, "预算边界移动实际提交成功");
            Equal(destination, rig.Actor(1).Position, "提交后的实际位置与有效预算内路径相符");
            Equal(77L, rig.Actor(1).ReadyAt.Value, "提交保存按有效速度创建的新排程");
            Equal(10d, rig.Actor(1).Definition.MovementBudget, "基础预算仍为十米");
        }

        /// <summary>基础模板仍可移动且远射时，有效束缚限制 AI，扩大有效射程后 AI 原地普攻。</summary>
        public static void G05_EffectiveRangeChangesTargetLegalityAndAiChoice()
        {
            var range = new BattleBuffDefinition("acceptance-range", modifiers: new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.AttackRange, BattleModifierOperation.Flat,
                    4, "range-metres", "definition")
            });
            var rig = Create(new[] { range }, AcceptanceAiAbilities("acceptance-range", range.BuffId),
                contributions: new[] { AcceptanceRestrictedMovement() });
            var before = rig.Runtime.Evaluate(rig.Intent(BattleAbilityIds.Attack, 3));
            Equal(BattleRejectCode.OutOfRange, before.RejectCode, "有效两米射程拒绝四米外的目标");
            var clock = new BattleStopwatchClock();
            var options = new BattleAiOptions(timeoutMilliseconds: 10000);
            var defensive = BattleAiPlanner.Plan(rig.Runtime, clock, options);
            Require(!defensive.IsFallback, "无移动且射程不足属于正常防御选择");
            Equal(BattleAbilityIds.Defend, defensive.Intent.AbilityId, "AI 不能使用基础模板的百米射程");

            rig.Use("acceptance-range", 1);
            rig.Ready();
            Equal(6d, rig.Actor(1).Attributes.AttackRange, "有效射程从二米增加至六米");
            Require(rig.Runtime.Evaluate(rig.Intent(BattleAbilityIds.Attack, 3)).IsValid,
                "同一目标在扩大后的有效射程内合法");
            var offensive = BattleAiPlanner.Plan(rig.Runtime, clock, options);
            Require(!offensive.IsFallback, "扩大射程后正常选出攻击");
            Equal(BattleAbilityIds.Attack, offensive.Intent.AbilityId, "AI 使用当前有效射程选择普攻");
            var submitted = rig.Runtime.Submit(offensive.Intent);
            rig.Capture(submitted.Step);
            Require(submitted.Accepted, "AI 的有效射程普攻经公共提交被接纳");
            Equal(new BattlePoint(2, 0), rig.Actor(1).Position, "有效移动预算为零，攻击保持原地");
            Equal(900, rig.Actor(offensive.Intent.TargetActorId.Value).Hp, "普攻实际扣除一百 HP");
        }

        /// <summary>有效移动从零增加至三米后，AI 能生成并提交预算内的移动普攻。</summary>
        public static void G05_EffectiveMovementChangesAiApproachAndAttack()
        {
            var mobility = new BattleBuffDefinition("acceptance-ai-mobility", modifiers: new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget, BattleModifierOperation.Flat,
                    3, "ai-movement-metres", "definition")
            });
            var rig = Create(new[] { mobility }, AcceptanceAiAbilities("acceptance-ai-mobility", mobility.BuffId),
                contributions: new[] { AcceptanceRestrictedMovement() });
            rig.Use("acceptance-ai-mobility", 1);
            rig.Ready();
            var plan = BattleAiPlanner.Plan(rig.Runtime, new BattleStopwatchClock(),
                new BattleAiOptions(timeoutMilliseconds: 10000));
            Require(!plan.IsFallback, "有效移动后的普攻选择没有退化");
            Equal(BattleAbilityIds.Attack, plan.Intent.AbilityId, "三米有效预算足以移动后进入两米射程");
            var preview = rig.Runtime.Evaluate(plan.Intent);
            Require(preview.IsValid && preview.PathLength > 0 && preview.PathLength <= 3,
                "AI 的实际移动路径为正且没有使用基础十米预算");
            var submitted = rig.Runtime.Submit(plan.Intent);
            rig.Capture(submitted.Step);
            Require(submitted.Accepted, "AI 移动普攻实际被接纳");
            Require(rig.Actor(1).Position.DistanceTo(new BattlePoint(2, 0)) > 0,
                "有效移动贡献确实改变了运行态位置");
            Equal(900, rig.Actor(plan.Intent.TargetActorId.Value).Hp, "移动后的普攻实际落地");
        }

        /// <summary>AT40 加速不改旧 ReadyAt100；AT100 新建吟唱与恢复排程读取二百速度。</summary>
        public static void G05_HasteAtFortyKeepsReadyAtHundredAndChangesNewSchedules()
        {
            var haste = FlatBuff("acceptance-ready-haste", BattleAttributeId.Speed, 100);
            var cast = Ability("acceptance-new-cast", new[] { Physical() }, castAt: 100, recoveryAt: 100);
            var rig = Create(new[] { haste }, new[]
            {
                Ability("acceptance-ready-haste", Apply(haste.BuffId)),
                cast
            }, secondReadyAt: 100);
            Equal(100L, rig.Actor(2).ReadyAt.Value, "角色二原有明确 ReadyAt100");
            rig.Until(40);
            rig.Use("acceptance-ready-haste", 2);
            Equal(40L, rig.Snapshot.At, "加速实际施加于 AT40");
            Equal(200, rig.Actor(2).Attributes.Speed, "角色二当前有效速度增加");
            Equal(100L, rig.Actor(2).ReadyAt.Value, "AT40 改速不重算既有 ReadyAt100");
            rig.Until(100);
            var wait = rig.Runtime.Submit(AcceptanceMovementIntent(rig, rig.Actor(1).Position));
            rig.Capture(wait.Step);
            Require(wait.Accepted, "同 AT 较小角色编号先完成自己的待机");
            rig.Ready();
            Equal(2, rig.Snapshot.DecisionActorId.Value, "角色二仍在 AT100 获得原有决策");
            Equal(100L, rig.Snapshot.At, "加速没有提前原有就绪");
            var preview = rig.Runtime.Evaluate(rig.Intent(cast.AbilityId, 3));
            Require(preview.IsValid, "新吟唱可以创建");
            Equal(150L, preview.ResolveAt.Value, "新吟唱按有效二百速度折算为五十 AT");
            Equal(200L, preview.NextReadyAt.Value, "新恢复同样按有效速度折算");
            rig.Use(cast.AbilityId, 3);
            Equal(150L, rig.Actor(2).CastResolveAt.Value, "提交保存新的加速吟唱完成时刻");
            Equal(200L, rig.Actor(2).ReadyAt.Value, "提交保存新的加速恢复时刻");
        }

        /// <summary>吟唱中分别加速与减速，不改已接纳时刻；下一次吟唱和恢复使用届时有效速度。</summary>
        public static void G05_CastingHasteAndSlowKeepAcceptedTimesAndAffectNextCast()
        {
            AcceptanceCastingSpeedChange(100, 250, 300);
            AcceptanceCastingSpeedChange(-50, 400, 600);
        }

        /// <summary>吟唱中加／减速在同 AT 到期时，完成、末跳、到期、决策只按契约各执行一次。</summary>
        public static void G05_SameAtCastTickExpiryAndReadyRespectEffectiveAttributes()
        {
            AcceptanceSameAtSpeedChange(100);
            AcceptanceSameAtSpeedChange(-50);
        }

        /// <summary>临时上限 100→150→100 时 HP80 保持不变，胜利结果也不补血。</summary>
        public static void G06_TemporaryMaxHpKeepsEightyWithoutRefill()
        {
            AcceptanceTemporaryHealthPath(80);
        }

        /// <summary>临时上限内实际治疗到 HP140，降回一百时同一效果／推进结果立即夹取。</summary>
        public static void G06_TemporaryMaxHpAllowsHealingThenClampsOneForty()
        {
            AcceptanceTemporaryHealthPath(140);
        }

        /// <summary>临时上限内死亡后清理贡献回到一百，旧到期与普通治疗均不能使 HP0 复活。</summary>
        public static void G06_TemporaryMaxHpDeathStaysZeroThroughExpiryAndHealing()
        {
            AcceptanceTemporaryHealthPath(0);
        }

        /// <summary>同一 Runtime 经施加与移除得到防御 60→70→60，缓存失效及 Buff 层在兄弟 Fork 间独立。</summary>
        public static void G06_WorldDependencyCacheTracksSourcesAndForksStayIndependent()
        {
            var power = FlatBuff("acceptance-dependent-power", BattleAttributeId.Attack, 20);
            var dependency = BattleAttributeModifier.DerivedFlat(BattleAttributeId.Defense,
                BattleAttributeId.Attack, 5000, "acceptance-defense-from-attack", "definition");
            var rig = Create(new[] { power }, new[]
            {
                Ability("acceptance-dependent-power", Apply(power.BuffId)),
                Ability("acceptance-remove-power", Effect(new BattleRemoveBuffSpec(power.BuffId))),
                Ability("acceptance-dependent-hit", Physical())
            }, defense: 10, contributions: new[]
            {
                Contribution(3, "acceptance-dependency", modifiers: new[] { dependency })
            });
            var initial = rig.Actor(3);
            Equal(60, initial.Attributes.Defense, "基础物防十加有效物攻一百的一半");
            Require(ReferenceEquals(initial.Attributes, rig.Actor(3).Attributes), "重复读取命中同一不可变属性缓存");
            rig.Use("acceptance-dependent-power", 3);
            var powered = rig.Actor(3);
            Equal(120, powered.Attributes.Attack, "真实施加增加目标自身攻击来源");
            Equal(70, powered.Attributes.Defense, "同 World 派生防御缓存由六十更新为七十");
            Require(powered.AttributeRevision > initial.AttributeRevision, "属性修订随来源变化前进");
            var hit = rig.Use("acceptance-dependent-hit", 3).Step.Batch.CombatFacts
                .Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(30, hit.ActualHpLoss, "伤害消费者实际读取已缓存的派生七十防御");

            var world = AcceptanceField(rig.Runtime, "_world");
            var original = AcceptanceField(world, "_data");
            var changedFork = AcceptanceInvoke(original, "Fork");
            var siblingFork = AcceptanceInvoke(original, "Fork");
            var changedActor = ((IDictionary)AcceptanceField(changedFork, "ActorsById"))[3];
            var changedFeatures = AcceptanceField(changedActor, "Features");
            var originalActor = ((IDictionary)AcceptanceField(original, "ActorsById"))[3];
            var originalFeatures = AcceptanceField(originalActor, "Features");
            Require(!ReferenceEquals(originalFeatures, changedFeatures), "Fork 不共享可变特性容器");
            var originalBuffs = (IList)AcceptanceField(originalFeatures, "Buffs");
            var changedBuffs = (IList)AcceptanceField(changedFeatures, "Buffs");
            Require(!ReferenceEquals(originalBuffs[0], changedBuffs[0]), "Fork 不共享可变 Buff 实例");
            Require(!ReferenceEquals(AcceptanceField(originalBuffs[0], "Layers"),
                AcceptanceField(changedBuffs[0], "Layers")), "Fork 不共享可变层列表");
            changedBuffs.Clear();
            AcceptanceInvoke(changedFeatures, "Invalidate");
            Equal(60, AcceptanceForkAttributes(changedFork, 3).Defense, "只移除一个 Fork 的攻击来源后重算为六十");
            Equal(70, AcceptanceForkAttributes(original, 3).Defense, "Fork 失效没有清空权威缓存");
            Equal(70, AcceptanceForkAttributes(siblingFork, 3).Defense, "兄弟 Fork 仍保留自己的来源与七十缓存");
            Equal(70, rig.Actor(3).Attributes.Defense, "真实 Runtime 也仍读取七十");

            rig.Use("acceptance-remove-power", 3);
            var removed = rig.Actor(3);
            Equal(100, removed.Attributes.Attack, "真实移除撤销攻击来源");
            Equal(60, removed.Attributes.Defense, "同 World 的完整轨迹回到六十");
            Require(removed.AttributeRevision > powered.AttributeRevision, "移除再次推进属性修订");
            Equal(70, powered.Attributes.Defense, "已发布快照保持移除前七十");
            Equal(70, AcceptanceForkAttributes(siblingFork, 3).Defense, "权威移除没有撤销兄弟 Fork 的 Buff");
            Equal(60, AcceptanceForkAttributes(changedFork, 3).Defense, "已独立失效的 Fork 保持六十");
            var restoredHit = rig.Use("acceptance-dependent-hit", 3).Step.Batch.CombatFacts
                .Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(40, restoredHit.ActualHpLoss, "来源移除后的伤害实际读取恢复为六十的派生防御");
        }

        /// <summary>在当前决策上创建带米制落点的真实待机意图，不额外推进或复制工厂定义。</summary>
        private static BattleActionIntent AcceptanceMovementIntent(Rig rig, BattlePoint destination)
        {
            var snapshot = rig.Snapshot;
            return new BattleActionIntent(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
                BattleCommandKind.Wait, destination);
        }

        /// <summary>为 AI 场景装配与旧命令对应的真实攻击、防御能力；待机继续由共用 Rig 提供。</summary>
        private static BattleAbilityDefinition[] AcceptanceAiAbilities(string applyAbilityId, string buffId)
        {
            return new[]
            {
                new BattleAbilityDefinition(BattleAbilityIds.Attack, "普攻",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy,
                        useActorAttackRange: true), new BattleTimingDefinition(100), new[] { Physical() }),
                new BattleAbilityDefinition(BattleAbilityIds.Defend, "防御",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(100), new[] { Effect(new BattleDefendSpec()) }),
                Ability(applyAbilityId, Apply(buffId))
            };
        }

        /// <summary>以明确贡献把有效移动设为零、射程设为二米，保留基础模板十米移动与百米射程作对照。</summary>
        private static BattleActorContribution AcceptanceRestrictedMovement()
        {
            return Contribution(1, "acceptance-spatial-restriction", modifiers: new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget, BattleModifierOperation.Flat,
                    -10, "movement-restriction", "definition"),
                BattleAttributeModifier.Metres(BattleAttributeId.AttackRange, BattleModifierOperation.Flat,
                    -98, "range-restriction", "definition")
            });
        }

        /// <summary>在 AT40 修改正在吟唱角色的速度，并比较原有与下一次接纳的真实完成／恢复时刻。</summary>
        private static void AcceptanceCastingSpeedChange(int speedChange, long nextResolveAt, long nextReadyAt)
        {
            var speed = FlatBuff("acceptance-casting-speed", BattleAttributeId.Speed, speedChange);
            var cast = Ability("acceptance-casting", new[] { Physical() }, castAt: 100, recoveryAt: 100);
            var rig = Create(new[] { speed }, new[]
            {
                cast,
                Ability("acceptance-change-casting-speed", Apply(speed.BuffId))
            }, secondReadyAt: 40);
            rig.Use(cast.AbilityId, 3);
            Equal(100L, rig.Actor(1).CastResolveAt.Value, "起手建立 AT100 完成");
            Equal(200L, rig.Actor(1).ReadyAt.Value, "起手建立 AT200 恢复");
            rig.Ready();
            Equal(40L, rig.Snapshot.At, "队友在 AT40 决策");
            Equal(2, rig.Snapshot.DecisionActorId.Value, "队友负责对吟唱者施加改速");
            rig.Use("acceptance-change-casting-speed", 1);
            Equal(100 + speedChange, rig.Actor(1).Attributes.Speed, "吟唱中有效速度实时改变");
            Equal(100L, rig.Actor(1).CastResolveAt.Value, "改速不重排已经接纳的吟唱");
            Equal(200L, rig.Actor(1).ReadyAt.Value, "改速不重排已经接纳的恢复");
            rig.Until(100);
            Equal(900, rig.Actor(3).Hp, "原吟唱仍恰在 AT100 落地");
            Equal(1, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Damage), "没有提前或重复落地");
            rig.Until(200);
            Equal(1, rig.Snapshot.DecisionActorId.Value, "旧恢复仍在 AT200 打开决策");
            var next = rig.Runtime.Evaluate(rig.Intent(cast.AbilityId, 3));
            Require(next.IsValid, "下一次吟唱可按当前有效速度接纳");
            Equal(nextResolveAt, next.ResolveAt.Value, "下一次吟唱读取加速或减速后的值");
            Equal(nextReadyAt, next.NextReadyAt.Value, "下一次恢复读取加速或减速后的值");
            rig.Use(cast.AbilityId, 3);
            Equal(nextResolveAt, rig.Actor(1).CastResolveAt.Value, "新的完成时刻实际提交");
            Equal(nextReadyAt, rig.Actor(1).ReadyAt.Value, "新的恢复时刻实际提交");
        }

        /// <summary>AT40 施加持续六十 AT 的速度与攻击贡献，使末跳、到期及原吟唱均恰逢 AT100。</summary>
        private static void AcceptanceSameAtSpeedChange(int speedChange)
        {
            var speed = new BattleBuffDefinition("acceptance-same-at", BattleBuffDurationKind.FixedAt, 60,
                tickIntervalAt: 60, tickCount: 2, tickEffects: new[] { Direct(7) }, modifiers: new[]
                {
                    Flat(BattleAttributeId.Speed, speedChange, "same-at-speed"),
                    Flat(BattleAttributeId.Attack, 20, "same-at-attack")
                });
            var cast = Ability("acceptance-same-at-cast", new[] { Physical() }, castAt: 100, recoveryAt: 100);
            var rig = Create(new[] { speed }, new[]
            {
                cast,
                Ability("acceptance-same-at-apply", Apply(speed.BuffId))
            }, secondReadyAt: 40);
            rig.Use(cast.AbilityId, 3);
            rig.Ready();
            rig.Use("acceptance-same-at-apply", 1);
            var timed = rig.Actor(1).Buffs.Single();
            Equal(100L, timed.ExpiresAt.Value, "改速贡献在吟唱完成的同 AT 到期");
            Equal(100L, timed.NextTickAt.Value, "首跳与到期及完成同 AT");
            Equal(100L, rig.Actor(1).CastResolveAt.Value, "吟唱中改速保留原完成时刻");
            rig.Until(100);
            var atHundred = rig.Batches.Where(batch => batch.At == 100).ToArray();
            var damage = atHundred.SelectMany(batch => batch.CombatFacts)
                .Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal(2, damage.Length, "同 AT 只有一次吟唱伤害和一次末跳");
            Equal(3, damage[0].TargetActorId, "吟唱完成先攻击敌人");
            Equal(120, damage[0].ActualHpLoss, "完成阶段仍读取尚未到期的有效攻击");
            Equal(1, damage[1].TargetActorId, "末跳在吟唱之后结算持有者");
            Equal(7, damage[1].ActualHpLoss, "末跳伤害只执行一次");
            var events = atHundred.SelectMany(batch => batch.Events).ToArray();
            var completion = Array.FindIndex(events, item => item.Kind == BattleEventKind.CastCompleted);
            var tick = Array.FindLastIndex(events, item => item.Payload is BattleDamageAppliedPayload);
            var expiry = Array.FindIndex(events, item => item.Payload is BattleBuffChangedPayload changed
                && changed.Reason == "Expired");
            var ready = Array.FindIndex(events, item => item.Kind == BattleEventKind.DecisionOpened);
            Require(completion >= 0 && tick > completion && expiry > tick && ready > expiry,
                "同 AT 严格完成、末跳、到期、决策，且每阶段有真实事件");
            Equal(0, rig.Actor(1).Buffs.Count, "打开决策前贡献已经移除");
            Equal(100, rig.Actor(1).Attributes.Attack, "到期后攻击回到基础值");
            Equal(100, rig.Actor(1).Attributes.Speed, "到期后速度回到基础值");
            Equal(200L, rig.Actor(1).ReadyAt.Value, "改速与到期都不改原有恢复");
            rig.Until(161);
            Equal(2, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Damage),
                "到期之后不补第二跳，也不重复完成吟唱");
            Equal(1, rig.Batches.SelectMany(batch => batch.Events)
                .Count(item => item.Kind == BattleEventKind.CastCompleted), "完成事件只发布一次");
            Equal(1, rig.Changes.Count(change => change.Reason == "Expired"), "到期只移除一次");
        }

        /// <summary>同一临时上限操作分别保留八十、治疗到一百四十或死亡到零，并检查快照和终局交付。</summary>
        private static void AcceptanceTemporaryHealthPath(int raisedHp)
        {
            var vigor = new BattleBuffDefinition("acceptance-vigor", BattleBuffDurationKind.FixedAt, 10,
                modifiers: new[] { Flat(BattleAttributeId.MaxHp, 50) });
            var rig = Create(new[] { vigor }, new[]
            {
                Ability("acceptance-wound", Direct(20)),
                Ability("acceptance-vigor", Apply(vigor.BuffId)),
                Ability("acceptance-heal", Heal(60)),
                Ability("acceptance-lethal", Direct(80)),
                Ability("acceptance-finish", Direct(1000))
            }, maxHp: 100, playerHp: 100, enemyHp: 100);
            rig.Use("acceptance-wound", 2);
            var original = rig.Actor(2);
            Equal(100, original.Attributes.MaxHp, "临时操作前上限为一百");
            Equal(80, original.Hp, "三条路径都从真实受伤后的八十 HP 开始");
            rig.Use("acceptance-vigor", 2);
            var raised = rig.Actor(2);
            Equal(150, raised.Attributes.MaxHp, "实际施加将上限增加至一百五十");
            Equal(80, raised.Hp, "增加上限的同一落地不补血");
            var expiresAt = raised.Buffs.Single().ExpiresAt.Value;
            if (raisedHp == 140)
            {
                rig.Use("acceptance-heal", 2);
                Equal(140, rig.Actor(2).Hp, "普通治疗读取有效上限，容纳超过基础上限的 HP140");
            }
            else if (raisedHp == 0)
            {
                rig.Use("acceptance-lethal", 2);
                Equal(0, rig.Actor(2).Hp, "临时上限内真实致死后 HP 为零");
                Require(!rig.Actor(2).IsAlive, "上限增益不能阻止零 HP 死亡");
                Equal(100, rig.Actor(2).Attributes.MaxHp, "死亡同一落地清理临时上限贡献");
            }

            rig.Until(expiresAt);
            var lowered = rig.Actor(2);
            var expectedHp = raisedHp == 140 ? 100 : raisedHp;
            Equal(100, lowered.Attributes.MaxHp, "到期后有效上限恢复一百");
            Equal(expectedHp, lowered.Hp, "降低上限只夹取超额资源，不补血、不复活");
            Equal(80, original.Hp, "先前基础快照仍保持八十 HP");
            Equal(150, raised.Attributes.MaxHp, "先前增益快照保持一百五十上限");
            Equal(80, raised.Hp, "先前增益快照没有被后续治疗或死亡改写");
            if (raisedHp == 0)
            {
                var rejectedHeal = rig.Runtime.Submit(rig.Intent("acceptance-heal", 2));
                Require(!rejectedHeal.Accepted, "普通治疗拒绝死亡目标");
                Equal(BattleRejectCode.InvalidTarget, rejectedHeal.RejectCode, "死亡治疗使用明确目标拒绝");
                var rejectedVigor = rig.Runtime.Submit(rig.Intent("acceptance-vigor", 2));
                Require(!rejectedVigor.Accepted, "重新增加上限也拒绝死亡目标");
                Equal(0, rig.Actor(2).Hp, "治疗与上限重新申请后仍为零");
                Equal(0, rig.Actor(2).Buffs.Count, "失效的旧到期没有重建死亡角色贡献");
            }

            rig.Use("acceptance-finish", 3);
            rig.Use("acceptance-finish", 4);
            Equal(BattlePhase.Ended, rig.Snapshot.Phase, "真实清除敌人后形成胜利结果");
            var resultActor = rig.Snapshot.Result.Actors.Single(actor => actor.ActorId == 2);
            Equal(100, resultActor.Attributes.MaxHp, "发布的胜利角色资源上限已恢复");
            Equal(expectedHp, resultActor.Hp, "交给上层 Party 捕获的真实胜利快照符合有效上限");
            Equal(expectedHp > 0, resultActor.IsAlive, "胜利交付不改变倒地状态");
        }

        /// <summary>读取测试专用 Fork 入口的字段，避免给生产程序集增加可写公开接口或友元。</summary>
        private static object AcceptanceField(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Require(field != null, "既有 Fork 测试字段必须存在: " + fieldName);
            return field.GetValue(target);
        }

        /// <summary>仅调用现有无参数 Fork／Invalidate，沿用生产深复制和缓存失效实现。</summary>
        private static object AcceptanceInvoke(object target, string methodName)
        {
            var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            Require(method != null, "既有 Fork 测试方法必须存在: " + methodName);
            return method.Invoke(target, null);
        }

        /// <summary>在指定 Fork 的角色上调用生产缓存入口，保留真实派生目录与属性修订行为。</summary>
        private static BattleAttributeValues AcceptanceForkAttributes(object data, int actorId)
        {
            var actor = ((IDictionary)AcceptanceField(data, "ActorsById"))[actorId];
            var calculate = typeof(BattleFeatureAttributes).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(method => method.Name == "Calculate" && method.GetParameters().Length == 1);
            return (BattleAttributeValues)calculate.Invoke(null, new[] { actor });
        }
    }
}
