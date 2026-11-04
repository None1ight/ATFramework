using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    public static class BattleAbilityIds
    {
        public const string Attack = "attack", Defend = "defend", Wait = "wait", Fireball = "fireball";
        internal static string FromLegacy(BattleCommandKind command)
        {
            switch (command)
            {
                case BattleCommandKind.Attack: return Attack;
                case BattleCommandKind.Defend: return Defend;
                case BattleCommandKind.Wait: return Wait;
                case BattleCommandKind.Fireball: return Fireball;
                default: return null;
            }
        }
        internal static BattleCommandKind Legacy(string id)
        {
            switch (id)
            {
                case Attack: return BattleCommandKind.Attack;
                case Defend: return BattleCommandKind.Defend;
                case Wait: return BattleCommandKind.Wait;
                case Fireball: return BattleCommandKind.Fireball;
                default: return BattleCommandKind.UseAbility;
            }
        }
    }

    public enum BattleTargetKind { Self, SingleActor, GroundCircle }
    [Flags] public enum BattleTargetRelation { None = 0, Self = 1, Ally = 2, Enemy = 4 }

    /// <summary>Ally 不含自身；普通攻击的射程显式引用角色属性。</summary>
    public sealed class BattleTargetingDefinition
    {
        public BattleTargetKind Kind { get; }
        public BattleTargetRelation Relations { get; }
        public double Range { get; }
        public double Radius { get; }
        public bool UseActorAttackRange { get; }
        public bool RequiresLineOfSight { get; }
        public bool RequireWalkableGround { get; }
        public BattleTargetingDefinition(BattleTargetKind kind, BattleTargetRelation relations = BattleTargetRelation.Enemy,
            double range = 0, double radius = 0, bool useActorAttackRange = false,
            bool requiresLineOfSight = true, bool requireWalkableGround = true)
        {
            Kind = kind; Relations = relations; Range = range; Radius = radius;
            UseActorAttackRange = useActorAttackRange; RequiresLineOfSight = requiresLineOfSight;
            RequireWalkableGround = requireWalkableGround;
        }
        public double RangeFor(ActorDefinition actor) => UseActorAttackRange ? actor.AttackRange : Range;

        /// <summary>
        /// 仅判断身份和阵营关系：同一 ActorId 为 Self，同队其他角色为 Ally。
        /// 存活、目标形状、射程和视线由调用方继续校验，不属于关系掩码。
        /// </summary>
        public bool AllowsTarget(ActorDefinition source, ActorDefinition target)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));
            var relation = source.ActorId == target.ActorId ? BattleTargetRelation.Self :
                source.Team == target.Team ? BattleTargetRelation.Ally : BattleTargetRelation.Enemy;
            return (Relations & relation) != 0;
        }
    }

    public sealed class BattleTimingDefinition
    {
        public long RecoveryAt { get; }
        public long CastAt { get; }
        public bool IsDelayed { get; }
        public BattleTimingDefinition(long recoveryAt, long castAt = 0, bool delayed = false)
        { RecoveryAt = recoveryAt; CastAt = castAt; IsDelayed = delayed || castAt > 0; }
    }

    /// <summary>配置只保存有限标量与稳定 ID；扩展处理器不能把可写对象藏入定义。</summary>
    public sealed class BattleEffectDefinition
    {
        public string EffectId { get; }
        public int Amount { get; }
        public int Numerator { get; }
        public int Denominator { get; }
        public string StatusId { get; }
        public int Stacks { get; }
        public BattleEffectDefinition(string effectId, int amount = 0, int numerator = 1, int denominator = 1,
            string statusId = null, int stacks = 1)
        { EffectId = effectId; Amount = amount; Numerator = numerator; Denominator = denominator; StatusId = statusId; Stacks = stacks; }
        public static BattleEffectDefinition PhysicalDamage(int amount = 0, int numerator = 1, int denominator = 1) =>
            new BattleEffectDefinition(BattleEffectIds.PhysicalDamage, amount, numerator, denominator);
        public static BattleEffectDefinition MagicDamage(int amount = 0, int numerator = 1, int denominator = 1) =>
            new BattleEffectDefinition(BattleEffectIds.MagicDamage, amount, numerator, denominator);
        public static BattleEffectDefinition DirectDamage(int amount) => new BattleEffectDefinition(BattleEffectIds.DirectDamage, amount);
        public static BattleEffectDefinition Heal(int amount) => new BattleEffectDefinition(BattleEffectIds.Heal, amount);
        public static BattleEffectDefinition Defend() => new BattleEffectDefinition(BattleEffectIds.Defend);
        public static BattleEffectDefinition ApplyStatus(string statusId, int stacks = 1) =>
            new BattleEffectDefinition(BattleEffectIds.ApplyStatus, statusId: statusId, stacks: stacks);
    }

    public sealed class BattleAbilityDefinition
    {
        public string AbilityId { get; }
        public string DisplayName { get; }
        public BattleTargetingDefinition Targeting { get; }
        public BattleTimingDefinition Timing { get; }
        public IReadOnlyList<BattleEffectDefinition> Effects { get; }
        public int EpCost { get; }
        public string PresentationKey { get; }
        public BattleAbilityDefinition(string abilityId, string displayName, BattleTargetingDefinition targeting,
            BattleTimingDefinition timing, IEnumerable<BattleEffectDefinition> effects, int epCost = 0, string presentationKey = null)
        {
            AbilityId = abilityId; DisplayName = displayName ?? ""; Targeting = targeting; Timing = timing;
            Effects = Frozen.Copy(effects); EpCost = epCost; PresentationKey = presentationKey ?? abilityId;
        }
    }

    /// <summary>有限周期状态，按 AT 调度；每次施加创建独立实例，不隐含刷新或合并规则。</summary>
    public sealed class BattleStatusDefinition
    {
        public string StatusId { get; }
        public string DisplayName { get; }
        public long IntervalAt { get; }
        public int TickCount { get; }
        public int MaxStacks { get; }
        public IReadOnlyList<BattleEffectDefinition> TickEffects { get; }
        public BattleStatusDefinition(string statusId, string displayName, long intervalAt, int tickCount,
            IEnumerable<BattleEffectDefinition> tickEffects, int maxStacks = 1)
        {
            StatusId = statusId; DisplayName = displayName ?? ""; IntervalAt = intervalAt;
            TickCount = tickCount; MaxStacks = maxStacks; TickEffects = Frozen.Copy(tickEffects);
        }
    }

    public sealed class BattleStatusSnapshot
    {
        public long InstanceId { get; }
        public string StatusId { get; }
        public int SourceActorId { get; }
        public int TargetActorId { get; }
        public int Stacks { get; }
        public long AppliedAt { get; }
        public long? NextTickAt { get; }
        public long ExpiresAt { get; }
        public int RemainingTicks { get; }
        internal BattleStatusSnapshot(long instanceId, string statusId, int sourceActorId, int targetActorId,
            int stacks, long appliedAt, long? nextTickAt, long expiresAt, int remainingTicks)
        {
            InstanceId = instanceId; StatusId = statusId; SourceActorId = sourceActorId; TargetActorId = targetActorId;
            Stacks = stacks; AppliedAt = appliedAt; NextTickAt = nextTickAt; ExpiresAt = expiresAt; RemainingTicks = remainingTicks;
        }
    }

    /// <summary>旧四指令仅在此转换为内容定义，运行时统一执行效果。</summary>
    public static class BattleBuiltInAbilities
    {
        public static IReadOnlyList<BattleAbilityDefinition> Create(BattleRules rules = null)
        {
            rules = rules ?? new BattleRules();
            var self = new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self);
            return Frozen.Copy(new[]
            {
                new BattleAbilityDefinition(BattleAbilityIds.Attack, "攻击",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, useActorAttackRange: true),
                    new BattleTimingDefinition(rules.AttackRecovery), new[] { BattleEffectDefinition.PhysicalDamage() }),
                new BattleAbilityDefinition(BattleAbilityIds.Defend, "防御", self,
                    new BattleTimingDefinition(rules.DefendRecovery), new[] { BattleEffectDefinition.Defend() }),
                new BattleAbilityDefinition(BattleAbilityIds.Wait, "待机", self,
                    new BattleTimingDefinition(rules.WaitRecovery), Array.Empty<BattleEffectDefinition>()),
                new BattleAbilityDefinition(BattleAbilityIds.Fireball, "火球",
                    new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: rules.FireballRange, radius: rules.FireballRadius),
                    new BattleTimingDefinition(rules.FireballRecovery, rules.FireballCast, true),
                    new[] { BattleEffectDefinition.MagicDamage(rules.FireballBaseDamage, rules.FireballMagicNumerator, rules.FireballMagicDenominator) }, rules.FireballEp)
            });
        }
    }

    public static class BattleEffectIds
    {
        public const string PhysicalDamage = "physical-damage", MagicDamage = "magic-damage", DirectDamage = "direct-damage",
            Heal = "heal", Defend = "defend", ApplyStatus = "apply-status";
    }

    /// <summary>扩展只读入参。返回受控效果，不能获得 ActorState 或状态写接口。</summary>
    public sealed class BattleEffectContext
    {
        public ActorViewSnapshot Source { get; }
        public ActorViewSnapshot Target { get; }
        public BattleRules Rules { get; }
        public string AbilityId { get; }
        public long At { get; }
        public BattleStatusSnapshot Status { get; }
        internal BattleEffectContext(ActorViewSnapshot source, ActorViewSnapshot target, BattleRules rules,
            string abilityId, long at, BattleStatusSnapshot status = null)
        { Source = source; Target = target; Rules = rules; AbilityId = abilityId; At = at; Status = status; }
    }

    public abstract class BattleEffectOutcome
    {
        public int TargetActorId { get; }
        protected BattleEffectOutcome(int targetActorId) { TargetActorId = targetActorId; }
    }
    public sealed class BattleDamageOutcome : BattleEffectOutcome
    {
        public int Amount { get; }
        public BattleDamageOutcome(int targetActorId, int amount) : base(targetActorId) { Amount = amount; }
    }
    public sealed class BattleHealOutcome : BattleEffectOutcome
    {
        public int Amount { get; }
        public BattleHealOutcome(int targetActorId, int amount) : base(targetActorId) { Amount = amount; }
    }
    public sealed class BattleDefenseOutcome : BattleEffectOutcome
    {
        public bool Defending { get; }
        public BattleDefenseOutcome(int targetActorId, bool defending = true) : base(targetActorId) { Defending = defending; }
    }
    public sealed class BattleApplyStatusOutcome : BattleEffectOutcome
    {
        public string StatusId { get; }
        public int Stacks { get; }
        public BattleApplyStatusOutcome(int targetActorId, string statusId, int stacks = 1) : base(targetActorId)
        { StatusId = statusId; Stacks = stacks; }
    }

    public interface IBattleEffectHandler
    {
        string EffectId { get; }
        /// <summary>准备阶段校验自定义标量 schema，非法时抛出 BattlePreparationException。</summary>
        void Validate(BattleEffectDefinition effect);
        /// <summary>必须无状态且无副作用；结果必须指向当前 context.Target。</summary>
        IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect);
    }

    /// <summary>构造时复制并冻结映射；不存在开战后注册入口，重试复用同一处理器集合。</summary>
    public sealed class BattleEffectRegistry
    {
        private readonly Dictionary<string, IBattleEffectHandler> _handlers = new Dictionary<string, IBattleEffectHandler>(StringComparer.Ordinal);
        public BattleEffectRegistry(IEnumerable<IBattleEffectHandler> handlers = null, bool includeBuiltIns = true)
        {
            if (includeBuiltIns)
                foreach (var id in new[] { BattleEffectIds.PhysicalDamage, BattleEffectIds.MagicDamage, BattleEffectIds.DirectDamage,
                    BattleEffectIds.Heal, BattleEffectIds.Defend, BattleEffectIds.ApplyStatus }) Add(new StandardHandler(id));
            if (handlers != null) foreach (var handler in handlers) Add(handler);
        }
        private void Add(IBattleEffectHandler handler)
        {
            if (handler == null || !BattleContentValidator.ValidId(handler.EffectId) || _handlers.ContainsKey(handler.EffectId))
                throw new BattlePreparationException("EffectRegistry: 处理器 ID 非法或重复");
            _handlers.Add(handler.EffectId, handler);
        }
        public BattleEffectRegistry Freeze() => this;
        public bool Contains(string effectId) => effectId != null && _handlers.ContainsKey(effectId);
        internal IBattleEffectHandler Get(string effectId)
        {
            if (effectId == null || !_handlers.TryGetValue(effectId, out var handler))
                throw new BattlePreparationException("Effects[" + effectId + "]: 缺少处理器");
            return handler;
        }

        private sealed class StandardHandler : IBattleEffectHandler
        {
            public string EffectId { get; }
            internal StandardHandler(string id) { EffectId = id; }
            public void Validate(BattleEffectDefinition effect)
            {
                if (effect.Amount < 0 || effect.Numerator < 0 || effect.Denominator <= 0 || effect.Stacks <= 0)
                    throw new BattlePreparationException("Effects[" + EffectId + "]: 数量和倍率 schema 非法");
                if (EffectId == BattleEffectIds.ApplyStatus && !BattleContentValidator.ValidId(effect.StatusId))
                    throw new BattlePreparationException("Effects.apply-status.StatusId: 非法 ID");
            }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
            {
                var id = context.Target.ActorId; var stacks = context.Status?.Stacks ?? 1;
                BattleEffectOutcome outcome;
                if (EffectId == BattleEffectIds.ApplyStatus) outcome = new BattleApplyStatusOutcome(id, effect.StatusId, effect.Stacks);
                else if (EffectId == BattleEffectIds.Defend) outcome = new BattleDefenseOutcome(id);
                else if (EffectId == BattleEffectIds.Heal) outcome = new BattleHealOutcome(id, checked(effect.Amount * stacks));
                else
                {
                    long raw;
                    if (EffectId == BattleEffectIds.PhysicalDamage)
                        raw = Math.Max(1L, checked((long)effect.Amount + (long)context.Source.Definition.Attack * effect.Numerator / effect.Denominator - context.Target.Definition.Defense));
                    else if (EffectId == BattleEffectIds.MagicDamage)
                        raw = Math.Max(1L, checked((long)effect.Amount + (long)context.Source.Definition.MagicAttack * effect.Numerator / effect.Denominator - context.Target.Definition.MagicDefense));
                    else raw = effect.Amount;
                    raw = checked(raw * stacks);
                    if (context.Target.IsDefending && EffectId != BattleEffectIds.DirectDamage)
                        raw = Math.Max(1L, checked(raw + context.Rules.DefenseDamageDivisor - 1) / context.Rules.DefenseDamageDivisor);
                    outcome = new BattleDamageOutcome(id, checked((int)raw));
                }
                return Frozen.Copy(new[] { outcome });
            }
        }
    }

    internal static class BattleContentValidator
    {
        internal const int MaxEffectsPerDefinition = 32, MaxOutcomesPerStep = 256, MaxStatusesPerActor = 32, MaxStatusTicks = 10000;
        internal static bool ValidId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 96) return false;
            foreach (var c in id) if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')) return false;
            return true;
        }
        internal static void Validate(BattleDefinition definition, BattleEffectRegistry registry)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ability in definition.Abilities)
            {
                Check(ability != null && ValidId(ability.AbilityId) && ids.Add(ability.AbilityId), "Abilities: ID 非法或重复");
                Check(ability.Targeting != null && ability.Timing != null, "Abilities[" + ability.AbilityId + "]: 缺少目标或时间定义");
                var target = ability.Targeting; var timing = ability.Timing;
                Check(Enum.IsDefined(typeof(BattleTargetKind), target.Kind) && target.Relations != BattleTargetRelation.None &&
                    (target.Relations & ~(BattleTargetRelation.Self | BattleTargetRelation.Ally | BattleTargetRelation.Enemy)) == 0,
                    "Abilities[" + ability.AbilityId + "].Targeting: 非法目标类型或关系");
                Check(target.Kind != BattleTargetKind.Self || (target.Relations & BattleTargetRelation.Self) != 0,
                    "Abilities[" + ability.AbilityId + "].Targeting: Self 必须允许自身");
                Check(FiniteDistance(target.Range) && FiniteDistance(target.Radius), "Abilities[" + ability.AbilityId + "].Targeting: 非法射程或半径");
                Check(timing.RecoveryAt >= 0 && timing.CastAt >= 0 && timing.RecoveryAt <= long.MaxValue / BattleRuleConstants.SpeedReference &&
                    timing.CastAt <= long.MaxValue / BattleRuleConstants.SpeedReference && ability.EpCost >= 0,
                    "Abilities[" + ability.AbilityId + "].Timing/EpCost: 非法代价");
                ValidateEffects(ability.Effects, definition, registry, "Abilities[" + ability.AbilityId + "]");
            }
            var statusIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var status in definition.Statuses)
            {
                Check(status != null && ValidId(status.StatusId) && statusIds.Add(status.StatusId), "Statuses: ID 非法或重复");
                Check(status.IntervalAt > 0 && status.TickCount > 0 && status.TickCount <= MaxStatusTicks && status.MaxStacks > 0,
                    "Statuses[" + status.StatusId + "]: 周期、次数或层数非法");
                try { _ = checked(status.IntervalAt * status.TickCount); }
                catch (OverflowException) { throw new BattlePreparationException("Statuses[" + status.StatusId + "]: 到期 AT 溢出"); }
                ValidateEffects(status.TickEffects, definition, registry, "Statuses[" + status.StatusId + "]");
                for (var actorIndex = 0; actorIndex < definition.Actors.Count; actorIndex++)
                    foreach (var effect in status.TickEffects)
                        ValidateMaximumAmount(effect, definition.Actors[actorIndex], status.MaxStacks,
                            "Statuses[" + status.StatusId + "].TickEffects[" + effect.EffectId + "]", "Actors[" + actorIndex + "]");
            }
            // 仅支持有限周期工作，不允许状态再次施加状态而形成无界工作链。
            foreach (var status in definition.Statuses)
                foreach (var effect in status.TickEffects)
                    Check(effect.EffectId != BattleEffectIds.ApplyStatus, "Statuses[" + status.StatusId + "]: 周期效果不能再次施加状态");
            for (var actorIndex = 0; actorIndex < definition.Actors.Count; actorIndex++)
            {
                var actor = definition.Actors[actorIndex];
                // 与基础属性校验保持相同的数组下标路径，ActorId 不是配置集合下标。
                var actorPath = "Actors[" + actorIndex + "]";
                var granted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in actor.Abilities)
                {
                    Check(id != null && ids.Contains(id) && granted.Add(id), actorPath + ".Abilities: 技能缺失或重复");
                    var ability = definition.GetAbility(id);
                    var movement = (long)Math.Ceiling(actor.MovementBudget * definition.Rules.MovementAtPerMetre);
                    try
                    {
                        var recovery = BattleRuntime.SpeedAdjusted(checked(ability.Timing.RecoveryAt + movement), actor.Speed);
                        var cast = ability.Timing.IsDelayed ? BattleRuntime.SpeedAdjusted(ability.Timing.CastAt, actor.Speed) : 0;
                        _ = checked(recovery + cast);
                        foreach (var effect in ability.Effects)
                            ValidateMaximumAmount(effect, actor, 1,
                                "Abilities[" + ability.AbilityId + "].Effects[" + effect.EffectId + "]", actorPath);
                    }
                    catch (OverflowException) { throw new BattlePreparationException(actorPath + ".Abilities[" + ability.AbilityId + "]: 组合 AT 溢出"); }
                }
            }
        }
        private static void ValidateEffects(IReadOnlyList<BattleEffectDefinition> effects, BattleDefinition definition,
            BattleEffectRegistry registry, string path)
        {
            Check(effects.Count <= MaxEffectsPerDefinition, path + ".Effects: 超出有界效果数量");
            foreach (var effect in effects)
            {
                Check(effect != null && ValidId(effect.EffectId), path + ".Effects: 非法效果 ID");
                try { registry.Get(effect.EffectId).Validate(effect); }
                catch (BattlePreparationException) { throw; }
                catch (Exception exception) { throw new BattlePreparationException(path + ".Effects[" + effect.EffectId + "]: schema 校验失败: " + exception.Message); }
                if (effect.EffectId == BattleEffectIds.ApplyStatus)
                {
                    BattleStatusDefinition found = null;
                    foreach (var status in definition.Statuses) if (status != null && status.StatusId == effect.StatusId) found = status;
                    Check(found != null && effect.Stacks <= found.MaxStacks, path + ".Effects: 状态缺失或层数超限");
                }
            }
        }
        private static void ValidateMaximumAmount(BattleEffectDefinition effect, ActorDefinition source, int stacks,
            string effectPath, string actorPath)
        {
            if (effect.EffectId != BattleEffectIds.PhysicalDamage && effect.EffectId != BattleEffectIds.MagicDamage &&
                effect.EffectId != BattleEffectIds.DirectDamage && effect.EffectId != BattleEffectIds.Heal) return;
            var path = effect.EffectId == BattleEffectIds.MagicDamage ? actorPath + ".MagicAttack / " + effectPath :
                effect.EffectId == BattleEffectIds.PhysicalDamage ? actorPath + ".Attack / " + effectPath : effectPath;
            try
            {
                long maximum = effect.Amount;
                if (effect.EffectId == BattleEffectIds.MagicDamage) maximum = checked(maximum + (long)source.MagicAttack * effect.Numerator / effect.Denominator);
                if (effect.EffectId == BattleEffectIds.PhysicalDamage) maximum = checked(maximum + (long)source.Attack * effect.Numerator / effect.Denominator);
                if (effect.EffectId == BattleEffectIds.MagicDamage || effect.EffectId == BattleEffectIds.PhysicalDamage) maximum = Math.Max(1, maximum);
                Check(checked(maximum * stacks) <= int.MaxValue, path + ": 效果数量乘层数后溢出");
            }
            catch (OverflowException) { throw new BattlePreparationException(path + ": 效果数量乘层数后溢出"); }
        }
        private static bool FiniteDistance(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value * BattleRuleConstants.MillimetresPerMetre < long.MaxValue;
        private static void Check(bool condition, string diagnostic) { if (!condition) throw new BattlePreparationException(diagnostic); }
    }
}
