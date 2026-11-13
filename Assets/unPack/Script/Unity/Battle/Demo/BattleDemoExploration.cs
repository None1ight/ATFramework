using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Actors;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>探索输入与遭遇适配；先求连续命中/接触，再统一截断双方本 Tick 的移动。</summary>
    public sealed class BattleDemoExploration
    {
        private readonly BattleDemoConfiguration config;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Camera camera;
        private readonly IBattleSpace space;
        private readonly BattleDemoGeometry geometry;
        private readonly Action<int, bool> encounter;
        private readonly Action<string> report;
        private readonly List<Vector2> trail = new List<Vector2>();
        // 屏幕横向分量不足行进意图的 10% 时保持原朝向，过滤导航/碰撞的侧向微调。
        // 使用方向比例而非每帧距离，避免 30/60/120 FPS 下转向阈值不同。
        private const float MinimumFacingHorizontalFraction = 0.1f;
        // 单帧行进可超过 3 厘米，因此反向移动还须连续成立 0.12 秒，过滤大于距离门槛的交替纠偏。
        private const float MinimumFollowerTurnDistanceMetres = 0.03f;
        private const float MinimumFollowerTurnSeconds = 0.12f;
        private float followerTurnDistance;
        private float followerTurnSeconds;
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
            Camera viewCamera, IBattleSpace battleSpace, Action<int, bool> onEncounter, Action<string> onReport,
            UnityBattleSpaceConfiguration geometryConfiguration = null)
        {
            config = value; actors = views; camera = viewCamera; space = battleSpace; encounter = onEncounter; report = onReport;
            geometry = new BattleDemoGeometry(geometryConfiguration ?? UnityBattleSpaceConfiguration.CreateDemo());
        }

        /// <summary>先原子交接玩家控制再更新领队和轨迹；旧领队进入 Follow，旧租约立即失效。</summary>
        public void SetLeader(int id)
        {
            actors[id].TakePlayerControl();
            LeaderId = id;
            ResetTrail();
        }

        /// <summary>入场恢复时重置探索状态并重新指定首位领队；战斗资源由 Party 单独投影。</summary>
        public void Reset()
        {
            EnemiesCleared = false;
            contactArmed = true;
            suppressionUntil = 0;
            attackElapsed = -1;
            lostFollowerTime = 0;
            SetLeader(1);
        }

        public void ResetTrail()
        {
            ResetFollowerTurn();
            trail.Clear();
            var follower = actors[LeaderId == 1 ? 2 : 1];
            trail.Add(follower.Point);
            trail.Add(Leader.Point);
        }

        public void SuppressFailedEncounter()
        { suppressionUntil = Time.unscaledTime + config.FailedEncounterSuppressionSeconds; contactArmed = false; attackElapsed = -1; }

        /// <summary>探索攻击只接受当前玩家领队的战斗能力，不通过阵营推断输入权限。</summary>
        public bool TryStartAttack()
        {
            if (IsAttacking || !Leader.IsAlive
                || !Leader.CanUseControl(ActorControlMode.Player, ActorCapability.Combat))
            {
                return false;
            }
            ResetFollowerTurn();
            attackElapsed = 0;
            Leader.Play(CharacterMotion.Attack, true);
            return true;
        }

        public void Stop()
        {
            ResetFollowerTurn();
            attackElapsed = -1;
            foreach (var actor in actors.Values) if (actor.IsAlive) actor.Play(CharacterMotion.Idle, true);
        }

        public void Tick(Vector2 input, bool running, float deltaTime)
        {
            var dt = Mathf.Clamp(deltaTime, 0, BattleDemoGeometry.MaximumTickSeconds);
            if (dt <= 0) return;
            var leader = Leader;
            var leaderDelta = IsAttacking
                || !leader.CanUseControl(ActorControlMode.Player, ActorCapability.Movement)
                ? Vector2.zero : SafeDelta(leader.Point,
                GroundInput(input) * ((running ? config.RunSpeed : config.WalkSpeed) * dt));
            var enemyDeltas = new Dictionary<int, Vector2>();
            if (!EnemiesCleared)
            {
                for (var id = 3; id <= 4; id++)
                {
                    var enemy = actors[id];
                    var delta = Vector2.zero;
                    if (id == 3 && enemy.IsAlive
                        && enemy.CanUseControl(ActorControlMode.AI, ActorCapability.Movement))
                    {
                        var chase = Vector2.Distance(enemy.Point, leader.Point) < config.EnemyChaseDistance &&
                            space.HasLineOfSight(Point(enemy.Point), Point(leader.Point));
                        var target = chase ? leader.Point : (patrolForward ? config.EnemyPatrolEnd : config.EnemyPatrolStart);
                        if (!chase && Vector2.Distance(enemy.Point, target) < config.EnemyPatrolArrivalDistance) patrolForward = !patrolForward;
                        delta = Vector2.ClampMagnitude(target - enemy.Point, config.EnemySpeed * dt);
                        delta = SafeDelta(enemy.Point, delta);
                        if (!space.IsPointWalkable(Point(enemy.Point + delta), BattleDemoGeometry.NavigationRadius)) delta = Vector2.zero;
                    }
                    enemyDeltas[id] = delta;
                }
            }

            var contactId = 0;
            var contactFraction = float.PositiveInfinity;
            if (!EnemiesCleared)
            {
                for (var id = 3; id <= 4; id++)
                {
                    var enemy = actors[id];
                    if (!enemy.IsAlive) continue;
                    if (Vector2.Distance(leader.Point, enemy.Point) < BattleDemoGeometry.MinimumSeparation)
                    { report("探索站立体积已重叠，拒绝入场；请重置 Demo。"); return; }
                    if (!BattleDemoContact.TryFirstContact(leader.Point, leaderDelta, enemy.Point, enemyDeltas[id],
                        config.ContactDistance, out var fraction)) continue;
                    var leaderAt = leader.Point + leaderDelta * fraction;
                    var enemyAt = enemy.Point + enemyDeltas[id] * fraction;
                    if (!space.IsPointWalkable(Point(leaderAt), BattleDemoGeometry.NavigationRadius) || !space.IsPointWalkable(Point(enemyAt), BattleDemoGeometry.NavigationRadius) ||
                        !space.HasLineOfSight(Point(leaderAt), Point(enemyAt))) continue;
                    if (fraction < contactFraction - 0.000001f || Mathf.Abs(fraction - contactFraction) < 0.000001f && id < contactId)
                    { contactFraction = fraction; contactId = id; }
                }
            }

            var hitId = 0;
            var hitFraction = float.PositiveInfinity;
            var nearestHitDistance = float.PositiveInfinity;
            if (IsAttacking && !EnemiesCleared)
            {
                var facing = leader.FacingLeft ? Vector2.left : Vector2.right;
                foreach (var pair in enemyDeltas)
                {
                    var enemy = actors[pair.Key];
                    if (!enemy.IsAlive || !space.IsPointWalkable(Point(leader.Point), BattleDemoGeometry.NavigationRadius)) continue;
                    if (!BattleDemoContact.TryFirstSectorHit(leader.Point, leaderDelta, enemy.Point, pair.Value,
                        facing, config.AttackRange, config.AttackHalfAngleDegrees, attackElapsed, dt,
                        config.AttackWindowStart, config.AttackWindowEnd,
                        at => space.HasLineOfSight(Point(leader.Point + leaderDelta * at), Point(enemy.Point + pair.Value * at)),
                        geometry.VisibilityBoundaries(leader.Point, enemy.Point, pair.Value), out var hit)) continue;
                    if (!BattleDemoContact.HitPrecedesContact(hit, contactFraction, attackElapsed, dt, config.AttackWindowStart)) continue;
                    var hitDistance = Vector2.Distance(leader.Point + leaderDelta * hit, enemy.Point + pair.Value * hit);
                    if (hit < hitFraction - 0.000001f || Mathf.Abs(hit - hitFraction) < 0.000001f &&
                        (hitDistance < nearestHitDistance - 0.000001f || Mathf.Abs(hitDistance - nearestHitDistance) < 0.000001f && pair.Key < hitId))
                    { hitId = pair.Key; hitFraction = hit; nearestHitDistance = hitDistance; }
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
                    if (actors[id].IsAlive && Vector2.Distance(leader.Point, actors[id].Point) <= config.ContactDistance + config.ContactReleaseMargin) released = false;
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
            if (IsAttacking) return;
            var actor = Leader;
            var before = actor.Point;
            if (!actor.TryMove(new Vector3(delta.x, -BattleDemoGeometry.GroundStickSpeed * dt, delta.y),
                ActorControlMode.Player))
            {
                actor.Play(CharacterMotion.Idle);
                return;
            }
            var moved = actor.Point - before;
            var screenHorizontal = Vector3.Dot(new Vector3(moved.x, 0, moved.y), camera.transform.right);
            if (Mathf.Abs(screenHorizontal) > 0.0001f) actor.SetFacing(screenHorizontal < 0);
            actor.Play(moved.sqrMagnitude < 0.000001f ? CharacterMotion.Idle :
                running ? CharacterMotion.Run : CharacterMotion.Walk);
        }

        private void MoveActor(BattleDemoActor actor, Vector2 delta, float dt)
        {
            var isFollower = actor.ActorId == (LeaderId == 1 ? 2 : 1);
            var before = actor.Point;
            var mode = isFollower ? ActorControlMode.Follow : ActorControlMode.AI;
            if (!actor.TryMove(new Vector3(delta.x, -BattleDemoGeometry.GroundStickSpeed * dt, delta.y), mode))
            {
                actor.Play(CharacterMotion.Idle);
                return;
            }
            var moved = actor.Point - before;
            if (delta.sqrMagnitude < BattleDemoGeometry.MovementEpsilonSquared
                || moved.sqrMagnitude < BattleDemoGeometry.MovementEpsilonSquared)
            {
                if (isFollower)
                {
                    ResetFollowerTurn();
                }

                actor.Play(CharacterMotion.Idle);
                return;
            }

            // 贴地、脱离穿透和沿墙滑动也会改变实际位置；只有请求与实际横移同向才是有效转身。
            // 到位后的纯侧向纠偏占实际位移的比例可达 100%，不能独自成为新的左右意图。
            var requestedHorizontal = Vector3.Dot(new Vector3(delta.x, 0, delta.y), camera.transform.right);
            var horizontal = Vector3.Dot(new Vector3(moved.x, 0, moved.y), camera.transform.right);
            if (Mathf.Abs(requestedHorizontal) > delta.magnitude * MinimumFacingHorizontalFraction
                && Mathf.Abs(horizontal) > moved.magnitude * MinimumFacingHorizontalFraction
                && requestedHorizontal * horizontal > 0)
            {
                var facingLeft = horizontal < 0;
                if (isFollower)
                {
                    if (facingLeft == actor.FacingLeft)
                    {
                        ResetFollowerTurn();
                    }
                    else
                    {
                        followerTurnDistance += Mathf.Abs(horizontal);
                        followerTurnSeconds += dt;
                        if (followerTurnDistance >= MinimumFollowerTurnDistanceMetres
                            && followerTurnSeconds >= MinimumFollowerTurnSeconds)
                        {
                            actor.SetFacing(facingLeft);
                            ResetFollowerTurn();
                        }
                    }
                }
                else
                {
                    actor.SetFacing(facingLeft);
                }
            }
            else if (isFollower)
            {
                ResetFollowerTurn();
            }

            actor.Play(CharacterMotion.Walk);
        }

        private void ResetFollowerTurn()
        {
            followerTurnDistance = 0;
            followerTurnSeconds = 0;
        }

        private void Follow(float dt)
        {
            var follower = actors[LeaderId == 1 ? 2 : 1];
            if (!follower.CanUseControl(ActorControlMode.Follow, ActorCapability.Movement))
            {
                ResetFollowerTurn();
                return;
            }
            if (!follower.IsAlive) return;
            if (trail.Count == 0 || Vector2.Distance(trail[trail.Count - 1], Leader.Point) > BattleDemoGeometry.TrailSampleDistance) trail.Add(Leader.Point);
            while (trail.Count > BattleDemoGeometry.MaximumTrailSamples) trail.RemoveAt(0);
            var remaining = config.FollowDistance;
            var target = trail[0];
            var segmentEnd = Leader.Point;
            for (var index = trail.Count - 1; index >= 0; index--)
            {
                var segmentStart = trail[index];
                var segment = Vector2.Distance(segmentEnd, segmentStart);
                if (segment >= remaining)
                {
                    target = Vector2.Lerp(segmentEnd, segmentStart, remaining / segment);
                    break;
                }

                remaining -= segment;
                segmentEnd = segmentStart;
            }
            var delta = FollowerDelta(follower.Point, target, config.FollowerSpeed * dt);
            MoveActor(follower, SafeDelta(follower.Point, delta), dt);
            if (Vector2.Distance(follower.Point, Leader.Point) > config.FollowerRecoveryDistance) lostFollowerTime += dt; else lostFollowerTime = 0;
            if (lostFollowerTime < config.FollowerRecoverySeconds) return;
            foreach (var offset in config.DeploymentOffsets)
            {
                var candidate = Leader.Point + offset;
                if (Vector2.Distance(candidate, Leader.Point) < BattleDemoGeometry.MinimumSeparation ||
                    !geometry.ContainsGround(candidate) || actors.Values.AnyActorOccupies(candidate, follower.ActorId)) continue;
                if (space.IsPointWalkable(Point(Leader.Point), BattleDemoGeometry.NavigationRadius) && space.IsPointWalkable(Point(candidate), BattleDemoGeometry.NavigationRadius))
                {
                    var path = space.FindPath(Point(Leader.Point), Point(candidate), BattleDemoGeometry.NavigationRadius);
                    if (path.Status != BattlePathStatus.Complete) continue;
                }
                else if ((SafeDelta(Leader.Point, offset) - offset).sqrMagnitude > 0.000001f) continue;
                follower.SetPosition(candidate); lostFollowerTime = 0; ResetTrail(); return;
            }
            lostFollowerTime = 0;
            report("队友无法在附近合法归队，保持实际位置。");
        }

        private Vector2 FollowerDelta(Vector2 origin, Vector2 target, float maximumDistance)
        {
            var destination = target;
            var start = Point(origin);
            if (space.IsPointWalkable(start, BattleDemoGeometry.NavigationRadius)
                && space.IsPointWalkable(Point(target), BattleDemoGeometry.NavigationRadius))
            {
                var path = space.FindPath(start, Point(target), BattleDemoGeometry.NavigationRadius);
                if (path.Status == BattlePathStatus.Complete && path.Points.Count > 1)
                {
                    destination = origin;
                    for (var index = path.Points.Count - 1; index > 0; index--)
                    {
                        var waypoint = path.Points[index];
                        if (!space.IsPathWalkable(new[] { start, waypoint }, BattleDemoGeometry.NavigationRadius))
                        {
                            continue;
                        }

                        destination = new Vector2((float)waypoint.X, (float)waypoint.Z);
                        break;
                    }
                }
            }

            return Vector2.ClampMagnitude(destination - origin, maximumDistance);
        }

        private Vector2 GroundInput(Vector2 input)
        {
            var normalized = Vector2.ClampMagnitude(input, 1);
            var right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
            var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            var direction = right * normalized.x + forward * normalized.y;
            return new Vector2(direction.x, direction.z);
        }

        private Vector2 SafeDelta(Vector2 origin, Vector2 desired) => geometry.SafeDelta(origin, desired);

        private static BattlePoint Point(Vector2 value) => new BattlePoint(value.x, value.y);
    }

    internal static class BattleDemoActorOccupancy
    {
        public static bool AnyActorOccupies(this ICollection<BattleDemoActor> actors, Vector2 candidate, int excludedId)
        {
            foreach (var actor in actors)
                if (actor.ActorId != excludedId && actor.IsAlive && actor.Root.activeSelf && Vector2.Distance(actor.Point, candidate) < BattleDemoGeometry.MinimumSeparation) return true;
            return false;
        }
    }
}
