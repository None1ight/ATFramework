using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace ATFramework.Battle
{
    /// <summary>对 C09 默认整数边界的显式收紧；不允许放宽系统合法范围。</summary>
    public sealed class BattleAttributeLimit
    {
        /// <summary>约束的整数属性。</summary>
        public BattleAttributeId Attribute { get; }
        /// <summary>包含在内的输出下界。</summary>
        public int Minimum { get; }
        /// <summary>包含在内的输出上界。</summary>
        public int Maximum { get; }

        /// <summary>校验并冻结整数属性的玩法范围。</summary>
        public BattleAttributeLimit(BattleAttributeId attribute, int minimum, int maximum)
        {
            if (BattleAttributeSchema.IsMetres(attribute)
                || minimum < BattleAttributeSchema.Minimum(attribute)
                || maximum > BattleAttributeSchema.Maximum(attribute)
                || minimum > maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(attribute), "玩法边界必须收紧默认整数范围");
            }

            Attribute = attribute;
            Minimum = minimum;
            Maximum = maximum;
        }
    }

    /// <summary>一条本角色的潜在实时依赖；目标读取来源，坐标指向该派生定义。</summary>
    public sealed class BattleAttributeDependency
    {
        /// <summary>依赖其他属性的目标。</summary>
        public BattleAttributeId Attribute { get; }
        /// <summary>被读取的有效整数属性。</summary>
        public BattleAttributeId SourceAttribute { get; }
        /// <summary>声明这条依赖的稳定定义 ID。</summary>
        public string DefinitionId { get; }
        /// <summary>完整内容坐标。</summary>
        public BattleAttributeCoordinate Coordinate { get; }

        /// <summary>从不可变修饰复制一条内容依赖。</summary>
        internal BattleAttributeDependency(BattleAttributeModifier modifier)
        {
            Attribute = modifier.Attribute;
            SourceAttribute = modifier.SourceAttribute;
            DefinitionId = modifier.DefinitionId;
            Coordinate = modifier.Coordinate;
        }
    }

    /// <summary>准备阶段发现完整目录依赖环；包含环上的每条定义和原始字段坐标。</summary>
    public sealed class BattleAttributeDependencyException : ArgumentException
    {
        /// <summary>稳定错误分类，供内容适配器转换为准备错误。</summary>
        public string Code => "AttributeDependencyCycle";
        /// <summary>依次构成闭环的边，不包含与环无关的 DFS 前缀。</summary>
        public IReadOnlyList<BattleAttributeDependency> Cycle { get; }

        /// <summary>冻结闭环证据，不保存可写的遍历栈。</summary>
        internal BattleAttributeDependencyException(IEnumerable<BattleAttributeDependency> cycle)
            : this(new List<BattleAttributeDependency>(cycle))
        {
        }

        /// <summary>使用私有列表形成消息和只读环路，禁止外部修改证据。</summary>
        private BattleAttributeDependencyException(List<BattleAttributeDependency> cycle)
            : base(DescribeCycle(cycle))
        {
            Cycle = new ReadOnlyCollection<BattleAttributeDependency>(cycle);
        }

        /// <summary>形成“属性 → 定义／字段 → 属性”的完整可定位诊断。</summary>
        private static string DescribeCycle(IReadOnlyList<BattleAttributeDependency> cycle)
        {
            var builder = new StringBuilder("AttributeDependencyCycle: ");
            builder.Append(cycle[0].Attribute);
            foreach (var dependency in cycle)
            {
                builder.Append(" → ");
                builder.Append(dependency.DefinitionId);
                builder.Append(" (");
                builder.Append(dependency.Coordinate);
                builder.Append(") → ");
                builder.Append(dependency.SourceAttribute);
            }

            return builder.ToString();
        }
    }

    /// <summary>
    /// 冻结目录级保守 DAG。Create 检查所有潜在实时依赖，互斥内容也纳入；
    /// 拓扑顺序、边身份和失效闭包只在准备时构造，候选求值可共享这个不可变目录。
    /// </summary>
    public sealed class BattleAttributeCatalog
    {
        /// <summary>逐个整数属性的冻结下限。</summary>
        private readonly int[] minimums;
        /// <summary>逐个整数属性的冻结上限。</summary>
        private readonly int[] maximums;
        /// <summary>已声明的实时依赖身份，仅作成员检查，不使用哈希枚举决定顺序。</summary>
        private readonly HashSet<DependencyIdentity> identities;
        /// <summary>每个属性变化后按拓扑顺序失效的属性闭包。</summary>
        private readonly IReadOnlyList<BattleAttributeId>[] affectedAttributes;

        /// <summary>无派生边的默认目录，不需要每个角色重复构造。</summary>
        public static BattleAttributeCatalog Empty { get; } = Create(Array.Empty<BattleAttributeModifier>());
        /// <summary>来源先于目标的固定求值顺序。</summary>
        public IReadOnlyList<BattleAttributeId> TopologicalOrder { get; }
        /// <summary>按稳定定义顺序保存的全部潜在依赖，含可追溯坐标。</summary>
        public IReadOnlyList<BattleAttributeDependency> Dependencies { get; }

        /// <summary>接管准备阶段创建的私有数组和列表，构造固定身份集合与失效闭包。</summary>
        private BattleAttributeCatalog(
            List<BattleAttributeDependency> dependencies,
            List<BattleAttributeId> order,
            int[] minimums,
            int[] maximums)
        {
            Dependencies = dependencies.AsReadOnly();
            TopologicalOrder = order.AsReadOnly();
            this.minimums = minimums;
            this.maximums = maximums;
            identities = new HashSet<DependencyIdentity>();
            foreach (var dependency in dependencies)
            {
                identities.Add(new DependencyIdentity(
                    dependency.Attribute, dependency.SourceAttribute, dependency.DefinitionId));
            }

            affectedAttributes = BuildAffectedAttributes(dependencies, order);
        }

        /// <summary>
        /// 在开局准备时一次校验全目录。allPotentialModifiers 必须包含互斥、暂未激活内容的派生项。
        /// 活动来源的重绑不改变定义依赖身份，因此 WithSource 不需要重新排序整张图。
        /// </summary>
        public static BattleAttributeCatalog Create(
            IEnumerable<BattleAttributeModifier> allPotentialModifiers,
            IEnumerable<BattleAttributeLimit> limits = null)
        {
            if (allPotentialModifiers == null)
            {
                throw new ArgumentNullException(nameof(allPotentialModifiers));
            }

            var modifiers = new List<BattleAttributeModifier>();
            foreach (var modifier in allPotentialModifiers)
            {
                if (modifier == null)
                {
                    throw new ArgumentException("目录修饰不能包含 null", nameof(allPotentialModifiers));
                }

                modifiers.Add(modifier);
            }

            modifiers.Sort(BattleAttributeModifier.StableComparer);
            var dependencies = new List<BattleAttributeDependency>();
            var outgoing = new List<BattleAttributeDependency>[BattleAttributeSchema.IntegerCount];
            for (var index = 0; index < outgoing.Length; index++)
            {
                outgoing[index] = new List<BattleAttributeDependency>();
            }

            foreach (var modifier in modifiers)
            {
                if (modifier.IsDerived)
                {
                    var dependency = new BattleAttributeDependency(modifier);
                    dependencies.Add(dependency);
                    outgoing[(int)dependency.Attribute].Add(dependency);
                }
            }

            var states = new byte[BattleAttributeSchema.IntegerCount];
            var path = new List<BattleAttributeDependency>();
            var order = new List<BattleAttributeId>();
            for (var index = 0; index < outgoing.Length; index++)
            {
                Visit((BattleAttributeId)index, outgoing, states, path, order);
            }

            var minimums = new int[BattleAttributeSchema.IntegerCount];
            var maximums = new int[BattleAttributeSchema.IntegerCount];
            for (var index = 0; index < minimums.Length; index++)
            {
                minimums[index] = BattleAttributeSchema.Minimum((BattleAttributeId)index);
                maximums[index] = BattleAttributeSchema.Maximum((BattleAttributeId)index);
            }

            ApplyLimits(limits, minimums, maximums);
            return new BattleAttributeCatalog(dependencies, order, minimums, maximums);
        }

        /// <summary>取得一个整数属性变化后需要失效的本角色属性，包含自身且按拓扑顺序返回。</summary>
        public IReadOnlyList<BattleAttributeId> GetAffectedAttributes(BattleAttributeId changed)
        {
            BattleAttributeSchema.Validate(changed);
            return affectedAttributes[(int)changed];
        }

        /// <summary>检查活动派生项是否已在冻结目录声明；来源实例可在本场自由重绑。</summary>
        internal bool Contains(BattleAttributeModifier modifier)
        {
            return identities.Contains(new DependencyIdentity(
                modifier.Attribute, modifier.SourceAttribute, modifier.DefinitionId));
        }

        /// <summary>读取已经冻结的合法下界。</summary>
        internal int Minimum(BattleAttributeId attribute)
        {
            return minimums[(int)attribute];
        }

        /// <summary>读取已经冻结的合法上界。</summary>
        internal int Maximum(BattleAttributeId attribute)
        {
            return maximums[(int)attribute];
        }

        /// <summary>在深度优先的活动栈上找闭环，完成后将来源先写入拓扑顺序。</summary>
        private static void Visit(
            BattleAttributeId attribute,
            List<BattleAttributeDependency>[] outgoing,
            byte[] states,
            List<BattleAttributeDependency> path,
            List<BattleAttributeId> order)
        {
            var index = (int)attribute;
            if (states[index] == 2)
            {
                return;
            }

            states[index] = 1;
            foreach (var dependency in outgoing[index])
            {
                path.Add(dependency);
                if (states[(int)dependency.SourceAttribute] == 1)
                {
                    var cycleStart = path.FindIndex(edge => edge.Attribute == dependency.SourceAttribute);
                    throw new BattleAttributeDependencyException(path.GetRange(cycleStart, path.Count - cycleStart));
                }

                if (states[(int)dependency.SourceAttribute] == 0)
                {
                    Visit(dependency.SourceAttribute, outgoing, states, path, order);
                }

                path.RemoveAt(path.Count - 1);
            }

            states[index] = 2;
            order.Add(attribute);
        }

        /// <summary>只接受每个整数属性的一条范围声明，避免目录输入顺序改变规则。</summary>
        private static void ApplyLimits(
            IEnumerable<BattleAttributeLimit> limits,
            int[] minimums,
            int[] maximums)
        {
            if (limits == null)
            {
                return;
            }

            var seen = new bool[BattleAttributeSchema.IntegerCount];
            foreach (var limit in limits)
            {
                if (limit == null || seen[(int)limit.Attribute])
                {
                    throw new ArgumentException("属性范围不得为空或重复", nameof(limits));
                }

                seen[(int)limit.Attribute] = true;
                minimums[(int)limit.Attribute] = limit.Minimum;
                maximums[(int)limit.Attribute] = limit.Maximum;
            }
        }

        /// <summary>准备阶段预先计算失效闭包；米制属性只会使自身失效。</summary>
        private static IReadOnlyList<BattleAttributeId>[] BuildAffectedAttributes(
            IReadOnlyList<BattleAttributeDependency> dependencies,
            IReadOnlyList<BattleAttributeId> order)
        {
            var result = new IReadOnlyList<BattleAttributeId>[BattleAttributeSchema.AttributeCount];
            for (var changed = 0; changed < result.Length; changed++)
            {
                var affected = new bool[BattleAttributeSchema.AttributeCount];
                affected[changed] = true;
                foreach (var attribute in order)
                {
                    foreach (var dependency in dependencies)
                    {
                        if (dependency.Attribute == attribute && affected[(int)dependency.SourceAttribute])
                        {
                            affected[(int)attribute] = true;
                        }
                    }
                }

                var attributes = new List<BattleAttributeId>();
                foreach (var attribute in order)
                {
                    if (affected[(int)attribute])
                    {
                        attributes.Add(attribute);
                    }
                }

                if (changed >= BattleAttributeSchema.IntegerCount)
                {
                    attributes.Add((BattleAttributeId)changed);
                }

                result[changed] = attributes.AsReadOnly();
            }

            return result;
        }

        /// <summary>冻结图的边身份只包含定义与属性，不包含本场来源、对象引用或随机 HashCode。</summary>
        private readonly struct DependencyIdentity : IEquatable<DependencyIdentity>
        {
            /// <summary>依赖的目标属性。</summary>
            private readonly BattleAttributeId attribute;
            /// <summary>被读取的本角色来源属性。</summary>
            private readonly BattleAttributeId source;
            /// <summary>声明该边的冻结定义身份。</summary>
            private readonly string definitionId;

            /// <summary>边身份不包含可在运行时重绑的来源实例。</summary>
            internal DependencyIdentity(BattleAttributeId attribute, BattleAttributeId source, string definitionId)
            {
                this.attribute = attribute;
                this.source = source;
                this.definitionId = definitionId;
            }

            /// <summary>按目标、来源和定义身份判断已声明边。</summary>
            public bool Equals(DependencyIdentity other)
            {
                return attribute == other.attribute && source == other.source
                    && StringComparer.Ordinal.Equals(definitionId, other.definitionId);
            }

            /// <summary>为集合提供相同的值比较语义。</summary>
            public override bool Equals(object other)
            {
                return other is DependencyIdentity identity && Equals(identity);
            }

            /// <summary>只用于集合成员查找，不参与稳定排序、随机播种或持久摘要。</summary>
            public override int GetHashCode()
            {
                return unchecked(((int)attribute * 397 ^ (int)source) * 397
                    ^ StringComparer.Ordinal.GetHashCode(definitionId));
            }
        }
    }
}
