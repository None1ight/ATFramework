using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using ATFramework.Battle;

namespace ATFramework.Battle.Tests
{
    public static partial class BattleBuffScenarios
    {
        private const string DepthChainRuleId = "diagnostic-counter";
        private const string DepthChainContentId = "buff-diagnostic-content-v1";

        public static void B01_IndependentKeepsSeparateInstancesAndSchedules()
        {
            var rig = PolicyRig(BattleBuffStackPolicy.Independent);
            rig.Use("apply", 3);
            var first = rig.Actor(3).Buffs.Single();
            rig.Use("apply", 3);
            var buffs = rig.Actor(3).Buffs;
            Equal(2, buffs.Count, "Independent 每次施加创建实例");
            Require(buffs[0].InstanceId != buffs[1].InstanceId, "实例身份独立");
            Equal(first.InstanceId, buffs[0].InstanceId, "已有实例不替换");
            Equal(10L, buffs[0].NextTickAt.Value, "第一份保留 AT10 首跳");
            Equal(11L, buffs[1].NextTickAt.Value, "第二份从 AT1 独立排程");
            rig.Until(11);
            Equal("10,11", string.Join(",", rig.DamageBatches(3).Select(batch => batch.At)), "独立实例各执行一次");
            Equal(986, rig.Actor(3).Hp, "两份周期均真实扣血");
        }

        public static void B01_RefreshPreservesCapturedLayersAndTickBudget()
        {
            var rig = PolicyRig(BattleBuffStackPolicy.Refresh);
            rig.Use("apply", 3);
            var original = rig.Actor(3).Buffs.Single();
            rig.Until(11);
            Equal(1, rig.Actor(3).Buffs.Single().RemainingTicks, "首跳已消费一次");
            rig.Use("apply", 3);
            var refreshed = rig.Actor(3).Buffs.Single();
            Equal(original.InstanceId, refreshed.InstanceId, "Refresh 保持身份");
            Equal(1, refreshed.Layers.Count, "Refresh 不增层");
            Equal(0L, refreshed.Layers[0].AppliedAt, "Refresh 不重捕获旧层");
            Equal(31L, refreshed.ExpiresAt.Value, "刷新公共到期");
            Equal(20L, refreshed.NextTickAt.Value, "刷新不重排下一跳");
            Equal(1, refreshed.RemainingTicks, "刷新不补周期次数");
            Require(refreshed.ExpiryGeneration > original.ExpiryGeneration, "旧到期代数失效");
            rig.Until(32);
            Equal(2, rig.DamageBatches(3).Count, "到期后没有额外补跳");
            Equal(0, rig.Actor(3).Buffs.Count, "刷新后最终按新到期清理");
        }

        public static void B01_InfiniteRefreshNearMaxAtPreservesLegalFirstTick()
        {
            const long firstAppliedAt = long.MaxValue - 10;
            const long refreshedAt = long.MaxValue - 9;
            var periodic = new BattleBuffDefinition("max-at-periodic", BattleBuffDurationKind.Infinite,
                stackPolicy: BattleBuffStackPolicy.Refresh, tickIntervalAt: 10, tickCount: 1,
                tickEffects: new[] { Direct(7) });
            var rig = Create(new[] { periodic }, new[] { Ability("apply", Apply("max-at-periodic")) },
                at: firstAppliedAt, enemyReadyAt: long.MaxValue, onePlayer: true, oneEnemy: true);
            rig.Use("apply", 3);
            var original = rig.Actor(3).Buffs.Single();
            Equal(firstAppliedAt, original.AppliedAt, "首次在 MAX-10 创建 Infinite 周期实例");
            Equal(long.MaxValue, original.NextTickAt.Value, "首次施加的 MAX 首跳合法");
            Equal(1, original.RemainingTicks, "创建后周期尚未消费");
            Require(original.ExpiresAt == null, "Infinite 不安排时间到期");
            rig.Until(refreshedAt);
            var before = Fingerprint(rig.Snapshot);
            var intent = rig.Intent("apply", 3);
            var preview = rig.Runtime.Evaluate(intent);
            Require(preview.IsValid && preview.Candidate != null,
                "MAX-9 Refresh 必须复用首跳，不能重算 MAX+1 导致溢出: " + preview.Message);
            Equal(before, Fingerprint(rig.Snapshot), "边界 Refresh 的 Evaluate 保持权威状态");
            var submitted = rig.Runtime.Submit(intent);
            Require(submitted.Accepted, "边界 Refresh 的 Submit 必须接纳: " + submitted.Message);
            var refreshed = rig.Actor(3).Buffs.Single();
            Equal(original.InstanceId, refreshed.InstanceId, "边界 Refresh 不重建实例");
            Equal(original.AppliedAt, refreshed.AppliedAt, "边界 Refresh 保留首次施加时间");
            Equal(original.NextTickAt, refreshed.NextTickAt, "边界 Refresh 保留 MAX 首跳排程");
            Equal(original.RemainingTicks, refreshed.RemainingTicks, "边界 Refresh 不补回周期次数");
            Equal(original.Source, refreshed.Source, "边界 Refresh 保留合并来源");
            Equal(Fingerprint(original.Layers), Fingerprint(refreshed.Layers), "边界 Refresh 不重捕获旧层");
            Require(refreshed.ExpiresAt == null && rig.Snapshot.Phase != BattlePhase.Faulted,
                "合法 Refresh 保持 Infinite 且不使权威战斗故障");
            Equal(1000, rig.Actor(3).Hp, "MAX 首跳尚未到达，不应提前执行");
            var previewActor = preview.Candidate.Snapshot.GetActor(3);
            Equal(Fingerprint(previewActor.Buffs), Fingerprint(rig.Actor(3).Buffs),
                "边界 Refresh 的候选和实际提交具有相同周期状态");
            rig.Until(long.MaxValue);
            var finished = rig.Actor(3).Buffs.Single();
            Equal(original.InstanceId, finished.InstanceId, "Infinite 实例在最后周期后继续存续");
            Equal(0, finished.RemainingTicks, "保留的旧周期在 MAX 真实消费一次");
            Require(finished.NextTickAt == null, "最后周期不计算超出 MAX 的下一跳");
            Equal(993, rig.Actor(3).Hp, "MAX 首跳真实扣除7HP");
            Equal(1, rig.DamageBatches(3).Count, "Refresh 不增加或丢失旧周期的伤害批次");
            Equal(long.MaxValue, rig.DamageBatches(3).Single().At, "唯一周期批次保持 MAX 原排程");
            Equal(long.MaxValue, original.NextTickAt.Value, "周期结束不改写首次施加时的旧快照");
            Equal(1, original.RemainingTicks, "周期结束不改写旧快照的剩余次数");
        }

        public static void B01_StackAtCapOnlyRefreshesExpiry()
        {
            var rig = PolicyRig(BattleBuffStackPolicy.StackAndRefresh);
            rig.Use("apply", 3);
            rig.Use("apply", 3);
            var stacked = rig.Actor(3).Buffs.Single();
            rig.Use("apply", 3);
            var capped = rig.Actor(3).Buffs.Single();
            Equal(stacked.InstanceId, capped.InstanceId, "满层重施保留实例");
            Equal(2, capped.Layers.Count, "不超过 MaxLayers");
            Equal("0,1", string.Join(",", capped.Layers.Select(layer => layer.AppliedAt)), "满层不覆盖旧快照");
            Equal(22L, capped.ExpiresAt.Value, "满层仍刷新公共到期");
            Equal(10L, capped.NextTickAt.Value, "新增层及满层不改下一跳");
            Equal(BattleBuffApplyKind.Refreshed, rig.Changes.Last().Change, "发布满层刷新结果");
            rig.Until(10);
            Equal(986, rig.Actor(3).Hp, "同实例两层只执行一次聚合落地");
            Equal(1, rig.DamageBatches(3).Count, "本次周期只发布一条伤害事实");
        }

        public static void B01_ReplaceRebuildsAndInvalidatesOldTick()
        {
            var rig = PolicyRig(BattleBuffStackPolicy.Replace);
            rig.Use("apply", 3);
            var original = rig.Actor(3).Buffs.Single();
            rig.Until(11);
            rig.Use("apply", 3);
            var replacement = rig.Actor(3).Buffs.Single();
            Require(original.InstanceId != replacement.InstanceId, "Replace 创建新身份");
            Equal(2, replacement.RemainingTicks, "Replace 重置周期次数");
            Equal(21L, replacement.NextTickAt.Value, "新实例从替换 AT 起算周期");
            var reserved = rig.Snapshot.RandomContextsReserved;
            var lastAction = rig.Snapshot.LastActionId;
            rig.Until(20);
            Equal(1, rig.DamageBatches(3).Count, "旧 AT20 Tick 已失效");
            Equal(reserved + rig.Snapshot.LastActionId - lastAction, rig.Snapshot.RandomContextsReserved,
                "只为实际接纳 Wait 预留，不为旧 Tick 预留");
            rig.Until(21);
            Equal(2, rig.DamageBatches(3).Count, "新实例合法周期仍执行");
        }

        public static void B02_PerLayerSourceSnapshotsAggregateTwentyFour()
        {
            var poison = new BattleBuffDefinition("poison", stackPolicy: BattleBuffStackPolicy.StackAndRefresh,
                maxLayers: 2, tickIntervalAt: 10, tickCount: 2, tickEffects: new[] { Physical(1, 10) });
            var power = FlatBuff("power", BattleAttributeId.Attack, 100);
            var rig = Create(new[] { poison, power }, new[]
            {
                Ability("apply", Apply("poison")), Ability("power", Apply("power"))
            }, defense: 3);
            rig.Use("apply", 3);
            rig.Use("power", 1);
            Equal(200, rig.Actor(1).Attributes.Attack, "来源攻击确实变为 200");
            rig.Use("apply", 3);
            rig.Use("apply", 3);
            var layers = rig.Actor(3).Buffs.Single().Layers;
            Equal("100,200", string.Join(",", layers.Select(layer => layer.SourceAttributes.Attack)),
                "新增层捕获本次攻击，满层刷新不改写旧层");
            rig.Until(10);
            var damage = rig.DamageBatches(3).Single().CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(24, damage.RequestedAmount, "逐层减防后求和为 7+17");
            Equal(24, damage.ActualHpLoss, "聚合实际损血");
            Equal(976, rig.Actor(3).Hp, "实际执行了周期伤害");
        }

        public static void B03_CastThenLastTickThenExpiryThenReady()
        {
            var poison = new BattleBuffDefinition("poison", BattleBuffDurationKind.FixedAt, 20,
                tickIntervalAt: 10, tickCount: 3, modifiers: new[] { Flat(BattleAttributeId.Defense, 3) },
                tickEffects: new[] { Physical(1, 10) });
            var cast = Ability("cast", new[] { Physical() }, castAt: 20, recoveryAt: 100);
            var rig = Create(new[] { poison }, new[] { Ability("apply", Apply("poison")), cast },
                secondReadyAt: 0, enemyReadyAt: 20);
            rig.Use("apply", 3);
            rig.Use("cast", 3);
            rig.Until(20);
            var atTwenty = rig.Batches.Where(batch => batch.At == 20).ToArray();
            var damage = atTwenty.SelectMany(batch => batch.CombatFacts)
                .Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal(2, damage.Length, "AT20 吟唱和最后 Tick 都执行");
            Equal(97, damage[0].RequestedAmount, "吟唱先完成且仍读取到期前防御");
            Equal(7, damage[1].RequestedAmount, "最后 Tick 在到期前计算");
            var events = atTwenty.SelectMany(batch => batch.Events).ToArray();
            var expiryIndex = Array.FindIndex(events, item => item.Payload is BattleBuffChangedPayload changed
                && changed.Reason == "Expired");
            var lastDamageIndex = Array.FindLastIndex(events, item => item.Payload is BattleDamageAppliedPayload);
            Require(expiryIndex > lastDamageIndex, "最后伤害之后才移除 Buff");
            Equal(0, rig.Actor(3).Buffs.Count, "Ready 打开前已清理到期 Buff");
            Equal(0, rig.Actor(3).Attributes.Defense, "属性贡献已撤销");
            rig.Until(31);
            Equal(2, rig.DamageBatches(3).Sum(batch => batch.CombatFacts.Count(fact =>
                fact.Kind == BattleCombatFactKind.Damage && fact.EffectPath.Contains("/tick/"))), "到期后不补第三跳");
        }

        public static void B04_RefreshPreservesUsesChargesAndCooldown()
        {
            foreach (var policy in new[] { BattleBuffStackPolicy.Refresh, BattleBuffStackPolicy.StackAndRefresh })
            {
                var react = Rule("heal", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self,
                    Heal(3), charges: 2, cooldownAt: 10);
                var buff = new BattleBuffDefinition("guard", BattleBuffDurationKind.EventUses, stackPolicy: policy,
                    maxLayers: 2, eventUses: 4, tickIntervalAt: 5, tickCount: 3,
                    tickEffects: new[] { Direct(1) }, reactions: new[] { react });
                var rig = Create(new[] { buff }, new[]
                {
                    Ability("apply", Apply("guard")), Ability("hit", Direct(2))
                }, enemyHp: 800);
                rig.Use("apply", 3);
                rig.Use("hit", 3);
                Equal(3, rig.Actor(3).Buffs.Single().RemainingUses, "首次准入消费 Buff uses");
                rig.Use("apply", 3);
                Equal(3, rig.Actor(3).Buffs.Single().RemainingUses, "刷新和叠层不补 uses");
                rig.Use("hit", 3);
                Equal(1, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "刷新不清 ICD");
                rig.Until(12);
                Equal(3, rig.Actor(3).Buffs.Single().RemainingUses, "周期与事件预算分开，冷却中的 Tick 不消费 uses");
                rig.Use("hit", 3);
                rig.Until(23);
                rig.Use("hit", 3);
                Equal(2, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "Charges 用尽后刷新也不补回");
                Equal(2, rig.Actor(3).Buffs.Single().RemainingUses, "剩余 uses 不替代耗尽 Charges");
            }
        }

        public static void B04_ReplaceRebuildsReactionBudget()
        {
            var buff = new BattleBuffDefinition("guard", BattleBuffDurationKind.EventUses,
                stackPolicy: BattleBuffStackPolicy.Replace, eventUses: 3,
                reactions: new[] { Rule("heal", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self,
                    Heal(3), charges: 1, cooldownAt: 100) });
            var rig = Create(new[] { buff }, new[] { Ability("apply", Apply("guard")), Ability("hit", Direct(2)) },
                enemyHp: 800);
            rig.Use("apply", 3);
            rig.Use("hit", 3);
            var old = rig.Actor(3).Buffs.Single();
            rig.Use("apply", 3);
            Equal(3, rig.Actor(3).Buffs.Single().RemainingUses, "替换恢复新 Buff 使用预算");
            Require(old.InstanceId != rig.Actor(3).Buffs.Single().InstanceId, "绑定属于新实例");
            rig.Use("hit", 3);
            Equal(2, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "新绑定不继承旧 Charges 和 ICD");
        }

        public static void B05_DeadSourceSnapshotAndLiveReadCleanedAttributes()
        {
            foreach (var mode in new[] { BattleBuffSourceRead.SnapshotOnApply, BattleBuffSourceRead.LiveAtTick })
            {
                var poison = new BattleBuffDefinition("poison", sourceRead: mode, tickIntervalAt: 10, tickCount: 1,
                    tickEffects: new[] { Physical(1, 10) });
                var power = FlatBuff("power", BattleAttributeId.Attack, 100);
                var armor = FlatBuff("armor", BattleAttributeId.Defense, 3);
                var rig = Create(new[] { poison, power, armor }, new[]
                {
                    Ability("power", Apply("power")), Ability("apply", Apply("poison")),
                    Ability("armor", Apply("armor")), Ability("kill", Direct(2000))
                }, secondReadyAt: 10);
                rig.Use("power", 1);
                rig.Use("apply", 3);
                rig.Use("armor", 3);
                rig.Use("kill", 1);
                Equal(0, rig.Actor(1).Hp, "来源真实死亡");
                Equal(100, rig.Actor(1).Attributes.Attack, "死亡清理来源加攻");
                Equal(1, rig.Actor(3).Buffs.Count(buff => buff.BuffId == "poison"), "来源死亡不移除目标 DOT");
                rig.Until(11);
                var tick = rig.Facts.Single(fact => fact.Kind == BattleCombatFactKind.Damage
                    && fact.TargetActorId == 3);
                Equal(mode == BattleBuffSourceRead.SnapshotOnApply ? 17 : 7, tick.RequestedAmount,
                    "来源读取策略与 Tick 时目标防御同时生效");
                Equal(1, tick.SourceActorId.Value, "来源死亡仍保留归属");
            }
        }

