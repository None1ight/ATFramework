using System;
using System.Collections.Generic;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.Space;
using NUnit.Framework;
using UnityEngine;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoDeploymentTests
    {
        private BattleDemoConfiguration configuration;
        private UnityBattleSpaceConfiguration spatialConfiguration;
        private DeploymentSpace space;

        [SetUp]
        public void SetUp()
        {
            configuration = ScriptableObject.CreateInstance<BattleDemoConfiguration>();
            configuration.DeploymentOffsets = new[] { new Vector2(0, -1) };
            spatialConfiguration = new UnityBattleSpaceConfiguration(new Rect(-3, -3, 6, 6),
                new[] { new Rect(-12, -8, 24, 16) }, Array.Empty<Bounds>());
            space = new DeploymentSpace();
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(configuration);

        [Test]
        public void LegalOriginalPositionWinsEvenWhenAnOffsetHasAShorterPath()
        {
            var current = CurrentPositions();
            current[2] = new Vector2(0, -2);
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[1], Is.EqualTo(new BattlePoint(0, 0)));
            Assert.That(planned[3], Is.EqualTo(new BattlePoint(4, 0)));
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(0, -2)));
            Assert.That(space.PathDestinations, Has.No.Member(new BattlePoint(0, -1)), "保留原位后无需查询偏移候选");
        }

        [Test]
        public void ChoosesShortestNavigationPathAndKeepsTheFirstEqualLengthCandidate()
        {
            var current = CurrentPositions();
            current[2] = Vector2.zero;
            configuration.DeploymentPlayerPathLimit = 10;
            configuration.DeploymentOffsets = new[] { new Vector2(1, 0), new Vector2(0, 2), new Vector2(0, -2) };
            space.Path = (from, to) => Complete(from, to, to == new BattlePoint(1, 0) ? new BattlePoint(0, 2) : (BattlePoint?)null);
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(0, 2)), "按实际导航路径排序，不按直线距离；同长保留先出现的偏移");
        }

        [Test]
        public void PlayerPathLimitRejectsLongerRoutesAndIncludesItsBoundary()
        {
            var current = CurrentPositions();
            current[2] = Vector2.zero;
            configuration.DeploymentPlayerPathLimit = 3;
            configuration.DeploymentOffsets = new[] { new Vector2(0, 2), new Vector2(0, -3) };
            space.Path = (from, to) => Complete(from, to, to == new BattlePoint(0, 2) ? new BattlePoint(0, -1) : (BattlePoint?)null);
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(0, -3)));
        }

        [Test]
        public void EnemyUsesGridWhenOriginalAndConfiguredOffsetsAreOccupied()
        {
            var current = CurrentPositions();
            current[4] = current[3];
            configuration.DeploymentOffsets = new[] { current[2] };
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(-2, 0)));
            Assert.That(planned[4], Is.EqualTo(new BattlePoint(0, -2)), "等长网格候选按 X 再 Z 的既有枚举顺序选择");
        }

        [Test]
        public void PlayerDoesNotUseEnemyGridWhenNoConfiguredCandidateIsLegal()
        {
            var current = CurrentPositions();
            current[2] = Vector2.zero;
            configuration.DeploymentOffsets = new[] { Vector2.zero };
            Assert.That(Plan(current, out _), Is.False, "即使网格有空位，玩家只能使用原位和配置偏移");
        }

        [Test]
        public void LowerActorIdClaimsAnEqualPreferredCandidateFirst()
        {
            // 输入字典顺序故意让敌方在前；规划顺序仍由固定 ActorId 决定。
            var current = new Dictionary<int, Vector2>
            {
                { 4, new Vector2(4, 0) }, { 3, new Vector2(4, 0) }, { 2, Vector2.zero }, { 1, Vector2.zero }
            };
            configuration.DeploymentOffsets = new[] { new Vector2(-2, 0), new Vector2(0, 2) };
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(-2, 0)));
            Assert.That(planned[4], Is.EqualTo(new BattlePoint(0, 2)));
        }

        [Test]
        public void NoLegalEnemyPositionRejectsThePlanWithoutChangingInput()
        {
            var current = CurrentPositions();
            current[4] = current[3];
            configuration.DeploymentOffsets = new[] { current[2] };
            space.PointWalkable = point => point == new BattlePoint(0, 0) || point == new BattlePoint(4, 0) || point == new BattlePoint(-2, 0);
            var before = new Dictionary<int, Vector2>(current);
            Assert.That(Plan(current, out _), Is.False);
            Assert.That(current, Is.EquivalentTo(before));
        }

        public enum FixedPointFailure { LeaderUnwalkable, ContactUnwalkable, ContactOverlaps, Disconnected }

        [TestCase(FixedPointFailure.LeaderUnwalkable)]
        [TestCase(FixedPointFailure.ContactUnwalkable)]
        [TestCase(FixedPointFailure.ContactOverlaps)]
        [TestCase(FixedPointFailure.Disconnected)]
        public void InvalidFixedPointsRejectThePlanBeforePlacingOthers(FixedPointFailure failure)
        {
            var current = CurrentPositions();
            if (failure == FixedPointFailure.LeaderUnwalkable) space.PointWalkable = point => point != new BattlePoint(0, 0);
            if (failure == FixedPointFailure.ContactUnwalkable) space.PointWalkable = point => point != new BattlePoint(4, 0);
            if (failure == FixedPointFailure.ContactOverlaps) current[3] = new Vector2(0.1f, 0);
            if (failure == FixedPointFailure.Disconnected)
                space.Path = (from, to) => new BattlePathResult(BattlePathStatus.Partial, new[] { from });
            Assert.That(Plan(current, out var planned), Is.False);
            Assert.That(planned, Is.Empty);
        }

        [Test]
        public void OffsetAdditionRetainsUnityFloatCoordinatesBeforeConversion()
        {
            var current = CurrentPositions();
            current[1] = current[2] = new Vector2(0.1f, 0.2f);
            var offset = new Vector2(1.2f, 1.2f);
            configuration.DeploymentOffsets = new[] { offset };
            var expected = current[1] + offset;
            Assert.That(Plan(current, out var planned), Is.True);
            Assert.That(planned[2], Is.EqualTo(new BattlePoint(expected.x, expected.y)));
        }

        private bool Plan(IReadOnlyDictionary<int, Vector2> positions, out Dictionary<int, BattlePoint> planned) =>
            new BattleDemoDeployment(configuration, spatialConfiguration, space).TryPlan(positions, 1, 3, out planned);

        private static Dictionary<int, Vector2> CurrentPositions() => new Dictionary<int, Vector2>
        {
            { 1, Vector2.zero }, { 2, new Vector2(-2, 0) }, { 3, new Vector2(4, 0) }, { 4, new Vector2(8, 0) }
        };

        private static BattlePathResult Complete(BattlePoint from, BattlePoint to, BattlePoint? via = null) =>
            new BattlePathResult(BattlePathStatus.Complete, via.HasValue ? new[] { from, via.Value, to } : new[] { from, to });

        private sealed class DeploymentSpace : IBattleSpace
        {
            public long MapVersion => 1;
            internal Func<BattlePoint, bool> PointWalkable = point => true;
            internal Func<BattlePoint, BattlePoint, BattlePathResult> Path = (from, to) => Complete(from, to);
            internal readonly List<BattlePoint> PathDestinations = new List<BattlePoint>();
            public BattlePathResult FindPath(BattlePoint from, BattlePoint to, double radius)
            { PathDestinations.Add(to); return Path(from, to); }
            public bool IsPointWalkable(BattlePoint point, double radius) => PointWalkable(point);
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) => true;
            public bool HasLineOfSight(BattlePoint from, BattlePoint to) => true;
        }
    }
}
