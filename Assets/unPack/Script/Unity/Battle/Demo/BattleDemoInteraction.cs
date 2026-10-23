using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    public sealed partial class BattleDemoController
    {
        // 光标是决策预览，速度独立于探索角色与行动表现，单位：米/秒。
        private const float TacticalCursorSpeedMetersPerSecond = 4f;
        private const float PickPaddingReferencePixels = 10f;
        public string SelectionLabel => Selection == BattleDemoSelection.Move ? "调整站位" :
            Selection == BattleDemoSelection.Attack ? "普攻" : Selection == BattleDemoSelection.Magic ? "火球" :
            Selection == BattleDemoSelection.Defend ? "防御" : "待机";

        private IEnumerable<ActorViewSnapshot> LivingEnemies() =>
            Snapshot.Actors.Where(actor => actor.IsAlive && actor.Team == BattleTeam.Enemy);

        private void SelectInitialAttackTarget()
        {
            var current = Snapshot.GetActor(Snapshot.DecisionActorId.Value);
            var candidates = LivingEnemies().OrderBy(actor => actor.Position.DistanceTo(destination ?? current.Position)).ThenBy(actor => actor.ActorId).ToArray();
            // 优先可攻击目标；都不可攻击时仍显示最近目标及核心给出的失败原因。
            foreach (var candidate in candidates)
            {
                var reply = session.Evaluate(session.SessionId, Intent(BattleCommandKind.Attack, destination, candidate.ActorId, null));
                if (reply.Preview != null && reply.Preview.IsValid) { targetActorId = candidate.ActorId; return; }
            }
            if (candidates.Length > 0) targetActorId = candidates[0].ActorId;
        }

        public bool CycleAttackTarget(int direction)
        {
            if (!CanAcceptBattleInput || Selection != BattleDemoSelection.Attack || direction == 0) return false;
            var candidates = LivingEnemies().OrderBy(actor => viewCamera.WorldToScreenPoint(World(actor.Position, 0)).x)
                .ThenBy(actor => actor.ActorId).Select(actor => actor.ActorId).ToArray();
            if (candidates.Length == 0) return false;
            var index = System.Array.IndexOf(candidates, targetActorId ?? 0);
            if (index < 0) index = direction > 0 ? -1 : 0;
            return SelectTarget(candidates[(index + (direction > 0 ? 1 : -1) + candidates.Length) % candidates.Length]);
        }

        /// <summary>只编辑预览，核心位置与 AT 在确认前保持不变；非法落点继续使用现有空间校验。</summary>
        public bool MoveTacticalCursor(Vector2 input, float deltaTime)
        {
            if (!CanAcceptBattleInput || input.sqrMagnitude == 0 || !float.IsFinite(input.x) || !float.IsFinite(input.y) ||
                !float.IsFinite(deltaTime) || deltaTime <= 0 || Selection == BattleDemoSelection.Defend || Selection == BattleDemoSelection.Wait) return false;
            var normalized = Vector2.ClampMagnitude(input, 1);
            var right = Vector3.ProjectOnPlane(viewCamera.transform.right, Vector3.up).normalized;
            var forward = Vector3.ProjectOnPlane(viewCamera.transform.forward, Vector3.up).normalized;
            var delta = (right * normalized.x + forward * normalized.y) *
                (TacticalCursorSpeedMetersPerSecond * Mathf.Min(deltaTime, BattleDemoGeometry.MaximumTickSeconds));
            var origin = Selection == BattleDemoSelection.Magic ? groundTarget : destination;
            var point = origin ?? Snapshot.GetActor(Snapshot.DecisionActorId.Value).Position;
            return ClickGround(new BattlePoint(point.X + delta.x, point.Z + delta.z));
        }

        private Rect ActorScreenRect(int actorId, float scale)
        {
            var actor = GetActor(actorId);
            var renderer = actor.View.Animation.GetComponent<Renderer>();
            if (!renderer) return Rect.zero;
            var bounds = renderer.bounds;
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            // 投影实际 Spine 网格，而非只在逻辑脚底附近给固定的狭小命中框。
            for (var corner = 0; corner < 8; corner++)
            {
                var screen = viewCamera.WorldToScreenPoint(bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                if (screen.z <= 0) return Rect.zero;
                min = Vector2.Min(min, screen); max = Vector2.Max(max, screen);
            }
            var padding = PickPaddingReferencePixels * scale;
            return Rect.MinMaxRect(min.x - padding, min.y - padding, max.x + padding, max.y + padding);
        }
    }
}
