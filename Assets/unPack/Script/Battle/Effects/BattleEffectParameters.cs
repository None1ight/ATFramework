using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle
{
    /// <summary>
    /// 宿主（技能、Buff 施加/周期、反应规则）持有的不可变效果数值参数包。
    /// 效果 Spec 只表达纯行为与可选参数键，具体数值由宿主统一声明并在执行时经 BattleEffectContext.Parameters 注入。
    /// </summary>
    public sealed class BattleEffectParameters
    {
        /// <summary>缩放基点基准值：10000 表示 100%（1.0 倍）。</summary>
        public const int DefaultScaleBp = 10000;

        /// <summary>空的只读扩展参数字典，避免无扩展槽宿主产生额外分配。</summary>
        private static readonly IReadOnlyDictionary<string, long> EmptyExtra =
            new ReadOnlyDictionary<string, long>(new Dictionary<string, long>(0, StringComparer.Ordinal));

        /// <summary>共享的空参数包实例：BaseValue = 0，ScaleBp = 10000，Stacks = 1，无扩展槽。</summary>
        public static BattleEffectParameters Empty
        {
            get;
        } = new BattleEffectParameters();

        /// <summary>主固定数值（如直伤、治疗量、火球基础伤害、反伤固定值）。</summary>
        public int BaseValue
        {
            get;
        }

        /// <summary>主属性或事件缩放万分比（10000 = 100%，例如 12000 表示 120%，5000 表示 50%）。</summary>
        public int ScaleBp
        {
            get;
        }

        /// <summary>主施加层数（默认 1）。</summary>
        public int Stacks
        {
            get;
        }

        /// <summary>多效果宿主的可选命名参数槽（例如 heal=20、buff2Stacks=2），只读不可变。</summary>
        public IReadOnlyDictionary<string, long> Extra
        {
            get;
        }

        /// <summary>是否为完全默认空参数包，用于兼容旧标量效果定义的回退判定。</summary>
        internal bool IsDefault
        {
            get;
        }

        /// <summary>
        /// 构造不可变宿主数值参数包并深拷贝扩展参数槽；具体非负/上界合法性由准备阶段结合效果 Spec 统一校验。
        /// </summary>
        public BattleEffectParameters(
            int baseValue = 0,
            int scaleBp = DefaultScaleBp,
            int stacks = 1,
            IEnumerable<KeyValuePair<string, long>> extra = null
        )
        {
            BaseValue = baseValue;
            ScaleBp = scaleBp;
            Stacks = stacks;

            if (extra != null)
            {
                var copy = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var pair in extra)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                    {
                        throw new BattlePreparationException("BattleEffectParameters.Extra: 命名参数键不能为空");
                    }

                    copy[pair.Key] = pair.Value;
                }

                Extra = copy.Count == 0 ? EmptyExtra : new ReadOnlyDictionary<string, long>(copy);
            }
            else
            {
                Extra = EmptyExtra;
            }

            IsDefault = BaseValue == 0 && ScaleBp == DefaultScaleBp && Stacks == 1 && Extra.Count == 0;
        }

        /// <summary>
        /// 读取固定基础值；若指定了非空命名键则从 Extra 解析并校验 Int32 范围，否则返回主 BaseValue。
        /// </summary>
        public int ResolveBaseValue(string valueKey = null)
        {
            if (string.IsNullOrEmpty(valueKey))
            {
                return BaseValue;
            }

            if (!Extra.TryGetValue(valueKey, out var raw))
            {
                throw new BattlePreparationException("BattleEffectParameters: 缺少所需数值参数键 '" + valueKey + "'");
            }

            return checked((int)raw);
        }

        /// <summary>
        /// 读取缩放万分比；若指定了非空命名键则从 Extra 解析并校验 Int32 范围，否则返回主 ScaleBp。
        /// </summary>
        public int ResolveScaleBp(string scaleKey = null)
        {
            if (string.IsNullOrEmpty(scaleKey))
            {
                return ScaleBp;
            }

            if (!Extra.TryGetValue(scaleKey, out var raw))
            {
                throw new BattlePreparationException("BattleEffectParameters: 缺少所需倍率参数键 '" + scaleKey + "'");
            }

            return checked((int)raw);
        }

        /// <summary>
        /// 读取施加层数；若指定了非空命名键则从 Extra 解析并校验 Int32 范围，否则返回主 Stacks。
        /// </summary>
        public int ResolveStacks(string stacksKey = null)
        {
            if (string.IsNullOrEmpty(stacksKey))
            {
                return Stacks;
            }

            if (!Extra.TryGetValue(stacksKey, out var raw))
            {
                throw new BattlePreparationException("BattleEffectParameters: 缺少所需层数参数键 '" + stacksKey + "'");
            }

            return checked((int)raw);
        }

        /// <summary>检查指定命名参数键是否存在于扩展槽中。</summary>
        public bool TryGetExtra(string key, out long value)
        {
            if (string.IsNullOrEmpty(key))
            {
                value = 0;
                return false;
            }

            return Extra.TryGetValue(key, out value);
        }

        /// <summary>
        /// 将旧的分子/分母比例转换为万分比（ScaleBp，10000 = 100%）；拒绝负分子或非正分母。
        /// </summary>
        public static int ToScaleBp(int numerator, int denominator)
        {
            if (numerator < 0 || denominator <= 0)
            {
                throw new BattlePreparationException("效果缩放比例非法: " + numerator + "/" + denominator);
            }

            return checked((int)((long)numerator * DefaultScaleBp / denominator));
        }

        /// <summary>构造简洁的内联属性修饰器，避免简单 Buff / Relic 在外部表维护碎片化条目。</summary>
        public static BattleAttributeModifier InlineModifier(
            BattleAttributeId attribute,
            BattleModifierOperation operation,
            long value,
            string ownerId,
            int index = 0,
            int priority = 0
        )
        {
            var id = string.IsNullOrWhiteSpace(ownerId) ? "inline" : ownerId;
            return new BattleAttributeModifier(
                attribute,
                operation,
                value,
                id + ".inline." + index,
                id,
                priority: priority
            );
        }
    }
}
