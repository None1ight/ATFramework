using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>从正式冻结配表构造受控站位与就绪时间，供 Standalone 和 Unity 共用 Demo 技能回归。</summary>
    public static class BattleDemoBuffScenarios
    {
        private const int MaximumSteps = 256;
        private const long DistantReadyAt = 1000;

        /// <summary>共享场景的稳定名称，供两个测试入口逐项发现和报告。</summary>
        public static string[] Names => new[]
        {
            "DemoBuffCatalogGrantsAndRejectsInvalidTargets",
            "DemoBattlecryStacksUnlocksAndExpires",
            "DemoGuardHalvesIncomingDamageAndExpires",
            "DemoThornsReturnsDamageToAttackerAndExpires",
            "DemoDebuffsChangeAttributesAndFutureRecovery",
            "DemoRegenerationHealsExactlyFourTimes",
            "DemoCleanseRemovesNegativeBuffsAndKeepsPositive"
        };

        /// <summary>运行指定场景；技能、Buff 和规则均取自传入目录，断言失败向测试入口抛出异常。</summary>
        public static void Run(string name, BattleFrozenContent content)
        {
            switch (name)
            {
                case "DemoBuffCatalogGrantsAndRejectsInvalidTargets":
                    Catalog(content);
                    break;
                case "DemoBattlecryStacksUnlocksAndExpires":
                    Battlecry(content);
                    break;
                case "DemoGuardHalvesIncomingDamageAndExpires":
                    Guard(content);
                    break;
                case "DemoThornsReturnsDamageToAttackerAndExpires":
                    Thorns(content);
                    break;
                case "DemoDebuffsChangeAttributesAndFutureRecovery":
                    Debuffs(content);
                    break;
                case "DemoRegenerationHealsExactlyFourTimes":
                    Regeneration(content);
                    break;
                case "DemoCleanseRemovesNegativeBuffsAndKeepsPositive":
                    Cleanse(content);
                    break;
                default:
                    throw new ArgumentException("未知 Demo Buff 场景：" + name, nameof(name));
            }
        }

        /// <summary>核验正式角色授权、非法目标、临时技能拒绝与工作簿字段坐标。</summary>
        private static void Catalog(BattleFrozenContent content)
        {
            var front = Create(content);
            var frontView = Seek(front, 1);
            var frontAbilities = frontView.GetActor(1).Abilities;
            foreach (var abilityId in new[] { "demo.battlecry", "demo.guard", "demo.thorns", "demo.armorbreak", "demo.berserk" })
            {
                Require(frontAbilities.Contains(abilityId), "前排授予技能：" + abilityId);
                Require(content.FindSource("Ability", abilityId, "effects[0].buffId").Cell.Length > 0,
                    "新增技能保留真实工作簿字段坐标");
            }

            Require(!frontAbilities.Contains("demo.empowered.strike"), "重击不能在战意生效前使用");
            Require(!front.Evaluate(Intent(frontView, "demo.empowered.strike", 3)).IsValid, "拒绝未解锁重击");
            Require(!front.Evaluate(Intent(frontView, "demo.armorbreak", 2)).IsValid, "破甲不能作用于友军");

            var mage = Create(content, firstActorId: 2);
            var mageView = Seek(mage, 2);
            foreach (var abilityId in new[] { "demo.regeneration", "demo.weakness", "demo.slow", "demo.cleanse" })
            {
                Require(mageView.GetActor(2).Abilities.Contains(abilityId), "法师授予技能：" + abilityId);
            }

            foreach (var abilityId in new[] { "demo.regeneration", "demo.cleanse" })
            {
                Require(mage.Evaluate(Intent(mageView, abilityId, 1)).IsValid, "友方技能允许队友：" + abilityId);
                Require(mage.Evaluate(Intent(mageView, abilityId, 2)).IsValid, "友方技能允许自身：" + abilityId);
                Require(!mage.Evaluate(Intent(mageView, abilityId, 3)).IsValid, "友方技能拒绝敌人：" + abilityId);
            }

            foreach (var abilityId in new[] { "demo.weakness", "demo.slow" })
            {
                Require(mage.Evaluate(Intent(mageView, abilityId, 3)).IsValid, "减益允许敌人：" + abilityId);
                Require(!mage.Evaluate(Intent(mageView, abilityId, 1)).IsValid, "减益拒绝友军：" + abilityId);
            }

            Require(content.Buffs.Get("sample.burn").Tags.Contains("demo.debuff"), "既有燃烧加入净化标签");
        }

        /// <summary>核验叠层上限、刷新、有效攻击重击及到期撤销临时技能。</summary>
        private static void Battlecry(BattleFrozenContent content)
        {
            var runtime = Create(content);
            var expectedAttacks = new[] { 39, 48, 57, 57 };
            long? instanceId = null;
            long lastExpiry = 0;
            for (var index = 0; index < expectedAttacks.Length; index++)
            {
                var applied = Use(runtime, 1, "demo.battlecry").Step.Snapshot.GetActor(1);
                var buff = applied.Buffs.Single(item => item.BuffId == "demo.battlecry");
                Require(applied.Attributes.Attack == expectedAttacks[index], "战意按同乘区每层增加30%攻击");
                Require(buff.Layers.Count == Math.Min(index + 1, 3), "战意最多三层");
                Require(!instanceId.HasValue || buff.InstanceId == instanceId.Value, "同源叠层和刷新复用实例");
                Require(buff.ExpiresAt.Value > lastExpiry, "达到层数上限仍刷新持续时间");
                Require(applied.Abilities.Contains("demo.empowered.strike"), "战意授予实际临时重击");
                instanceId = buff.InstanceId;
                lastExpiry = buff.ExpiresAt.Value;
            }

            var targetHp = runtime.ReadSnapshot().GetActor(3).Hp;
            Use(runtime, 1, "demo.empowered.strike", 3);
            Require(targetHp - runtime.ReadSnapshot().GetActor(3).Hp == 79, "重击使用有效攻击57，伤害为57×1.5减6后取整");
            AdvanceUntil(runtime, view => view.At >= lastExpiry && !HasBuff(view, 1, "demo.battlecry"));
            var restored = Seek(runtime, 1);
            Require(restored.GetActor(1).Attributes.Attack == 30, "战意到期恢复基础攻击");
            Require(!restored.GetActor(1).Abilities.Contains("demo.empowered.strike"), "到期同时撤销临时重击");
            Require(!runtime.Evaluate(Intent(restored, "demo.empowered.strike", 3)).IsValid, "过期重击不能提交");
        }

        /// <summary>用相同敌方普攻比较铁壁生效期间和到期后的实际 HP 损失。</summary>
        private static void Guard(BattleFrozenContent content)
        {
            var runtime = Create(content, readyAt: new Dictionary<int, long>
            {
                [3] = 1
            });
            Use(runtime, 1, "demo.guard");
            var expiry = runtime.ReadSnapshot().GetActor(1).Buffs.Single().ExpiresAt.Value;
            Use(runtime, 3, BattleAbilityIds.Attack, 1);
            Require(runtime.ReadSnapshot().GetActor(1).Hp == 153, "铁壁将14点物理伤害减半为7");
            AdvanceUntil(runtime, view => view.At >= expiry && !HasBuff(view, 1, "demo.guard"));
            var before = runtime.ReadSnapshot().GetActor(1).Hp;
            Use(runtime, 3, BattleAbilityIds.Attack, 1);
            Require(before - runtime.ReadSnapshot().GetActor(1).Hp == 14, "铁壁到期后伤害恢复");
        }

        /// <summary>核验反伤落向攻击者、保留规则与实例归属，并在到期后撤销绑定。</summary>
        private static void Thorns(BattleFrozenContent content)
        {
            var runtime = Create(content, readyAt: new Dictionary<int, long>
            {
                [3] = 1
            });
            Use(runtime, 1, "demo.thorns");
            var buff = runtime.ReadSnapshot().GetActor(1).Buffs.Single();
            var hit = Use(runtime, 3, BattleAbilityIds.Attack, 1);
            Require(hit.Step.Snapshot.GetActor(1).Hp == 146, "荆棘不替代原受击伤害");
            Require(hit.Step.Snapshot.GetActor(3).Hp == 94, "受击后对攻击者返回6点伤害");
            var reflected = hit.Step.Batch.CombatFacts.Single(fact => fact.RuleId == "demo.thorns.on.hit");
            Require(reflected.SourceActorId == 1 && reflected.TargetActorId == 3 && reflected.ActualHpLoss == 6,
                "反伤来源归属荆棘持有者，目标为本次攻击者");
            Require(reflected.BuffInstanceId == buff.InstanceId, "反伤携带来源Buff实例");
            AdvanceUntil(runtime, view => view.At >= buff.ExpiresAt.Value && !HasBuff(view, 1, "demo.thorns"));
            var afterExpiry = Use(runtime, 3, BattleAbilityIds.Attack, 1);
            Require(afterExpiry.Step.Snapshot.GetActor(3).Hp == 94, "到期后不再反伤");
            Require(afterExpiry.Step.Batch.CombatFacts.All(fact => fact.RuleId != "demo.thorns.on.hit"), "到期后移除反应绑定");
        }

        /// <summary>比较三个减益的有效属性、真实伤害以及速度仅影响未来排程的契约。</summary>
        private static void Debuffs(BattleFrozenContent content)
        {
            var runtime = Create(content, readyAt: new Dictionary<int, long>
            {
                [2] = 1,
                [3] = 200
            });
            Use(runtime, 1, "demo.armorbreak", 3);
            Use(runtime, 2, "demo.weakness", 3);
            Use(runtime, 2, "demo.slow", 3);
            var weakened = runtime.ReadSnapshot().GetActor(3);
            Require(weakened.Attributes.Defense == 3 && weakened.Attributes.Attack == 15 && weakened.Attributes.Speed == 77,
                "破甲减防50%，衰弱减攻30%，迟缓减速30%，最终统一取整");
            Require(weakened.ReadyAt == 200, "迟缓不回算已建立的就绪时间");
            var expiry = weakened.Buffs.Max(buff => buff.ExpiresAt.Value);
            Use(runtime, 1, BattleAbilityIds.Attack, 3);
            Require(runtime.ReadSnapshot().GetActor(3).Hp == 73, "破甲后的真实物理攻击造成27点伤害");
            var hit = Use(runtime, 3, BattleAbilityIds.Attack, 1);
            Require(hit.Step.Snapshot.GetActor(1).Hp == 153, "衰弱后的攻击只造成7点伤害");
            Require(hit.Step.Snapshot.GetActor(3).ReadyAt == 330, "迟缓使随后新建的100AT恢复折算为130AT");
            AdvanceUntil(runtime, view => view.At >= expiry && view.GetActor(3).Buffs.Count == 0);
            var restored = runtime.ReadSnapshot().GetActor(3);
            Require(restored.Attributes.Defense == 6 && restored.Attributes.Attack == 22 && restored.Attributes.Speed == 110,
                "三个减益到期后恢复全部基础属性");
            Require(restored.ReadyAt == 330, "迟缓到期也不回算既有排程");
        }

        /// <summary>核验回春施加不立即回血、周期治疗次数与数值，以及 Tick 的来源实例。</summary>
        private static void Regeneration(BattleFrozenContent content)
        {
            var runtime = Create(content, firstActorId: 2, frontHp: 100);
            var applied = Use(runtime, 2, "demo.regeneration", 1);
            var buff = applied.Step.Snapshot.GetActor(1).Buffs.Single();
            Require(applied.Step.Snapshot.GetActor(1).Hp == 100, "回春施加时不立即回血");
            Require(applied.Step.Snapshot.GetActor(2).Ep == 56, "回春只扣4EP");
            Require(buff.NextTickAt == 40 && buff.ExpiresAt == 200, "首跳40AT，总持续200AT");
            var facts = new List<BattleCombatFact>();
            AdvanceUntil(runtime, view => view.At >= 240 && !HasBuff(view, 1, "demo.regeneration"), facts);
            var ticks = facts.Where(fact => fact.Kind == BattleCombatFactKind.Heal && fact.BuffInstanceId == buff.InstanceId).ToArray();
            Require(ticks.Length == 4, "回春只跳四次，到期后没有额外治疗");
            Require(ticks.All(fact => fact.SourceActorId == 2 && fact.TargetActorId == 1), "周期治疗保留施法者和受益者");
            Require(runtime.ReadSnapshot().GetActor(1).Hp == 132, "四次每次8点，总治疗32");
        }

        /// <summary>通过狂暴制造混合状态，验证净化仅移除负面标签并保留增益与授予能力。</summary>
        private static void Cleanse(BattleFrozenContent content)
        {
            var runtime = Create(content, readyAt: new Dictionary<int, long>
            {
                [2] = 1
            });
            Use(runtime, 1, "demo.berserk");
            var berserk = runtime.ReadSnapshot().GetActor(1);
            Require(berserk.Attributes.Attack == 39 && berserk.Attributes.Defense == 4,
                "狂暴同时施加战意增益与破甲减益，形成玩家可操作的净化场景");
            Use(runtime, 1, "demo.guard");
            var result = Use(runtime, 2, "demo.cleanse", 1);
            var cleansed = result.Step.Snapshot.GetActor(1);
            Require(cleansed.Attributes.Defense == 8 && !HasBuff(result.Step.Snapshot, 1, "demo.armorbreak"), "净化移除破甲并恢复防御");
            Require(HasBuff(result.Step.Snapshot, 1, "demo.guard"), "净化保留铁壁正面Buff");
            Require(cleansed.Attributes.Attack == 39 && cleansed.Abilities.Contains("demo.empowered.strike"),
                "净化保留战意攻击加成与临时重击");
            Require(cleansed.Hp == 160 && result.Step.Snapshot.GetActor(2).Ep == 57, "净化不改变HP且只扣3EP");
            var noDebuff = Use(runtime, 2, "demo.cleanse", 1);
            Require(noDebuff.Step.Snapshot.GetActor(1).Buffs.Count == 2, "无减益时净化也不误删两个增益");
        }

        /// <summary>只覆盖站位、资源与就绪时间，保留正式遭遇的技能目录、属性和随机初态。</summary>
        private static BattleRuntime Create(BattleFrozenContent content, int firstActorId = 1,
            IReadOnlyDictionary<int, long> readyAt = null, int frontHp = 160)
        {
            var initial = content.CreateInitial("demo.2v2");
            var positions = new[] { new BattlePoint(0, 0), new BattlePoint(0, 2), new BattlePoint(1, 0), new BattlePoint(4, 2) };
            var actors = initial.Actors.Select(actor =>
            {
                var ready = actor.ActorId == firstActorId ? 0 : DistantReadyAt;
                if (readyAt != null && readyAt.TryGetValue(actor.ActorId, out var configuredReadyAt))
                {
                    ready = configuredReadyAt;
                }

                return new ActorInitialState(actor.ActorId, positions[actor.ActorId - 1],
                    actor.ActorId == 1 ? frontHp : actor.Hp, actor.Ep, ready);
            });
            return BattleRuntime.Create(new BattleInitialSnapshot(initial.Definition, actors, BattleOpening.FixedFixture,
                snapshotId: "demo-buff-skills"), new FlatSpace());
        }

        /// <summary>从当前快照复制行动角色和令牌，避免测试绕过正式行动权校验。</summary>
        private static BattleActionIntent Intent(BattleViewSnapshot view, string abilityId, int? targetActorId = null)
        {
            return BattleActionIntent.UseAbility(view.DecisionActorId.Value, view.DecisionToken.Value, abilityId,
                targetActorId: targetActorId);
        }

        /// <summary>在同一行动权下比较重复完整预览和正式提交，并确认预览不改权威版本或随机状态。</summary>
        private static SubmitResult Use(BattleRuntime runtime, int actorId, string abilityId, int? targetActorId = null)
        {
            var before = Seek(runtime, actorId);
            var intent = Intent(before, abilityId, targetActorId);
            var first = runtime.Evaluate(intent);
            var second = runtime.Evaluate(intent);
            Require(first.IsValid && first.Candidate.IsAvailable && second.IsValid && second.Candidate.IsAvailable,
                "完整预览可用：" + abilityId);
            var unchanged = runtime.ReadSnapshot();
            Require(unchanged.StateRevision == before.StateRevision && unchanged.RandomState == before.RandomState
                && unchanged.RandomWordsConsumed == before.RandomWordsConsumed, "反复预览不改写权威状态或随机流");
            Require(Equivalent(first.Candidate.Snapshot, second.Candidate.Snapshot), "重复预览一致：" + abilityId);
            var result = runtime.Submit(intent);
            Require(result.Accepted, abilityId + "：" + result.Message);
            Require(Equivalent(first.Candidate.Snapshot, result.Step.Snapshot), "预览与提交一致：" + abilityId);
            Require(first.Candidate.CombatFacts.Select(FactIdentity).SequenceEqual(result.Step.Batch.CombatFacts.Select(FactIdentity)),
                "预览与提交的效果来源和实际数值一致：" + abilityId);
            return result;
        }

        /// <summary>比较效果种类、双方角色、规则实例和实际扣血，避免只比较最终 HP。</summary>
        private static string FactIdentity(BattleCombatFact fact)
        {
            return string.Join("/", fact.Kind, fact.SourceActorId, fact.TargetActorId, fact.RuleId,
                fact.BuffInstanceId, fact.ActualHpLoss);
        }

        /// <summary>比较本组技能涉及的资源、排程、有效属性、能力、Buff 与随机状态。</summary>
        private static bool Equivalent(BattleViewSnapshot expected, BattleViewSnapshot actual)
        {
            return expected.StateRevision == actual.StateRevision && expected.At == actual.At && expected.Phase == actual.Phase
                && expected.RandomState == actual.RandomState && expected.RandomWordsConsumed == actual.RandomWordsConsumed
                && expected.Actors.All(actor =>
                {
                    var counterpart = actual.GetActor(actor.ActorId);
                    return actor.Hp == counterpart.Hp && actor.Ep == counterpart.Ep && actor.ReadyAt == counterpart.ReadyAt
                        && actor.Attributes.Attack == counterpart.Attributes.Attack
                        && actor.Attributes.Defense == counterpart.Attributes.Defense
                        && actor.Attributes.Speed == counterpart.Attributes.Speed
                        && actor.Abilities.SequenceEqual(counterpart.Abilities)
                        && actor.Buffs.Select(BuffIdentity).SequenceEqual(counterpart.Buffs.Select(BuffIdentity));
                });
        }

        /// <summary>比较实例、层数和下一次生命周期时间，识别预览和提交中的排程差异。</summary>
        private static string BuffIdentity(BattleBuffSnapshot buff)
        {
            return string.Join("/", buff.InstanceId, buff.BuffId, buff.Layers.Count, buff.ExpiresAt, buff.NextTickAt);
        }

        /// <summary>按角色与定义编号查询本场实例是否仍存在。</summary>
        private static bool HasBuff(BattleViewSnapshot view, int actorId, string buffId)
        {
            return view.GetActor(actorId).Buffs.Any(buff => buff.BuffId == buffId);
        }

        /// <summary>推进到指定角色持有行动权，其他角色只提交待机。</summary>
        private static BattleViewSnapshot Seek(BattleRuntime runtime, int actorId)
        {
            return AdvanceUntil(runtime, view => view.DecisionActorId == actorId);
        }

        /// <summary>用真实待机和 AT 推进到目标状态，限制步数并拒绝以终局或故障冒充场景完成。</summary>
        private static BattleViewSnapshot AdvanceUntil(BattleRuntime runtime, Func<BattleViewSnapshot, bool> completed,
            List<BattleCombatFact> facts = null)
        {
            for (var index = 0; index < MaximumSteps; index++)
            {
                var view = runtime.ReadSnapshot();
                Require(view.Result == null && view.Phase != BattlePhase.Faulted, "场景推进中不应终局或故障");
                if (completed(view))
                {
                    return view;
                }

                BattleStep step;
                if (view.Phase == BattlePhase.CanAdvance)
                {
                    step = runtime.Advance();
                }
                else
                {
                    Require(view.DecisionActorId.HasValue && view.DecisionToken.HasValue, "有界推进必须持有有效行动权");
                    var waited = runtime.Submit(Intent(view, BattleAbilityIds.Wait));
                    Require(waited.Accepted, "等待推进失败：" + waited.Message);
                    step = waited.Step;
                }

                if (step.Batch != null && facts != null)
                {
                    facts.AddRange(step.Batch.CombatFacts);
                }
            }

            throw new InvalidOperationException("Demo Buff 场景超过推进步数上限");
        }

        /// <summary>统一抛出包含场景语义的失败消息，供 NUnit 与独立入口报告。</summary>
        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>测试用平坦空间只固定导航条件，战斗数据和效果计算仍走生产运行库。</summary>
        private sealed class FlatSpace : IBattleSpace
        {
            public long MapVersion => 1;

            /// <summary>返回直线路径，不增加测试场景之外的导航约束。</summary>
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
            }

            /// <summary>平面内只接受有限坐标。</summary>
            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return point.IsFinite;
            }

            /// <summary>本夹具路径始终畅通，移动合法性仍由运行库处理。</summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                return true;
            }

            /// <summary>本夹具没有遮挡，目标关系和射程仍由正式规则决定。</summary>
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return true;
            }
        }
    }
}
