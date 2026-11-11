namespace ATFramework.Battle
{
    /// <summary>可修饰的有效属性；当前 HP、EP 和静态碰撞半径不属于此目录。</summary>
    public enum BattleAttributeId
    {
        /// <summary>生命上限，至少为 1。</summary>
        MaxHp,
        /// <summary>能量上限，至少为 0。</summary>
        MaxEp,
        /// <summary>物理攻击。</summary>
        Attack,
        /// <summary>魔法攻击。</summary>
        MagicAttack,
        /// <summary>物理防御。</summary>
        Defense,
        /// <summary>魔法防御。</summary>
        MagicDefense,
        /// <summary>创建后续排程时读取的速度，至少为 1。</summary>
        Speed,
        /// <summary>暴击概率，单位 BP，范围为 0 至 10000。</summary>
        CritRate,
        /// <summary>暴击倍率，单位 BP，至少为 10000。</summary>
        CritMultiplier,
        /// <summary>一次行动的移动预算，单位米。</summary>
        MovementBudget,
        /// <summary>普通攻击射程，单位米。</summary>
        AttackRange
    }

    /// <summary>属性乘区；派生项只作为 Flat 贡献进入计算。</summary>
    public enum BattleModifierOperation
    {
        /// <summary>同单位常量或显式派生平加。</summary>
        Flat,
        /// <summary>相对于 10000 BP 基准累加的比率。</summary>
        AddRateBp,
        /// <summary>独立非负 BP 倍率。</summary>
        MultiplyBp,
        /// <summary>按优先级及稳定来源顺序选出的覆盖值。</summary>
        Override
    }
}
