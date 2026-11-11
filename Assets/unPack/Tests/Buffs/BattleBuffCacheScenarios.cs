using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using ATFramework.Battle;

namespace ATFramework.Battle.Tests
{
    /// <summary>核验角色视图缓存的复用条件，以及候选、事件和周期推进中的不可变快照隔离。</summary>
    public static partial class BattleBuffScenarios
    {
        /// <summary>
        /// 无变化查询复用角色视图；预览只替换候选缓存，提交后的事件和旧快照保持各自的观察值。
        /// </summary>
        public static void V01_CacheReusesViewsAndIsolatesPreviewAndCommit()
        {
            var rig = Create(Array.Empty<BattleBuffDefinition>(), new[] { Ability("cache-hit", Direct(7)) });
            var original = rig.Snapshot;
            var originalActor = original.GetActor(3);
            var originalFingerprint = Fingerprint(original);
            Require(ReferenceEquals(originalActor, rig.Actor(3)), "无变化查询复用同一不可变角色视图");

            var intent = rig.Intent("cache-hit", 3);
            var preview = rig.Runtime.Evaluate(intent);
            Require(preview.IsValid && preview.Candidate?.IsAvailable == true, "伤害预览应提供完整候选");
            var predicted = preview.Candidate.Snapshot.GetActor(3);
            Equal(993, predicted.Hp, "候选视图包含实际伤害");
            Require(!ReferenceEquals(originalActor, predicted), "候选变化替换自己的视图引用");
            Require(ReferenceEquals(originalActor, rig.Actor(3)), "预览未替换权威角色缓存");
            Equal(originalFingerprint, Fingerprint(rig.Snapshot), "预览保留全部权威事实");

            var submitted = rig.Runtime.Submit(intent);
            Require(submitted.Accepted, "同一意图实际提交应接纳: " + submitted.Message);
            var damage = submitted.Step.Batch.Events.Select(item => item.Payload).Single(payload =>
                payload.Kind == BattleEventKind.DamageApplied && payload.TargetActorId == 3);
            var committed = rig.Actor(3);
            Require(ReferenceEquals(originalActor, damage.Before), "伤害前视图复用未变化的权威观察值");
            Require(ReferenceEquals(damage.After, committed), "伤害后无后续变化时复用事件视图");
            Equal(Fingerprint(predicted), Fingerprint(committed), "候选和提交的完整角色视图一致");
            Equal(originalFingerprint, Fingerprint(original), "提交未改写已发布的旧全场快照");
        }

        /// <summary>
        /// Refresh 保留实例和层来源，只更新公共到期及修订；旧视图和旧层始终保持施加时的内容。
        /// </summary>
        public static void V02_CacheRefreshReplacesViewAndPreservesOldLayers()
        {
            var rig = PolicyRig(BattleBuffStackPolicy.Refresh);
            rig.Use("apply", 3);
            var before = rig.Actor(3);
            var oldBuff = before.Buffs.Single();
            var beforeFingerprint = Fingerprint(before);
            Require(ReferenceEquals(before, rig.Actor(3)), "初次施加后无变化查询命中缓存");

            rig.Use("apply", 3);
            var refreshed = rig.Actor(3);
            var currentBuff = refreshed.Buffs.Single();
            Require(!ReferenceEquals(before, refreshed), "刷新到期和修订后必须重建角色视图");
            Equal(oldBuff.InstanceId, currentBuff.InstanceId, "Refresh 保留实例标识");
            Equal(oldBuff.AppliedAt, currentBuff.AppliedAt, "Refresh 保留首次施加 AT");
            Equal(oldBuff.NextTickAt, currentBuff.NextTickAt, "Refresh 保留旧下跳排程");
            Equal(oldBuff.RemainingTicks, currentBuff.RemainingTicks, "Refresh 不补回周期次数");
            Equal<long?>(20, oldBuff.ExpiresAt, "旧视图保留首次到期 AT");
            Equal<long?>(21, currentBuff.ExpiresAt, "第二次施加把到期刷新到 AT21");
            Require(currentBuff.ExpiryGeneration > oldBuff.ExpiryGeneration, "刷新推进到期代际");
            Require(refreshed.AttributeRevision > before.AttributeRevision, "刷新推进特性修订");
            Require(ReferenceEquals(oldBuff.Layers.Single(), currentBuff.Layers.Single()), "刷新共享原不可变层");
            Equal(beforeFingerprint, Fingerprint(before), "刷新没有改写旧角色及旧层");
            Require(ReferenceEquals(refreshed, rig.Actor(3)), "刷新后稳定查询复用新视图");
        }

