using System;
using System.Collections.Generic;
using System.Globalization;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Battle.Content;

namespace ATFramework.Unity.Battle.Content
{
    /// <summary>Unity 组合根把整份导表内容转为纯应用层 Run；应用层不引用表或 Resources。</summary>
    public static class BattleRunContentAdapter
    {
        /// <summary>冻结所有遭遇与完整遗物等级；持久身份由宿主显式映射，表重导不再影响本目录。</summary>
        public static RunContentCatalog Create(BattleFrozenContent content, Func<string, int, string> persistentActorId)
        {
            if (content == null || persistentActorId == null)
            {
                throw new ArgumentNullException(content == null ? nameof(content) : nameof(persistentActorId));
            }

            var levelsByRelic = new SortedDictionary<string, List<RunRelicLevelDefinition>>(StringComparer.Ordinal);
            foreach (var level in content.Relics)
            {
                if (!levelsByRelic.TryGetValue(level.RelicId, out var levels))
                {
                    levels = new List<RunRelicLevelDefinition>();
                    levelsByRelic.Add(level.RelicId, levels);
                }

                levels.Add(new RunRelicLevelDefinition(level.Level, level.Modifiers, level.Tags,
                    level.GrantedAbilities, level.Reactions, level.ContextRules));
            }

            var relics = new List<RunRelicDefinition>();
            foreach (var entry in levelsByRelic)
            {
                entry.Value.Sort((left, right) => left.Level.CompareTo(right.Level));
                relics.Add(new RunRelicDefinition(entry.Key, entry.Value));
            }

            var encounters = new List<RunEncounterDefinition>();
            foreach (var encounterId in content.EncounterIds)
            {
                var initial = content.CreateInitial(encounterId);
                var bindings = new List<RunPartyActorBinding>();
                foreach (var actor in initial.Definition.Actors)
                {
                    if (actor.Team == BattleTeam.Player)
                    {
                        bindings.Add(new RunPartyActorBinding(persistentActorId(encounterId, actor.ActorId), actor.ActorId));
                    }
                }

                encounters.Add(new RunEncounterDefinition(encounterId, initial, bindings));
            }

            return new RunContentCatalog(content.ContentHash, relics, encounters);
        }

        /// <summary>为 Demo 固定队员槽位建立新 Party 和 Run；种子、整份内容与身份在完整重置前固定。</summary>
        public static RunState CreateRun(BattleFrozenContent content, string encounterId, string runId, ulong seed)
        {
            var catalog = Create(content, (id, actorId) => DemoPersistentActorId(actorId));
            var initial = catalog.GetEncounter(encounterId).Initial;
            var identities = new List<PartyActorIdentity>();
            foreach (var actor in initial.Definition.Actors)
            {
                if (actor.Team == BattleTeam.Player)
                {
                    identities.Add(new PartyActorIdentity(DemoPersistentActorId(actor.ActorId), actor));
                }
            }

            return new RunState(runId, seed, catalog, PartyState.Create(identities));
        }

        /// <summary>把现场站位和开局转换为同目录初态；玩家资源仍由 Run 按持久身份统一捕获。</summary>
        public static BattleInitialSnapshot CaptureDeployment(
            RunState run,
            string encounterId,
            IEnumerable<ActorInitialState> actors,
            BattleOpening opening,
            int leaderActorId)
        {
            if (run == null)
            {
                throw new ArgumentNullException(nameof(run));
            }

            var template = run.Catalog.GetEncounter(encounterId).Initial;
            return new BattleInitialSnapshot(template.Definition, actors, opening, leaderActorId,
                template.At, template.SnapshotId);
        }

        /// <summary>Demo 约定 ActorId 对应固定独立队员槽位；不以可重复的模板 ID 充当实例身份。</summary>
        private static string DemoPersistentActorId(int actorId)
        {
            return "demo.party/" + actorId.ToString(CultureInfo.InvariantCulture);
        }
    }
}