        public static void B06_ActorAndAbilitySourcesStayIndependentOnRemoval()
        {
            var buff = new BattleBuffDefinition("mark", stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 4,
                modifiers: new[] { Flat(BattleAttributeId.Defense, 3) });
            var firstSource = BattleSourceIdentity.Ability(1, "apply-a");
            var rig = Create(new[] { buff }, new[]
            {
                Ability("apply-a", Apply("mark")), Ability("apply-b", Apply("mark")),
                Ability("remove", Effect(new BattleRemoveBuffSpec("mark", sourceKey: firstSource.Key)))
            }, secondReadyAt: 0);
            rig.Use("apply-a", 3);
            rig.Use("apply-a", 3);
            rig.Use("apply-a", 3);
            rig.Use("apply-b", 3);
            Equal(3, rig.Actor(3).Buffs.Count, "两角色与同角色不同技能使用不同合并键");
            var first = rig.Actor(3).Buffs.Single(instance => instance.Source.Equals(firstSource));
            Equal(2, first.Layers.Count, "同角色同能力才合并");
            Equal(12, rig.Actor(3).Attributes.Defense, "四层贡献实际参与属性");
            rig.Use("remove", 3);
            Equal(2, rig.Actor(3).Buffs.Count, "只移除指定来源");
            Equal(6, rig.Actor(3).Attributes.Defense, "剩余来源贡献重新计算");
            Require(rig.Actor(3).Buffs.All(instance => !instance.Source.Equals(firstSource)), "来源匹配没有串删");
        }