        /// <summary>
        /// 零伤害周期只改变剩余次数和下跳，HP 与属性修订均不变，仍须使角色视图失效。
        /// </summary>
        public static void V03_CacheTickProgressInvalidatesWithoutHpOrRevisionChange()
        {
            var buff = new BattleBuffDefinition("cache-periodic", tickIntervalAt: 10, tickCount: 2,
                tickEffects: new[] { Direct(0) });
            var rig = Create(new[] { buff }, new[] { Ability("cache-periodic-apply", Apply(buff.BuffId)) });
            rig.Use("cache-periodic-apply", 3);
            var before = rig.Actor(3);
            var beforeFingerprint = Fingerprint(before);
            Equal(2, before.Buffs.Single().RemainingTicks, "施加后保留两跳");
            Equal<long?>(10, before.Buffs.Single().NextTickAt, "首次下跳在 AT10");

            rig.Until(10);
            var firstTick = rig.Actor(3);
            Require(!ReferenceEquals(before, firstTick), "仅周期进度变化也必须替换视图");
            Equal(before.Hp, firstTick.Hp, "零伤害没有 HP 变化来触发失效");
            Equal(before.AttributeRevision, firstTick.AttributeRevision, "周期不依赖属性修订失效");
            Equal(1, firstTick.Buffs.Single().RemainingTicks, "首跳消费一个周期");
            Equal<long?>(20, firstTick.Buffs.Single().NextTickAt, "首跳推进下跳到 AT20");
            var firstTickFingerprint = Fingerprint(firstTick);
            Require(ReferenceEquals(firstTick, rig.Actor(3)), "同一周期进度重复查询命中缓存");

            rig.Until(20);
            var lastTick = rig.Actor(3);
            Require(!ReferenceEquals(firstTick, lastTick), "末跳清空下跳后再次替换视图");
            Equal(before.Hp, lastTick.Hp, "末跳仍未改变 HP");
            Equal(before.AttributeRevision, lastTick.AttributeRevision, "末跳仍未改变属性修订");
            Equal(0, lastTick.Buffs.Single().RemainingTicks, "无限持续实例在末跳后保留零次数");
            Require(lastTick.Buffs.Single().NextTickAt == null, "末跳后无新周期");
            Equal(beforeFingerprint, Fingerprint(before), "周期推进未改写施加时旧快照");
            Equal(firstTickFingerprint, Fingerprint(firstTick), "末跳未改写首跳旧快照");
        }

        /// <summary>
        /// 非末次反应准入只消费 RemainingUses；以同 HP、同修订的伤害后视图隔离验证次数失效。
        /// </summary>
        public static void V04_CacheRemainingUsesInvalidatesBeforeZeroHealing()
        {
            var buff = new BattleBuffDefinition("cache-uses", BattleBuffDurationKind.EventUses, eventUses: 3,
                reactions: new[] { Rule("cache-uses-heal", BattleReactionTrigger.DamageTaken,
                    BattleReactionTarget.Self, Heal(0)) });
            var rig = Create(new[] { buff }, new[]
            {
                Ability("cache-uses-apply", Apply(buff.BuffId)),
                Ability("cache-uses-hit", Direct(1))
            });
            rig.Use("cache-uses-apply", 3);
            var before = rig.Actor(3);
            var result = rig.Use("cache-uses-hit", 3);
            var rootDamage = result.Step.Batch.Events.Select(item => item.Payload).Single(payload =>
                payload.Kind == BattleEventKind.DamageApplied && payload.TargetActorId == 3);
            var admitted = rig.Actor(3);
            Equal(3, rootDamage.After.Buffs.Single().RemainingUses, "根伤害后视图先于反应准入捕获");
            Equal(rootDamage.After.Hp, admitted.Hp, "零治疗没有后续 HP 变化来掩盖次数失效");
            Equal(rootDamage.After.AttributeRevision, admitted.AttributeRevision, "非末次准入不递增属性修订");
            Equal(2, admitted.Buffs.Single().RemainingUses, "反应准入实际消费一次事件预算");
            Require(!ReferenceEquals(rootDamage.After, admitted), "只改变 RemainingUses 也必须重建视图");
            Require(ReferenceEquals(admitted, rig.Actor(3)), "消费后稳定查询复用新视图");
            var admittedFingerprint = Fingerprint(admitted);

            rig.Use("cache-uses-hit", 3);
            Equal(1, rig.Actor(3).Buffs.Single().RemainingUses, "第二次准入继续消费同一实例");
            rig.Use("cache-uses-hit", 3);
            Require(rig.Actor(3).Buffs.Count == 0, "末次准入移除耗尽实例");
            Equal(3, before.Buffs.Single().RemainingUses, "后续消费不改写初次施加快照");
            Equal(3, rootDamage.After.Buffs.Single().RemainingUses, "后续消费不改写根事实后视图");
            Equal(admittedFingerprint, Fingerprint(admitted), "末次移除不改写非末次准入快照");
        }

