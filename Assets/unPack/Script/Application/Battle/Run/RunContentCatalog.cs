using System;
using System.Collections.Generic;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>持久角色到本场角色编号的显式映射，允许后续遭遇更换 ActorId。</summary>
    public sealed class RunPartyActorBinding
    {
        /// <summary>Party 内唯一的持久队员身份。</summary>
        public string PersistentActorId
        {
            get;
        }
        /// <summary>本场模板的玩家编号，可与 Party 基础模板编号不同。</summary>
        public int ActorId
        {
            get;
        }

        /// <summary>建立显式映射；空白身份与非正编号在内容准备阶段拒绝。</summary>
        public RunPartyActorBinding(string persistentActorId, int actorId)
        {
            RunFrozen.RequireId(persistentActorId, nameof(persistentActorId));
            if (actorId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(actorId));
            }

            PersistentActorId = persistentActorId;
            ActorId = actorId;
        }
    }

    /// <summary>冻结遭遇布局与角色映射；玩家资源在首次入场时由 Party 捕获。</summary>
    public sealed class RunEncounterDefinition
    {
        /// <summary>目录中的遭遇 ID；重复游玩通过遭遇序号区分。</summary>
        public string EncounterId
        {
            get;
        }
        /// <summary>冻结的站位、排程和敌方初态；玩家资源在入场时另行捕获。</summary>
        public BattleInitialSnapshot Initial
        {
            get;
        }
        /// <summary>覆盖全部玩家角色且双方均唯一的队员映射。</summary>
        public IReadOnlyList<RunPartyActorBinding> PartyBindings
        {
            get;
        }

        /// <summary>复制初态与映射，校验玩家完整性；地图可行性由 Runtime 入场校验。</summary>
        public RunEncounterDefinition(
            string encounterId,
            BattleInitialSnapshot initial,
            IEnumerable<RunPartyActorBinding> partyBindings)
        {
            RunFrozen.RequireId(encounterId, nameof(encounterId));
            if (initial?.Definition == null)
            {
                throw new ArgumentNullException(nameof(initial));
            }

            EncounterId = encounterId;
            Initial = new BattleInitialSnapshot(
                initial.Definition, initial.Actors, initial.Opening,
                initial.LeaderActorId, initial.At, initial.SnapshotId);
            PartyBindings = RunFrozen.Copy(partyBindings);
            var actorIds = new HashSet<int>();
            var persistentIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in PartyBindings)
            {
                if (!actorIds.Add(binding.ActorId) || !persistentIds.Add(binding.PersistentActorId))
                {
                    throw new ArgumentException("遭遇队员映射重复", nameof(partyBindings));
                }

                var actor = FindActor(initial.Definition, binding.ActorId);
                if (actor == null || actor.Team != BattleTeam.Player)
                {
                    throw new ArgumentException("队员映射必须指向玩家角色", nameof(partyBindings));
                }
            }

            foreach (var actor in initial.Definition.Actors)
            {
                if (actor == null || (actor.Team == BattleTeam.Player && !actorIds.Contains(actor.ActorId)))
                {
                    throw new ArgumentException("遭遇存在未映射玩家或空定义", nameof(initial));
                }
            }
        }

        /// <summary>按本场编号寻找冻结基础定义，缺失时供上层返回准备失败。</summary>
        internal static ActorDefinition FindActor(BattleDefinition definition, int actorId)
        {
            foreach (var actor in definition.Actors)
            {
                if (actor != null && actor.ActorId == actorId)
                {
                    return actor;
                }
            }

            return null;
        }
    }

    /// <summary>Run 的整份内容所有权入口；适配器先完成导表校验，再显式交付不可变定义。</summary>
    public sealed class RunContentCatalog
    {
        /// <summary>按稳定定义 ID 索引；构造完成后只读，不接收表重导更新。</summary>
        private readonly Dictionary<string, RunRelicDefinition> relics;
        /// <summary>按遭遇 ID 索引，与公开冻结列表共享相同不可变定义。</summary>
        private readonly Dictionary<string, RunEncounterDefinition> encounters;

        /// <summary>内容版本身份，由内容适配器明确提供并在整个 Run 内固定。</summary>
        public string ContentId
        {
            get;
        }
        /// <summary>本 Run 可用的遗物定义副本。</summary>
        public IReadOnlyList<RunRelicDefinition> Relics
        {
            get;
        }
        /// <summary>本 Run 可入场的遭遇定义副本。</summary>
        public IReadOnlyList<RunEncounterDefinition> Encounters
        {
            get;
        }

        /// <summary>冻结全部定义并建立唯一索引，重复 ID 在构造时拒绝。</summary>
        public RunContentCatalog(
            string contentId,
            IEnumerable<RunRelicDefinition> relics,
            IEnumerable<RunEncounterDefinition> encounters)
        {
            RunFrozen.RequireId(contentId, nameof(contentId));
            ContentId = contentId;
            Relics = RunFrozen.Copy(relics);
            Encounters = RunFrozen.Copy(encounters);
            this.relics = new Dictionary<string, RunRelicDefinition>(StringComparer.Ordinal);
            this.encounters = new Dictionary<string, RunEncounterDefinition>(StringComparer.Ordinal);
            foreach (var relic in Relics)
            {
                this.relics.Add(relic.RelicId, relic);
            }

            foreach (var encounter in Encounters)
            {
                this.encounters.Add(encounter.EncounterId, encounter);
            }
        }

        /// <summary>按精确 ID 读取遗物；缺失时抛出异常。</summary>
        public RunRelicDefinition GetRelic(string relicId)
        {
            return relics[relicId];
        }

        /// <summary>按精确 ID 读取遭遇；缺失时抛出异常。</summary>
        public RunEncounterDefinition GetEncounter(string encounterId)
        {
            return encounters[encounterId];
        }

        /// <summary>供成长准备检查遗物定义，不读取外部配置。</summary>
        internal bool TryGetRelic(string relicId, out RunRelicDefinition definition)
        {
            return relics.TryGetValue(relicId, out definition);
        }

        /// <summary>供入场准备检查遭遇定义，不改变冻结目录。</summary>
        internal bool TryGetEncounter(string encounterId, out RunEncounterDefinition definition)
        {
            return encounters.TryGetValue(encounterId, out definition);
        }
    }
}