        public static void B06_FirstLethalFactKeepsKillCredit()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("overkill", new[] { Direct(100), Direct(999) })
            }, enemyHp: 7, contributions: new[] { Contribution(1, "killer", reactions: new[]
            {
                Rule("kill-heal", BattleReactionTrigger.Kill, BattleReactionTarget.Self, Heal(3))
            }) }, playerHp: 500);
            var result = rig.Use("overkill", 3);
            var damage = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(100, damage.RequestedAmount, "旧请求量保留过量部分");
            Equal(7, damage.ActualHpLoss, "致死事实记录实际损血");
            Require(damage.IsLethal, "首次正数到零转换为致死");
            var death = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.ActorDied);
            Equal(damage.Sequence, death.ParentSequence.Value, "死亡父事实为首次致死伤害");
            Equal(damage.RootId, death.RootId, "死亡继承首次致死根");
            Equal(1, death.SourceActorId.Value, "击杀来源稳定");
            Equal(503, rig.Actor(1).Hp, "击杀规则仅执行一次");
        }

        public static void B07_ExclusiveRejectionAndEqualPriorityReplacement()
        {
            var low = new BattleBuffDefinition("low", exclusiveGroup: "stance", priority: 1,
                modifiers: new[] { Flat(BattleAttributeId.Attack, 10) });
            var high = new BattleBuffDefinition("high", exclusiveGroup: "stance", priority: 2,
                modifiers: new[] { Flat(BattleAttributeId.Attack, 20) });
            var peer = new BattleBuffDefinition("peer", exclusiveGroup: "stance", priority: 2,
                modifiers: new[] { Flat(BattleAttributeId.Attack, 30) });
            var rig = Create(new[] { low, high, peer }, new[]
            {
                Ability("low", Apply("low")), Ability("high", Apply("high")), Ability("peer", Apply("peer"))
            });
            rig.Use("high", 1);
            var original = rig.Actor(1).Buffs.Single();
            var rejected = rig.Use("low", 1);
            Equal(original.InstanceId, rig.Actor(1).Buffs.Single().InstanceId, "低优先级拒绝不先删除旧实例");
            Equal(120, rig.Actor(1).Attributes.Attack, "拒绝保留旧属性贡献");
            Equal(0, rejected.Step.Batch.CombatFacts.Count, "拒绝不发布成功施加事实");
            Equal(BattleBuffApplyKind.ExclusiveRejected, rig.Changes.Last().Change, "拒绝类型明确");
            rig.Use("peer", 1);
            Equal("peer", rig.Actor(1).Buffs.Single().BuffId, "同优先级新申请替换旧实例");
            Equal(130, rig.Actor(1).Attributes.Attack, "替换后只保留新贡献");
        }

        public static void B07_CapacityRejectionPreservesOldInstanceAndSchedule()
        {
            var old = new BattleBuffDefinition("old", exclusiveGroup: "stance", priority: 1,
                tickIntervalAt: 10, tickCount: 1, tickEffects: new[] { Direct(7) },
                modifiers: new[] { Flat(BattleAttributeId.Defense, 3) });
            var oversized = new BattleBuffDefinition("oversized", exclusiveGroup: "stance", priority: 2,
                modifiers: Enumerable.Range(0, 129).Select(index => Flat(BattleAttributeId.Defense, 1, "m" + index)));
            var rig = Create(new[] { old, oversized }, new[]
            {
                Ability("old", Apply("old")), Ability("oversized", Apply("oversized"))
            });
            rig.Use("old", 3);
            var original = rig.Actor(3).Buffs.Single();
            var rejected = rig.Use("oversized", 3);
            Equal(original.InstanceId, rig.Actor(3).Buffs.Single().InstanceId, "容量不足不先删除可被替换的旧实例");
            Equal(3, rig.Actor(3).Attributes.Defense, "拒绝保留旧修饰");
            Equal(0, rejected.Step.Batch.CombatFacts.Count, "容量拒绝不算 BuffApplied");
            Equal(BattleBuffApplyKind.CapacityRejected, rig.Changes.Last().Change, "容量结果明确");
            rig.Until(10);
            Equal(993, rig.Actor(3).Hp, "旧排程在容量拒绝后继续执行");
        }

        public static void B07_SharedTagsAndGrantedAbilitySurviveOneSourceRemoval()
        {
            var first = new BattleBuffDefinition("first", tags: new[] { "empowered" }, grantedAbilities: new[] { "granted" });
            var second = new BattleBuffDefinition("second", tags: new[] { "empowered" }, grantedAbilities: new[] { "granted" });
            var granted = Ability("granted", Direct(9));
            var rig = Create(new[] { first, second }, new[]
            {
                Ability("first", Apply("first")), Ability("second", Apply("second")),
                Ability("remove-first", Effect(new BattleRemoveBuffSpec("first"))),
                Ability("remove-second", Effect(new BattleRemoveBuffSpec("second"))), granted
            }, excludedAbility: "granted");
            rig.Use("first", 1);
            rig.Use("second", 1);
            rig.Use("remove-first", 1);
            Require(rig.Actor(1).Tags.Contains("empowered"), "另一来源继续提供标签");
            rig.Use("granted", 3);
            Equal(991, rig.Actor(3).Hp, "另一来源授权的技能真实可用");
            rig.Use("remove-second", 1);
            Require(!rig.Actor(1).Tags.Contains("empowered"), "最后来源删除才撤销标签");
            rig.Ready();
            var rejected = rig.Runtime.Submit(rig.Intent("granted", 3));
            Equal(BattleRejectCode.SkillUnavailable, rejected.RejectCode, "最后授权移除后技能拒绝");
        }

        public static void BExtra_SourceHeldReleaseOnlyRemovesHeldInstances()
        {
            var held = new BattleBuffDefinition("held", BattleBuffDurationKind.SourceHeld,
                tags: new[] { "held" }, modifiers: new[] { Flat(BattleAttributeId.Attack, 10) });
            var infinite = new BattleBuffDefinition("infinite", tags: new[] { "permanent" });
            var applicationHandle = BattleSourceIdentity.Ability(1, "grant").Key;
            var rig = Create(new[] { held, infinite }, new[]
            {
                Ability("grant", new[] { Apply("held"), Apply("infinite") }),
                Ability("release", Effect(new BattleReleaseSourceSpec(applicationHandle)))
            });
            rig.Use("grant", 1);
            rig.Use("release", 1);
            Equal("infinite", rig.Actor(1).Buffs.Single().BuffId, "显式释放只撤销 SourceHeld，Infinite 仍持续");
            Equal(100, rig.Actor(1).Attributes.Attack, "持有贡献已清理");
            rig.Until(30);
            Require(rig.Actor(1).Tags.Contains("permanent"), "Infinite 无隐式到期");
        }

        public static void E01_BeforeAndAfterConditionsUseImmutableFact()
        {
            var before = new BattleFactCondition(moment: BattleObservationMoment.Before, hpBelowBp: 5000);
            var after = new BattleFactCondition(moment: BattleObservationMoment.After, hpBelowBp: 5000);
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("hit", new[] { Direct(20), Heal(30) })
            }, playerHp: 100, enemyHp: 60, maxHp: 100, contributions: new[] { Contribution(3, "observer", reactions: new[]
            {
                Rule("before", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Heal(9), conditions: new[] { before }),
                Rule("after", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Heal(3), conditions: new[] { after })
            }) });
            var result = rig.Use("hit", 3);
            var damage = result.Step.Batch.CombatFacts.First();
            Equal(60, damage.TargetBefore.Hp, "命中前 HP 固定");
            Equal(40, damage.TargetAfter.Hp, "命中后 HP 固定");
            Equal(73, rig.Actor(3).Hp, "只触发 After，后续治疗至70不改写事实条件");
            Equal(1, result.Step.Batch.CombatFacts.Count(fact => fact.Kind == BattleCombatFactKind.Heal
                && fact.ParentSequence == damage.Sequence), "After 反应实际落地一次");
        }

        public static void E02_SameWaveUsesOldAttackAndOnApplyUsesNextWave()
        {
            var power = new BattleBuffDefinition("power", modifiers: new[] { Flat(BattleAttributeId.Attack, 100) },
                onApplyEffects: new[] { Physical() });
            var rig = Create(new[] { power }, new[] { Ability("hit", new[] { Apply("power"), Physical() }) });
            var result = rig.Use("hit", 1);
            var damage = result.Step.Batch.CombatFacts.Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Equal(2, damage.Length, "主波次和显式 OnApply 后续波均执行");
            Equal(100, damage[0].RequestedAmount, "同波先加攻不改变已计算主伤害");
            Equal(200, damage[1].RequestedAmount, "后续波重新读取攻击");
            Equal(700, rig.Actor(1).Hp, "两波真实总损血为300");
        }

        /// <summary>将真实内置处理器按正反顺序合法注册，核对同波冻结与后续波重新读取的完整结果。</summary>
        public static void E02_ReversingLegalProcessorRegistrationKeepsWaveResults()
        {
            var power = new BattleBuffDefinition("registration-power",
                modifiers: new[] { Flat(BattleAttributeId.Attack, 100) }, onApplyEffects: new[] { Physical() });
            var ability = Ability("registration-hit", new[] { Apply("registration-power"), Physical() });
            string expectedSnapshot = null;
            string expectedFacts = null;
            foreach (var reverse in new[] { false, true })
            {
                var factoryType = typeof(BattleRuntime).Assembly.GetType(
                    "ATFramework.Battle.BattleBuiltInEffectProcessors", true);
                var factory = factoryType.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic);
                Require(factory != null, "取得共同候选的真实内置处理器注册工厂");
                var registrations = ((IEnumerable<BattleEffectProcessorRegistration>)factory.Invoke(null, null)).ToArray();
                Require(registrations.Length >= 2, "顺序对照须包含不同合法处理器");
                var registry = BattleEffectRegistry.CreateWithProcessors(
                    reverse ? registrations.Reverse() : registrations, includeBuiltIns: false);
                var rig = Create(new[] { power }, new[] { ability }, effects: registry);
                var before = Fingerprint(rig.Snapshot);
                var intent = rig.Intent("registration-hit", 1);
                var preview = rig.Runtime.Evaluate(intent);
                Require(preview.IsValid && preview.Candidate.IsAvailable, "两种注册顺序均能真实展开候选");
                Equal(before, Fingerprint(rig.Snapshot), "处理器顺序对照的预览不污染权威");
                var result = rig.Runtime.Submit(intent);
                Require(result.Accepted, "两种合法注册顺序均能正式提交");
                Equal(Fingerprint(preview.Candidate.Snapshot), Fingerprint(result.Step.Snapshot),
                    "每种注册顺序均由相同候选和提交语义执行");
                var damage = result.Step.Batch.CombatFacts.Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
                Equal(2, damage.Length, "根伤害及 OnApply 伤害均落地");
                Equal(100, damage[0].RequestedAmount, "根波读取施加 Buff 前的攻击");
                Equal(0, damage[0].Wave, "原始伤害仍属于根波");
                Equal(200, damage[1].RequestedAmount, "OnApply 后续波读取新攻击");
                Equal(1, damage[1].Wave, "OnApply 显式进入下一波");
                var applied = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.BuffApplied);
                Equal(applied.Sequence, damage[1].ParentSequence.Value, "后续波父链指向本次真实 BuffApplied");
                Equal(applied.RootId, damage[1].RootId, "OnApply 保留施加事实的独立事件根");
                Equal(700, rig.Actor(1).Hp, "顺序互换后两波仍真实损血三百");
                expectedSnapshot = expectedSnapshot ?? Fingerprint(rig.Snapshot);
                expectedFacts = expectedFacts ?? Fingerprint(result.Step.Batch.CombatFacts);
                Equal(expectedSnapshot, Fingerprint(rig.Snapshot), "正反注册的完整公开状态一致");
                Equal(expectedFacts, Fingerprint(result.Step.Batch.CombatFacts), "正反注册的有序事实及因果轨迹一致");
            }
        }

        public static void E02_ContextRulesMultiplyExactlyBeforeCritical()
        {
            var modifiers = new[] { Flat(BattleAttributeId.CritRate, 10000), Flat(BattleAttributeId.CritMultiplier, 5000) };
            var context = new[]
            {
                new BattleContextRule("low", 15000, priority: -50),
                new BattleContextRule("high", 15000, priority: 50)
            };
            foreach (var reverse in new[] { false, true })
            {
                var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", Physical()) },
                    contributions: new[] { Contribution(1, "context", modifiers, contextRules: reverse ? context.Reverse() : context) });
                var result = rig.Use("hit", 3);
                var damage = result.Step.Batch.CombatFacts.Single();
                Equal(450, damage.RequestedAmount, "100×1.5×1.5=225，再乘2倍暴击=450");
                Require(damage.IsCritical, "暴击标记真实产生");
                Equal(550, rig.Actor(3).Hp, "倍率真实参与落地");
            }
        }

        public static void E02_ContextFloorsOnceAndRespectsSourceTargetAbility()
        {
            var contexts = new[]
            {
                new BattleContextRule("fraction-a", 15000, abilityId: "hit"),
                new BattleContextRule("fraction-b", 15000, abilityId: "hit"),
                new BattleContextRule("wrong-ability", 100000, abilityId: "never")
            };
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("hit", Direct(1)), Ability("never", Direct(1))
            },
                contributions: new[]
                {
                    Contribution(1, "outgoing", contextRules: contexts),
                    Contribution(3, "incoming", contextRules: new[] { new BattleContextRule("incoming", 15000, incoming: true) })
                });
            var result = rig.Use("hit", 3);
            Equal(3, result.Step.Batch.CombatFacts.Single().RequestedAmount, "1×1.5×1.5×1.5 只在末尾 Floor 为3");
            Equal(997, rig.Actor(3).Hp, "来源和目标匹配倍率都参与，技能过滤生效");
        }

        public static void E02_BuffContextSnapshotsFreezeAndOldExpiryCannotRemoveRefresh()
        {
            var buff = new BattleBuffDefinition("context", BattleBuffDurationKind.FixedAt, 4,
                stackPolicy: BattleBuffStackPolicy.Refresh,
                contextRules: new[] { new BattleContextRule("outgoing", 15000, abilityId: "hit") });
            var rig = Create(new[] { buff }, new[]
            {
                Ability("apply", Apply("context")), Ability("hit", Physical()),
                Ability("remove", Effect(new BattleRemoveBuffSpec("context")))
            });
            rig.Use("apply", 1);
            var original = rig.Snapshot;
            var frozen = Fingerprint(original);
            var oldBuff = original.GetActor(1).Buffs.Single();
            Equal(1, original.GetActor(1).ContextRules.Count, "已发布快照包含实际生效的上下文规则");
            var firstHit = rig.Use("hit", 3);
            Equal(150, firstHit.Step.Batch.CombatFacts.Single().RequestedAmount, "Buff 上下文倍率实际参与计算");
            rig.Use("apply", 1);
            var refreshed = rig.Actor(1).Buffs.Single();
            Equal(oldBuff.InstanceId, refreshed.InstanceId, "刷新保持实例身份");
            Require(refreshed.ExpiryGeneration > oldBuff.ExpiryGeneration, "刷新推进到期代数");
            Equal(6L, refreshed.ExpiresAt.Value, "AT2 刷新后公共到期为6");
            rig.Until(4);
            Equal(refreshed.ExpiryGeneration, rig.Actor(1).Buffs.Single().ExpiryGeneration, "旧 AT4 到期不能删除刷新实例");
            var refreshedHit = rig.Use("hit", 3);
            Equal(150, refreshedHit.Step.Batch.CombatFacts.Single().RequestedAmount, "旧到期后倍率继续生效");
            rig.Use("remove", 1);
            Equal(0, rig.Actor(1).ContextRules.Count, "移除贡献同步撤销上下文规则");
            var ordinaryHit = rig.Use("hit", 3);
            Equal(100, ordinaryHit.Step.Batch.CombatFacts.Single().RequestedAmount, "撤销后伤害恢复基础值");
            Equal(frozen, Fingerprint(original), "刷新、移除及后续行动不改写旧快照");
            Equal(4L, oldBuff.ExpiresAt.Value, "旧 Buff 到期值保持冻结");
            Throws<NotSupportedException>(() => ((IList<BattleContextRule>)original.GetActor(1).ContextRules).Clear(),
                "公开上下文集合不可写");
        }

        public static void E03_NewBindingIgnoresOwnApplicationAndSeesLaterFact()
        {
            var listener = new BattleBuffDefinition("listener", reactions: new[]
            {
                Rule("listen", BattleReactionTrigger.BuffApplied, BattleReactionTarget.Self, Heal(3))
            });
            var marker = new BattleBuffDefinition("marker");
            var rig = Create(new[] { listener, marker }, new[]
            {
                Ability("listener", Apply("listener")), Ability("marker", Apply("marker"))
            }, playerHp: 500);
            rig.Use("listener", 1);
            Equal(500, rig.Actor(1).Hp, "新绑定不监听自身施加");
            rig.Use("marker", 1);
            Equal(503, rig.Actor(1).Hp, "已安装绑定监听之后的成功施加");
            Equal(1, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "成功触发仅一次");
        }

        public static void E03_ImmuneApplicationCreatesNoSuccessfulFact()
        {
            var marker = new BattleBuffDefinition("marker", blockedByTags: new[] { "immune" });
            var rig = Create(new[] { marker }, new[] { Ability("apply", Apply("marker")) },
                playerHp: 500, contributions: new[] { Contribution(1, "immune", tags: new[] { "immune" }, reactions: new[]
                {
                    Rule("listen", BattleReactionTrigger.BuffApplied, BattleReactionTarget.Self, Heal(3))
                }) });
            var result = rig.Use("apply", 1);
            Equal(0, result.Step.Batch.CombatFacts.Count, "免疫不产生成功施加事实");
            Equal(500, rig.Actor(1).Hp, "免疫不触发 BuffApplied 监听");
            Equal(BattleBuffApplyKind.Immune, rig.Changes.Single().Change, "免疫拒绝类型");
        }

        public static void E05_TwoOriginalHitsShareIcdAndKeepIndependentRoots()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", new[] { Direct(1), Direct(1) }) },
                at: 100, enemyHp: 500, contributions: new[] { Contribution(3, "icd", reactions: new[]
                {
                    Rule("heal", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Heal(3), charges: 3, cooldownAt: 10)
                }) });
            var first = rig.Use("hit", 3);
            var roots = first.Step.Batch.CombatFacts.Where(fact => fact.Kind == BattleCombatFactKind.Damage).ToArray();
            Require(roots[0].RootId != roots[1].RootId, "两个原始命中使用独立根身份");
            Equal(1, first.Step.Batch.CombatFacts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "AT100 第二命中不能穿透 ICD");
            var binding = ReactionBinding(CacheReadField(CacheReadField(rig.Runtime, "_world"), "_data"), 3, "heal");
            Equal(2, (int)CacheReadField(binding, "RemainingCharges"), "双命中只消费一次准入次数");
            Equal(110L, (long)CacheReadField(binding, "ReadyAt"), "双命中后的绝对冷却时间为 AT110");
            rig.Use("hit", 3);
            Equal(1, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "AT101 尚未恢复");
            rig.Until(110);
            rig.Use("hit", 3);
            rig.Until(120);
            rig.Use("hit", 3);
            rig.Until(130);
            rig.Use("hit", 3);
            Equal(3, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "Charges3 准入三次后耗尽");
        }

        public static void E04_ConditionTargetAndCertainProbabilityDoNotDraw()
        {
            var first = Rule("first", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                Heal(2), priority: 30, probabilityBp: 5000);
            var second = Rule("second", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                Heal(7), priority: 10, probabilityBp: 5000);
            var rules = new[]
            {
                Rule("condition", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self, Heal(100),
                    conditions: new[] { new BattleFactCondition(requiredTag: "absent") }, priority: 100, probabilityBp: 5000),
                Rule("target", BattleReactionTrigger.DamageDealt, BattleReactionTarget.EnemiesNearOwner,
                    Heal(100), priority: 90, probabilityBp: 5000, radiusMetres: 0.1),
                Rule("zero", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                    Heal(100), priority: 80, probabilityBp: 0), first,
                Rule("certain", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self, Heal(3), priority: 20), second
            };
            var reference = BattleRandomStream.FromEncounter(42, 0, "buff-regression").ReserveContext();
            var expected = 503 + (reference.RollProbability(5000) ? 2 : 0) + (reference.RollProbability(5000) ? 7 : 0);
            foreach (var order in new[] { rules.AsEnumerable(), rules.Reverse() })
            {
                var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", Direct(1)) },
                    playerHp: 500, contributions: new[] { Contribution(1, "random", reactions: order) });
                var result = rig.Use("hit", 3);
                Equal(expected, rig.Actor(1).Hp, "仅两条非确定概率规则消费上下文抽样，插入顺序无关");
                Equal(4L, rig.Snapshot.RandomWordsConsumed, "整个根行动仅预留四个主流 word");
                Require(result.Step.Batch.CombatFacts.All(fact => !fact.EffectPath.StartsWith("condition", StringComparison.Ordinal)
                    && !fact.EffectPath.StartsWith("target", StringComparison.Ordinal)
                    && !fact.EffectPath.StartsWith("zero", StringComparison.Ordinal)), "准入前失败没有任务落地");
            }
        }

        public static void E04_ProbabilityFailureDoesNotConsumeChargeOrStartCooldown()
        {
            ulong selectedSeed = 0;
            var found = false;
            for (ulong seed = 0; seed < 1000; seed++)
            {
                var stream = BattleRandomStream.FromEncounter(seed, 0, "buff-regression");
                if (!stream.ReserveContext().RollProbability(5000) && stream.ReserveContext().RollProbability(5000))
                {
                    selectedSeed = seed;
                    found = true;
                    break;
                }
            }

            Require(found, "固定有界种子集应存在先失败后成功的概率轨迹");
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", Direct(1)) },
                playerHp: 500, seed: selectedSeed, contributions: new[] { Contribution(1, "chance", reactions: new[]
                {
                    Rule("chance", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self, Heal(3),
                        probabilityBp: 5000, charges: 1, cooldownAt: 100)
                }) });
            rig.Use("hit", 3);
            Equal(500, rig.Actor(1).Hp, "第一概率未命中");
            rig.Use("hit", 3);
            Equal(503, rig.Actor(1).Hp, "AT1 可以命中，证明失败没有消费最后 Charge 或启动100AT冷却");
            rig.Use("hit", 3);
            Equal(1, rig.Facts.Count(fact => fact.Kind == BattleCombatFactKind.Heal), "成功后最后 Charge 确实耗尽");
        }

        public static void E04_AdmittedRejectedApplicationsConsumeLastUse()
        {
            foreach (var rejection in new[] { BattleBuffApplyKind.Immune, BattleBuffApplyKind.ExclusiveRejected,
                BattleBuffApplyKind.CapacityRejected })
            {
                var blocker = new BattleBuffDefinition("blocker", exclusiveGroup: "stance", priority: 10);
                var attempted = new BattleBuffDefinition("attempted", exclusiveGroup: "stance", priority: 1,
                    blockedByTags: rejection == BattleBuffApplyKind.Immune ? new[] { "immune" } : null,
                    modifiers: rejection == BattleBuffApplyKind.CapacityRejected
                        ? Enumerable.Range(0, 129).Select(index => Flat(BattleAttributeId.Defense, 1, "m" + index)) : null);
                var trigger = new BattleBuffDefinition("trigger", BattleBuffDurationKind.EventUses, eventUses: 1,
                    reactions: new[] { Rule("apply", BattleReactionTrigger.DamageDealt,
                        BattleReactionTarget.EventTarget, Apply("attempted")) });
                var rig = Create(new[] { blocker, attempted, trigger }, new[]
                {
                    Ability("trigger", Apply("trigger")), Ability("blocker", Apply("blocker")), Ability("hit", Direct(1))
                }, contributions: new[] { Contribution(3, "immunity", tags: new[] { "immune" }) });
                if (rejection == BattleBuffApplyKind.ExclusiveRejected)
                {
                    rig.Use("blocker", 3);
                }

                rig.Use("trigger", 1);
                var result = rig.Use("hit", 3);
                Equal(0, rig.Actor(1).Buffs.Count, "已准入后拒绝仍消费最后一次 Buff uses");
                Equal(rejection, rig.Changes.Last().Change, "申请按预期类型拒绝");
                Equal(0, result.Step.Batch.CombatFacts.Count(fact => fact.Kind == BattleCombatFactKind.BuffApplied),
                    "后续拒绝不制造成功施加事实");
                var rejectedCount = rig.Changes.Count(change => change.Reason == "ApplyRejected");
                rig.Use("hit", 3);
                Equal(rejectedCount, rig.Changes.Count(change => change.Reason == "ApplyRejected"),
                    "消费不退款，第二命中不重新准入");
            }
        }

        public static void E04_AdmittedZeroDamageStillConsumesLastUse()
        {
            var buff = new BattleBuffDefinition("trigger", BattleBuffDurationKind.EventUses, eventUses: 1,
                reactions: new[] { Rule("zero", BattleReactionTrigger.DamageDealt, BattleReactionTarget.EventTarget, Direct(0)) });
            var rig = Create(new[] { buff }, new[] { Ability("apply", Apply("trigger")), Ability("hit", Direct(1)) });
            rig.Use("apply", 1);
            var result = rig.Use("hit", 3);
            Equal(0, rig.Actor(1).Buffs.Count, "准入后的零损血仍消费 uses");
            var zero = result.Step.Batch.CombatFacts.Single(fact => fact.Depth == 1);
            Equal(0, zero.ActualHpLoss, "反应确实落地为零");
            rig.Use("hit", 3);
            Equal(1, rig.Facts.Count(fact => fact.Depth == 1), "不退还最后一次使用");
        }

        public static void E07_OncePerRootStopsLoopButNewRootsRemainEligible()
        {
            var contributions = new[]
            {
                Contribution(1, "left", reactions: new[] { Rule("left", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.EventSource, Direct(1), allowChain: true) }),
                Contribution(3, "right", reactions: new[] { Rule("right", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.EventSource, Direct(1), allowChain: true) })
            };
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", new[] { Direct(1), Direct(1) }) },
                contributions: contributions);
            var result = rig.Use("hit", 3);
            Equal(6, result.Step.Batch.CombatFacts.Count, "两个原始根各有两次反应，循环不无限准入");
            var grouped = result.Step.Batch.CombatFacts.GroupBy(fact => fact.RootId).ToArray();
            Equal(2, grouped.Length, "每个原始命中独立根");
            Require(grouped.All(group => group.Count() == 3), "同绑定每根最多准入一次");
            Equal(998, rig.Actor(1).Hp, "反伤真实执行两次");
            Equal(996, rig.Actor(3).Hp, "主命中和二级反应都执行");
        }

        public static void E07_OncePerRootFalseCannotBypassBindingRootGate()
        {
            var contributions = new[]
            {
                Contribution(1, "left", reactions: new[] { Rule("left", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.EventSource, Direct(1), allowChain: true, oncePerRoot: false) }),
                Contribution(3, "right", reactions: new[] { Rule("right", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.EventSource, Direct(1), allowChain: true, oncePerRoot: false) })
            };
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", new[] { Direct(1), Direct(1) }) },
                contributions: contributions);
            var result = rig.Use("hit", 3);
            Equal(6, result.Step.Batch.CombatFacts.Count, "OncePerRoot=false 仍只能让每根的两个不同绑定各执行一次");
            var roots = result.Step.Batch.CombatFacts.GroupBy(fact => fact.RootId).ToArray();
            Equal(2, roots.Length, "两个原始命中独立根，新根继续合法触发");
            Require(roots.All(root => root.Count() == 3 && root.Max(fact => fact.Depth) == 2),
                "首版 C08 门禁不得被 OncePerRoot=false 绕过");
            Equal(998, rig.Actor(1).Hp, "每根反伤真实执行一次");
            Equal(996, rig.Actor(3).Hp, "每根原始命中及不同绑定二级反应真实执行");
        }

        public static void D01_DeathCapturesAttributesPositionAndCleansBeforeExplosion()
        {
            var explosive = new BattleBuffDefinition("explosive", tags: new[] { "explosive" },
                modifiers: new[] { Flat(BattleAttributeId.Attack, 70) }, reactions: new[]
                {
                    Rule("explode", BattleReactionTrigger.Death, BattleReactionTarget.EnemiesNearOwner,
                        Physical(), radiusMetres: 3)
                });
            var rig = Create(new[] { explosive }, new[] { Ability("apply", Apply("explosive")), Ability("kill", Direct(2000)) });
            rig.Use("apply", 3);
            var result = rig.Use("kill", 3);
            var death = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.ActorDied);
            Equal(170, death.TargetBefore.Attributes.Attack, "死亡上下文保留清理前攻击");
            Require(death.TargetBefore.Tags.Contains("explosive"), "保留清理前标签");
            Equal(0, death.TargetAfter.Buffs.Count, "发布死亡事实前已清理 Buff");
            Equal(100, death.TargetAfter.Attributes.Attack, "清理后基础攻击恢复");
            Equal(0, rig.Actor(3).Buffs.Count, "死亡规则没有恢复正式绑定");
            Equal(1000, rig.Actor(1).Hp, "死亡位置范围外角色不受影响");
            Equal(830, rig.Actor(2).Hp, "死亡任务使用捕获攻击170和原位置筛选目标");
            var blast = result.Step.Batch.CombatFacts.Single(fact => fact.Depth == 1 && fact.Kind == BattleCombatFactKind.Damage);
            Equal(death.Sequence, blast.ParentSequence.Value, "爆炸继承死亡父事实");
            Equal(3, blast.RuleOwnerActorId.Value, "死亡任务保留规则持有者");
            Equal(3, blast.SourceActorId.Value, "死亡角色仍为爆炸来源");
        }

        public static void D02_SimultaneousDeathsHaveIndependentLastUseLedgers()
        {
            var explosive = new BattleBuffDefinition("explosive", BattleBuffDurationKind.EventUses, eventUses: 1,
                reactions: new[]
                {
                    Rule("first", BattleReactionTrigger.Death, BattleReactionTarget.AllEnemies, Direct(7), priority: 10),
                    Rule("second", BattleReactionTrigger.Death, BattleReactionTarget.AllEnemies, Direct(999))
                });
            var sweep = new BattleAbilityDefinition("sweep", "sweep",
                new BattleTargetingDefinition(BattleTargetKind.GroundCircle, BattleTargetRelation.Enemy, range: 100, radius: 3),
                new BattleTimingDefinition(1), new[] { Direct(2000) });
            var rig = Create(new[] { explosive }, new[] { Ability("apply", Apply("explosive")), sweep });
            rig.Use("apply", 3);
            rig.Use("apply", 4);
            rig.Ready();
            var snapshot = rig.Snapshot;
            var result = rig.Runtime.Submit(BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value,
                snapshot.DecisionToken.Value, "sweep", groundTarget: new BattlePoint(7, 0)));
            rig.Capture(result.Step);
            Require(result.Accepted, "双目标扫击应接纳");
            Equal("3,4", string.Join(",", result.Step.Batch.CombatFacts
                .Where(fact => fact.Kind == BattleCombatFactKind.ActorDied).Select(fact => fact.TargetActorId)),
                "同波死亡按 ActorId 确认");
            Equal(986, rig.Actor(1).Hp, "两个死者账本分别允许一次7伤害");
            Equal(986, rig.Actor(2).Hp, "同 Buff 两条死亡规则不能重复消费最后 uses");
            Equal(4, result.Step.Batch.CombatFacts.Count(fact => fact.Depth == 1 && fact.Kind == BattleCombatFactKind.Damage),
                "每名死者仅一条任务，任务分别落地两个合法目标");
        }

        public static void D03_DeathChainRequiresExplicitPermission()
        {
            foreach (var allowChain in new[] { false, true })
            {
                var contributions = new[]
                {
                    Contribution(3, "first", reactions: new[] { Rule("first", BattleReactionTrigger.Death,
                        BattleReactionTarget.AllAllies, Direct(2000), allowChain: allowChain) }),
                    Contribution(4, "second", reactions: new[] { Rule("second", BattleReactionTrigger.Death,
                        BattleReactionTarget.AllEnemies, Direct(7)) })
                };
                var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("kill", Direct(2000)) },
                    contributions: contributions);
                var result = rig.Use("kill", 3);
                Equal(0, rig.Actor(4).Hp, "首个死亡反应仍可杀死第二角色");
                Equal(2, result.Step.Batch.CombatFacts.Count(fact => fact.Kind == BattleCombatFactKind.ActorDied),
                    "关闭连锁也必须清理并发布派生死亡");
                Equal(allowChain ? 993 : 1000, rig.Actor(1).Hp, "只有明确开启连锁才执行第二次死亡爆炸");
                Equal(allowChain ? 993 : 1000, rig.Actor(2).Hp, "第二爆炸目标集合一致");
                Equal(BattlePhase.Ended, rig.Snapshot.Phase, "反应队列处理完后才判定胜负");
            }
        }

        public static void D04_DeathExplosionResolvesBeforeFinalDefeat()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("kill", Direct(2000)) },
                onePlayer: true, oneEnemy: true, contributions: new[] { Contribution(3, "explosive", reactions: new[]
                {
                    Rule("explosion", BattleReactionTrigger.Death, BattleReactionTarget.AllEnemies, Direct(2000))
                }) });
            var result = rig.Use("kill", 3);
            Equal(0, rig.Actor(1).Hp, "最后友军被死亡爆炸击杀");
            Equal(BattleOutcome.Defeat, rig.Snapshot.Result.Outcome, "双方全灭沿用失败规则");
            var lastDeath = result.Step.Batch.Events.ToList().FindLastIndex(item => item.Payload is BattleActorDiedPayload);
            var ended = result.Step.Batch.Events.ToList().FindIndex(item => item.Payload is BattleEndedPayload);
            Require(ended > lastDeath, "终局事件在全部死亡反应之后发布");
        }

        public static void D04_AdmittedOrdinaryTaskSkipsOwnerKilledByEarlierTask()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", Direct(1)) },
                at: 100, contributions: new[] { Contribution(3, "suicide", reactions: new[]
                {
                    Rule("first-self-kill", BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Direct(2000), priority: 10),
                    Rule("later-counter", BattleReactionTrigger.DamageTaken, BattleReactionTarget.EventSource, Direct(999),
                        charges: 3, cooldownAt: 10)
                }) });
            AssertDeadOwnerAdmissionRetainsBudget(rig);
            var result = rig.Use("hit", 3);
            Equal(0, rig.Actor(3).Hp, "较早准入任务先使持有者死亡");
            Equal(1000, rig.Actor(1).Hp, "已死亡持有者的普通后续任务应跳过");
            Require(!result.Step.Batch.CombatFacts.Any(fact => fact.EffectPath.StartsWith("later-counter", StringComparison.Ordinal)),
                "跳过任务不得发布落地伤害事实");
        }

        /// <summary>保留真实 Fork 中即将被死亡清理的绑定引用，直接核对跳过后的次数与冷却账本。</summary>
        private static void AssertDeadOwnerAdmissionRetainsBudget(Rig rig)
        {
            var world = CacheReadField(rig.Runtime, "_world");
            var staged = CacheFork(CacheReadField(world, "_data"));
            var binding = ReactionBinding(staged, 3, "later-counter");
            Equal(3, (int)CacheReadField(binding, "RemainingCharges"), "候选准入前保留三次预算");
            var contextType = typeof(BattleRuntime).Assembly.GetType("ATFramework.Battle.BattleExecutionContext", true);
            var space = world.GetType().GetProperty("Space", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
            var context = Activator.CreateInstance(contextType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { world, staged, space }, CultureInfo.InvariantCulture);
            CacheWriteField(context, "Random", ((BattleRandomStream)CacheReadField(staged, "Random")).ReserveContext());
            var resolutionType = typeof(BattleRuntime).Assembly.GetType("ATFramework.Battle.BattleResolutionComponent", true);
            var resolution = ((IDictionary)CacheReadField(world, "_components"))[resolutionType];
            var apply = resolutionType.GetMethod("ApplyOutcomes", BindingFlags.Instance | BindingFlags.NonPublic);
            Require(apply != null, "死亡跳过核验必须调用真实结算入口");
            apply.Invoke(resolution, new object[]
            {
                context, 1, "hit", new List<BattleEffectOutcome> { new BattleDamageOutcome(3, 1) }, new List<BattleEvent>()
            });
            var actors = (IDictionary)CacheReadField(staged, "ActorsById");
            Equal(0, CacheView(actors[3]).Hp, "候选中的较早反应实际杀死持有者");
            Equal(1000, CacheView(actors[1]).Hp, "候选中的已准入反击确实因死亡跳过");
            Equal(0, ((IList)CacheReadField(CacheReadField(actors[3], "Features"), "Bindings")).Count,
                "死亡已清空活动绑定，账本断言使用清理前同一对象");
            Equal(2, (int)CacheReadField(binding, "RemainingCharges"), "死亡跳过不退还已消费次数");
            Equal(110L, (long)CacheReadField(binding, "ReadyAt"), "死亡跳过不撤销已启动的绝对冷却");
        }

        /// <summary>仅测试读取内部绑定，规则不存在或重复时立即失败，不扩大生产可写接口。</summary>
        private static object ReactionBinding(object data, int actorId, string ruleId)
        {
            var actor = ((IDictionary)CacheReadField(data, "ActorsById"))[actorId];
            var features = CacheReadField(actor, "Features");
            return ((IList)CacheReadField(features, "Bindings")).Cast<object>().Single(binding =>
                ((BattleReactionRule)CacheReadField(binding, "Rule")).RuleId == ruleId);
        }

        public static void F01_InstanceCapacityRejectsThirtyThirdAndChargesAdmittedReaction()
        {
            var old = new BattleBuffDefinition("old", tickIntervalAt: 10, tickCount: 1,
                tickEffects: new[] { Direct(7) }, modifiers: new[] { Flat(BattleAttributeId.Defense, 3) });
            var rig = CapacityRig(new[] { old, new BattleBuffDefinition("filler"), new BattleBuffDefinition("overflow") },
                new[]
                {
                    Ability("fill-sixteen", Enumerable.Repeat(Apply("filler"), 16)),
                    Ability("fill-fifteen", Enumerable.Repeat(Apply("filler"), 15))
                });
            rig.Use("apply-old", 3);
            rig.Use("fill-sixteen", 3);
            rig.Use("fill-fifteen", 3);
            Equal(BattleFeatureLimits.MaxBuffsPerActor, rig.Actor(3).Buffs.Count, "真实施加恰好32个活动实例");
            AssertCapacityRejectionAndCharge(rig, 7);
        }

        public static void F01_TotalLayerCapacityRejectsOneHundredTwentyNinthAndKeepsAllSources()
        {
            var old = new BattleBuffDefinition("old", maxLayers: 32, tickIntervalAt: 10, tickCount: 1,
                tickEffects: new[] { Direct(1) }, modifiers: new[] { Flat(BattleAttributeId.Defense, 1) });
            var rig = CapacityRig(new[]
            {
                old, new BattleBuffDefinition("filler", maxLayers: 32), new BattleBuffDefinition("overflow")
            }, new[] { Ability("fill-layers", Enumerable.Repeat(Apply("filler"), 3), parameters: new BattleEffectParameters(stacks: 32)) }, initialLayers: 32);
            rig.Use("apply-old", 3);
            rig.Use("fill-layers", 3);
            Equal(4, rig.Actor(3).Buffs.Count, "四个合法实例未触及实例容量");
            Equal(BattleFeatureLimits.MaxLayersPerActor, rig.Actor(3).Buffs.Sum(buff => buff.Layers.Count),
                "四个实例恰好128层，逐层容量真实累积");
            AssertCapacityRejectionAndCharge(rig, 32);
        }

        public static void F01_ModifierCapacityRejectsOneHundredTwentyNinthBeforeExclusiveRemoval()
        {
            var old = new BattleBuffDefinition("old", exclusiveGroup: "capacity-stance", priority: 1,
                tickIntervalAt: 10, tickCount: 1, tickEffects: new[] { Direct(7) });
            var overflow = new BattleBuffDefinition("overflow", exclusiveGroup: "capacity-stance", priority: 2,
                modifiers: new[] { Flat(BattleAttributeId.Defense, 1) });
            var contribution = Contribution(3, "full-modifiers", modifiers: Enumerable.Range(0, 128)
                .Select(index => Flat(BattleAttributeId.Defense, 1, "capacity-modifier-" + index)));
            var rig = CapacityRig(new[] { old, overflow }, contributions: new[] { contribution });
            rig.Use("apply-old", 3);
            Equal(128, rig.Actor(3).Attributes.Defense, "128份合法贡献已经参与真实属性求值");
            AssertCapacityRejectionAndCharge(rig, 7);
        }

        public static void F01_BindingCapacityRejectsSixtyFifthBeforeExclusiveRemoval()
        {
            var old = new BattleBuffDefinition("old", exclusiveGroup: "capacity-stance", priority: 1,
                tickIntervalAt: 10, tickCount: 1, tickEffects: new[] { Direct(7) });
            var overflow = new BattleBuffDefinition("overflow", exclusiveGroup: "capacity-stance", priority: 2,
                reactions: new[] { Rule("sixty-fifth", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.Self, Heal(1)) });
            var contribution = Contribution(3, "full-bindings", reactions: Enumerable.Range(0, 64).Select(index =>
                Rule("capacity-binding-" + index, BattleReactionTrigger.BuffApplied, BattleReactionTarget.Self,
                    Heal(1), conditions: new[] { new BattleFactCondition(requiredTag: "capacity-absent") })));
            var rig = CapacityRig(new[] { old, overflow }, contributions: new[] { contribution });
            rig.Use("apply-old", 3);
            AssertCapacityRejectionAndCharge(rig, 7);
        }

        public static void F01_SingleBuffThirtyTwoLayerCapRefreshesWithoutReplacingOrRefillingTicks()
        {
            var capped = new BattleBuffDefinition("capped", BattleBuffDurationKind.FixedAt, 20,
                stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 32,
                tickIntervalAt: 10, tickCount: 2, tickEffects: new[] { Direct(1) });
            var rig = Create(new[] { capped }, new[] { Ability("apply", Apply("capped"), parameters: new BattleEffectParameters(stacks: 32)) });
            rig.Use("apply", 3);
            var original = rig.Actor(3).Buffs.Single();
            Equal(BattleFeatureLimits.MaxLayersPerBuff, original.Layers.Count, "单实例真实接纳32层");
            rig.Until(1);
            rig.Use("apply", 3);
            var refreshed = rig.Actor(3).Buffs.Single();
            Equal(BattleBuffApplyKind.Refreshed, rig.Changes.Last().Change, "单实例满层按C04刷新，不能误报容量拒绝");
            Equal(original.InstanceId, refreshed.InstanceId, "满层重施加保持实例身份");
            Equal(Fingerprint(original.Layers), Fingerprint(refreshed.Layers), "满层保留全部32个来源快照");
            Equal(original.NextTickAt, refreshed.NextTickAt, "满层刷新保留旧首跳");
            Equal(21L, refreshed.ExpiresAt.Value, "只刷新公共到期");
            rig.Until(11);
            Equal(968, rig.Actor(3).Hp, "第一次真实周期聚合32层，只产生32伤害");
            rig.Use("apply", 3);
            Equal(1, rig.Actor(3).Buffs.Single().RemainingTicks, "满层刷新不补回已消费周期");
            rig.Until(31);
            Equal(936, rig.Actor(3).Hp, "保留的第二跳再聚合32层");
            Equal(2, rig.DamageBatches(3).Count, "满层刷新没有增加周期批次");
            Equal(0, rig.Actor(3).Buffs.Count, "刷新后的公共到期真实清理32层");
            Equal(32, original.Layers.Count, "后续刷新和清理不改写旧层快照");
            Throws<BattlePreparationException>(() => Create(new[] { capped },
                new[] { Ability("invalid-layers", Apply("capped"), parameters: new BattleEffectParameters(stacks: 33)) }), "33层单次请求在真实Runtime准备时拒绝");
        }

        public static void F02_DepthBudgetRollsBackEvaluateAndSubmit()
        {
            var rig = DepthChainRig(BattleFeatureLimits.MaxReactionDepth + 1);
            AssertBudgetRollback(rig, "hit", "Depth", BattleFeatureLimits.MaxReactionDepth);
        }

        public static void F02_AdmissionBudgetRollsBackEvaluateAndSubmit()
        {
            var reactions = Enumerable.Range(0, 64).Select(index => Rule("taken-" + index,
                BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Heal(1)));
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("hit", new[] { Direct(1) }, epCost: 7) },
                contributions: new[]
                {
                    Contribution(3, "taken", reactions: reactions),
                    Contribution(1, "dealt", reactions: new[] { Rule("dealt", BattleReactionTrigger.DamageDealt,
                        BattleReactionTarget.Self, Heal(1)) })
                });
            AssertBudgetRollback(rig, "hit", "ReactionAdmissions", BattleFeatureLimits.MaxReactionAdmissions);
        }

        public static void F02_EffectBudgetRollsBackBuffCostRandomAndIdentity()
        {
            var effects = Enumerable.Repeat(Apply("marker"), 16);
            var rig = Create(new[] { new BattleBuffDefinition("marker", BattleBuffDurationKind.FixedAt, 20,
                tickIntervalAt: 5, tickCount: 2, tickEffects: new[] { Direct(1) },
                onApplyEffects: Enumerable.Repeat(Physical(1, 100), 16)) },
                new[] { Ability("hit", effects, epCost: 7) }, contributions: new[]
                {
                    Contribution(3, "random-before-overflow", reactions: new[]
                    {
                        Rule("draw-before-overflow", BattleReactionTrigger.BuffApplied,
                            BattleReactionTarget.Self, Heal(1), probabilityBp: 5000, charges: 1)
                    })
                });
            AssertBudgetRollback(rig, "hit", "EffectResults", BattleFeatureLimits.MaxEffectResults);
        }

        public static void F02_InspectionBudgetIncludesConditionMismatches()
        {
            var reactions = Enumerable.Range(0, 64).Select(index => Rule("inspect-" + index,
                BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Heal(1),
                conditions: new[] { new BattleFactCondition(requiredTag: "absent") }));
            var rig = Create(new[] { new BattleBuffDefinition("inspection-source",
                onApplyEffects: Enumerable.Repeat(Direct(1), 14)) },
                new[] { Ability("hit", Enumerable.Repeat(Apply("inspection-source"), 5), epCost: 7) },
                contributions: new[] { Contribution(3, "inspections", reactions: reactions) });
            AssertBudgetRollback(rig, "hit", "RuleInspections", BattleFeatureLimits.MaxRuleInspections);
        }

        public static void C13_BudgetDiagnosticRetainsFailedRootProvenanceAndCausalChain()
        {
            var control = DepthChainRig(BattleFeatureLimits.MaxReactionDepth, originalCount: 2);
            var accepted = control.Use("hit", 3);
            var facts = accepted.Step.Batch.CombatFacts;
            var roots = facts.Where(fact => fact.Depth == 0).ToArray();
            Equal(2, roots.Length, "成功对照必须真实落地两次原始 Buff 施加");
            Require(roots[0].RootId != roots[1].RootId, "两个原始命中必须有独立根身份");
            foreach (var root in roots)
            {
                Equal(1, root.SourceActorId.Value, "根施加来源");
                Equal(3, root.TargetActorId, "根施加目标");
                Require(root.ParentSequence == null, "原始事实没有父事实");
                var branch = facts.Where(fact => fact.RootId == root.RootId).OrderBy(fact => fact.Depth).ToArray();
                Equal(BattleFeatureLimits.MaxReactionDepth + 1, branch.Length, "每根经八个不同绑定实际执行到第八层");
                for (var depth = 1; depth < branch.Length; depth++)
                {
                    var fact = branch[depth];
                    var ownerId = depth % 2 == 1 ? 3 : 1;
                    var targetId = ownerId == 3 ? 1 : 3;
                    var handle = "diagnostic-binding-" + depth;
                    var origin = "ReactionRule/diagnostic-stage-" + depth
                        + "/effects [ReactionRule反应规则配置表.xlsx/Rules/J" + (depth + 1) + "]";
                    Equal(BattleCombatFactKind.BuffApplied, fact.Kind, "链的每一步均真实施加下一个标记 Buff");
                    Equal(depth, fact.Depth, "后续波次与根内深度对应");
                    Equal(depth, fact.Wave, "事实保留实际执行波次");
                    Equal(branch[depth - 1].Sequence, fact.ParentSequence.Value, "父链只连接同一根的前序事实");
                    Equal(ownerId, fact.RuleOwnerActorId.Value, "同名规则按实际持有者归属");
                    Equal(ownerId, fact.SourceActorId.Value, "反应伤害来源为本规则持有者");
                    Equal(targetId, fact.TargetActorId, "EventSource 选择触发事实来源作为本次目标");
                    Equal(BattleSourceIdentity.Reaction(ownerId, handle, DepthChainRuleId), fact.SourceIdentity,
                        "同名规则保留各自实际绑定来源句柄");
                    Equal(origin, fact.Origin, "完整保留注入的表、记录、字段和工作簿坐标");
                    Equal(DepthChainRuleId, fact.RuleId, "成功落地保留真实规则 ID");
                    Equal(handle, fact.SourceHandle, "成功落地保留不同绑定的来源句柄");
                    Require(fact.BindingId.HasValue && fact.BindingId.Value > 0, "成功事实带有真实绑定身份");
                    Require(fact.BuffInstanceId == null, "持续来源绑定不伪造 Buff 实例身份");
                    Equal(DepthChainRuleId + "/effects[0]/target[" + targetId + "]", fact.EffectPath,
                        "落地路径保留规则、效果下标和目标");
                }

                Equal(BattleFeatureLimits.MaxReactionDepth, branch.Skip(1).Select(fact => fact.BindingId).Distinct().Count(),
                    "深度链中的每次准入均为不同绑定，同名 RuleId 不被误合并");
            }

            var rig = DepthChainRig(BattleFeatureLimits.MaxReactionDepth + 1, originalCount: 2);
            var before = Fingerprint(rig.Snapshot);
            var intent = rig.Intent("hit", 3);
            var preview = rig.Runtime.Evaluate(intent);
            var submitted = rig.Runtime.Submit(intent);
            Require(!preview.IsValid && preview.Candidate == null, "真实超限不能发布半个候选");
            Equal(BattleRejectCode.ContentBudgetExceeded, preview.RejectCode, "Evaluate 返回内容预算拒绝");
            Require(!submitted.Accepted && submitted.Step.Batch == null, "Submit 拒绝并丢弃整笔工作");
            Equal(BattleRejectCode.ContentBudgetExceeded, submitted.RejectCode, "Submit 保留预算拒绝类型");
            Equal(before, Fingerprint(rig.Snapshot), "诊断捕获不改变权威费用、事实、随机和决策身份");
            Equal(Fingerprint(preview.Failure), Fingerprint(submitted.Preview.Failure),
                "相同命令的 Evaluate 与 Submit 必须定位同一个失败现场");
            var diagnostic = preview.Failure.Diagnostic;
            Require(diagnostic != null, "拒绝必须携带结构化诊断");
            Equal(DepthChainContentId, diagnostic.ContentId, "诊断内容身份来自入场Definition.Version的真实输入");
            Equal("Depth", diagnostic.Budget, "合法双根在第九个不同绑定触发深度预算");
            Equal(BattleFeatureLimits.MaxReactionDepth, diagnostic.Limit, "诊断保留上限");
            Equal(BattleFeatureLimits.MaxReactionDepth + 1, diagnostic.Attempted, "诊断定位被拒绝的下一波");
            Equal(roots[0].RootId, diagnostic.RootId, "拒绝位置属于第一个原始命中的因果根");
            Equal(DepthChainRuleId, diagnostic.EffectPath, "拒绝的是实际同名规则");
            Equal("ReactionRule/diagnostic-stage-9/effects [ReactionRule反应规则配置表.xlsx/Rules/J10]", diagnostic.Origin,
                "拒绝坐标应来自第九个绑定而非同名的前八个绑定");
            Equal("ReactionAdmission", diagnostic.FailureSite, "拒绝位置是下一次反应准入");
            Equal(BattleFeatureLimits.MaxReactionDepth + 1, diagnostic.Wave, "失败保留被拒绝的第九波");
            Equal(diagnostic.Wave, diagnostic.Depth, "线性合法链失败深度为第九层");
            Equal(diagnostic.Attempted, diagnostic.Used, "Used 对应已用或首个超限尝试值");
            Require(!string.IsNullOrEmpty(diagnostic.WorkId) && diagnostic.WorkId != diagnostic.RootId,
                "根工作与具体原始事件身份分别保留");
            Require(diagnostic.RootId.StartsWith(diagnostic.WorkId + "/fact:", StringComparison.Ordinal),
                "事件根可追溯到本次工作");
            Equal(3, diagnostic.OwnerActorId.Value, "第九绑定真实持有者");
            Equal(3, diagnostic.SourceActorId.Value, "失败任务来源为持有者，不误用触发事实来源");
            Equal(1, diagnostic.TargetActorId.Value, "失败任务 EventSource 目标");
            Require(diagnostic.TargetActorIds.SequenceEqual(new[] { 1 }), "失败诊断冻结实际选定目标全集");
            Equal(DepthChainRuleId, diagnostic.RuleId, "同名规则由真实绑定进一步区分");
            Equal("diagnostic-binding-9", diagnostic.SourceHandle, "失败来源来自第九绑定");
            Require(diagnostic.BindingId.HasValue && diagnostic.BindingId.Value > 0, "失败保留真实绑定身份");
            Require(diagnostic.BuffInstanceId == null, "持续来源诊断不伪造 Buff 实例");
            Equal(BattleSourceIdentity.Reaction(3, "diagnostic-binding-9", DepthChainRuleId), diagnostic.SourceIdentity,
                "失败保留真实结构化反应来源");
            Require(diagnostic.FactSequence == null, "准入失败尚未生成事实");
            Require(!diagnostic.FactsTruncated, "有界九层父链必须完整保留");
            Equal(BattleFeatureLimits.MaxReactionDepth + 1, diagnostic.Facts.Count, "父链包含原始事实至第八层触发事实");
            var failedBranch = facts.Where(fact => fact.RootId == diagnostic.RootId).OrderBy(fact => fact.Depth).ToArray();
            for (var depth = 0; depth < diagnostic.Facts.Count; depth++)
            {
                var observed = diagnostic.Facts[depth];
                var expected = failedBranch[depth];
                Equal(expected.Sequence, observed.Sequence, "失败父链事实序号与真实成功对照一致");
                Equal(expected.ParentSequence, observed.ParentSequence, "父链按实际父序号连接");
                Equal(diagnostic.RootId, observed.RootId, "父链不得混入其他根或旁支");
                Equal(depth, observed.Depth, "父链从根到触发事实有序且完整");
                Equal(expected.SourceIdentity, observed.SourceIdentity, "父链保留每层真实来源");
                Equal(expected.Origin, observed.Origin, "父链保留各绑定完整表来源坐标");
                Require(observed.BindingId != diagnostic.BindingId, "被拒绝绑定没有伪造已落地事实");
            }

            var trigger = diagnostic.Facts.Last();
            Equal(Fingerprint(trigger), Fingerprint(diagnostic.TriggerFact), "触发事实必须是精确父链末项");
            Equal(Fingerprint(trigger), Fingerprint(diagnostic.ParentFact), "准入失败的直接父事实就是触发事实");
            Equal(trigger.Sequence, diagnostic.ParentSequence.Value, "失败位置连接真实触发事实序号");
            Equal(1, trigger.SourceActorId.Value, "触发事实来源与失败任务来源不同，诊断不可混淆");
            Equal(3, trigger.TargetActorId, "触发事实目标保留原值");
            var ancestors = facts.Where(fact => fact.RootId == diagnostic.RootId && fact.Depth > 0).ToArray();
            Equal(ancestors.Length, diagnostic.Chain.Count,
                "C13 失败根的父链不得混入另一个原始根已准入的规则；拒绝节点由 EffectPath 单独定位");
            Require(diagnostic.Chain.All(path => path == DepthChainRuleId), "因果链中的规则必须来自真实准入");
            Equal(diagnostic.RootId, diagnostic.RootUsage.RootId, "失败根消耗使用事件根身份");
            Equal(8, diagnostic.RootUsage.Admissions, "第九层深度拒绝不增加失败根成功准入数");
            Equal(9, diagnostic.RootUsage.Outcomes, "失败根已执行原始结果和八层后续结果");
            Equal(9, diagnostic.RootUsage.MaxDepth, "失败根最大深度包含拒绝尝试");
            Equal(diagnostic.WorkId, diagnostic.CandidateUsage.RootId, "候选总计使用工作身份");
            Equal(16, diagnostic.CandidateUsage.Admissions, "候选总计包含两个根各八次准入");
            Equal(18, diagnostic.CandidateUsage.Outcomes, "候选总计包含两次原始结果和十六次后续结果");
            Equal(9, diagnostic.CandidateUsage.MaxDepth, "候选最大深度包含第九层拒绝");
            Equal(2, diagnostic.RootUsages.Count, "两个原始事实各自记账");
            var otherUsage = diagnostic.RootUsages.Single(usage => usage.RootId != diagnostic.RootId);
            Equal(roots[1].RootId, otherUsage.RootId, "另一根消耗可以独立追溯");
            Equal(8, otherUsage.Admissions, "另一根的八次准入不混入失败根");
            Equal(8, otherUsage.MaxDepth, "另一根尚未尝试被拒绝的第九层");
            Equal(diagnostic.CandidateUsage.Inspections, diagnostic.RootUsages.Sum(usage => usage.Inspections),
                "每根考察次数之和等于候选累计");
            Equal(diagnostic.CandidateUsage.Admissions, diagnostic.RootUsages.Sum(usage => usage.Admissions),
                "每根准入次数之和等于候选累计");
            Equal(diagnostic.CandidateUsage.Outcomes, diagnostic.RootUsages.Sum(usage => usage.Outcomes),
                "每根落地次数之和等于候选累计");
            Require(diagnostic.SkipCounts.Sum(skip => skip.Count) >= diagnostic.SkipSamples.Count,
                "普通跳过按原因总计覆盖全部保留样本");
            Require(diagnostic.SkipSamples.Count <= BattleFeatureLimits.MaxReactionAdmissions,
                "普通跳过样本保持有界");
            Equal(diagnostic.SkipCounts.Sum(skip => skip.Count) > diagnostic.SkipSamples.Count,
                diagnostic.SkipSamplesTruncated, "普通跳过截断标记反映实际计数");
            Require(diagnostic.SkipSamples.All(sample => diagnostic.RootUsages.Any(usage => usage.RootId == sample.RootId)),
                "跳过样本仍指向真实事件根");
        }

        /// <summary>用同一真实 Runtime 依次提交等待、防御和主动能力，并穿插非法命令及重复预览。</summary>
        public static void R02_WaitDefendIllegalAndActiveReserveFourWords()
        {
            const ulong seed = 97;
            var defend = new BattleAbilityDefinition(BattleAbilityIds.Defend, "defend",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(1), new[] { Effect(new BattleDefendSpec()) });
            var rig = Create(Array.Empty<BattleBuffDefinition>(),
                new[] { defend, Ability("reservation-hit", Direct(7)) }, seed: seed);
            var reference = BattleRandomStream.FromEncounter(seed, 0, "buff-regression");
            Equal(reference.State, rig.Snapshot.RandomState, "开场推进到决策不预留随机上下文");
            Equal(0L, rig.Snapshot.RandomWordsConsumed, "首个根行动前没有主流消耗");
            foreach (var command in new[] { BattleCommandKind.Wait, BattleCommandKind.Defend, BattleCommandKind.UseAbility })
            {
                rig.Ready();
                var initial = rig.Snapshot;
                var before = Fingerprint(initial);
                var token = initial.DecisionToken.Value;
                var illegal = new[]
                {
                    new BattleActionIntent(1, token, (BattleCommandKind)int.MaxValue),
                    new BattleActionIntent(1, token - 1, BattleCommandKind.Wait),
                    new BattleActionIntent(2, token, BattleCommandKind.Wait),
                    BattleActionIntent.UseAbility(1, token, "reservation-hit", targetActorId: 999)
                };
                var rejections = new[]
                {
                    BattleRejectCode.InvalidCommand, BattleRejectCode.StaleDecisionToken,
                    BattleRejectCode.WrongActor, BattleRejectCode.InvalidTarget
                };
                for (var index = 0; index < illegal.Length; index++)
                {
                    var rejectedPreview = rig.Runtime.Evaluate(illegal[index]);
                    var rejectedSubmit = rig.Runtime.Submit(illegal[index]);
                    Equal(rejections[index], rejectedPreview.RejectCode, "非法预览保持明确拒绝分类");
                    Equal(rejections[index], rejectedSubmit.RejectCode, "非法提交保持同一拒绝分类");
                    Require(!rejectedSubmit.Accepted && rejectedSubmit.Step.Batch == null, "非法根不发布行动批次");
                    Equal(before, Fingerprint(rig.Snapshot), "每次非法输入均不改主流、费用、决策及事实身份");
                }

                var intent = command == BattleCommandKind.UseAbility
                    ? BattleActionIntent.UseAbility(1, token, "reservation-hit", targetActorId: 3)
                    : new BattleActionIntent(1, token, command);
                reference.ReserveContext();
                BattlePreview preview = null;
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    preview = rig.Runtime.Evaluate(intent);
                    Require(preview.IsValid && preview.Candidate.IsAvailable, "等待、防御和主动能力均执行完整候选");
                    Equal(reference.State, preview.Candidate.Snapshot.RandomState, "预览副本恰好预留四个主流 word");
                    Equal(reference.Increment, preview.Candidate.Snapshot.RandomIncrement, "副本保留相同主流增量");
                    Equal(initial.RandomWordsConsumed + 4, preview.Candidate.Snapshot.RandomWordsConsumed,
                        "没有概率效果的根行动也固定收费四 word");
                    Equal(initial.RandomContextsReserved + 1, preview.Candidate.Snapshot.RandomContextsReserved,
                        "每个候选恰好创建一个根上下文");
                    Equal(before, Fingerprint(rig.Snapshot), "重复预览始终只消费候选副本");
                }

                var submitted = rig.Runtime.Submit(intent);
                Require(submitted.Accepted, "合法根正式提交成功: " + command);
                rig.Capture(submitted.Step);
                Equal(Fingerprint(preview.Candidate.Snapshot), Fingerprint(rig.Snapshot), "预览及提交采用同一公开状态");
                Equal(reference.State, rig.Snapshot.RandomState, "提交主流与四 word 参考流一致");
                Equal(checked((long)reference.WordsConsumed), rig.Snapshot.RandomWordsConsumed, "非法和预览均未额外消费主流");
                Equal(checked((long)reference.ReservedContexts), rig.Snapshot.RandomContextsReserved, "只接纳真实合法根上下文");
                Equal(initial.LastActionId + 1, rig.Snapshot.LastActionId, "每个合法根真实创建一次行动身份");
                Equal(initial.GetActor(3).Hp - (command == BattleCommandKind.UseAbility ? 7 : 0), rig.Actor(3).Hp,
                    "主动根造成真实损血，等待和防御不产生伪伤害");
                if (command == BattleCommandKind.Defend)
                {
                    Require(rig.Actor(1).IsDefending, "防御效果确实写入当前角色");
                }
            }
        }

        /// <summary>反转角色入场及规则输入，逐根核对一次概率覆盖整个目标集合和有序落地的因果轨迹。</summary>
        public static void R03_MultiTargetProbabilityAndReversedInputsKeepCausalTrace()
        {
            const ulong seed = 247;
            var rules = Enumerable.Range(0, 8).Select(index => Rule("probability-" + index,
                BattleReactionTrigger.DamageDealt, BattleReactionTarget.AllEnemies, Direct(index + 2),
                probabilityBp: 5000)).ToArray();
            string expectedTrace = null;
            string expectedRolls = null;
            foreach (var reverseActors in new[] { false, true })
            {
                foreach (var reverseRules in new[] { false, true })
                {
                    var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("probability-hit", Direct(1)) },
                        playerHp: 10000, enemyHp: 10000, maxHp: 10000, seed: seed, reverseActors: reverseActors,
                        contributions: new[] { Contribution(1, "probability-source",
                            reactions: reverseRules ? rules.Reverse() : rules) });
                    var reference = BattleRandomStream.FromEncounter(seed, 0, "buff-regression");
                    var trace = new List<string>();
                    var rolls = new List<BattleProbabilityRoll>();
                    var bindings = new Dictionary<string, long>(StringComparer.Ordinal);
                    var hits = 0;
                    var misses = 0;
                    for (var rootIndex = 0; rootIndex < 4; rootIndex++)
                    {
                        rig.Ready();
                        var before = rig.Snapshot;
                        var context = reference.ReserveContext();
                        var result = rig.Use("probability-hit", 3);
                        var facts = result.Step.Batch.CombatFacts;
                        var original = facts.Single(fact => fact.Depth == 0);
                        Equal(BattleCombatFactKind.Damage, original.Kind, "每根从一次真实主动伤害开始");
                        Equal(1, original.RequestedAmount, "原始根效果不插入概率抽样");
                        Equal(3, original.TargetActorId, "根目标固定便于追踪不同反应目标");
                        var orderedRules = rules.OrderBy(rule => rule.RuleId, StringComparer.Ordinal).ToArray();
                        var expectedTargets = new List<int>();
                        var expectedRuleIds = new List<string>();
                        var totalDamage = 0;
                        for (var ruleIndex = 0; ruleIndex < orderedRules.Length; ruleIndex++)
                        {
                            var rule = orderedRules[ruleIndex];
                            var roll = context.RollProbabilityDetailed(rule.ProbabilityBp);
                            rolls.Add(roll);
                            Equal((ulong)(ruleIndex + 1), roll.LogicalSampleOrdinal, "每条普通规则只占一个逻辑概率序号");
                            var matched = facts.Where(fact => fact.RuleId == rule.RuleId).ToArray();
                            Equal(roll.Succeeded ? 2 : 0, matched.Length, "一次概率命中全部目标，未命中整个目标集合为空");
                            if (!roll.Succeeded)
                            {
                                misses++;
                                continue;
                            }

                            hits++;
                            totalDamage += ruleIndex + 2;
                            Equal("3,4", string.Join(",", matched.Select(fact => fact.TargetActorId)),
                                "目标集合按 ActorId 排序落地，角色输入反序不影响轨迹");
                            foreach (var fact in matched)
                            {
                                Equal(BattleCombatFactKind.Damage, fact.Kind, "命中通过真实伤害处理器落地");
                                Equal(ruleIndex + 2, fact.RequestedAmount, "规则独有伤害识别下游抽样是否错位");
                                Equal(fact.RequestedAmount, fact.ActualHpLoss, "无死亡和减免干扰真实损血");
                                Equal(original.RootId, fact.RootId, "两个目标属于同一个原始事实根");
                                Equal(original.Sequence, fact.ParentSequence.Value, "两个目标的直接父事实均为根伤害");
                                Equal(1, fact.Wave, "普通反应在后续第一波执行");
                                Equal(1, fact.Depth, "两个目标不被误作递归链");
                                Equal(1, fact.SourceActorId.Value, "反应来源保留持有者");
                                Equal(1, fact.RuleOwnerActorId.Value, "规则归属真实玩家绑定");
                                Equal(BattleSourceIdentity.Reaction(1, "probability-source", rule.RuleId), fact.SourceIdentity,
                                    "目标集合保留同一结构化反应来源");
                                Require(fact.BindingId.HasValue, "真实落地保留绑定身份");
                                if (bindings.TryGetValue(rule.RuleId, out var bindingId))
                                {
                                    Equal(bindingId, fact.BindingId.Value, "同一规则各目标及后续根复用本场真实绑定");
                                }
                                else
                                {
                                    bindings.Add(rule.RuleId, fact.BindingId.Value);
                                }

                                expectedTargets.Add(fact.TargetActorId);
                                expectedRuleIds.Add(rule.RuleId);
                            }
                        }

                        Equal(string.Join(",", expectedRuleIds), string.Join(",", facts.Skip(1).Select(fact => fact.RuleId)),
                            "规则按稳定 ID 顺序执行，不依赖贡献输入顺序");
                        Equal(string.Join(",", expectedTargets), string.Join(",", facts.Skip(1).Select(fact => fact.TargetActorId)),
                            "规则和目标两层排序共同保持预期轨迹");
                        Equal(before.GetActor(3).Hp - 1 - totalDamage, rig.Actor(3).Hp, "原始目标包含根伤害及命中规则伤害");
                        Equal(before.GetActor(4).Hp - totalDamage, rig.Actor(4).Hp, "第二个目标只受到集合命中伤害");
                        Equal(reference.State, rig.Snapshot.RandomState, "多目标反应不再次从主流预留上下文");
                        Equal(checked((long)reference.WordsConsumed), rig.Snapshot.RandomWordsConsumed, "每根只有四个主流 word");
                        trace.Add(Fingerprint(facts.Select(fact => new
                        {
                            fact.Sequence, fact.RootId, fact.ParentSequence, fact.Depth, fact.Wave, fact.Kind,
                            fact.RuleId, fact.SourceActorId, fact.RuleOwnerActorId, fact.TargetActorId,
                            fact.SourceIdentity, fact.SourceHandle, fact.EffectPath, fact.Origin,
                            fact.RequestedAmount, fact.ActualHpLoss, fact.IsCritical, fact.CanTrigger
                        }).ToArray()));
                    }

                    Require(hits > 0 && misses > 0, "固定四根覆盖真实命中与失败，避免全中或全败的空对照");
                    Equal(bindings.Count, bindings.Values.Distinct().Count(), "不同规则仍有独立绑定身份");
                    expectedTrace = expectedTrace ?? Fingerprint(trace);
                    expectedRolls = expectedRolls ?? Fingerprint(rolls);
                    Equal(expectedTrace, Fingerprint(trace), "角色和规则四种输入组合的完整语义事实轨迹一致");
                    Equal(expectedRolls, Fingerprint(rolls), "每根对应的参考样本值、上下文、逻辑序号和 word 轨迹一致");
                }
            }
        }

        public static void F03_MandatoryTickBudgetFaultsOnceAndKeepsGameplay()
        {
            var periodic = new BattleBuffDefinition("overflow", tickIntervalAt: 1, tickCount: 2,
                tickEffects: Enumerable.Repeat(Direct(1), 16));
            var reactions = Enumerable.Range(0, 17).Select(index => new BattleReactionRule("overflow-" + index,
                BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Enumerable.Repeat(Heal(1), 16),
                charges: 1, origin: "BuffTests/overflow/reactions[" + index + "]/effects"));
            var rig = Create(new[] { periodic }, new[] { Ability("apply", Apply("overflow")) },
                contributions: new[] { Contribution(3, "tick-overflow", reactions: reactions) });
            rig.Use("apply", 3);
            var before = rig.Snapshot;
            var failed = rig.Runtime.Advance();
            rig.Capture(failed);
            Equal(BattlePhase.Faulted, failed.Phase, "必须执行 Tick 超预算进入故障");
            Equal(before.GetActor(3).Hp, rig.Actor(3).Hp, "已落地前缀伤害回滚");
            Equal(before.GetActor(3).Buffs.Single().RemainingTicks, rig.Actor(3).Buffs.Single().RemainingTicks,
                "周期次数与 Tick 消费回滚");
            Equal(before.RandomState, rig.Snapshot.RandomState, "失败 Tick 不接纳 RNG");
            Equal(before.RandomWordsConsumed, rig.Snapshot.RandomWordsConsumed, "失败 Tick 不消费主流");
            Equal(before.RandomContextsReserved, rig.Snapshot.RandomContextsReserved, "失败 Tick 不分配上下文");
            Equal(before.LastActionId, rig.Snapshot.LastActionId, "失败不分配行动身份");
            Require(rig.Snapshot.Fault.Contains("EffectResults"), "故障诊断明确预算种类");
            Equal(1, failed.Batch.Events.Count(item => item.Payload is BattleFaultedPayload), "首次只发布一次故障");
            var payload = failed.Batch.Events.Select(item => item.Payload).OfType<BattleFaultedPayload>().Single();
            var diagnostic = payload.BudgetDiagnostic;
            Require(diagnostic != null, "Advance 故障载荷必须传递真实结构化预算现场");
            Equal("EffectResults", diagnostic.Budget, "故障强类型字段定位结果预算");
            Equal(BattleFeatureLimits.MaxEffectResults, diagnostic.Limit, "故障保留实际结果上限");
            Equal(BattleFeatureLimits.MaxEffectResults + 1, diagnostic.Used, "第257次真实落地尝试触发整笔失败");
            Equal(diagnostic.Used, diagnostic.Attempted, "兼容字段与强类型 Used 一致");
            Equal("EffectResult", diagnostic.FailureSite, "失败发生在具体结果落地而非预检");
            Equal(before.Definition.Version, diagnostic.ContentId, "故障内容身份来自本场冻结定义");
            Equal(1, diagnostic.Wave, "Tick 根之后第一波反应落地失败");
            Equal(1, diagnostic.Depth, "失败反应仍为第一层，不能误报深度耗尽");
            Equal(3, diagnostic.OwnerActorId.Value, "失败规则的真实持有者为中毒目标");
            Equal(3, diagnostic.SourceActorId.Value, "反应来源为持有者而非周期来源玩家");
            Equal(3, diagnostic.TargetActorId.Value, "失败治疗目标为持有者自身");
            Equal(1, diagnostic.TargetActorIds.Count, "落地现场保留完整单目标集合");
            Equal(3, diagnostic.TargetActorIds[0], "目标集合与单目标字段一致");
            var failedRule = reactions.OrderBy(rule => rule.RuleId, StringComparer.Ordinal).ElementAt(15);
            Equal(failedRule.RuleId, diagnostic.RuleId, "前16个周期结果和15组16治疗后，定位下一条真实规则");
            Equal("tick-overflow", diagnostic.SourceHandle, "故障保留实际贡献来源句柄");
            Equal(failedRule.Origin, diagnostic.Origin, "故障保留对应规则输入的内容字段坐标");
            Equal(failedRule.RuleId + "/effects[0]/target[3]", diagnostic.EffectPath,
                "失败路径精确到首个超限效果及目标");
            Require(diagnostic.BindingId.HasValue && diagnostic.BindingId.Value > 0, "故障带有真实绑定编号");
            Require(diagnostic.BuffInstanceId == null, "失败的是贡献规则，不伪造 Tick Buff 的实例归属");
            Equal(BattleSourceIdentity.Reaction(3, "tick-overflow", failedRule.RuleId), diagnostic.SourceIdentity,
                "故障结构化来源与规则持有者、句柄、规则 ID 一致");
            Require(diagnostic.RootId.StartsWith(diagnostic.WorkId + "/fact:", StringComparison.Ordinal),
                "失败事件根可追溯到此次 Tick 工作");
            Require(diagnostic.FactSequence == null && diagnostic.ParentSequence.HasValue,
                "第257项尚未成为新事实，仍保留触发父事实");
            Require(!diagnostic.FactsTruncated, "一层反应父链须完整保留");
            Equal(1, diagnostic.Facts.Count, "失败父链只有原始 Tick 伤害，不混入旁支治疗");
            var trigger = diagnostic.Facts.Single();
            Equal(BattleCombatFactKind.Damage, trigger.Kind, "故障父事实为已落地的周期伤害");
            Equal<long?>(before.GetActor(3).Buffs.Single().InstanceId, trigger.BuffInstanceId,
                "预算故障父链直接记录来源 Tick 的 Buff 实例，不解析效果路径");
            Equal(0, trigger.Depth, "Tick 父事实处于根深度");
            Equal(1, trigger.SourceActorId.Value, "周期父事实仍保留施加者，区别于失败反应来源");
            Equal(3, trigger.TargetActorId, "周期父事实目标正确");
            Equal(diagnostic.RootId, trigger.RootId, "失败只继承当前 Tick 原始事实根");
            Equal(trigger.Sequence, diagnostic.ParentSequence.Value, "现场父序号指向真实 Tick 事实");
            Equal(Fingerprint(trigger), Fingerprint(diagnostic.TriggerFact), "TriggerFact 与父链末项一致");
            Equal(Fingerprint(trigger), Fingerprint(diagnostic.ParentFact), "ParentFact 与实际直接父事实一致");
            Equal(1, diagnostic.Chain.Count, "准入链只保留失败任务自身，不混入15组并列治疗");
            Equal(failedRule.RuleId, diagnostic.Chain[0], "准入链定位已获准的实际失败规则");
            Equal(diagnostic.RootId, diagnostic.RootUsage.RootId, "根消耗与失败根对应");
            Equal(242, diagnostic.RootUsage.Outcomes, "失败根包含1根伤害、240治疗和首个超限尝试");
            Equal(17, diagnostic.RootUsage.Admissions, "所有17条反应已准入，失败时不篡改现场计数");
            Equal(257, diagnostic.CandidateUsage.Outcomes, "候选累计还包含另外15个独立 Tick 根");
            Equal(diagnostic.WorkId, diagnostic.CandidateUsage.RootId, "候选累计保留工作身份");
            Equal(16, diagnostic.RootUsages.Count, "周期16个原始伤害分别持有独立根账本");
            var frozen = Fingerprint(rig.Snapshot);
            var frozenDiagnostic = Fingerprint(diagnostic);
            for (var repeat = 0; repeat < 5; repeat++)
            {
                Require(rig.Runtime.Advance().Batch == null, "故障后不每帧重试并重新发布");
                Equal(frozen, Fingerprint(rig.Snapshot), "重复 Advance 不污染故障后的事实");
                Equal(frozenDiagnostic, Fingerprint(payload.BudgetDiagnostic), "故障后的推进不改写已发布诊断父链及现场");
            }
        }

        /// <summary>完整 AI 使用真实内容预算失败排除攻击，必要时回退 Wait，随后权威仍可正常继续。</summary>
        public static void F03_FullAiPlannerSkipsBudgetFailuresAndAuthorityContinues()
        {
            foreach (var defendOverflows in new[] { false, true })
            {
                var control = AiBudgetRig(false, defendOverflows);
                var controlPlan = BattleAiPlanner.Plan(control.Runtime, new FixedBuffPlanningClock());
                Require(!controlPlan.IsFallback, "去掉反应预算内容时完整 AI 可正常规划");
                Equal(BattleCommandKind.Attack, controlPlan.Intent.Command, "同位置、授权和移动属性下原本会选择普攻");
                var controlSubmit = BattleAiPlanner.Submit(control.Runtime, controlPlan);
                Require(controlSubmit.Accepted && control.Actor(3).Hp < 1000, "无预算干扰的攻击确实落地");

                var rig = AiBudgetRig(true, defendOverflows);
                var before = rig.Snapshot;
                var frozen = Fingerprint(before);
                var attack = rig.Intent(BattleAbilityIds.Attack, 3);
                var preview = rig.Runtime.Evaluate(attack);
                var rejected = rig.Runtime.Submit(attack);
                Equal(BattleRejectCode.ContentBudgetExceeded, preview.RejectCode, "AI 待排除的普攻确实因内容预算失败");
                Equal(BattleRejectCode.ContentBudgetExceeded, rejected.RejectCode, "同一普攻正式提交亦按内容预算拒绝");
                Require(!rejected.Accepted && rejected.Step.Batch == null, "失败普攻不提交已执行前缀");
                var attackDiagnostic = preview.Failure.Diagnostic;
                Require(attackDiagnostic != null, "真实失败带有可识别预算现场");
                Equal("EffectResults", attackDiagnostic.Budget, "失败来自结果预算而非空间或计时预算");
                Equal(256, attackDiagnostic.Limit, "完整 AI 夹具使用共同候选的结果上限");
                Equal(257, attackDiagnostic.Used, "第257个真实结果被拒绝");
                Equal(Fingerprint(attackDiagnostic), Fingerprint(rejected.Preview.Failure.Diagnostic),
                    "手动预览和提交指向相同预算现场");
                Equal(frozen, Fingerprint(rig.Snapshot), "已拒绝攻击完整回滚随机、费用、次数和行动权");
                if (defendOverflows)
                {
                    var defense = rig.Runtime.Evaluate(new BattleActionIntent(1, before.DecisionToken.Value,
                        BattleCommandKind.Defend));
                    Equal(BattleRejectCode.ContentBudgetExceeded, defense.RejectCode, "防御也真实命中同一种内容预算");
                    Equal(attackDiagnostic.Budget, defense.Failure.Diagnostic.Budget, "应急回退前两种候选预算分类相同");
                    Equal(attackDiagnostic.Used, defense.Failure.Diagnostic.Used, "防御同样执行至第257项才失败");
                }

                BattleAiPlan plan = null;
                for (var repeat = 0; repeat < 3; repeat++)
                {
                    plan = BattleAiPlanner.Plan(rig.Runtime, new FixedBuffPlanningClock());
                    Equal(defendOverflows, plan.IsFallback, "只有所有正式选择失败才使用应急 Wait 路径");
                    Equal(defendOverflows ? BattleCommandKind.Wait : BattleCommandKind.Defend, plan.Intent.Command,
                        "攻击失败后选择合法防御；防御也失败时完整规划器回退原地 Wait");
                    Equal(before.DecisionActorId.Value, plan.Intent.ActorId, "AI 替代命令保留当前行动者");
                    Equal(before.DecisionToken.Value, plan.Intent.DecisionToken, "AI 不因失败候选丢失当前决策令牌");
                    Require(plan.QueryCount > 0 && plan.QueryCount < new BattleAiOptions().MaxQueries,
                        "完整规划实际执行空间查询且未耗尽查询预算");
                    Equal(0d, plan.ElapsedMilliseconds, "固定测试时钟排除超时引起的伪回退");
                    Equal(frozen, Fingerprint(rig.Snapshot), "完整 AI 的反复失败探索不污染权威");
                    Require(rig.Runtime.TakeFaultStep() == null, "普通内容预算拒绝不产生战斗故障通知");
                }

                var accepted = BattleAiPlanner.Submit(rig.Runtime, plan);
                Require(accepted.Accepted, "AI 替代或应急 Wait 可正式提交");
                rig.Capture(accepted.Step);
                Equal(before.RandomWordsConsumed + 4, rig.Snapshot.RandomWordsConsumed,
                    "所有失败候选丢弃，只有最终合法根预留四 word");
                Equal(before.RandomContextsReserved + 1, rig.Snapshot.RandomContextsReserved, "失败探索不泄漏根上下文");
                Equal(before.LastActionId + 1, rig.Snapshot.LastActionId, "失败探索不泄漏行动身份");
                Equal(before.GetActor(3).Hp, rig.Actor(3).Hp, "失败攻击的部分伤害和反应治疗均没有提交");
                Equal(before.GetActor(1).Ep, rig.Actor(1).Ep, "失败攻击预扣的 EP 已回滚");
                Require(accepted.Step.Batch.Events.All(item => !(item.Payload is BattleFaultedPayload)),
                    "合法回退不转成权威 Faulted");
                if (!defendOverflows)
                {
                    Require(rig.Actor(1).IsDefending, "正常替代防御确实生效");
                }

                rig.Ready();
                var next = rig.Snapshot;
                var continued = rig.Runtime.Submit(new BattleActionIntent(next.DecisionActorId.Value,
                    next.DecisionToken.Value, BattleCommandKind.Wait));
                Require(continued.Accepted, "预算失败及 AI 回退之后权威可继续下一次真实行动");
                Equal(before.RandomWordsConsumed + 8, rig.Snapshot.RandomWordsConsumed, "连续两个合法根只消费八 word");
                Equal(before.RandomContextsReserved + 2, rig.Snapshot.RandomContextsReserved,
                    "后续决策随机上下文连续，没有被失败候选占号");
                Require(rig.Snapshot.Phase != BattlePhase.Faulted && rig.Runtime.TakeFaultStep() == null,
                    "持续推进保持正常战斗状态");
            }
        }

        public static void K01_RepeatedPreviewMatchesSubmitAndKeepsSnapshotsFrozen()
        {
            var poison = new BattleBuffDefinition("poison", BattleBuffDurationKind.FixedAt, 20,
                stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 2, tickIntervalAt: 10, tickCount: 2,
                tags: new[] { "burning" }, tickEffects: new[] { Physical(1, 10) });
            var rig = Create(new[] { poison }, new[] { Ability("hit", new[] { Apply("poison"), Direct(10) }, epCost: 7) },
                playerHp: 500, contributions: new[] { Contribution(1, "preview", reactions: new[]
                {
                    Rule("steal", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                        Effect(new BattleEventAmountSpec(heal: true)), probabilityBp: 5000,
                        parameters: new BattleEffectParameters(scaleBp: 5000))
                }) });
            var initial = rig.Snapshot;
            var before = Fingerprint(initial);
            var intent = rig.Intent("hit", 3);
            BattlePreview preview = null;
            for (var repeat = 0; repeat < 30; repeat++)
            {
                preview = rig.Runtime.Evaluate(intent);
                Require(preview.IsValid && preview.Candidate.IsAvailable, "真实完整预览可用");
                Equal(before, Fingerprint(rig.Snapshot), "合法预览隔离 Buff、属性、随机、时间轴和身份");
            }

            var held = Fingerprint(preview.Candidate.Snapshot);
            var heldFacts = Fingerprint(preview.Candidate.CombatFacts);
            var result = rig.Runtime.Submit(intent);
            rig.Capture(result.Step);
            Require(result.Accepted, "紧接预览提交成功");
            Equal(held, Fingerprint(result.Step.Snapshot), "即时预览与重新执行提交完整公开状态一致");
            Equal(heldFacts, Fingerprint(result.Step.Batch.CombatFacts), "有序事实和因果链一致");
            rig.Use("hit", 3);
            Equal(held, Fingerprint(preview.Candidate.Snapshot), "后续叠层不改写旧预览");
            Equal(before, Fingerprint(initial), "旧权威快照冻结");
            var frozenBuff = preview.Candidate.Snapshot.GetActor(3).Buffs.Single();
            Throws<NotSupportedException>(() => ((IList<BattleBuffLayerSnapshot>)frozenBuff.Layers).Clear(),
                "层快照容器不可写");
            Equal(1, frozenBuff.Layers.Count, "旧快照层数保持一层");
        }

        private static void AssertBudgetRollback(Rig rig, string abilityId, string budget, int limit)
        {
            var before = Fingerprint(rig.Snapshot);
            var intent = rig.Intent(abilityId, 3);
            var preview = rig.Runtime.Evaluate(intent);
            Require(!preview.IsValid && preview.Candidate == null, "预算失败预览不暴露部分候选");
            Equal(BattleRejectCode.ContentBudgetExceeded, preview.RejectCode, "预览明确返回预算拒绝");
            var failure = preview.Failure;
            Require(failure != null, "保留结构化候选失败");
            Equal(BattleCandidateFailureCode.ExecutionBudgetExceeded, failure.Code, "预算与内部故障分开分类");
            Equal(budget, failure.BudgetKind, "超限预算名称");
            Equal((long)limit, failure.Limit.Value, "预算上限");
            Require(failure.Used > failure.Limit, "诊断保留实际超限位置");
            Require(failure.Diagnostic != null && failure.Diagnostic.RootId.Length > 0
                && failure.Diagnostic.EffectPath.Length > 0, "诊断含根工作和失败路径");
            Equal(before, Fingerprint(rig.Snapshot), "Evaluate 失败完整回滚");
            var submitted = rig.Runtime.Submit(intent);
            Require(!submitted.Accepted, "预算失败 Submit 拒绝");
            Equal(BattleRejectCode.ContentBudgetExceeded, submitted.RejectCode, "提交明确返回预算拒绝");
            Equal(budget, submitted.Preview.Failure.BudgetKind, "提交保留同种结构化失败");
            Require(submitted.Step.Batch == null, "不得发布前半段效果或故障批次");
            Equal(before, Fingerprint(rig.Snapshot), "Submit 失败完整回滚费用、随机、状态和公开身份");
            Equal(BattlePhase.AwaitDecision, rig.Snapshot.Phase, "原决策继续有效");
            var snapshot = rig.Snapshot;
            var fallback = rig.Runtime.Submit(new BattleActionIntent(snapshot.DecisionActorId.Value,
                snapshot.DecisionToken.Value, BattleCommandKind.Wait));
            Require(fallback.Accepted, "预算拒绝后同决策可以选择其他行动");
        }

        private static string Fingerprint(object value)
        {
            var builder = new StringBuilder();
            AppendFingerprint(builder, value);
            return builder.ToString();
        }

        private static void AppendFingerprint(StringBuilder builder, object value)
        {
            if (value == null)
            {
                builder.Append("null;");
                return;
            }

            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || value is string || value is decimal)
            {
                var text = Convert.ToString(value, CultureInfo.InvariantCulture);
                builder.Append(text.Length).Append(':').Append(text).Append(';');
                return;
            }

            if (value is IEnumerable collection)
            {
                builder.Append('[');
                foreach (var item in collection)
                {
                    AppendFingerprint(builder, item);
                }

                builder.Append(']');
                return;
            }

            builder.Append(type.Name).Append('{');
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.GetIndexParameters().Length == 0 && property.Name != "Definition")
                .OrderBy(property => property.Name, StringComparer.Ordinal))
            {
                builder.Append(property.Name).Append('=');
                AppendFingerprint(builder, property.GetValue(value, null));
            }

            builder.Append('}');
        }

        private static void Throws<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException(message);
        }

        public static void E06_LifestealUsesActualLossAndZeroDoesNotTrigger()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("hit", Direct(100)), Ability("zero", Direct(0))
            }, enemyHp: 7, playerHp: 500, contributions: new[] { Contribution(1, "lifesteal", reactions: new[]
            {
                Rule("steal", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                    Effect(new BattleEventAmountSpec(heal: true)),
                    parameters: new BattleEffectParameters(scaleBp: 5000))
            }) });
            rig.Use("zero", 3);
            Equal(500, rig.Actor(1).Hp, "零损血不触发 DamageDealt");
            var result = rig.Use("hit", 3);
            var damage = result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(7, damage.ActualHpLoss, "实际损血裁剪为剩余7HP");
            Equal(3, result.Step.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Heal).RequestedAmount,
                "吸血 Floor(7/2)，不读请求100");
            Equal(503, rig.Actor(1).Hp, "吸血真实恢复3HP");
            Equal(100, result.Step.Batch.Events.Single(item => item.Payload is BattleDamageAppliedPayload).Amount,
                "旧公开 Amount 保留请求量");
        }

        public static void E07_LastUseAdmitsOneRuleAndTaskUsesCleanedAttributes()
        {
            var buff = new BattleBuffDefinition("last", BattleBuffDurationKind.EventUses, eventUses: 1,
                modifiers: new[] { Flat(BattleAttributeId.Attack, 100) }, tags: new[] { "last" }, reactions: new[]
                {
                    Rule("first", BattleReactionTrigger.DamageTaken, BattleReactionTarget.EventSource, Physical(), priority: 10),
                    Rule("second", BattleReactionTrigger.DamageTaken, BattleReactionTarget.EventSource, Direct(999), priority: 0)
                });
            var rig = Create(new[] { buff }, new[] { Ability("apply", Apply("last")), Ability("hit", Direct(1)) });
            rig.Use("apply", 3);
            var result = rig.Use("hit", 3);
            Equal(0, rig.Actor(3).Buffs.Count, "最后一次 uses 先清理绑定和贡献");
            Require(!rig.Actor(3).Tags.Contains("last"), "清理撤销标签");
            var reaction = result.Step.Batch.CombatFacts.Single(fact => fact.Depth == 1);
            Equal(100, reaction.RequestedAmount, "已准入任务继续，用清理后的实时攻击100");
            Equal(900, rig.Actor(1).Hp, "第二规则没有重复消费最后一次 uses");
        }

        private static Rig CapacityRig(IEnumerable<BattleBuffDefinition> definitions,
            IEnumerable<BattleAbilityDefinition> fills = null, IEnumerable<BattleActorContribution> contributions = null,
            int initialLayers = 1)
        {
            var charged = new BattleBuffDefinition("capacity-spend", BattleBuffDurationKind.EventUses, eventUses: 1,
                reactions: new[] { Rule("capacity-paid", BattleReactionTrigger.DamageDealt,
                    BattleReactionTarget.EventTarget, Apply("overflow")) });
            var abilities = new[]
            {
                Ability("apply-old", Apply("old"), parameters: new BattleEffectParameters(stacks: initialLayers)),
                Ability("overflow", Apply("overflow")),
                Ability("arm", Apply("capacity-spend")),
                Ability("hit", new[] { Direct(1) }, epCost: 7)
            }.Concat(fills ?? Array.Empty<BattleAbilityDefinition>());
            return Create(definitions.Concat(new[] { charged }), abilities, contributions: contributions);
        }

        private static void AssertCapacityRejectionAndCharge(Rig rig, int tickDamage)
        {
            rig.Ready();
            var before = rig.Snapshot;
            var originalBuffs = Fingerprint(rig.Actor(3).Buffs);
            var originalAttributes = Fingerprint(rig.Actor(3).Attributes);
            var originalRevision = rig.Actor(3).AttributeRevision;
            var originalSchedule = Fingerprint(before.Timeline.Where(item => item.Kind == BattleTimelineKind.BuffTick
                || item.Kind == BattleTimelineKind.BuffExpire));
            var beforeFingerprint = Fingerprint(before);
            var preview = rig.Runtime.Evaluate(rig.Intent("overflow", 3));
            Require(preview.IsValid && preview.Candidate != null, "单次容量拒绝保持合法行动可用");
            Equal(beforeFingerprint, Fingerprint(rig.Snapshot), "容量拒绝预览不改变权威状态及随机流");
            Equal(originalBuffs, Fingerprint(preview.Candidate.Snapshot.GetActor(3).Buffs), "预览保留全部旧实例和层快照");
            var rejected = rig.Use("overflow", 3);
            Equal(BattleBuffApplyKind.CapacityRejected, rig.Changes.Last().Change, "满额后的下一次申请明确返回容量拒绝");
            Equal(0, rejected.Step.Batch.CombatFacts.Count, "容量拒绝不生成成功施加事实");
            Equal(originalBuffs, Fingerprint(rig.Actor(3).Buffs), "直接拒绝保留全部旧实例及周期计数");
            Equal(originalAttributes, Fingerprint(rig.Actor(3).Attributes), "直接拒绝保留全部旧贡献");
            Equal(originalRevision, rig.Actor(3).AttributeRevision, "直接拒绝不伪造属性修订");
            Equal(originalSchedule, Fingerprint(rig.Snapshot.Timeline.Where(item => item.Kind == BattleTimelineKind.BuffTick
                || item.Kind == BattleTimelineKind.BuffExpire)), "直接拒绝不删除或新增Buff排程");
            Equal(before.RandomWordsConsumed + 4, rig.Snapshot.RandomWordsConsumed, "合法行动仅预留一次主流随机上下文");
            Equal(before.RandomContextsReserved + 1, rig.Snapshot.RandomContextsReserved, "容量拒绝不重复预留上下文");
            rig.Use("arm", 1);
            rig.Ready();
            var armed = rig.Snapshot;
            var armedFingerprint = Fingerprint(armed);
            var paidPreview = rig.Runtime.Evaluate(rig.Intent("hit", 3));
            Require(paidPreview.IsValid && paidPreview.Candidate != null, "准入后容量拒绝不使根命中失败");
            Equal(armedFingerprint, Fingerprint(rig.Snapshot), "预览不消耗反应最后一次uses、费用或随机");
            Require(paidPreview.Candidate.Snapshot.GetActor(1).Buffs.All(buff => buff.BuffId != "capacity-spend"),
                "候选真实消费已准入反应最后一次uses");
            var paid = rig.Use("hit", 3);
            Equal(BattleBuffApplyKind.CapacityRejected, rig.Changes.Last().Change, "已准入任务在落地时遇到实际满额容量");
            Require(rig.Actor(1).Buffs.All(buff => buff.BuffId != "capacity-spend"), "容量拒绝不退还准入消耗");
            Equal(armed.GetActor(1).Ep - 7, rig.Actor(1).Ep, "合法根行动仍支付技能EP费用");
            Equal(1, paid.Step.Batch.CombatFacts.Count, "仅根伤害真实落地，失败申请没有伪造Buff事实");
            Equal(originalBuffs, Fingerprint(rig.Actor(3).Buffs), "准入后拒绝保留所有旧实例及层");
            Equal(originalAttributes, Fingerprint(rig.Actor(3).Attributes), "准入后拒绝保留所有旧贡献");
            Equal(originalRevision, rig.Actor(3).AttributeRevision, "准入后拒绝保留属性修订");
            Equal(originalSchedule, Fingerprint(rig.Snapshot.Timeline.Where(item => item.Kind == BattleTimelineKind.BuffTick
                || item.Kind == BattleTimelineKind.BuffExpire)), "准入后拒绝保留旧周期排程");
            Equal(armed.RandomWordsConsumed + 4, rig.Snapshot.RandomWordsConsumed, "确定性准入不额外消费主流随机");
            Equal(armed.RandomContextsReserved + 1, rig.Snapshot.RandomContextsReserved, "只为根行动预留一次上下文");
            var expectedRandom = BattleRandomStream.FromEncounter(42, 0, "buff-regression");
            for (var reservation = 0L; reservation < rig.Snapshot.RandomContextsReserved; reservation++)
            {
                expectedRandom.ReserveContext();
            }

            Equal(expectedRandom.State, rig.Snapshot.RandomState, "容量拒绝后的主随机状态与合法根预留序列完全一致");
            var rejectedCount = rig.Changes.Count(change => change.Change == BattleBuffApplyKind.CapacityRejected);
            rig.Use("hit", 3);
            Equal(rejectedCount, rig.Changes.Count(change => change.Change == BattleBuffApplyKind.CapacityRejected),
                "第二命中不再准入已耗尽uses的申请");
            rig.Until(10);
            Equal(before.GetActor(3).Hp - 2 - tickDamage, rig.Actor(3).Hp, "两次拒绝之后旧周期仍按原AT真实执行");
            Equal(1, rig.DamageBatches(3).Count(batch => batch.At == 10), "旧周期只执行原有的一次批次");
        }

        /// <summary>仅移动为零、无空间或计时拒绝；通过真实反应数量使攻击或防御超出结果预算。</summary>
        private static Rig AiBudgetRig(bool enableBudgetFailure, bool defendOverflows)
        {
            var reactions = Enumerable.Range(0, 17).Select(index => new BattleReactionRule("ai-overflow-" + index,
                BattleReactionTrigger.DamageTaken, BattleReactionTarget.Self, Enumerable.Repeat(Heal(1), 16),
                charges: 1, origin: "BuffTests/ai-overflow/reactions[" + index + "]/effects")).ToArray();
            var movement = BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget,
                BattleModifierOperation.Override, 0, "ai-stationary", "ai-budget-source");
            var contributions = new List<BattleActorContribution>
            {
                Contribution(1, "ai-budget-source", new[] { movement }, reactions: enableBudgetFailure && defendOverflows
                    ? reactions : Array.Empty<BattleReactionRule>())
            };
            if (enableBudgetFailure)
            {
                contributions.Add(Contribution(3, "ai-budget-target", reactions: reactions));
            }

            var defenseEffects = new[] { Effect(new BattleDefendSpec()) }.Concat(
                defendOverflows ? Enumerable.Repeat(Direct(1), 15) : Array.Empty<BattleEffectDefinition>());
            var defend = new BattleAbilityDefinition(BattleAbilityIds.Defend, "defend",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(1), defenseEffects);
            return Create(Array.Empty<BattleBuffDefinition>(),
                new[] { Ability(BattleAbilityIds.Attack, Enumerable.Repeat(Direct(1), 16), epCost: 7), defend },
                onePlayer: true, oneEnemy: true, contributions: contributions);
        }

        /// <summary>将活动耗时固定为零，只测试内容预算拒绝和选择逻辑，避免机器负载触发超时回退。</summary>
        private sealed class FixedBuffPlanningClock : IBattlePlanningClock
        {
            /// <summary>本场景没有时间推进，不允许计时预算掩盖内容预算失败。</summary>
            public double ElapsedMilliseconds => 0;
        }

        private static Rig DepthChainRig(int ruleCount, int originalCount = 1)
        {
            var buffs = Enumerable.Range(0, ruleCount + 1).Select(stage => new BattleBuffDefinition(
                "diagnostic-stage-" + stage, tags: new[] { "diagnostic-stage-" + stage }));
            var contributions = Enumerable.Range(1, ruleCount).Select(depth =>
            {
                var stage = depth - 1;
                var ownerId = depth % 2 == 1 ? 3 : 1;
                var rule = new BattleReactionRule(DepthChainRuleId, BattleReactionTrigger.BuffApplied,
                    BattleReactionTarget.EventSource, new[] { Apply("diagnostic-stage-" + depth) },
                    conditions: new[]
                    {
                        new BattleFactCondition(moment: BattleObservationMoment.After,
                            requiredTag: "diagnostic-stage-" + stage, forbiddenTag: "diagnostic-stage-" + (stage + 2))
                    }, allowChain: true, origin: "ReactionRule/diagnostic-stage-" + depth
                        + "/effects [ReactionRule反应规则配置表.xlsx/Rules/J" + (depth + 1) + "]");
                return Contribution(ownerId, "diagnostic-binding-" + depth, reactions: new[] { rule });
            });
            return Create(buffs, new[] { Ability("hit", Enumerable.Repeat(Apply("diagnostic-stage-0"), originalCount),
                epCost: 7) }, contributions: contributions, version: DepthChainContentId);
        }

        private static Rig PolicyRig(BattleBuffStackPolicy policy)
        {
            var buff = new BattleBuffDefinition("periodic", BattleBuffDurationKind.FixedAt, 20,
                stackPolicy: policy, maxLayers: 2, tickIntervalAt: 10, tickCount: 2, tickEffects: new[] { Direct(7) });
            return Create(new[] { buff }, new[] { Ability("apply", Apply("periodic")) });
        }

        private static BattleAttributeModifier Flat(BattleAttributeId attribute, int value, string id = "modifier")
        {
            return new BattleAttributeModifier(attribute, BattleModifierOperation.Flat, value, id, "definition");
        }

        private static BattleBuffDefinition FlatBuff(string id, BattleAttributeId attribute, int value)
        {
            return new BattleBuffDefinition(id, modifiers: new[] { Flat(attribute, value) });
        }

        private static BattleEffectDefinition Effect(BattleEffectSpec spec)
        {
            return BattleEffectDefinition.FromSpec(spec);
        }

        private static BattleEffectDefinition Apply(string id)
        {
            return Effect(new BattleApplyBuffSpec(id));
        }

        private static BattleEffectDefinition Direct(int damage)
        {
            return BattleEffectDefinition.DirectDamage(damage);
        }

        private static BattleEffectDefinition Heal(int amount)
        {
            return BattleEffectDefinition.Heal(amount);
        }

        private static BattleEffectDefinition Physical(int numerator = 1, int denominator = 1)
        {
            return BattleEffectDefinition.PhysicalDamage(numerator: numerator, denominator: denominator);
        }

        private static BattleAbilityDefinition Ability(string id, BattleEffectDefinition effect,
            BattleEffectParameters parameters = null)
        {
            return Ability(id, new[] { effect }, parameters: parameters);
        }

        private static BattleAbilityDefinition Ability(string id, IEnumerable<BattleEffectDefinition> effects,
            long castAt = 0, long recoveryAt = 1, int epCost = 0, BattleEffectParameters parameters = null)
        {
            return new BattleAbilityDefinition(id, id,
                new BattleTargetingDefinition(BattleTargetKind.SingleActor,
                    BattleTargetRelation.Self | BattleTargetRelation.Ally | BattleTargetRelation.Enemy, range: 100),
                new BattleTimingDefinition(recoveryAt, castAt, delayed: castAt > 0), effects, epCost, parameters: parameters);
        }

        private static BattleReactionRule Rule(string id, BattleReactionTrigger trigger, BattleReactionTarget target,
            BattleEffectDefinition effect, IEnumerable<BattleFactCondition> conditions = null, int priority = 0,
            int probabilityBp = 10000, int charges = -1, long cooldownAt = 0, bool allowChain = false,
            double radiusMetres = 0, bool oncePerRoot = true, BattleEffectParameters parameters = null)
        {
            return new BattleReactionRule(id, trigger, target, new[] { effect }, conditions, priority,
                probabilityBp, charges, cooldownAt, oncePerRoot, allowChain, radiusMetres,
                "BuffTests/ReactionRule[" + id + "]/effects[0]", parameters: parameters);
        }

        private static BattleActorContribution Contribution(int actorId, string handle,
            IEnumerable<BattleAttributeModifier> modifiers = null, IEnumerable<string> tags = null,
            IEnumerable<BattleReactionRule> reactions = null, IEnumerable<BattleContextRule> contextRules = null)
        {
            return new BattleActorContribution(actorId, BattleSourceIdentity.Environment(handle), handle,
                modifiers, tags, reactions: reactions, contextRules: contextRules);
        }

        private static Rig Create(IEnumerable<BattleBuffDefinition> buffs, IEnumerable<BattleAbilityDefinition> abilities,
            int defense = 0, int playerHp = 1000, int enemyHp = 1000, int maxHp = 1000,
            long at = 0, long? secondReadyAt = null, long? enemyReadyAt = null,
            IEnumerable<BattleActorContribution> contributions = null, string excludedAbility = null,
            bool onePlayer = false, bool oneEnemy = false, ulong seed = 42, string version = "demo-v0.1",
            BattleEffectRegistry effects = null, bool reverseActors = false,
            IEnumerable<BattleStatusDefinition> statuses = null)
        {
            var catalog = abilities.Concat(new[]
            {
                new BattleAbilityDefinition(BattleAbilityIds.Wait, "wait",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(1), Array.Empty<BattleEffectDefinition>())
            }).ToArray();
            var grants = catalog.Select(ability => ability.AbilityId)
                .Where(id => id != excludedAbility).ToArray();
            var actors = new List<ActorDefinition>();
            var states = new List<ActorInitialState>();
            foreach (var actorId in new[] { 1, 2, 3, 4 })
            {
                if ((actorId == 2 && onePlayer) || (actorId == 4 && oneEnemy))
                {
                    continue;
                }

                actors.Add(new ActorDefinition(actorId, "actor-" + actorId,
                    actorId <= 2 ? BattleTeam.Player : BattleTeam.Enemy, maxHp, 100, 100, 100,
                    actorId == 3 ? defense : 0, 0, 100, 10, 100, abilities: grants));
                var readyAt = actorId == 1 ? at : actorId == 2 ? secondReadyAt ?? at + 10000
                    : actorId == 3 ? enemyReadyAt ?? at + 10000 : at + 10000;
                states.Add(new ActorInitialState(actorId, new BattlePoint(actorId * 2, 0),
                    actorId == 1 ? playerHp : actorId == 3 ? enemyHp : maxHp, 100, readyAt));
            }

            if (reverseActors)
            {
                actors.Reverse();
                states.Reverse();
            }

            var definition = new BattleDefinition(actors, version: version, rules: new BattleRules(waitRecovery: 1), abilities: catalog,
                statuses: statuses,
                features: new BattleFeatureSet(new BattleBuffCatalog(buffs), contributions, seed,
                    encounterId: "buff-regression"));
            return new Rig(BattleRuntime.Create(new BattleInitialSnapshot(definition, states, at: at), new TestSpace(), effects));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            Require(EqualityComparer<T>.Default.Equals(expected, actual), message + "; expected=" + expected + "; actual=" + actual);
        }

        private sealed class Rig
        {
            internal readonly BattleRuntime Runtime;
            internal readonly List<BattleEventBatch> Batches = new List<BattleEventBatch>();
            internal BattleViewSnapshot Snapshot => Runtime.ReadSnapshot();
            internal IEnumerable<BattleCombatFact> Facts => Batches.SelectMany(batch => batch.CombatFacts);
            internal IEnumerable<BattleBuffChangedPayload> Changes => Batches.SelectMany(batch => batch.Events)
                .Select(item => item.Payload).OfType<BattleBuffChangedPayload>();

            internal Rig(BattleRuntime runtime)
            {
                Runtime = runtime;
                Ready();
            }

            internal ActorViewSnapshot Actor(int actorId)
            {
                return Snapshot.GetActor(actorId);
            }

            internal BattleActionIntent Intent(string abilityId, int targetId)
            {
                var snapshot = Snapshot;
                return BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
                    abilityId, targetActorId: targetId);
            }

            internal SubmitResult Use(string abilityId, int targetId)
            {
                Ready();
                var result = Runtime.Submit(Intent(abilityId, targetId));
                Capture(result.Step);
                Require(result.Accepted, abilityId + " 应接纳: " + result.RejectCode + " " + result.Message
                    + "; fault=" + Snapshot.Fault);
                return result;
            }

            internal void Ready()
            {
                for (var steps = 0; steps < 10000; steps++)
                {
                    var snapshot = Snapshot;
                    if (snapshot.Phase == BattlePhase.AwaitDecision)
                    {
                        return;
                    }

                    Require(snapshot.Phase == BattlePhase.CanAdvance, "需要可推进状态: " + snapshot.Phase + " " + snapshot.Fault);
                    Capture(Runtime.Advance());
                }

                throw new InvalidOperationException("等待决策超过有界推进次数");
            }

            internal void Until(long at)
            {
                for (var steps = 0; steps < 10000; steps++)
                {
                    var snapshot = Snapshot;
                    if (snapshot.At == at && snapshot.Phase == BattlePhase.AwaitDecision)
                    {
                        return;
                    }

                    Require(snapshot.At <= at, "时间轴越过指定 AT" + at + ": " + snapshot.At);
                    Require(snapshot.Phase != BattlePhase.Faulted && snapshot.Phase != BattlePhase.Ended,
                        "推进提前结束: " + snapshot.Phase + " " + snapshot.Fault);
                    if (snapshot.Phase == BattlePhase.AwaitDecision)
                    {
                        var intent = new BattleActionIntent(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
                            BattleCommandKind.Wait);
                        var result = Runtime.Submit(intent);
                        Require(result.Accepted, "推进用 Wait 应接纳");
                        Capture(result.Step);
                    }
                    else
                    {
                        Capture(Runtime.Advance());
                    }
                }

                throw new InvalidOperationException("推进超过有界次数，目标 AT=" + at);
            }

            internal void Capture(BattleStep step)
            {
                if (step?.Batch != null)
                {
                    Batches.Add(step.Batch);
                }
            }

            internal List<BattleEventBatch> DamageBatches(int targetId)
            {
                return Batches.Where(batch => batch.CombatFacts.Any(fact =>
                    fact.Kind == BattleCombatFactKind.Damage && fact.TargetActorId == targetId)).ToList();
            }
        }

        private sealed class TestSpace : IBattleSpace
        {
            public long MapVersion => 1;

            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double radius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
            }

            public bool IsPointWalkable(BattlePoint point, double radius)
            {
                return point.IsFinite;
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius)
            {
                return path.All(point => point.IsFinite);
            }

            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return true;
            }
        }
    }
}