        /// <summary>
        /// 旧 Status 的零伤害周期同样独立核对进度，末跳移除后仍保留旧事件观察值。
        /// </summary>
        public static void V05_CacheLegacyStatusTracksTickAndRemoval()
        {
            var rig = CacheLegacyRig();
            rig.Use("cache-legacy", 3);
            var before = rig.Actor(3);
            var beforeFingerprint = Fingerprint(before);
            Equal(2, before.Statuses.Single().RemainingTicks, "旧状态施加后有两跳");
            Equal<long?>(10, before.Statuses.Single().NextTickAt, "旧状态首次下跳在 AT10");

            rig.Until(10);
            var firstTick = rig.Actor(3);
            Require(!ReferenceEquals(before, firstTick), "旧状态周期进度使角色视图失效");
            Equal(before.Hp, firstTick.Hp, "旧状态零伤害不改变 HP");
            Equal(before.AttributeRevision, firstTick.AttributeRevision, "旧状态不使用特性修订驱动失效");
            Equal(1, firstTick.Statuses.Single().RemainingTicks, "旧状态首跳消费一个周期");
            Equal<long?>(20, firstTick.Statuses.Single().NextTickAt, "旧状态下跳推进到 AT20");
            var firstTickFingerprint = Fingerprint(firstTick);
            Require(ReferenceEquals(firstTick, rig.Actor(3)), "旧状态进度稳定时复用视图");

            rig.Until(20);
            var removed = rig.Actor(3);
            Require(!ReferenceEquals(firstTick, removed), "旧状态末跳移除使视图失效");
            Equal(0, removed.Statuses.Count, "旧状态末跳后移除实例");
            Equal(before.Hp, removed.Hp, "末跳仍没有 HP 变化");
            Equal(beforeFingerprint, Fingerprint(before), "旧状态周期没有改写施加时快照");
            Equal(firstTickFingerprint, Fingerprint(firstTick), "末跳移除没有改写首跳快照");
        }

        /// <summary>
        /// 死亡清理撤销 Buff、旧状态、能力与规则，并重算属性；死亡前快照保持所有旧来源。
        /// </summary>
        public static void V06_CacheDeathClearsFeaturesAndPreservesLivingSnapshot()
        {
            var rig = CacheLegacyRig();
            rig.Use("cache-prepare", 3);
            var before = rig.Actor(3);
            var beforeFingerprint = Fingerprint(before);
            Equal(1, before.Buffs.Count, "死亡前持有 Buff");
            Equal(1, before.Statuses.Count, "死亡前持有旧状态");
            Equal(130, before.Attributes.Attack, "死亡前 Buff 提供攻击属性");
            Require(before.Tags.Contains("cache-life") && before.Abilities.Contains("cache-gift"), "死亡前具有标签及授予技能");
            Equal(1, before.ContextRules.Count, "死亡前具有 Buff 上下文规则");

            rig.Use("cache-kill", 3);
            var dead = rig.Actor(3);
            Require(!ReferenceEquals(before, dead), "死亡后必须替换存活角色视图");
            Require(!dead.IsAlive && dead.Hp == 0 && dead.ReadyAt == null, "死亡视图清空可用排程");
            Require(dead.CastingActionId == null && !dead.IsDefending, "死亡后无吟唱或防御姿态");
            Equal(0, dead.Buffs.Count, "死亡清空 Buff");
            Equal(0, dead.Statuses.Count, "死亡清空旧状态");
            Equal(0, dead.Tags.Count, "死亡撤销 Buff 标签");
            Require(!dead.Abilities.Contains("cache-gift"), "死亡撤销 Buff 授予的技能");
            Equal(0, dead.ContextRules.Count, "死亡撤销上下文规则");
            Equal(100, dead.Attributes.Attack, "死亡后恢复基础攻击属性");
            Require(dead.AttributeRevision > before.AttributeRevision, "死亡清理推进特性修订");
            Equal(beforeFingerprint, Fingerprint(before), "死亡没有改写已发布的存活角色快照");
            Require(ReferenceEquals(dead, rig.Actor(3)), "终局重复读取复用死亡视图");
        }

