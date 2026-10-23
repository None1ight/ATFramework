using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>探索和跨战斗保存的资源快照；显示对象只能读取它。</summary>
    public sealed class PartyActorSnapshot
    {
        public ActorDefinition Definition { get; }
        public int ActorId => Definition.ActorId;
        public int Hp { get; }
        public int Ep { get; }
        public bool IsAlive => Hp > 0;
        internal PartyActorSnapshot(ActorDefinition definition, int hp, int ep)
        { Definition = definition; Hp = hp; Ep = ep; }
    }

    public sealed class PartySnapshot
    {
        public long Revision { get; }
        public IReadOnlyList<PartyActorSnapshot> Actors { get; }
        internal PartySnapshot(long revision, IEnumerable<PartyActorSnapshot> actors)
        { Revision = revision; Actors = new ReadOnlyCollection<PartyActorSnapshot>(new List<PartyActorSnapshot>(actors)); }
        public PartyActorSnapshot GetActor(int actorId)
        {
            foreach (var actor in Actors) if (actor.ActorId == actorId) return actor;
            throw new KeyNotFoundException("Party actor " + actorId);
        }
    }

    public sealed class PartyChangeResult
    {
        public bool Accepted { get; }
        public string Reason { get; }
        internal PartyChangeResult(bool accepted, string reason = "")
        { Accepted = accepted; Reason = reason ?? ""; }
    }

    /// <summary>
    /// 只持有队员的持久 HP/EP。战斗过程仍由 BattleRuntime 独占；仅显式胜利交接能写回。
    /// 定义在构造时冻结，重置不重新读取配置，倒地队员的零 HP 不会被自动复活。
    /// </summary>
    public sealed class PartyState
    {
        private readonly Dictionary<int, ActorDefinition> definitions = new Dictionary<int, ActorDefinition>();
        private readonly HashSet<long> appliedVictories = new HashSet<long>();
        private readonly HashSet<BattleResult> appliedResults = new HashSet<BattleResult>();
        private PartySnapshot snapshot;
        private long? battleSessionId;
        private long battleRevision;

        public PartyState(BattleDefinition frozenDefinition)
        {
            if (frozenDefinition == null) throw new ArgumentNullException(nameof(frozenDefinition));
            var roster = new List<PartyActorSnapshot>();
            var actorIds = new HashSet<int>();
            foreach (var actor in frozenDefinition.Actors)
            {
                if (actor == null || actor.ActorId <= 0 || !actorIds.Add(actor.ActorId))
                    throw new ArgumentException("队伍定义含空角色、非法编号或重复编号", nameof(frozenDefinition));
                if (actor.Team != BattleTeam.Player) continue;
                if (actor.MaxHp <= 0 || actor.MaxEp < 0)
                    throw new ArgumentException("队员资源上限不合法: " + actor.ActorId, nameof(frozenDefinition));
                definitions.Add(actor.ActorId, actor);
                roster.Add(new PartyActorSnapshot(actor, actor.MaxHp, actor.MaxEp));
            }
            if (roster.Count == 0) throw new ArgumentException("缺少玩家队员", nameof(frozenDefinition));
            roster.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            snapshot = new PartySnapshot(0, roster);
        }

        public PartySnapshot ReadSnapshot() => snapshot;

        /// <summary>
        /// 可信应用协调器在 Begin/Retry 成功后登记所捕获的队伍修订；只有该会话能够交接胜利。
        /// 这是本地资源生命周期约定，不验证不可信网络结果的来源。
        /// </summary>
        public PartyChangeResult BindBattle(long sessionId, long expectedPartyRevision)
        {
            if (sessionId <= 0) return Reject("InvalidSession");
            if (expectedPartyRevision != snapshot.Revision) return Reject("StalePartyRevision");
            if (appliedVictories.Contains(sessionId)) return Reject("VictoryAlreadyApplied");
            battleSessionId = sessionId; battleRevision = expectedPartyRevision;
            return Accept();
        }

        /// <summary>退出或回滚入场时撤销交接资格；旧会话不能撤销新的遭遇。</summary>
        public bool CancelBattle(long expectedSessionId)
        {
            if (battleSessionId != expectedSessionId) return false;
            battleSessionId = null;
            return true;
        }

        /// <summary>探索资源变更的集中入口；非法输入拒绝，不把越界值静默夹到上限。</summary>
        public PartyChangeResult SetResources(int actorId, int hp, int ep)
        {
            if (!definitions.TryGetValue(actorId, out var definition)) return Reject("UnknownPartyActor");
            if (!InRange(definition, hp, ep)) return Reject("ResourceOutOfRange");
            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
                changed.Add(actor.ActorId == actorId ? new PartyActorSnapshot(definition, hp, ep) : actor);
            Publish(changed);
            return Accept();
        }

        /// <summary>从本队构造时的冻结定义恢复；新配置应构造一个新的 PartyState。</summary>
        public void Reset()
        {
            var restored = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors)
                restored.Add(new PartyActorSnapshot(actor.Definition, actor.Definition.MaxHp, actor.Definition.MaxEp));
            Publish(restored);
            // 同一场结果即使在重置后再次到达也不能重新应用。
        }

        /// <summary>保留遭遇站位/时序和敌方初态，只以队伍快照填入玩家 HP/EP；此操作不写回队伍。</summary>
        public BattleInitialSnapshot CaptureInitial(BattleInitialSnapshot encounter)
        {
            if (encounter?.Definition == null) throw new ArgumentNullException(nameof(encounter));
            var initial = new List<ActorInitialState>(encounter.Actors.Count);
            var seen = new HashSet<int>();
            foreach (var actor in encounter.Actors)
            {
                if (actor == null || !seen.Add(actor.ActorId)) throw new ArgumentException("遭遇初态含空角色或重复编号", nameof(encounter));
                ActorDefinition definition = null;
                foreach (var candidate in encounter.Definition.Actors)
                    if (candidate.ActorId == actor.ActorId) { definition = candidate; break; }
                if (definition == null) throw new ArgumentException("遭遇初态含未知角色", nameof(encounter));
                if (definition.Team == BattleTeam.Player)
                {
                    if (!definitions.ContainsKey(actor.ActorId)) throw new ArgumentException("遭遇含未知队员", nameof(encounter));
                    var resource = snapshot.GetActor(actor.ActorId);
                    if (!InRange(definition, resource.Hp, resource.Ep)) throw new ArgumentException("队员资源超出遭遇定义", nameof(encounter));
                    initial.Add(new ActorInitialState(actor.ActorId, actor.Position, resource.Hp, resource.Ep, actor.ReadyAt, actor.Facing));
                }
                else initial.Add(actor);
            }
            foreach (var actorId in definitions.Keys)
                if (!seen.Contains(actorId)) throw new ArgumentException("遭遇缺少队员: " + actorId, nameof(encounter));
            return new BattleInitialSnapshot(encounter.Definition, initial, encounter.Opening, encounter.LeaderActorId,
                encounter.At, encounter.SnapshotId);
        }

        /// <summary>完整校验后一次发布；失败结果、重复会话、未知/重复角色或越界资源均不写入任何队员。</summary>
        public PartyChangeResult ApplyVictory(long sessionId, BattleResult result)
        {
            if (sessionId <= 0) return Reject("InvalidSession");
            if (appliedVictories.Contains(sessionId)) return Reject("VictoryAlreadyApplied");
            if (!battleSessionId.HasValue) return Reject("BattleNotBound");
            if (battleSessionId.Value != sessionId || battleRevision != snapshot.Revision) return Reject("StaleBattle");
            if (result == null || result.Outcome != BattleOutcome.Victory) return Reject("VictoryRequired");
            if (appliedResults.Contains(result)) return Reject("ResultAlreadyApplied");
            var seen = new HashSet<int>();
            var updates = new Dictionary<int, PartyActorSnapshot>();
            foreach (var actor in result.Actors)
            {
                if (actor?.Definition == null || actor.ActorId <= 0 || !seen.Add(actor.ActorId) ||
                    !Enum.IsDefined(typeof(BattleTeam), actor.Team) || actor.Definition.MaxHp <= 0 || actor.Definition.MaxEp < 0)
                    return Reject("InvalidResultActor");
                if (!InRange(actor.Definition, actor.Hp, actor.Ep)) return Reject("ResourceOutOfRange");
                // 对手属于本次遭遇；Party 不把第一场敌方编号保存为永久名单。
                if (actor.Team == BattleTeam.Player)
                {
                    if (!definitions.TryGetValue(actor.ActorId, out var definition)) return Reject("UnknownPartyActor");
                    if (!InRange(definition, actor.Hp, actor.Ep)) return Reject("ResourceOutOfRange");
                    updates.Add(actor.ActorId, new PartyActorSnapshot(definition, actor.Hp, actor.Ep));
                }
            }
            if (updates.Count != definitions.Count) return Reject("MissingPartyActor");
            var changed = new List<PartyActorSnapshot>(snapshot.Actors.Count);
            foreach (var actor in snapshot.Actors) changed.Add(updates[actor.ActorId]);
            Publish(changed);
            appliedVictories.Add(sessionId);
            appliedResults.Add(result);
            return Accept();
        }

        private void Publish(IEnumerable<PartyActorSnapshot> actors)
        {
            snapshot = new PartySnapshot(checked(snapshot.Revision + 1), actors);
            battleSessionId = null;
        }
        private static bool InRange(ActorDefinition definition, int hp, int ep) =>
            hp >= 0 && hp <= definition.MaxHp && ep >= 0 && ep <= definition.MaxEp;
        private static PartyChangeResult Accept() => new PartyChangeResult(true);
        private static PartyChangeResult Reject(string reason) => new PartyChangeResult(false, reason);
    }
}
