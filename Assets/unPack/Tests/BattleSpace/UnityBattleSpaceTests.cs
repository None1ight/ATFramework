using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Space;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ATFramework.Tests.BattleSpace
{
    /// <summary>Real runtime NavMesh builds and real BoxCollider rays; no fake spatial port.</summary>
    public sealed class UnityBattleSpaceTests
    {
        private readonly List<UnityBattleSpace> spaces = new List<UnityBattleSpace>();
        private Scene testScene;

        [SetUp]
        public void CreateIndependentGreyboxScene()
        {
            // A preview scene is allowed even when the editor's active scene is untitled.
            // Keep that active scene and its unsaved contents untouched.
            testScene = EditorSceneManager.NewPreviewScene();
            testScene.name = "BattleSpaceTests_" + Guid.NewGuid().ToString("N");
        }

        [TearDown]
        public void ReleaseOnlyOwnedGeometryAndNavMesh()
        {
            for (var i = spaces.Count - 1; i >= 0; i--) spaces[i].Dispose();
            spaces.Clear();
            if (testScene.IsValid() && testScene.isLoaded) EditorSceneManager.ClosePreviewScene(testScene);
        }

        [Test]
        public void WallDetourReturnsCompleteCornersAndActualLongerLength()
        {
            var space = Create();
            var start = new BattlePoint(-2, 0);
            var destination = new BattlePoint(3, 0);
            var path = space.FindPath(start, destination, 0.35);
            if (path.Status != BattlePathStatus.Complete)
            {
                TestContext.WriteLine("NavMesh path: " + string.Join(" -> ", path.Points));
                var filter = new NavMeshQueryFilter { agentTypeID = space.AgentTypeId, areaMask = 1 };
                Vector3? previous = null;
                foreach (var point in path.Points)
                {
                    var sampled = NavMesh.SamplePosition(new Vector3((float)point.X, 0, (float)point.Z), out var hit, 0.15f, filter);
                    TestContext.WriteLine("point=" + point + " walkable=" + space.IsPointWalkable(point, 0.35) +
                        " native=" + sampled + " sample=" + hit.position.ToString("R") +
                        " sampleXZDelta=" + new BattlePoint(hit.position.x, hit.position.z).DistanceTo(point));
                    if (previous.HasValue && sampled)
                    {
                        var blocked = NavMesh.Raycast(previous.Value, hit.position, out var edgeHit, filter);
                        var reverseBlocked = NavMesh.Raycast(hit.position, previous.Value, out var reverseHit, filter);
                        TestContext.WriteLine("edge " + previous.Value.ToString("R") + " -> " + hit.position.ToString("R") +
                            " blocked=" + blocked + " hit=" + edgeHit.position.ToString("R") +
                            " toDestination=" + Vector3.Distance(edgeHit.position, hit.position) +
                            " reverseBlocked=" + reverseBlocked + " reverseHit=" + reverseHit.position.ToString("R") +
                            " reverseToDestination=" + Vector3.Distance(reverseHit.position, previous.Value));
                    }
                    previous = sampled ? hit.position : (Vector3?)null;
                }
            }
            Assert.That(path.Status, Is.EqualTo(BattlePathStatus.Complete), path.Diagnostic);
            Assert.That(path.Points.Count, Is.GreaterThan(2));
            Assert.That(path.Points[0], Is.EqualTo(start));
            Assert.That(path.Points[path.Points.Count - 1], Is.EqualTo(destination));
            Assert.That(Length(path.Points), Is.GreaterThan(start.DistanceTo(destination) + 1));
            Assert.That(space.IsPathWalkable(path.Points, 0.35), Is.True);
            AssertPhysicalWallClearance(space, path.Points);
            Assert.That(space.HasLineOfSight(start, destination), Is.False);
        }

        [Test]
        public void StationaryPathStillRequiresRealWalkableGroundAndHasZeroLength()
        {
            var space = Create();
            var point = new BattlePoint(-3, 3);
            var result = space.FindPath(point, point, 0.35);
            Assert.That(result.Status, Is.EqualTo(BattlePathStatus.Complete), result.Diagnostic);
            Assert.That(Length(result.Points), Is.EqualTo(0));
            Assert.That(space.IsPathWalkable(result.Points, 0.35), Is.True);
            var wall = new BattlePoint(0.5, 0);
            Assert.That(space.FindPath(wall, wall, 0.35).Status, Is.EqualTo(BattlePathStatus.Invalid));
        }

        [Test]
        public void CompleteEndpointsKeepDoublePrecisionAndReturnedPathCannotBeEdited()
        {
            var space = Create();
            var start = new BattlePoint(-4.012345678901, 3.123456789012);
            var destination = new BattlePoint(-1.123456789012, 3.234567890123);
            var path = space.FindPath(start, destination, 0.35);
            Assert.That(path.Status, Is.EqualTo(BattlePathStatus.Complete), path.Diagnostic);
            Assert.That(path.Points[0], Is.EqualTo(start));
            Assert.That(path.Points[path.Points.Count - 1], Is.EqualTo(destination));
            Assert.Throws<NotSupportedException>(() => ((IList<BattlePoint>)path.Points)[0] = default);
        }

        [TestCase(0.5, 0)]
        [TestCase(-0.1, 0)]
        [TestCase(-7.01, 0)]
        [TestCase(0, 6.01)]
        [TestCase(double.NaN, 0)]
        [TestCase(double.PositiveInfinity, 0)]
        public void IllegalClicksAreRejectedWithoutNearestPointSubstitution(double x, double z)
        {
            var space = Create();
            var point = new BattlePoint(x, z);
            Assert.That(space.IsPointWalkable(point, 0.35), Is.False);
            var result = space.FindPath(new BattlePoint(-3, 0), point, 0.35);
            Assert.That(result.Status, Is.EqualTo(BattlePathStatus.Invalid));
            Assert.That(result.Points, Is.Empty);
        }

        [Test]
        public void DisconnectedRealNavMeshIslandsReturnPartialAndUnwalkableSourceReturnsInvalid()
        {
            var configuration = new UnityBattleSpaceConfiguration(new Rect(-6, -4, 12, 8),
                new[] { new Rect(-6, -4, 5, 8), new Rect(1, -4, 5, 8) }, null);
            var space = Create(configuration);
            var start = new BattlePoint(-3, 0);
            var destination = new BattlePoint(3, 0);
            Assert.That(space.IsPointWalkable(start, 0.35), Is.True);
            Assert.That(space.IsPointWalkable(destination, 0.35), Is.True);
            var partial = space.FindPath(start, destination, 0.35);
            Assert.That(partial.Status, Is.EqualTo(BattlePathStatus.Partial), partial.Diagnostic);
            Assert.That(partial.Points[partial.Points.Count - 1], Is.Not.EqualTo(destination));
            var invalid = space.FindPath(new BattlePoint(0, 0), destination, 0.35);
            Assert.That(invalid.Status, Is.EqualTo(BattlePathStatus.Invalid));
            Assert.That(invalid.Diagnostic, Is.EqualTo("start.not_walkable"));
        }

        [Test]
        public void NavMeshCompleteDetourOutsideInsetBattleAreaIsStillRejected()
        {
            var configuration = new UnityBattleSpaceConfiguration(new Rect(-4, -2, 8, 4),
                new[] { new Rect(-6, -5, 12, 10) },
                new[] { new Bounds(new Vector3(0, 1, 0), new Vector3(0.8f, 2, 5)) });
            var space = Create(configuration);
            var filter = new NavMeshQueryFilter { agentTypeID = space.AgentTypeId, areaMask = 1 };
            var native = new NavMeshPath();
            Assert.That(NavMesh.CalculatePath(new Vector3(-2, 0, 0), new Vector3(2, 0, 0), filter, native), Is.True);
            Assert.That(native.status, Is.EqualTo(NavMeshPathStatus.PathComplete));
            var result = space.FindPath(new BattlePoint(-2, 0), new BattlePoint(2, 0), 0.35);
            Assert.That(result.Status, Is.EqualTo(BattlePathStatus.Invalid));
            Assert.That(result.Diagnostic, Is.EqualTo("path.outside_battle_area"));
        }

        [Test]
        public void WholeSegmentsRejectCrossingWallsAndInsetBoundaryIsInclusive()
        {
            var space = Create();
            Assert.That(space.IsPathWalkable(new[] { new BattlePoint(-2, 0), new BattlePoint(3, 0) }, 0.35), Is.False);
            Assert.That(space.IsPointWalkable(new BattlePoint(-6.65, 5.65), 0.35), Is.True);
            Assert.That(space.IsPointWalkable(new BattlePoint(-6.650001, 5.65), 0.35), Is.False);
            Assert.That(space.IsPointWalkable(new BattlePoint(-6.65, 5.650001), 0.35), Is.False);
            Assert.That(space.IsPathWalkable(new[] { new BattlePoint(-6.65, -5.65), new BattlePoint(-6.65, 5.65) }, 0.35), Is.True);
            Assert.That(space.IsPathWalkable(new[] { new BattlePoint(-5, 0), new BattlePoint(-5, 5.7), new BattlePoint(-4, 0) }, 0.35), Is.False);
        }

        [Test]
        public void SegmentValidationRejectsFloorGapEvenWhenBothEndsAreWalkable()
        {
            var space = Create(new UnityBattleSpaceConfiguration(new Rect(-6, -4, 12, 8),
                new[] { new Rect(-6, -4, 5, 8), new Rect(1, -4, 5, 8) }, null));
            Assert.That(space.IsPathWalkable(new[] { new BattlePoint(-3, 0), new BattlePoint(3, 0) }, 0.35), Is.False);
        }

        [Test]
        public void NarrowCorridorFitsTheBaked035RadiusAndOtherRadiiAreNotPretendedSupported()
        {
            var space = Create(new UnityBattleSpaceConfiguration(new Rect(-4, -3, 8, 6),
                new[] { new Rect(-4, -3, 8, 6) }, new[]
                {
                    new Bounds(new Vector3(0, 1, -1.725f), new Vector3(8, 2, 2.55f)),
                    new Bounds(new Vector3(0, 1, 1.725f), new Vector3(8, 2, 2.55f))
                }));
            var start = new BattlePoint(-2, 0);
            var end = new BattlePoint(2, 0);
            Assert.That(space.FindPath(start, end, 0.35).Status, Is.EqualTo(BattlePathStatus.Complete));
            foreach (var radius in new[] { 0.0, 0.2, 0.35001, 0.6, double.NaN, double.PositiveInfinity })
            {
                Assert.That(space.FindPath(start, end, radius).Status, Is.EqualTo(BattlePathStatus.Invalid));
                Assert.That(space.IsPathWalkable(new[] { start, end }, radius), Is.False);
                if (radius != 0) Assert.That(space.IsPointWalkable(start, radius), Is.False);
            }
        }

        [Test]
        public void ZeroRadiusSkillCentresUseGroundGeometryWithoutClaimingAnotherNavigationRadius()
        {
            var space = Create();
            Assert.That(space.IsPointWalkable(new BattlePoint(-0.1, 0), 0), Is.True);
            Assert.That(space.IsPointWalkable(new BattlePoint(-0.1, 0), 0.35), Is.False);
            Assert.That(space.IsPointWalkable(new BattlePoint(-7, 0), 0), Is.True);
            Assert.That(space.IsPointWalkable(new BattlePoint(-7.000001, 0), 0), Is.False);
            Assert.That(space.IsPointWalkable(new BattlePoint(0.5, 0), 0), Is.False);
        }

        [Test]
        public void PhysicalRuleWallsBlockLineOfSightAndDebugRayReportsTheHit()
        {
            var space = Create();
            Assert.That(space.HasLineOfSight(new BattlePoint(-1, 0), new BattlePoint(2, 0)), Is.False);
            var query = space.LastLineOfSightQuery;
            Assert.That(query.Start, Is.EqualTo(new Vector3(-1, 1, 0)));
            Assert.That(query.Destination, Is.EqualTo(new Vector3(2, 1, 0)));
            Assert.That(query.HitWall, Is.EqualTo("RuleWall_0"));
            Assert.That(query.HitPoint.x, Is.EqualTo(0).Within(0.0001));
            Assert.That(query.RuleWallLayer, Is.EqualTo(31));
            Assert.That(space.HasLineOfSight(new BattlePoint(-1, 3), new BattlePoint(2, 3)), Is.True);
            Assert.That(space.HasLineOfSight(new BattlePoint(0.5, 0), new BattlePoint(2, 0)), Is.False);
            Assert.That(space.HasLineOfSight(new BattlePoint(-1, 3), new BattlePoint(-1, 3)), Is.True);
        }

        [Test]
        public void UnitsAndDecorationDoNotBlockEvenWhenAccidentallyOnTheSameWallLayer()
        {
            var space = Create();
            var decoration = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(decoration, testScene);
            decoration.name = "DecorationIsNotARuleWall";
            decoration.transform.position = new Vector3(-2, 1, 3);
            decoration.layer = 0;
            var unit = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(unit, testScene);
            unit.name = "ActorIsNotARuleWall";
            unit.transform.position = new Vector3(0, 1, 3);
            unit.layer = 31;
            Physics.SyncTransforms();
            var ray = new Ray(new Vector3(-4, 1, 3), Vector3.right);
            Assert.That(decoration.GetComponent<Collider>().Raycast(ray, out _, 7), Is.True);
            Assert.That(unit.GetComponent<Collider>().Raycast(ray, out _, 7), Is.True);
            Assert.That(space.HasLineOfSight(new BattlePoint(-4, 3), new BattlePoint(3, 3)), Is.True);
        }

        [Test]
        public void QueryMetricsCountEachPortCallOnceAndIncludeNativeWork()
        {
            var space = Create();
            space.ResetQueryStatistics();
            var path = space.FindPath(new BattlePoint(-3, 3), new BattlePoint(-1, 3), 0.35);
            Assert.That(path.Status, Is.EqualTo(BattlePathStatus.Complete), path.Diagnostic);
            space.IsPointWalkable(new BattlePoint(-3, 3), 0.35);
            space.IsPathWalkable(path.Points, 0.35);
            space.HasLineOfSight(new BattlePoint(-3, 3), new BattlePoint(-1, 3));
            var metrics = space.QueryStatistics;
            Assert.That(metrics.PathQueries, Is.EqualTo(1));
            Assert.That(metrics.PointQueries, Is.EqualTo(1));
            Assert.That(metrics.PathValidationQueries, Is.EqualTo(1));
            Assert.That(metrics.LineOfSightQueries, Is.EqualTo(1));
            Assert.That(metrics.TotalQueries, Is.EqualTo(4));
            Assert.That(metrics.NativeQueries, Is.GreaterThan(4));
            Assert.That(metrics.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void DestroyingOneSpaceReleasesItsDataWithoutRemovingAnotherSpace()
        {
            var initialSettingsCount = NavMesh.GetSettingsCount();
            var first = Create();
            var second = Create();
            Assert.That(first.AgentTypeId, Is.Not.EqualTo(second.AgentTypeId));
            Assert.That(second.MapVersion, Is.GreaterThan(first.MapVersion));
            Object.DestroyImmediate(first.Root);
            Assert.Throws<ObjectDisposedException>(() => first.IsPointWalkable(new BattlePoint(-3, 3), 0.35));
            Assert.That(second.FindPath(new BattlePoint(-3, 3), new BattlePoint(-1, 3), 0.35).Status,
                Is.EqualTo(BattlePathStatus.Complete));
            second.Dispose();
            second.Dispose();
            Assert.That(NavMesh.GetSettingsCount(), Is.EqualTo(initialSettingsCount));
        }

        [Test]
        public void MovingRulesAfterBakeFailsExplicitlyInsteadOfMixingNewWallsWithOldNavigation()
        {
            var space = Create();
            space.Root.transform.position = Vector3.right;
            Assert.Throws<InvalidOperationException>(() => space.HasLineOfSight(new BattlePoint(-3, 3), new BattlePoint(-1, 3)));
        }

        [Test]
        public void ConfigurationCopiesGeometryBeforeBake()
        {
            var grounds = new[] { new Rect(-12, -8, 24, 16) };
            var walls = new[] { new Bounds(new Vector3(0.5f, 1, 0), new Vector3(1, 2, 4)) };
            var configuration = new UnityBattleSpaceConfiguration(new Rect(-7, -6, 17, 12), grounds, walls);
            grounds[0] = new Rect(100, 100, 2, 2);
            walls[0] = new Bounds(new Vector3(100, 1, 100), Vector3.one);
            var space = Create(configuration);
            Assert.That(space.IsPointWalkable(new BattlePoint(-3, 3), 0.35), Is.True);
            Assert.That(space.HasLineOfSight(new BattlePoint(-1, 0), new BattlePoint(2, 0)), Is.False);
        }

        private UnityBattleSpace Create(UnityBattleSpaceConfiguration configuration = null)
        {
            var space = new UnityBattleSpace(configuration ?? UnityBattleSpaceConfiguration.CreateDemo());
            spaces.Add(space);
            SceneManager.MoveGameObjectToScene(space.Root, testScene);
            Physics.SyncTransforms();
            return space;
        }

        private static double Length(IReadOnlyList<BattlePoint> points)
        {
            var total = 0.0;
            for (var i = 1; i < points.Count; i++) total += points[i - 1].DistanceTo(points[i]);
            return total;
        }

        private static void AssertPhysicalWallClearance(UnityBattleSpace space, IReadOnlyList<BattlePoint> points)
        {
            // Independently probe Unity's physical collider surface along the returned polyline.
            // The original coarse bake cut through a wall corner by over 8 cm between legal vertices.
            var walls = space.Root.GetComponentsInChildren<BoxCollider>();
            for (var index = 1; index < points.Count; index++)
            {
                var a = points[index - 1];
                var b = points[index];
                var steps = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / 0.01));
                for (var sample = 0; sample <= steps; sample++)
                {
                    var t = (double)sample / steps;
                    var position = new Vector3((float)(a.X + (b.X - a.X) * t),
                        space.Configuration.GroundHeight + 1, (float)(a.Z + (b.Z - a.Z) * t));
                    foreach (var wall in walls)
                        Assert.That(Vector3.Distance(position, wall.ClosestPoint(position)),
                            Is.GreaterThanOrEqualTo(0.35f - 0.000001f),
                            "Physical radius intersects " + wall.name + " at " + position.ToString("R"));
                }
            }
        }
    }
}