        /// <summary>
        /// Fork 初始共享不可变视图，随后逐项修改本分支的 HP 与周期字段，旧视图及兄弟分支保持隔离。
        /// </summary>
        public static void V07_CacheForkSharesOnlyUnchangedImmutableViews()
        {
            var rig = CacheLegacyRig();
            rig.Use("cache-prepare", 3);
            var originalSnapshot = rig.Snapshot;
            var originalView = originalSnapshot.GetActor(3);
            var originalFingerprint = Fingerprint(originalSnapshot);
            var world = CacheReadField(rig.Runtime, "_world");
            var originalData = CacheReadField(world, "_data");
            var changedData = CacheFork(originalData);
            var siblingData = CacheFork(originalData);
            var changedActor = ((IDictionary)CacheReadField(changedData, "ActorsById"))[3];
            var siblingActor = ((IDictionary)CacheReadField(siblingData, "ActorsById"))[3];
            Require(ReferenceEquals(originalView, CacheView(changedActor)), "未变化 Fork 共享原不可变视图");
            Require(ReferenceEquals(originalView, CacheView(siblingActor)), "兄弟 Fork 也共享原不可变视图");

            CacheWriteField(changedActor, "Hp", originalView.Hp - 1);
            var hpChanged = CacheView(changedActor);
            Require(!ReferenceEquals(originalView, hpChanged), "Fork 的 HP 改变只替换本分支缓存");
            Equal(999, hpChanged.Hp, "本分支读取改变后的 HP");
            var hpChangedFingerprint = Fingerprint(hpChanged);
            var status = ((IList)CacheReadField(changedActor, "Statuses"))[0];
            CacheWriteField(status, "RemainingTicks", 1);
            var statusCountChanged = CacheView(changedActor);
            Require(!ReferenceEquals(hpChanged, statusCountChanged), "单独改变旧状态次数也使缓存失效");
            Equal(1, statusCountChanged.Statuses.Single().RemainingTicks, "Fork 读取新的旧状态次数");
            CacheWriteField(status, "NextTickAt", (long?)20);
            var statusAtChanged = CacheView(changedActor);
            Require(!ReferenceEquals(statusCountChanged, statusAtChanged), "单独改变旧状态下跳也使缓存失效");
            Equal<long?>(20, statusAtChanged.Statuses.Single().NextTickAt, "Fork 读取新的旧状态下跳");

            var features = CacheReadField(changedActor, "Features");
            var buff = ((IList)CacheReadField(features, "Buffs"))[0];
            CacheWriteField(buff, "RemainingTicks", 1);
            var buffCountChanged = CacheView(changedActor);
            Require(!ReferenceEquals(statusAtChanged, buffCountChanged), "单独改变 Buff 次数也使缓存失效");
            Equal(1, buffCountChanged.Buffs.Single().RemainingTicks, "Fork 读取新的 Buff 次数");
            CacheWriteField(buff, "NextTickAt", (long?)20);
            var buffAtChanged = CacheView(changedActor);
            Require(!ReferenceEquals(buffCountChanged, buffAtChanged), "单独改变 Buff 下跳也使缓存失效");
            Equal<long?>(20, buffAtChanged.Buffs.Single().NextTickAt, "Fork 读取新的 Buff 下跳");
            Equal(originalView.AttributeRevision, buffAtChanged.AttributeRevision, "进度隔离不依赖属性修订变化");

            Require(ReferenceEquals(originalView, CacheView(siblingActor)), "本分支变化不替换兄弟缓存");
            Require(ReferenceEquals(originalView, rig.Actor(3)), "本分支变化不替换权威缓存");
            Equal(2, CacheView(siblingActor).Statuses.Single().RemainingTicks, "兄弟 Fork 保留旧状态次数");
            Equal(2, CacheView(siblingActor).Buffs.Single().RemainingTicks, "兄弟 Fork 保留 Buff 次数");
            Equal(hpChangedFingerprint, Fingerprint(hpChanged), "进度变化没有改写本分支较早发布的视图");
            Equal(originalFingerprint, Fingerprint(rig.Snapshot), "Fork 的全部变化未污染权威状态");
        }

