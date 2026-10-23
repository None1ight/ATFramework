using System;
using System.Linq;
using ATFramework.Battle;

namespace ATFramework.Application
{
    /// <summary>显示层已经试走的请求；会话只在本次原子提交接受后认证，不进入核心规则。</summary>
    public sealed class BattlePresentedMovement
    {
        public long SessionId { get; }
        public long DecisionToken { get; }
        public long StateRevision { get; }
        public int ActorId { get; }
        public BattlePoint Origin { get; }
        public BattlePoint Endpoint { get; }
        public BattlePresentedMovement(long session, long token, long revision, int actor, BattlePoint origin, BattlePoint endpoint)
        { SessionId = session; DecisionToken = token; StateRevision = revision; ActorId = actor; Origin = origin; Endpoint = endpoint; }

        public bool Matches(long session, BattleViewSnapshot before, BattleActionIntent intent) =>
            before != null && intent != null && session == SessionId && before.StateRevision == StateRevision &&
            before.DecisionToken == DecisionToken && intent.DecisionToken == DecisionToken &&
            before.DecisionActorId == ActorId && intent.ActorId == ActorId &&
            before.GetActor(ActorId).Team == BattleTeam.Player && before.GetActor(ActorId).Position == Origin &&
            intent.Destination == Endpoint && Endpoint.IsFinite;
    }

    /// <summary>绑定已接受批次的单段位移；以事件序号区分同批其他位移，不能复用到下次 Play。</summary>
    public sealed class BattleMovementReceipt
    {
        public long SessionId { get; }
        public long ActionId { get; }
        public long BatchId { get; }
        public long EventSequence { get; }
        public int ActorId { get; }
        public BattlePoint Endpoint { get; }
        private bool claimed;
        /// <summary>只允许一个 Play 取得这张回执；Cancel 或重复投递也不能再次使用。</summary>
        public bool TryClaim(long session, BattleEventBatch batch)
        {
            if (claimed || !batch.Events.Any(item => Matches(session, batch, item))) return false;
            claimed = true; return true;
        }
        private BattleMovementReceipt(long session, BattleEventBatch batch, BattleEvent moved)
        { SessionId = session; ActionId = batch.ActionId.Value; BatchId = batch.BatchId; EventSequence = moved.Sequence; ActorId = moved.ActorId.Value; Endpoint = moved.After.Position; }
        public static BattleMovementReceipt Bind(long session, BattlePresentedMovement request, BattleEventBatch batch)
        {
            if (request == null || batch?.ActionId == null || session != request.SessionId) return null;
            var moved = batch.Events.FirstOrDefault(item => item.Kind == BattleEventKind.Moved && item.ActorId == request.ActorId &&
                item.Before != null && item.After != null && item.Before.Position == request.Origin && item.After.Position == request.Endpoint &&
                item.Path.Count > 0 && item.Path[item.Path.Count - 1] == request.Endpoint);
            return moved == null ? null : new BattleMovementReceipt(session, batch, moved);
        }
        public bool Matches(long session, BattleEventBatch batch, BattleEvent item) =>
            session == SessionId && batch.BatchId == BatchId && batch.ActionId == ActionId && item.Sequence == EventSequence &&
            item.Kind == BattleEventKind.Moved && item.ActorId == ActorId && item.After != null && item.After.Position == Endpoint;
    }

    public interface IBattlePresentedMovementPlayback
    {
        void BindPresentedMovement(BattleMovementReceipt receipt);
    }
}
