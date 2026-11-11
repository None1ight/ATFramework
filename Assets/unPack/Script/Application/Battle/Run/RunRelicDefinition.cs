using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>一档遗物的冻结贡献；等级变化替换整档贡献，不向基础角色写数值。</summary>
    public sealed class RunRelicLevelDefinition
    {
        /// <summary>大于零的发布等级；升级只能选择目录中更高的等级。</summary>
        public int Level
        {
            get;
        }
        /// <summary>本等级的完整属性贡献；装配时统一改用遗物实例的稳定来源。</summary>
        public IReadOnlyList<BattleAttributeModifier> Modifiers
        {
            get;
        }
        /// <summary>本等级授予的标签，随整档贡献一起替换。</summary>
        public IReadOnlyList<string> Tags
        {
            get;
        }
        /// <summary>本等级授予的能力 ID，解析由战斗能力目录负责。</summary>
        public IReadOnlyList<string> GrantedAbilities
        {
            get;
        }
        /// <summary>本等级安装的反应规则；战斗内可变状态不保存在此处。</summary>
        public IReadOnlyList<BattleReactionRule> Reactions
        {
            get;
        }
        /// <summary>本等级安装的上下文规则，战斗启动时交给核心装配。</summary>
        public IReadOnlyList<BattleContextRule> ContextRules
        {
            get;
        }

        /// <summary>复制各类贡献集合；空集合参数表示该等级没有对应贡献。</summary>
        public RunRelicLevelDefinition(
            int level,
            IEnumerable<BattleAttributeModifier> modifiers = null,
            IEnumerable<string> tags = null,
            IEnumerable<string> grantedAbilities = null,
            IEnumerable<BattleReactionRule> reactions = null,
            IEnumerable<BattleContextRule> contextRules = null)
        {
            if (level <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(level));
            }

            Level = level;
            Modifiers = RunFrozen.Copy(modifiers);
            Tags = RunFrozen.Copy(tags);
            GrantedAbilities = RunFrozen.Copy(grantedAbilities);
            Reactions = RunFrozen.Copy(reactions);
            ContextRules = RunFrozen.Copy(contextRules);
        }
    }

    /// <summary>按稳定 ID 保存全部已发布等级；构造后不再查询表或接收目录更新。</summary>
    public sealed class RunRelicDefinition
    {
        /// <summary>冻结目录中的遗物定义 ID，与持有的实例 ID 分离。</summary>
        public string RelicId
        {
            get;
        }
        /// <summary>按等级递增排列的完整定义，构造后不随原始列表变化。</summary>
        public IReadOnlyList<RunRelicLevelDefinition> Levels
        {
            get;
        }

        /// <summary>冻结至少一个等级，重复等级或空元素在发布目录前拒绝。</summary>
        public RunRelicDefinition(string relicId, IEnumerable<RunRelicLevelDefinition> levels)
        {
            RunFrozen.RequireId(relicId, nameof(relicId));
            RelicId = relicId;
            var ordered = new List<RunRelicLevelDefinition>(RunFrozen.Copy(levels));
            ordered.Sort((left, right) => left.Level.CompareTo(right.Level));
            var previous = 0;
            foreach (var level in ordered)
            {
                if (level.Level == previous)
                {
                    throw new ArgumentException("遗物等级重复", nameof(levels));
                }

                previous = level.Level;
            }

            if (ordered.Count == 0)
            {
                throw new ArgumentException("遗物必须至少定义一个等级", nameof(levels));
            }

            Levels = new ReadOnlyCollection<RunRelicLevelDefinition>(ordered);
        }

        /// <summary>读取精确等级；缺失时抛出异常，不隐式选取邻近等级。</summary>
        public RunRelicLevelDefinition GetLevel(int level)
        {
            foreach (var definition in Levels)
            {
                if (definition.Level == level)
                {
                    return definition;
                }
            }

            throw new KeyNotFoundException("Relic level " + RelicId + "/" + level);
        }

        /// <summary>供成长命令在准备候选前验证目标等级是否已发布。</summary>
        internal bool HasLevel(int level)
        {
            foreach (var definition in Levels)
            {
                if (definition.Level == level)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Run 内的持久遗物实例；来源身份跨等级和遭遇保持不变。</summary>
    public sealed class RunRelicInstance
    {
        /// <summary>本 Run 内唯一的遗物实例 ID；升级沿用该身份。</summary>
        public string InstanceId
        {
            get;
        }
        /// <summary>持有者的持久身份，不依赖任一场战斗的 ActorId。</summary>
        public string PersistentActorId
        {
            get;
        }
        /// <summary>授予时捕获的不可变遗物定义。</summary>
        public RunRelicDefinition Definition
        {
            get;
        }
        /// <summary>当前发布等级；升级以新实例快照替换旧快照。</summary>
        public int Level
        {
            get;
        }
        /// <summary>由持有者和实例 ID 构成的来源，跨场次和等级保持不变。</summary>
        public BattleSourceIdentity Source
        {
            get;
        }

        /// <summary>仅由已校验成长命令构造，并确认目标等级存在。</summary>
        internal RunRelicInstance(
            string instanceId,
            string persistentActorId,
            RunRelicDefinition definition,
            int level)
        {
            InstanceId = instanceId;
            PersistentActorId = persistentActorId;
            Definition = definition;
            Level = level;
            Source = BattleSourceIdentity.Relic(persistentActorId, instanceId);
            definition.GetLevel(level);
        }

        /// <summary>将当前整档贡献映射到本场编号；只改来源，不自行计算属性。</summary>
        internal BattleActorContribution Assemble(int actorId)
        {
            var definition = Definition.GetLevel(Level);
            var modifiers = new List<BattleAttributeModifier>(definition.Modifiers.Count);
            foreach (var modifier in definition.Modifiers)
            {
                modifiers.Add(modifier.WithSource(Source.Key));
            }

            return new BattleActorContribution(
                actorId, Source, Source.Key, modifiers, definition.Tags,
                definition.GrantedAbilities, definition.Reactions, definition.ContextRules);
        }
    }

    /// <summary>Run 定义的集合复制与稳定身份校验，隔离适配器的可变输入。</summary>
    internal static class RunFrozen
    {
        /// <summary>创建只读副本并拒绝空元素；传空集合参数时返回空副本。</summary>
        internal static IReadOnlyList<T> Copy<T>(IEnumerable<T> values)
        {
            var copied = values == null ? new List<T>() : new List<T>(values);
            foreach (var value in copied)
            {
                if (value == null)
                {
                    throw new ArgumentException("冻结集合不能包含空元素", nameof(values));
                }
            }

            return new ReadOnlyCollection<T>(copied);
        }

        /// <summary>拒绝空白身份；保留原文，以序数比较和核心来源编码处理身份。</summary>
        internal static void RequireId(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("必须提供稳定身份", parameter);
            }
        }
    }
}