        /// <summary>
        /// 属性修订覆盖 Buff 的属性、标签、授予技能和上下文规则；释放永久贡献也必须撤销对应投影。
        /// </summary>
        public static void V08_CacheFeatureRevisionTracksGrantedViewsAndSourceRelease()
        {
            var contextRule = new BattleContextRule("cache-rule", 15000, abilityId: "cache-gift");
            var buff = new BattleBuffDefinition("cache-grant", modifiers: new[] { Flat(BattleAttributeId.Attack, 30) },
                tags: new[] { "cache-grant" }, grantedAbilities: new[] { "cache-gift" }, contextRules: new[] { contextRule });
            var rig = Create(new[] { buff }, new[]
            {
                Ability("cache-grant-apply", Apply(buff.BuffId)),
                Ability("cache-grant-remove", Effect(new BattleRemoveBuffSpec(buff.BuffId))),
                Ability("cache-gift", Direct(0))
            }, excludedAbility: "cache-gift");
            var before = rig.Actor(3);
            Require(!before.Abilities.Contains("cache-gift"), "基础授权不含 Buff 授予技能");

            rig.Use("cache-grant-apply", 3);
            var granted = rig.Actor(3);
            Equal(130, granted.Attributes.Attack, "Buff 来源使属性视图失效并重算");
            Require(granted.Tags.Contains("cache-grant"), "新视图包含 Buff 标签");
            Require(granted.Abilities.Contains("cache-gift"), "新视图包含 Buff 授予技能");
            Require(ReferenceEquals(contextRule, granted.ContextRules.Single()), "新视图包含冻结上下文规则");
            Require(granted.AttributeRevision > before.AttributeRevision, "来源增加推进属性修订");
            var grantedFingerprint = Fingerprint(granted);

            rig.Use("cache-grant-remove", 3);
            var removed = rig.Actor(3);
            Equal(before.Attributes.Attack, removed.Attributes.Attack, "来源移除恢复基础属性");
            Equal(Fingerprint(before.Tags), Fingerprint(removed.Tags), "来源移除恢复基础标签");
            Equal(Fingerprint(before.Abilities), Fingerprint(removed.Abilities), "来源移除恢复基础授权");
            Equal(0, removed.ContextRules.Count, "来源移除撤销上下文规则");
            Require(removed.AttributeRevision > granted.AttributeRevision, "来源移除再次推进属性修订");
            Equal(grantedFingerprint, Fingerprint(granted), "移除没有改写完整授予视图");

            var sourceRig = Create(Array.Empty<BattleBuffDefinition>(), new[]
            {
                Ability("cache-source-release", Effect(new BattleReleaseSourceSpec("cache-source"))),
                Ability("cache-gift", Direct(0))
            }, contributions: new[]
            {
                Contribution(3, "cache-source", modifiers: new[] { Flat(BattleAttributeId.Attack, 15) },
                    tags: new[] { "cache-source" }, contextRules: new[] { contextRule })
            });
            var sourced = sourceRig.Actor(3);
            var sourcedFingerprint = Fingerprint(sourced);
            Equal(115, sourced.Attributes.Attack, "初始贡献参与属性缓存");
            sourceRig.Use("cache-source-release", 3);
            var released = sourceRig.Actor(3);
            Require(!ReferenceEquals(sourced, released), "释放贡献必须替换完整角色缓存");
            Equal(100, released.Attributes.Attack, "释放贡献撤销攻击修饰");
            Require(!released.Tags.Contains("cache-source"), "释放贡献撤销标签");
            Equal(0, released.ContextRules.Count, "释放贡献撤销上下文规则");
            Require(released.AttributeRevision > sourced.AttributeRevision, "释放贡献推进属性修订");
            Equal(sourcedFingerprint, Fingerprint(sourced), "释放贡献没有改写此前发布的视图");
        }

