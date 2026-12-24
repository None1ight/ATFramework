using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 内置排程策略解析器：按 BattleRules.TimelineMode 将配置标识映射到对应无状态策略单例。
    /// 调用方显式传入自定义策略时优先采用显式实例；未知内置标识抛出准备异常，避免静默回退。
    /// </summary>
    public static class BattleSchedulePolicyRegistry
    {
        /// <summary>连续空间 AT 跑条模式标识。</summary>
        public const string AtModeId = "AT";

        /// <summary>经典大回合速度序模式标识。</summary>
        public const string RoundModeId = "Round";

        /// <summary>判断配置标识是否为框架内置支持的时间线模式。</summary>
        public static bool IsBuiltInMode(string timelineMode)
        {
            return string.Equals(timelineMode, AtModeId, StringComparison.Ordinal)
                || string.Equals(timelineMode, RoundModeId, StringComparison.Ordinal);
        }

        /// <summary>
        /// 解析本场战斗应绑定的排程策略：显式传入优先，否则按冻结规则中的 TimelineMode 自动路由。
        /// </summary>
        public static IBattleSchedulePolicy Resolve(
            string timelineMode,
            IBattleSchedulePolicy explicitPolicy = null
        )
        {
            if (explicitPolicy != null)
            {
                return explicitPolicy;
            }

            if (string.IsNullOrWhiteSpace(timelineMode)
                || string.Equals(timelineMode, AtModeId, StringComparison.Ordinal))
            {
                return AtSchedulePolicy.Instance;
            }

            if (string.Equals(timelineMode, RoundModeId, StringComparison.Ordinal))
            {
                return RoundSchedulePolicy.Instance;
            }

            throw new BattlePreparationException(
                "Rules.TimelineMode: 未知内置时间线模式 '" + timelineMode + "'，仅支持 AT / Round 或显式传入自定义策略"
            );
        }
    }
}
