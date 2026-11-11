using System;
using System.Globalization;

namespace ATFramework.Battle
{
    /// <summary>来源身份的入口种类；合并身份与伤害施加者、贡献句柄分别保存。</summary>
    public enum BattleSourceKind
    {
        /// <summary>由战斗角色及稳定技能标识共同确定的技能来源。</summary>
        Ability,

        /// <summary>由持有者、绑定来源句柄和规则标识共同确定的反应来源。</summary>
        Reaction,

        /// <summary>由持久角色标识和遗物实例标识共同确定的遗物来源。</summary>
        Relic,

        /// <summary>由调用方显式稳定 token 确定的环境来源。</summary>
        Environment
    }

    /// <summary>
    /// 不可变的结构化来源身份，用于 Buff 合并、归属与稳定排序。
    /// 种类和长度前缀共同组成键，避免技能、遗物实例及环境 token 意外共享层池。
    /// </summary>
    public sealed class BattleSourceIdentity : IEquatable<BattleSourceIdentity>
    {
        /// <summary>来源入口种类，也是稳定键的一部分。</summary>
        public BattleSourceKind Kind
        {
            get;
        }

        /// <summary>使用固定文化数字与长度前缀编码的稳定键，比较时采用序号字符串规则。</summary>
        public string Key
        {
            get;
        }

        /// <summary>校验持有者与内容标识，并按种类及各段长度构造无歧义键。</summary>
        private BattleSourceIdentity(BattleSourceKind kind, string owner, string identity)
        {
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(identity))
            {
                throw new ArgumentException("来源身份必须包含明确的持有者和稳定标识");
            }

            Kind = kind;
            Key = ((int)kind).ToString(CultureInfo.InvariantCulture) + ":"
                + owner.Length.ToString(CultureInfo.InvariantCulture) + ":" + owner
                + identity.Length.ToString(CultureInfo.InvariantCulture) + ":" + identity;
        }

        /// <summary>为正战斗角色标识与稳定技能标识建立来源，不以技能显示名识别。</summary>
        public static BattleSourceIdentity Ability(int actorId, string abilityId)
        {
            RequireActor(actorId);
            return new BattleSourceIdentity(
                BattleSourceKind.Ability,
                actorId.ToString(CultureInfo.InvariantCulture),
                abilityId);
        }

        /// <summary>
        /// 为反应持有者、绑定来源句柄和稳定规则标识建立来源。
        /// 不同绑定来源即使引用同一规则，也不会因此合并到同一来源身份。
        /// </summary>
        public static BattleSourceIdentity Reaction(int ownerActorId, string bindingSourceHandle, string ruleId)
        {
            RequireActor(ownerActorId);
            if (string.IsNullOrWhiteSpace(bindingSourceHandle))
            {
                throw new ArgumentException("反应来源必须包含绑定来源句柄", nameof(bindingSourceHandle));
            }

            var owner = ownerActorId.ToString(CultureInfo.InvariantCulture) + ":"
                + bindingSourceHandle.Length.ToString(CultureInfo.InvariantCulture) + ":" + bindingSourceHandle;
            return new BattleSourceIdentity(BattleSourceKind.Reaction, owner, ruleId);
        }

        /// <summary>以持久角色和遗物实例建立来源；等级变化不参与此身份。</summary>
        public static BattleSourceIdentity Relic(string persistentActorId, string relicInstanceId)
        {
            return new BattleSourceIdentity(BattleSourceKind.Relic, persistentActorId, relicInstanceId);
        }

        /// <summary>以调用方提供的稳定非空 token 建立环境来源。</summary>
        public static BattleSourceIdentity Environment(string token)
        {
            return new BattleSourceIdentity(BattleSourceKind.Environment, "environment", token);
        }

        /// <summary>按稳定键的序号字符串相等性比较来源；空对象不相等。</summary>
        public bool Equals(BattleSourceIdentity other)
        {
            return other != null && string.Equals(Key, other.Key, StringComparison.Ordinal);
        }

        /// <summary>仅将同类型且稳定键相同的对象判为同一来源。</summary>
        public override bool Equals(object other)
        {
            return Equals(other as BattleSourceIdentity);
        }

        /// <summary>提供进程内集合查找哈希，不能用作稳定来源标识或随机种子。</summary>
        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Key);
        }

        /// <summary>返回包含种类与长度前缀的稳定来源键。</summary>
        public override string ToString()
        {
            return Key;
        }

        /// <summary>拒绝零或负的战斗角色标识，防止构造无持有者的角色来源。</summary>
        private static void RequireActor(int actorId)
        {
            if (actorId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(actorId));
            }
        }
    }
}