        /// <summary>
        /// 建立兼有旧状态与 Buff 周期的双角色夹具，保持零伤害周期以单独观察进度字段。
        /// </summary>
        private static Rig CacheLegacyRig()
        {
            var legacy = new BattleStatusDefinition("cache-legacy-state", "缓存旧状态", 10, 2, new[] { Direct(0) });
            var buff = new BattleBuffDefinition("cache-life", tickIntervalAt: 10, tickCount: 2,
                modifiers: new[] { Flat(BattleAttributeId.Attack, 30) }, tags: new[] { "cache-life" },
                grantedAbilities: new[] { "cache-gift" }, tickEffects: new[] { Direct(0) },
                contextRules: new[] { new BattleContextRule("cache-life-rule", 15000, abilityId: "cache-gift") });
            var abilities = new[]
            {
                Ability("cache-legacy", Effect(new BattleApplyStatusSpec(legacy.StatusId))),
                Ability("cache-prepare", new[] { Apply(buff.BuffId), Effect(new BattleApplyStatusSpec(legacy.StatusId)) }),
                Ability("cache-kill", Direct(1000)),
                Ability("cache-gift", Direct(0)),
                new BattleAbilityDefinition(BattleAbilityIds.Wait, "等待",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(1), Array.Empty<BattleEffectDefinition>())
            };
            var grants = abilities.Select(ability => ability.AbilityId).Where(id => id != "cache-gift").ToArray();
            var actors = new[]
            {
                new ActorDefinition(1, "缓存来源", BattleTeam.Player, 1000, 100, 100, 100, 0, 0, 100, 10, 100, abilities: grants),
                new ActorDefinition(3, "缓存目标", BattleTeam.Enemy, 1000, 100, 100, 100, 0, 0, 100, 10, 100, abilities: grants)
            };
            var states = new[]
            {
                new ActorInitialState(1, new BattlePoint(2, 0), 1000, 100, readyAt: 0),
                new ActorInitialState(3, new BattlePoint(6, 0), 1000, 100, readyAt: 10000)
            };
            var definition = new BattleDefinition(actors, version: "cache-view-tests", rules: new BattleRules(waitRecovery: 1),
                abilities: abilities, statuses: new[] { legacy }, features: new BattleFeatureSet(new BattleBuffCatalog(new[] { buff })));
            return new Rig(BattleRuntime.Create(new BattleInitialSnapshot(definition, states), new TestSpace()));
        }

        /// <summary>只在独立测试中反射读取既有内部字段，避免给生产程序集添加缓存可写接口。</summary>
        private static object CacheReadField(object target, string fieldName)
        {
            return CacheStateField(target, fieldName).GetValue(target);
        }

        /// <summary>只修改测试专用 Fork 的字段，以分别验证不伴随其他数值变化的缓存失效维度。</summary>
        private static void CacheWriteField(object target, string fieldName, object value)
        {
            CacheStateField(target, fieldName).SetValue(target, value);
        }

        /// <summary>解析既有内部状态字段；生产布局变化时以明确断言提示测试维护位置。</summary>
        private static FieldInfo CacheStateField(object target, string fieldName)
        {
            Require(target != null, "缓存测试目标不可为空: " + fieldName);
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Require(field != null, "缓存测试字段必须存在: " + fieldName);
            return field;
        }

        /// <summary>调用真实 WorldData.Fork，沿用生产的角色、状态和特性复制实现。</summary>
        private static object CacheFork(object data)
        {
            var method = data.GetType().GetMethod("Fork", BindingFlags.Instance | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            Require(method != null, "缓存测试必须调用既有 Fork 入口");
            return method.Invoke(data, null);
        }

        /// <summary>通过生产角色组件读取指定 Fork 的完整视图，使 Unity 独立测试程序集也能核验内部缓存。</summary>
        private static ActorViewSnapshot CacheView(object actor)
        {
            var componentType = typeof(BattleRuntime).Assembly.GetType("ATFramework.Battle.BattleActorComponent", true);
            var component = Activator.CreateInstance(componentType, true);
            var method = componentType.GetMethod("View", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { actor.GetType() }, null);
            Require(method != null, "缓存测试必须调用真实角色视图入口");
            return (ActorViewSnapshot)method.Invoke(component, new[] { actor });
        }
    }
}
