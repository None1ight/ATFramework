using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    public enum BattleDemoInteractionState
    {
        FreePosition,
        MagicList,
        GroundAim,
        ActorAim,
        Submitting
    }

    /// <summary>一张决策令牌内的显示位置；不写核心，收费始终从固定起点重算。</summary>
    public sealed class BattleDemoTurnDraft
    {
        public long SessionId
        {
            get;
        }
        public long DecisionToken
        {
            get;
        }
        public long StateRevision
        {
            get;
        }
        public long MapVersion
        {
            get;
        }
        public int ActorId
        {
            get;
        }
        public BattlePoint TurnOrigin
        {
            get;
        }
        public BattlePoint Position
        {
            get; internal set;
        }
        public bool FacingLeft
        {
            get; internal set;
        }
        public bool PositionOccupied
        {
            get; internal set;
        }
        public double PathLength
        {
            get; internal set;
        }
        public IReadOnlyList<BattlePoint> Path
        {
            get; internal set;
        }
        public long PreviewRevision
        {
            get; internal set;
        }

        internal BattleDemoTurnDraft(long sessionId, BattleViewSnapshot snapshot, long mapVersion)
        {
            SessionId = sessionId;
            DecisionToken = snapshot.DecisionToken.Value;
            StateRevision = snapshot.StateRevision;
            MapVersion = mapVersion;
            ActorId = snapshot.DecisionActorId.Value;
            Position = TurnOrigin = snapshot.GetActor(ActorId).Position;
            FacingLeft = snapshot.GetActor(ActorId).Facing.X < 0;
            Path = new[]
            {
                TurnOrigin
            };
        }

        public bool Matches(long sessionId, BattleViewSnapshot snapshot, long mapVersion)
        {
            return snapshot
                != null
                && SessionId
                == sessionId
                && DecisionToken
                == snapshot.DecisionToken
                && StateRevision
                == snapshot.StateRevision
                && ActorId
                == snapshot.DecisionActorId
                && MapVersion
                == mapVersion
                && snapshot.GetActor(
                ActorId
            ).IsAlive;
        }
    }
}
