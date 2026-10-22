using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Exploration coordinator around the existing 3C component; relative contact is clipped before Move.</summary>
    public sealed class BattleDemoExploration
    {
        private readonly BattleDemoConfiguration config;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Camera camera;
        private readonly IBattleSpace space;
        private readonly Action<int, bool> encounter;
        private readonly Action<string> report;
        private readonly List<Vector2> trail = new List<Vector2>();
        private float attackElapsed = -1;
        private float suppressionUntil;
        private bool contactArmed = true;
        private float lostFollowerTime;
        private bool patrolForward = true;
        public int LeaderId { get; private set; } = 1;
        public bool EnemiesCleared { get; set; }
        public bool IsAttacking => attackElapsed >= 0;
        public BattleDemoActor Leader => actors[LeaderId];

        public BattleDemoExploration(BattleDemoConfiguration value, IDictionary<int, BattleDemoActor> views,
            Camera viewCamera, IBattleSpace battleSpace, Action<int, bool> onEncounter, Action<string> onReport)
        { config = value; actors = views; camera = viewCamera; space = battleSpace; encounter = onEncounter; report = onReport; }

        public void SetLeader(int id)
        {
            LeaderId = id;
            ResetTrail();
        }

        public void Reset()
        { LeaderId = 1; EnemiesCleared = false; contactArmed = true; suppressionUntil = 0; attackElapsed = -1; lostFollowerTime = 0; ResetTrail(); }

        public void ResetTrail()
        {
            trail.Clear();
            var follower = actors[LeaderId == 1 ? 2 : 1];
            trail.Add(follower.Point);
            trail.Add(Leader.Point);
        }

        public void SuppressFailedEncounter()
        { suppressionUntil = Time.unscaledTime + 1; contactArmed = false; attackElapsed = -1; }

        public bool TryStartAttack()
        {
            if (IsAttacking || !Leader.IsAlive) return false;
            attackElapsed = 0;
            Leader.Play(CharacterMotion.Attack, true);
            return true;
        }

        public void Stop()
        {
            attackElapsed = -1;
            foreach (var actor in actors.Values) if (actor.IsAlive) actor.Play(CharacterMotion.Idle, true);
        }

        public void Tick(Vector2 input, bool running, float deltaTime)
        {
            var dt = Mathf.Clamp(deltaTime, 0, 0.05f);
            if (dt <= 0) return;
            var leader = Leader;
            var leaderDelta = IsAttacking ? Vector2.zero : SafeDelta(leader.Point,
                GroundInput(input) * ((running ? 4 : 2.5f) * dt));
            var enemyDeltas = new Dictionary<int, Vector2>();
            if (!EnemiesCleared)
            {
                for (var id = 3; id <= 4; id++)
                {
                    var enemy = actors[id];
                    var delta = Vector2.zero;
                    if (id == 3 && enemy.IsAlive)
                    {
                        var chase = Vector2.Distance(enemy.Point, leader.Point) < 4 &&
                            space.HasLineOfSight(Point(enemy.Point), Point(leader.Point));
                        var target = chase ? leader.Point : new Vector2(5, patrolForward ? 2 : -1);
                        if (!chase && Vector2.Distance(enemy.Point, target) < 0.15f) patrolForward = !patrolForward;
                        delta = Vector2.ClampMagnitude(target - enemy.Point, config.EnemySpeed * dt);
                        delta = SafeDelta(enemy.Point, delta);
                        if (!space.IsPointWalkable(Point(enemy.Point + delta), 0.35)) delta = Vector2.zero;
                    }
                    enemyDeltas[id] = delta;
                }
            }

            var contactId = 0;
            var contactFraction = float.MaxValue;
            if (!EnemiesCleared)
            {
                for (var id = 3; id <= 4; id++)
                {
                    var enemy = actors[id];
                    if (!enemy.IsAlive) continue;
                    if (Vector2.Distance(leader.Point, enemy.Point) < 0.699f)
                    { report("探索站立体积已重叠，拒绝入场；请重置 Demo。"); return; }
                    if (!BattleDemoContact.TryFirstContact(leader.Point, leaderDelta, enemy.Point, enemyDeltas[id],
                        config.ContactDistance, out var fraction)) continue;
                    var leaderAt = leader.Point + leaderDelta * fraction;
                    var enemyAt = enemy.Point + enemyDeltas[id] * fraction;
                    if (!space.IsPointWalkable(Point(leaderAt), 0.35) || !space.IsPointWalkable(Point(enemyAt), 0.35) ||
                        !space.HasLineOfSight(Point(leaderAt), Point(enemyAt))) continue;
                    if (fraction < contactFraction - 0.000001f || Mathf.Abs(fraction - contactFraction) < 0.000001f && id < contactId)
                    { contactFraction = fraction; contactId = id; }
                }
            }

            var hitId = 0;
            var hitFraction = 0f;
            // A contact before the active window interrupts the attack immediately.
            var contactBeforeWindow = contactId != 0 && IsAttacking &&
                attackElapsed + dt * contactFraction < config.AttackWindowStart;
            if (IsAttacking && !contactBeforeWindow && !EnemiesCleared &&
                attackElapsed <= config.AttackWindowEnd && attackElapsed + dt >= config.AttackWindowStart)
            {
                hitFraction = Mathf.Clamp01((Mathf.Max(config.AttackWindowStart, attackElapsed) - attackElapsed) / dt);
                var facing = leader.FacingLeft ? Vector2.left : Vector2.right;
                var nearest = float.MaxValue;
                foreach (var pair in enemyDeltas)
                {
                    var enemy = actors[pair.Key];
                    var point = enemy.Point + pair.Value * hitFraction;
                    var offset = point - leader.Point;
                    var distance = offset.magnitude;
                    if (!enemy.IsAlive || distance > config.AttackRange || distance < 0.0001f ||
                        Vector2.Dot(offset / distance, facing) < 0.5f ||
                        !space.IsPointWalkable(Point(leader.Point), 0.35) ||
                        !space.HasLineOfSight(Point(leader.Point), Point(point))) continue;
                    if (distance < nearest - 0.000001f || Mathf.Abs(distance - nearest) < 0.000001f && pair.Key < hitId)
                    { hitId = pair.Key; nearest = distance; }
                }
            }

            var fractionToMove = hitId != 0 ? hitFraction : contactId != 0 ? contactFraction : 1;
            MoveLeader(leaderDelta * fractionToMove, running, dt);
            foreach (var pair in enemyDeltas) MoveActor(actors[pair.Key], pair.Value * fractionToMove, dt);
            if (hitId != 0)
            {
                attackElapsed = -1;
                encounter(hitId, true);
                return;
            }
            if (contactId != 0 && contactArmed && Time.unscaledTime >= suppressionUntil)
            {
                attackElapsed = -1;
                encounter(contactId, false);
                return;
            }
            if (!contactArmed && Time.unscaledTime >= suppressionUntil)
            {
                var released = true;
                for (var id = 3; id <= 4; id++)
                    if (actors[id].IsAlive && Vector2.Distance(leader.Point, actors[id].Point) <= config.ContactDistance + 0.05f) released = false;
                if (released) contactArmed = true;
            }
            if (IsAttacking)
            {
                attackElapsed += dt;
                if (attackElapsed >= config.AttackDuration) { attackElapsed = -1; leader.Play(CharacterMotion.Idle, true); }
            }
            if (!IsAttacking) Follow(dt);
        }

        private void MoveLeader(Vector2 delta, bool running, float dt)
        {
            var step = (running ? 4 : 2.5f) * dt;
            var right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
            var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            var world = new Vector3(delta.x, 0, delta.y);
            var normalized = step > 0 ? new Vector2(Vector3.Dot(world, right), Vector3.Dot(world, forward)) / step : Vector2.zero;
            if (!IsAttacking)
            {
                Leader.Movement.Move(normalized, running, dt);
                // The 3C component flips its Spine view directly. Keep the attack-direction fact in sync with actual movement.
                var horizontal = Vector3.Dot(Leader.Movement.LastMovement, camera.transform.right);
                if (Mathf.Abs(horizontal) > 0.0001f) Leader.SetFacing(horizontal < 0);
                // External attack/entry/result animations do not update the 3C component's private cache.
                // The wrapper tracks its own semantic motion and restores it once when that state changes.
                Leader.Play(Leader.Movement.LastMovement.sqrMagnitude < 0.000001f ? CharacterMotion.Idle :
                    running ? CharacterMotion.Run : CharacterMotion.Walk);
            }
        }

        private void MoveActor(BattleDemoActor actor, Vector2 delta, float dt)
        {
            actor.Body.Move(new Vector3(delta.x, -2 * dt, delta.y));
            if (delta.sqrMagnitude > 0.000001f) { actor.Face(actor.Point + delta); actor.Play(CharacterMotion.Walk); }
            else actor.Play(CharacterMotion.Idle);
        }

        private void Follow(float dt)
        {
            var follower = actors[LeaderId == 1 ? 2 : 1];
            if (!follower.IsAlive) return;
            if (trail.Count == 0 || Vector2.Distance(trail[trail.Count - 1], Leader.Point) > 0.06f) trail.Add(Leader.Point);
            while (trail.Count > 400) trail.RemoveAt(0);
            var remaining = config.FollowDistance;
            var target = trail[0];
            for (var index = trail.Count - 1; index > 0; index--)
            {
                var segment = Vector2.Distance(trail[index], trail[index - 1]);
                if (segment >= remaining) { target = Vector2.Lerp(trail[index], trail[index - 1], remaining / segment); break; }
                remaining -= segment;
            }
            var delta = Vector2.ClampMagnitude(target - follower.Point, 4 * dt);
            if (space.IsPointWalkable(Point(follower.Point), 0.35) && space.IsPointWalkable(Point(target), 0.35))
            {
                var path = space.FindPath(Point(follower.Point), Point(target), 0.35);
                if (path.Status == BattlePathStatus.Complete && path.Points.Count > 1)
                    delta = Vector2.ClampMagnitude(new Vector2((float)path.Points[1].X, (float)path.Points[1].Z) - follower.Point, 4 * dt);
            }
            MoveActor(follower, SafeDelta(follower.Point, delta), dt);
            if (Vector2.Distance(follower.Point, Leader.Point) > 6) lostFollowerTime += dt; else lostFollowerTime = 0;
            if (lostFollowerTime < 2) return;
            foreach (var offset in config.DeploymentOffsets)
            {
                var candidate = Leader.Point + offset;
                if (Vector2.Distance(candidate, Leader.Point) < 0.7f || candidate.x < -11.65f || candidate.x > 11.65f ||
                    candidate.y < -7.65f || candidate.y > 7.65f || actors.Values.AnyActorOccupies(candidate, follower.ActorId)) continue;
                if (space.IsPointWalkable(Point(Leader.Point), 0.35) && space.IsPointWalkable(Point(candidate), 0.35))
                {
                    var path = space.FindPath(Point(Leader.Point), Point(candidate), 0.35);
                    if (path.Status != BattlePathStatus.Complete) continue;
                }
                else if ((SafeDelta(Leader.Point, offset) - offset).sqrMagnitude > 0.000001f) continue;
                follower.SetPosition(candidate); lostFollowerTime = 0; ResetTrail(); return;
            }
            lostFollowerTime = 0;
            report("队友无法在附近合法归队，保持实际位置。");
        }

        private Vector2 GroundInput(Vector2 input)
        { var ground = PlanarExplorationController.GroundDirection(camera, input); return new Vector2(ground.x, ground.z); }

        private static Vector2 SafeDelta(Vector2 origin, Vector2 desired)
        {
            var end = origin + desired;
            end.x = Mathf.Clamp(end.x, -11.65f, 11.65f); end.y = Mathf.Clamp(end.y, -7.65f, 7.65f);
            var delta = end - origin;
            if (delta.sqrMagnitude < 0.0000001f) return Vector2.zero;
            var direction = new Vector3(delta.x, 0, delta.y);
            if (Physics.SphereCast(new Vector3(origin.x, 0.7f, origin.y), 0.35f, direction.normalized,
                out var hit, direction.magnitude + 0.005f, 1 << 31, QueryTriggerInteraction.Ignore))
                return delta.normalized * Mathf.Max(0, hit.distance - 0.005f);
            return delta;
        }

        private static BattlePoint Point(Vector2 value) => new BattlePoint(value.x, value.y);
    }

    internal static class BattleDemoActorOccupancy
    {
        public static bool AnyActorOccupies(this ICollection<BattleDemoActor> actors, Vector2 candidate, int excludedId)
        {
            foreach (var actor in actors)
                if (actor.ActorId != excludedId && actor.IsAlive && actor.Root.activeSelf && Vector2.Distance(actor.Point, candidate) < 0.699f) return true;
            return false;
        }
    }
}
