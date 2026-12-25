using System;

namespace ATFramework.Battle.Content
{
    /// <summary>
    /// 战斗全局规则预设目录：将原先混在 BattleRules Excel 表中的程序级熔断上限与全局制式参数收口到纯 C# 代码预设，
    /// 避免在策划数值表里暴露未接通的内核护栏字段。
    /// </summary>
    public static class BattleRulesPresets
    {
        /// <summary>默认连续空间 AT 跑条制规则预设标识。</summary>
        public const string DemoAtRulesId = "demo.rules";

        /// <summary>经典大回合速度序规则预设标识。</summary>
        public const string DemoRoundRulesId = "demo.rules.round";

        /// <summary>AT 跑条制默认冻结规则（初始就绪 100、走位 10 AT/m、防御减伤除数 2）。</summary>
        public static BattleRules AtDefault { get; } = new BattleRules(
            initialReadyBase: 100,
            movementAtPerMetre: 10,
            defenseDamageDivisor: 2,
            timelineMode: BattleSchedulePolicyRegistry.AtModeId
        );

        /// <summary>经典大回合制默认冻结规则（走位不消耗回合 AT、防御减伤除数 2）。</summary>
        public static BattleRules RoundDefault { get; } = new BattleRules(
            initialReadyBase: 100,
            movementAtPerMetre: 0,
            defenseDamageDivisor: 2,
            timelineMode: BattleSchedulePolicyRegistry.RoundModeId
        );

        /// <summary>按规则预设标识或内置时间线模式尝试解析对应的冻结 BattleRules。</summary>
        public static bool TryResolve(string rulesId, out BattleRules rules)
        {
            if (string.Equals(rulesId, DemoAtRulesId, StringComparison.Ordinal)
                || string.Equals(rulesId, BattleSchedulePolicyRegistry.AtModeId, StringComparison.Ordinal))
            {
                rules = AtDefault;
                return true;
            }

            if (string.Equals(rulesId, DemoRoundRulesId, StringComparison.Ordinal)
                || string.Equals(rulesId, BattleSchedulePolicyRegistry.RoundModeId, StringComparison.Ordinal))
            {
                rules = RoundDefault;
                return true;
            }

            rules = null;
            return false;
        }

        /// <summary>按规则预设标识解析冻结 BattleRules；未知标识抛出异常。</summary>
        public static BattleRules Resolve(string rulesId)
        {
            if (TryResolve(rulesId, out var rules))
            {
                return rules;
            }

            throw new InvalidOperationException("未知战斗规则预设：" + rulesId);
        }
    }
}
