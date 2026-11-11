using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 不可变的角色基础属性或有效属性快照；同一实例可跨候选安全共享。
    /// 不保存当前资源、碰撞半径、来源对象或可写缓存。
    /// </summary>
    public sealed class BattleAttributeValues
    {
        /// <summary>仅由构造器持有的整数值副本，从不向调用者暴露数组。</summary>
        private readonly int[] integers;

        /// <summary>生命上限。</summary>
        public int MaxHp => integers[(int)BattleAttributeId.MaxHp];
        /// <summary>能量上限。</summary>
        public int MaxEp => integers[(int)BattleAttributeId.MaxEp];
        /// <summary>物理攻击。</summary>
        public int Attack => integers[(int)BattleAttributeId.Attack];
        /// <summary>魔法攻击。</summary>
        public int MagicAttack => integers[(int)BattleAttributeId.MagicAttack];
        /// <summary>物理防御。</summary>
        public int Defense => integers[(int)BattleAttributeId.Defense];
        /// <summary>魔法防御。</summary>
        public int MagicDefense => integers[(int)BattleAttributeId.MagicDefense];
        /// <summary>后续排程读取的有效速度。</summary>
        public int Speed => integers[(int)BattleAttributeId.Speed];
        /// <summary>暴击概率，单位 BP。</summary>
        public int CritRate => integers[(int)BattleAttributeId.CritRate];
        /// <summary>暴击倍率，单位 BP。</summary>
        public int CritMultiplier => integers[(int)BattleAttributeId.CritMultiplier];
        /// <summary>一次行动允许的移动路径长度，单位米。</summary>
        public double MovementBudget { get; }
        /// <summary>普通攻击射程，单位米。</summary>
        public double AttackRange { get; }

        /// <summary>按属性 ID 读取整数；读取米制属性时明确拒绝隐式单位换算。</summary>
        public int this[BattleAttributeId attribute]
        {
            get
            {
                if (BattleAttributeSchema.IsMetres(attribute))
                {
                    throw new ArgumentException("米制属性请使用 GetMetres", nameof(attribute));
                }

                return integers[(int)attribute];
            }
        }

        /// <summary>冻结并校验基础值；未配置暴击时使用 0 BP 概率与 15000 BP 倍率。</summary>
        public BattleAttributeValues(
            int maxHp,
            int maxEp,
            int attack,
            int magicAttack,
            int defense,
            int magicDefense,
            int speed,
            double movementBudget,
            double attackRange,
            int critRate = 0,
            int critMultiplier = 15000)
        {
            integers = new[] { maxHp, maxEp, attack, magicAttack, defense, magicDefense, speed, critRate, critMultiplier };
            for (var index = 0; index < integers.Length; index++)
            {
                var attribute = (BattleAttributeId)index;
                if (integers[index] < BattleAttributeSchema.Minimum(attribute)
                    || integers[index] > BattleAttributeSchema.Maximum(attribute))
                {
                    throw new ArgumentOutOfRangeException(nameof(attribute), attribute + " 基础值不在合法范围");
                }
            }

            BattleAttributeSchema.ValidateMetres(movementBudget, nameof(movementBudget), false);
            BattleAttributeSchema.ValidateMetres(attackRange, nameof(attackRange), false);
            MovementBudget = movementBudget;
            AttackRange = attackRange;
        }

        /// <summary>从既有角色定义复制数值，不改写旧定义，也不读取时钟或外部配置。</summary>
        public static BattleAttributeValues FromActorDefinition(ActorDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            return new BattleAttributeValues(
                definition.MaxHp,
                definition.MaxEp,
                definition.Attack,
                definition.MagicAttack,
                definition.Defense,
                definition.MagicDefense,
                definition.Speed,
                definition.MovementBudget,
                definition.AttackRange);
        }

        /// <summary>提供内容适配器使用的简短构造入口，语义与 FromActorDefinition 完全相同。</summary>
        public static BattleAttributeValues FromDefinition(ActorDefinition definition)
        {
            return FromActorDefinition(definition);
        }

        /// <summary>按米制单位读取预算或射程；整数属性不会隐式转换为米。</summary>
        public double GetMetres(BattleAttributeId attribute)
        {
            if (!BattleAttributeSchema.IsMetres(attribute))
            {
                throw new ArgumentException("整数属性请使用整数索引器", nameof(attribute));
            }

            return attribute == BattleAttributeId.MovementBudget ? MovementBudget : AttackRange;
        }
    }
}
