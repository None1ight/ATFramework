using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>不依赖空间服务的定义校验；Demo 准备和核心创建共用同一入口。</summary>
    public static class BattleDefinitionValidator
    {
        /// <summary>校验失败抛出带字段路径的准备异常；成功不会改写定义。</summary>
        public static void Validate(BattleDefinition definition, BattleEffectRegistry effects = null)
        {
            Check(definition != null, "Definition", "不能为空");
            Check(!string.IsNullOrWhiteSpace(definition.Version), "Definition.Version", "不能为空");
            var rules = definition.Rules;
            Check(rules != null, "Rules", "不能为空");
            ValidateAt(rules.InitialReadyBase, "Rules.InitialReadyBase");
            Check(FiniteNonnegative(rules.MovementAtPerMetre), "Rules.MovementAtPerMetre", "必须为有限非负数");
            Check(rules.DefenseDamageDivisor > 0, "Rules.DefenseDamageDivisor", "必须大于零");
            if (definition.UsesLegacyAbilityCatalog)
            {
                BattleLegacyCompatibility.ValidateRules(rules);
            }

            var ids = new HashSet<int>();
            var teams = new HashSet<BattleTeam>();
            for (var index = 0; index < definition.Actors.Count; index++)
            {
                var actor = definition.Actors[index];
                var path = "Actors[" + index + "]";
                Check(actor != null, path, "不能为空");
                Check(actor.ActorId > 0 && ids.Add(actor.ActorId), path + ".ActorId", "必须为正且唯一");
                Check(Enum.IsDefined(typeof(BattleTeam), actor.Team), path + ".Team", "未知阵营");
                Check(Enum.IsDefined(typeof(BattleAiStrategy), actor.AiStrategy), path + ".AiStrategy", "未知策略");
                Check(actor.MaxHp > 0, path + ".MaxHp", "必须大于零");
                Check(actor.MaxEp >= 0, path + ".MaxEp", "必须非负");
                Check(actor.Attack >= 0, path + ".Attack", "必须非负");
                Check(actor.MagicAttack >= 0, path + ".MagicAttack", "必须非负");
                Check(actor.Defense >= 0, path + ".Defense", "必须非负");
                Check(actor.MagicDefense >= 0, path + ".MagicDefense", "必须非负");
                Check(actor.Speed > 0, path + ".Speed", "必须大于零");
                ValidateDistance(actor.MovementBudget, path + ".MovementBudget");
                ValidateDistance(actor.AttackRange, path + ".AttackRange");
                ValidateDistance(actor.Radius, path + ".Radius");
                Check(actor.Radius > 0, path + ".Radius", "必须大于零");
                var movementAt = Math.Ceiling(actor.MovementBudget * rules.MovementAtPerMetre);
                Check(
                    FiniteNonnegative(
                        movementAt
                    ) && movementAt < (double)(long.MaxValue / BattleRuleConstants.SpeedReference),
                    path + ".MovementBudget",
                    "与 Rules.MovementAtPerMetre 组合后的移动 AT 超出可折算区间"
                );
                if (definition.UsesLegacyAbilityCatalog)
                {
                    BattleLegacyCompatibility.ValidateActor(actor, rules, movementAt, path);
                }

                teams.Add(actor.Team);
            }

            Check(teams.Contains(BattleTeam.Player) && teams.Contains(BattleTeam.Enemy), "Actors", "必须包含双方角色");
            BattleContentValidator.Validate(definition, effects ?? new BattleEffectRegistry());
        }

        private static void ValidateAt(long value, string path)
        {
            Check(value >= 0 && value <= long.MaxValue / BattleRuleConstants.SpeedReference, path, "必须非负且乘速度基准后不溢出");
        }

        private static void ValidateDistance(double value, string path)
        {
            // AI 以毫米排序，距离必须也能安全转换为其整数排序键。
            Check(
                FiniteNonnegative(value) && value * BattleRuleConstants.MillimetresPerMetre < (double)long.MaxValue,
                path,
                "必须为有限非负数且毫米换算不溢出"
            );
        }

        private static bool FiniteNonnegative(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
        }

        private static void Check(bool valid, string path, string reason)
        {
            if (!valid)
            {
                throw new BattlePreparationException(path + ": " + reason);
            }
        }
    }

    /// <summary>纯同步战斗入口；每场 World 持有稳定组件，成功事务才替换本场数据。</summary>
    public sealed class BattleRuntime
    {
        private readonly BattleWorld _world;
        private BattleRuntime(BattleWorld world)
        {
            _world = world;
        }

        public BattleInitialSnapshot InitialSnapshot => _world.Initial;
        internal IBattleSpace Space => _world.Space;

        public static BattleRuntime Create(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects = null
        )
        {
            return new BattleRuntime(BattleWorld.Create(initial, space, effects));
        }

        public BattlePreview Evaluate(BattleActionIntent intent)
        {
            return _world.Evaluate(intent);
        }

        /// <summary>只消费 Evaluate 生成的故障事实，不推进时间轴；会话必须至多交付一次。</summary>
        public BattleStep TakeFaultStep()
        {
            return _world.TakeFaultStep();
        }

        // AI 通过同一领域规划器及受限空间装饰器读取当前 World。
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries)
        {
            return _world.EvaluateForPlanning(intent, queries);
        }

        public SubmitResult Submit(BattleActionIntent intent)
        {
            return _world.Submit(intent, Space);
        }

        internal SubmitResult SubmitWithSpace(BattleActionIntent intent, IBattleSpace queries)
        {
            return _world.Submit(intent, queries);
        }

        public BattleStep Advance()
        {
            return _world.Advance();
        }

        public BattleViewSnapshot ReadSnapshot()
        {
            return _world.Read().Snapshot();
        }

        internal BattleEventBatch ReportFault(string context, Exception exception = null)
        {
            return _world.ReportFault(context, exception);
        }

        public static long SpeedAdjusted(long baseCost, int speed)
        {
            return BattleMath.SpeedAdjusted(baseCost, speed);
        }

        public static double PathLength(IReadOnlyList<BattlePoint> path)
        {
            return BattleMath.PathLength(path);
        }
    }
}
