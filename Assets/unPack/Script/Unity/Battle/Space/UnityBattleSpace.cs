using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using ATFramework.Battle;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace ATFramework.Unity.Battle.Space
{
    /// <summary>
    /// Unity main-thread adapter for immutable planar geometry. Does not store actors or occupancy.
    /// Each instance owns an agent type, NavMeshDataInstance and physical rule walls.
    /// </summary>
    public sealed class UnityBattleSpace : IBattleSpace, IDisposable
    {
        private const float VoxelSize = 0.025f;
        // Recast simplifies its voxel contour. Reserve two voxels in the bake source so
        // a native corner chord cannot cut inside the exact 0.35 m physical wall clearance.
        // The agent radius stays 0.35; physical walls and authoritative geometry are unchanged.
        private const float BakeObstaclePadding = VoxelSize * 2;
        private const float SurfaceProbeDistance = 0.15f;
        // Only absorbs XZ conversion noise. Sampled XZ is never substituted for a requested point.
        private const double ProjectionTolerance = 0.0001;
        private const double GeometryPrecision = 0.0000001;
        private const int WalkableArea = 0;
        private const int NotWalkableArea = 1;
        private static long nextMapVersion;

        private readonly UnityBattleSpaceConfiguration configuration;
        private readonly int threadId;
        private readonly List<BoxCollider> ruleWalls = new List<BoxCollider>();
        private readonly NavMeshPath nativePath = new NavMeshPath();
        private NavMeshData navMeshData;
        private NavMeshDataInstance navMeshInstance;
        private NavMeshQueryFilter filter;
        private bool ownsAgentSettings;
        private bool disposed;
        private long pathQueries, pointQueries, validationQueries, lineQueries, nativeQueries, elapsedTicks;

        public long MapVersion { get; }
        public GameObject Root { get; private set; }
        public int AgentTypeId { get; private set; }
        public UnityBattleSpaceConfiguration Configuration => configuration;
        public BattleLineOfSightQuery LastLineOfSightQuery { get; private set; }
        public BattleSpaceQueryStatistics QueryStatistics => new BattleSpaceQueryStatistics(
            pathQueries, pointQueries, validationQueries, lineQueries, nativeQueries, elapsedTicks);

        public UnityBattleSpace(UnityBattleSpaceConfiguration configuration, Transform parent = null)
        {
            this.configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            threadId = Thread.CurrentThread.ManagedThreadId;
            MapVersion = Interlocked.Increment(ref nextMapVersion);
            try
            {
                Root = new GameObject("BattleSpaceRules");
                if (parent != null) Root.transform.SetParent(parent, true);
                Root.AddComponent<UnityBattleSpaceLifetime>().Initialize(this);
                BuildRuleWalls();
                BuildNavigation();
                Physics.SyncTransforms();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
        {
            EnsureAvailable();
            pathQueries++;
            var started = Stopwatch.GetTimestamp();
            try
            {
                if (!SupportsNavigationRadius(actorRadius)) return Invalid("radius.unsupported");
                if (!TrySurfacePoint(start, actorRadius, out var source)) return Invalid("start.not_walkable");
                if (!TrySurfacePoint(destination, actorRadius, out var target)) return Invalid("destination.not_walkable");
                if (start == destination)
                    return new BattlePathResult(BattlePathStatus.Complete, new[] { start });
                nativePath.ClearCorners();
                nativeQueries++;
                var found = NavMesh.CalculatePath(source, target, filter, nativePath);
                var nativeStatus = nativePath.status;
                if (!found || nativeStatus == NavMeshPathStatus.PathInvalid) return Invalid("navmesh.path_invalid");
                var corners = nativePath.corners;
                if (corners.Length == 0) return Invalid("navmesh.no_corners");
                var points = new List<BattlePoint>(corners.Length + 1);
                foreach (var corner in corners) points.Add(new BattlePoint(corner.x, corner.z));
                if (points[0].DistanceTo(start) > ProjectionTolerance) return Invalid("navmesh.start_mismatch");
                points[0] = start;
                if (nativeStatus == NavMeshPathStatus.PathComplete)
                {
                    if (points[points.Count - 1].DistanceTo(destination) > ProjectionTolerance)
                        return Invalid("navmesh.destination_mismatch");
                    // Preserve the exact intent coordinates; the probe only verifies membership.
                    points[points.Count - 1] = destination;
                    if (points.Count == 1 && start != destination) points.Insert(0, start);
                }
                if (!ValidatePath(points, actorRadius, out var reason))
                    return new BattlePathResult(BattlePathStatus.Invalid, points, reason);
                return new BattlePathResult(
                    nativeStatus == NavMeshPathStatus.PathComplete ? BattlePathStatus.Complete : BattlePathStatus.Partial,
                    points, nativeStatus == NavMeshPathStatus.PathComplete ? "" : "navmesh.path_partial");
            }
            finally { elapsedTicks += Stopwatch.GetTimestamp() - started; }
        }

        public bool IsPointWalkable(BattlePoint point, double actorRadius)
        {
            EnsureAvailable();
            pointQueries++;
            var started = Stopwatch.GetTimestamp();
            try
            {
                // Radius zero is a ground skill centre, not another supported navigation bake.
                if (actorRadius == 0) return IsGeometryPointLegal(point, 0);
                return SupportsNavigationRadius(actorRadius) && TrySurfacePoint(point, actorRadius, out _);
            }
            finally { elapsedTicks += Stopwatch.GetTimestamp() - started; }
        }

        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
        {
            EnsureAvailable();
            validationQueries++;
            var started = Stopwatch.GetTimestamp();
            try { return SupportsNavigationRadius(actorRadius) && ValidatePath(path, actorRadius, out _); }
            finally { elapsedTicks += Stopwatch.GetTimestamp() - started; }
        }

        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            EnsureAvailable();
            lineQueries++;
            var started = Stopwatch.GetTimestamp();
            try
            {
                if (!CanConvert(start) || !CanConvert(destination))
                {
                    LastLineOfSightQuery = new BattleLineOfSightQuery(default, default, true,
                        "invalid.endpoints", default, configuration.RuleWallLayer);
                    return false;
                }
                var source = ToWorld(start, configuration.GroundHeight + configuration.LineOfSightHeight);
                var target = ToWorld(destination, source.y);
                var delta = target - source;
                var distance = delta.magnitude;
                if (float.IsNaN(distance) || float.IsInfinity(distance))
                {
                    LastLineOfSightQuery = new BattleLineOfSightQuery(source, target, true,
                        "invalid.ray_length", source, configuration.RuleWallLayer);
                    return false;
                }
                var blocked = false;
                var nearest = distance;
                var hitName = "";
                var hitPoint = target;
                var ray = new Ray(source, distance > 0 ? delta / distance : Vector3.forward);
                // Query only this map's registered rule walls. Units and decoration cannot occlude,
                // even if a caller accidentally gives them the same Unity layer.
                foreach (var wall in ruleWalls)
                {
                    if (Contains(wall.bounds, source) || Contains(wall.bounds, target))
                    {
                        blocked = true;
                        hitName = wall.name;
                        hitPoint = Contains(wall.bounds, source) ? source : target;
                        nearest = 0;
                        break;
                    }
                    if (distance == 0) continue;
                    nativeQueries++;
                    if (wall.Raycast(ray, out var hit, distance) && hit.distance <= nearest)
                    {
                        blocked = true;
                        nearest = hit.distance;
                        hitPoint = hit.point;
                        hitName = wall.name;
                    }
                }
                LastLineOfSightQuery = new BattleLineOfSightQuery(source, target, blocked,
                    hitName, hitPoint, configuration.RuleWallLayer);
                return !blocked;
            }
            finally { elapsedTicks += Stopwatch.GetTimestamp() - started; }
        }

        public void ResetQueryStatistics()
        {
            EnsureAvailable();
            pathQueries = pointQueries = validationQueries = lineQueries = nativeQueries = elapsedTicks = 0;
        }

        public void Dispose()
        {
            if (disposed) return;
            EnsureThread();
            disposed = true;
            if (navMeshInstance.valid) navMeshInstance.Remove();
            if (navMeshData != null) DestroyOwned(navMeshData);
            if (ownsAgentSettings) NavMesh.RemoveSettings(AgentTypeId);
            ownsAgentSettings = false;
            ruleWalls.Clear();
            if (Root != null)
            {
                Root.SetActive(false);
                DestroyOwned(Root);
            }
            Root = null;
        }

        internal void ReleaseAfterRootDestroyed()
        {
            Root = null;
            Dispose();
        }

        private void BuildRuleWalls()
        {
            for (var i = 0; i < configuration.Walls.Count; i++)
            {
                var value = configuration.Walls[i];
                var child = new GameObject("RuleWall_" + i) { layer = configuration.RuleWallLayer };
                child.transform.SetParent(Root.transform, false);
                child.transform.SetPositionAndRotation(value.center, Quaternion.identity);
                var collider = child.AddComponent<BoxCollider>();
                collider.size = value.size;
                ruleWalls.Add(collider);
            }
        }

        private void BuildNavigation()
        {
            var settings = NavMesh.CreateSettings();
            ownsAgentSettings = true;
            AgentTypeId = settings.agentTypeID;
            settings.agentRadius = (float)UnityBattleSpaceConfiguration.SupportedActorRadius;
            settings.agentHeight = 1.8f;
            settings.agentClimb = 0.2f;
            settings.agentSlope = 45;
            settings.overrideVoxelSize = true;
            settings.voxelSize = VoxelSize;
            settings.overrideTileSize = true;
            settings.tileSize = 256;
            settings.minRegionArea = 0;
            var sources = new List<NavMeshBuildSource>();
            var bounds = new Bounds();
            var hasBounds = false;
            foreach (var area in configuration.GroundAreas)
            {
                var ground = new Bounds(new Vector3(area.center.x, configuration.GroundHeight - 0.1f, area.center.y),
                    new Vector3(area.width, 0.2f, area.height));
                AddSource(sources, ground, WalkableArea);
                if (!hasBounds) { bounds = ground; hasBounds = true; }
                else bounds.Encapsulate(ground);
            }
            foreach (var wall in configuration.Walls)
            {
                var navigationWall = wall;
                navigationWall.Expand(new Vector3(BakeObstaclePadding * 2, 0, BakeObstaclePadding * 2));
                AddSource(sources, navigationWall, NotWalkableArea);
                bounds.Encapsulate(navigationWall);
            }
            bounds.Expand(new Vector3(1, settings.agentHeight * 2, 1));
            navMeshData = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (navMeshData == null) throw new InvalidOperationException("规则灰盒 NavMesh 烘焙失败或没有可行走表面。");
            navMeshData.name = "BattleSpaceNavMesh_" + MapVersion;
            navMeshInstance = NavMesh.AddNavMeshData(navMeshData);
            if (!navMeshInstance.valid) throw new InvalidOperationException("规则灰盒 NavMesh 注册失败。");
            navMeshInstance.owner = Root;
            filter = new NavMeshQueryFilter { agentTypeID = AgentTypeId, areaMask = 1 << WalkableArea };
        }

        private static void AddSource(List<NavMeshBuildSource> sources, Bounds bounds, int area) => sources.Add(new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box,
            transform = Matrix4x4.TRS(bounds.center, Quaternion.identity, Vector3.one),
            size = bounds.size,
            area = area
        });

        private bool TrySurfacePoint(BattlePoint point, double radius, out Vector3 surface)
        {
            surface = default;
            if (!IsGeometryPointLegal(point, radius)) return false;
            nativeQueries++;
            if (!NavMesh.SamplePosition(ToWorld(point, configuration.GroundHeight), out var hit, SurfaceProbeDistance, filter))
                return false;
            if (new BattlePoint(hit.position.x, hit.position.z).DistanceTo(point) > ProjectionTolerance) return false;
            // Keep input XZ, use only the actual navmesh height for the native query.
            surface = ToWorld(point, hit.position.y);
            return true;
        }

        private bool IsGeometryPointLegal(BattlePoint point, double radius)
        {
            if (!CanConvert(point) || !InsideInset(point, configuration.BattleArea, radius)) return false;
            var onGround = false;
            foreach (var ground in configuration.GroundAreas)
                if (InsideInset(point, ground, 0)) { onGround = true; break; }
            if (!onGround) return false;
            foreach (var wall in configuration.Walls)
            {
                var rectangle = WallRectangle(wall);
                if (InsideInset(point, rectangle, 0)) return false;
                if (ViolatesWallClearance(PointRectangleDistanceSquared(point, rectangle), radius))
                    return false;
            }
            return true;
        }

        private bool ValidatePath(IReadOnlyList<BattlePoint> path, double radius, out string reason)
        {
            reason = "path.empty";
            if (path == null || path.Count == 0) return false;
            for (var i = 0; i < path.Count; i++)
            {
                if (!InsideInset(path[i], configuration.BattleArea, radius))
                { reason = "path.outside_battle_area"; return false; }
                if (!TrySurfacePoint(path[i], radius, out var current))
                { reason = "path.point_not_walkable"; return false; }
                if (i == 0) continue;
                var previous = path[i - 1];
                // A rectangle is convex: coordinate extrema certify the entire continuous segment.
                // Wall distance and the native navmesh ray then check all interior points as well.
                if (!SegmentInsideInset(previous, path[i], configuration.BattleArea, radius))
                { reason = "path.outside_battle_area"; return false; }
                foreach (var wall in configuration.Walls)
                    if (ViolatesWallClearance(SegmentRectangleDistanceSquared(previous, path[i], WallRectangle(wall)), radius))
                    { reason = "path.wall_clearance"; return false; }
                if (!TrySurfacePoint(previous, radius, out var source))
                { reason = "path.point_not_walkable"; return false; }
                if (!IsNavigationSegmentClear(source, current))
                { reason = "path.segment_not_walkable"; return false; }
            }
            reason = "";
            return true;
        }

        private bool IsNavigationSegmentClear(Vector3 source, Vector3 destination)
        {
            nativeQueries++;
            if (!NavMesh.Raycast(source, destination, out var hit, filter)) return true;
            if (AtQueryEndpoint(hit.position, destination)) return true;
            // A native corner can lie on a contour vertex shared by multiple polygons.
            // Reversing tests the same complete segment when the first direction starts
            // in the wrong edge polygon; a real floor gap blocks both directions.
            nativeQueries++;
            return !NavMesh.Raycast(destination, source, out var reverseHit, filter) || AtQueryEndpoint(reverseHit.position, source);
        }

        private static bool AtQueryEndpoint(Vector3 hit, Vector3 endpoint) =>
            new BattlePoint(hit.x, hit.z).DistanceTo(new BattlePoint(endpoint.x, endpoint.z)) <= ProjectionTolerance;

        private static bool SupportsNavigationRadius(double radius) =>
            radius == UnityBattleSpaceConfiguration.SupportedActorRadius;
        private static bool CanConvert(BattlePoint value) => value.IsFinite &&
            Math.Abs(value.X) <= float.MaxValue && Math.Abs(value.Z) <= float.MaxValue;
        private static Vector3 ToWorld(BattlePoint value, float y) => new Vector3((float)value.X, y, (float)value.Z);
        private static BattlePathResult Invalid(string diagnostic) =>
            new BattlePathResult(BattlePathStatus.Invalid, Array.Empty<BattlePoint>(), diagnostic);
        private static Rect WallRectangle(Bounds value) => Rect.MinMaxRect(value.min.x, value.min.z, value.max.x, value.max.z);
        private static bool InsideInset(BattlePoint point, Rect area, double radius) => point.IsFinite &&
            point.X >= area.xMin + radius && point.X <= area.xMax - radius &&
            point.Z >= area.yMin + radius && point.Z <= area.yMax - radius;
        private static bool SegmentInsideInset(BattlePoint a, BattlePoint b, Rect area, double radius) =>
            a.IsFinite && b.IsFinite &&
            Math.Min(a.X, b.X) >= area.xMin + radius && Math.Max(a.X, b.X) <= area.xMax - radius &&
            Math.Min(a.Z, b.Z) >= area.yMin + radius && Math.Max(a.Z, b.Z) <= area.yMax - radius;
        private static bool Contains(Bounds value, Vector3 point) =>
            point.x >= value.min.x && point.x <= value.max.x && point.y >= value.min.y &&
            point.y <= value.max.y && point.z >= value.min.z && point.z <= value.max.z;

        private static bool ViolatesWallClearance(double distanceSquared, double radius)
        {
            // GeometryPrecision is a distance (0.1 micrometre), not a squared distance.
            // Native float coordinates such as 2.3499999046 must be compared in matching units.
            var minimum = Math.Max(0, radius - GeometryPrecision);
            return distanceSquared < minimum * minimum;
        }

        private static double PointRectangleDistanceSquared(BattlePoint point, Rect area)
        {
            var x = Math.Max(area.xMin - point.X, Math.Max(0, point.X - area.xMax));
            var z = Math.Max(area.yMin - point.Z, Math.Max(0, point.Z - area.yMax));
            return x * x + z * z;
        }

        private static double SegmentRectangleDistanceSquared(BattlePoint a, BattlePoint b, Rect area)
        {
            var enter = 0.0;
            var exit = 1.0;
            if (ClipAxis(a.X, b.X - a.X, area.xMin, area.xMax, ref enter, ref exit) &&
                ClipAxis(a.Z, b.Z - a.Z, area.yMin, area.yMax, ref enter, ref exit)) return 0;
            var minimum = Math.Min(PointRectangleDistanceSquared(a, area), PointRectangleDistanceSquared(b, area));
            minimum = Math.Min(minimum, PointSegmentDistanceSquared(new BattlePoint(area.xMin, area.yMin), a, b));
            minimum = Math.Min(minimum, PointSegmentDistanceSquared(new BattlePoint(area.xMin, area.yMax), a, b));
            minimum = Math.Min(minimum, PointSegmentDistanceSquared(new BattlePoint(area.xMax, area.yMin), a, b));
            return Math.Min(minimum, PointSegmentDistanceSquared(new BattlePoint(area.xMax, area.yMax), a, b));
        }

        private static bool ClipAxis(double origin, double delta, double minimum, double maximum, ref double enter, ref double exit)
        {
            if (delta == 0) return origin >= minimum && origin <= maximum;
            var first = (minimum - origin) / delta;
            var second = (maximum - origin) / delta;
            enter = Math.Max(enter, Math.Min(first, second));
            exit = Math.Min(exit, Math.Max(first, second));
            return enter <= exit;
        }

        private static double PointSegmentDistanceSquared(BattlePoint point, BattlePoint a, BattlePoint b)
        {
            var x = b.X - a.X;
            var z = b.Z - a.Z;
            var lengthSquared = x * x + z * z;
            var t = lengthSquared == 0 ? 0 : Math.Max(0, Math.Min(1, ((point.X - a.X) * x + (point.Z - a.Z) * z) / lengthSquared));
            var dx = point.X - (a.X + t * x);
            var dz = point.Z - (a.Z + t * z);
            return dx * dx + dz * dz;
        }

        private void EnsureAvailable()
        {
            EnsureThread();
            if (disposed || Root == null) throw new ObjectDisposedException(nameof(UnityBattleSpace));
            var transform = Root.transform;
            if (!Root.activeInHierarchy || transform.position.sqrMagnitude > 0.00000001f ||
                Quaternion.Angle(transform.rotation, Quaternion.identity) > 0.0001f ||
                (transform.lossyScale - Vector3.one).sqrMagnitude > 0.00000001f)
                throw new InvalidOperationException("规则几何创建后不能移动、缩放、旋转或停用；需要用新配置重建空间。");
            for (var i = 0; i < ruleWalls.Count; i++)
            {
                var wall = ruleWalls[i];
                var expected = configuration.Walls[i];
                if (wall == null || !wall.enabled || wall.isTrigger ||
                    wall.gameObject.layer != configuration.RuleWallLayer ||
                    (wall.bounds.center - expected.center).sqrMagnitude > 0.00000001f ||
                    (wall.bounds.size - expected.size).sqrMagnitude > 0.00000001f)
                    throw new InvalidOperationException("规则墙体创建后不能修改；需要用新配置重建空间。");
            }
        }

        private void EnsureThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != threadId)
                throw new InvalidOperationException("UnityBattleSpace 只允许在创建它的 Unity 主线程上查询和释放。");
        }

        private static void DestroyOwned(Object value)
        {
            if (UnityEngine.Application.isPlaying) Object.Destroy(value);
            else Object.DestroyImmediate(value);
        }
    }
}
