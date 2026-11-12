#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoFollowerTests
    {
        private BattleDemoController demo;
        private BattleDemoConfiguration config;

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            var deadline = Time.realtimeSinceStartup + 20;
            while (!(demo = Object.FindAnyObjectByType<BattleDemoController>()) || !demo.GameplayReady
                || !PanelBound())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                yield return null;
            }

            config = Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(
                "Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            config.EnemySpeed = 0;
            demo.Configure(config, demo.ViewCamera);
            demo.AutomaticExploration = false;
            demo.DebugSetPaused(false);
            yield return null;
        }

        [TearDown]
        public void Cleanup()
        {
            if (config)
            {
                Object.Destroy(config);
            }
        }

        private void Place(Vector2 leader, Vector2 follower)
        {
            Assert.That(demo.DebugPlaceExplorationActor(1, new BattlePoint(leader.x, leader.y)), Is.True);
            Assert.That(demo.DebugPlaceExplorationActor(2, new BattlePoint(follower.x, follower.y)), Is.True);
        }

        private bool PanelBound()
        {
            var panel = Object.FindAnyObjectByType<BattleDemoPanel>();
            return panel && panel.IsBound && panel.IsBoundTo(demo);
        }

        [UnityTest]
        public IEnumerator RealFramesDepthFollowingMovesWithoutRepeatedFacingChanges()
        {
            Place(new Vector2(-3, -2), new Vector2(-3, -3.2f));
            var trace = new FollowerTrace(demo.GetActor(2));
            yield return AdvanceRealFrames(Vector2.up, 120, trace);
            Assert.That(trace.DistanceTravelled, Is.GreaterThan(2), trace.ToString());
            Assert.That(trace.FacingChanges, Is.LessThanOrEqualTo(1), trace.ToString());
            Assert.That(trace.SkeletonFacingChanges, Is.LessThanOrEqualTo(1), trace.ToString());
        }

        [UnityTest]
        public IEnumerator RealFramesFollowSkipsAlternatingRedundantNavigationCorners()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var navigation = new AlternatingCornerSpace();
            var steering = CreateSteering(navigation);
            steering.EnemiesCleared = true;
            steering.ResetTrail();
            var follower = demo.GetActor(2);
            var origin = follower.Point;
            var trace = new FollowerTrace(follower);
            for (var frame = 0; frame < 120; frame++)
            {
                steering.Tick(Vector2.zero, false, 1f / 60);
                yield return null;
                trace.Sample();
            }

            TestContext.WriteLine(trace.ToString());
            Assert.That(follower.Point.y - origin.y, Is.GreaterThan(3), trace.ToString());
            Assert.That(trace.FacingChanges, Is.Zero, trace.ToString());
            Assert.That(navigation.PathQueries, Is.GreaterThan(0));
        }

        [UnityTest]
        public IEnumerator RealFramesDefaultSpawnFollowingAndStoppingRemainStable()
        {
            var follower = demo.GetActor(2);
            var trace = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.up, 120, trace);
            Assert.That(trace.DistanceTravelled, Is.GreaterThan(2), trace.ToString());
            Assert.That(trace.FacingChanges, Is.LessThanOrEqualTo(2), trace.ToString());
            yield return AdvanceRealFrames(Vector2.zero, 90, new FollowerTrace(follower));
            var stopped = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.zero, 90, stopped);
            Assert.That(stopped.DistanceTravelled, Is.LessThan(0.02f), stopped.ToString());
            Assert.That(stopped.FacingChanges, Is.Zero, stopped.ToString());
            Assert.That(stopped.SkeletonFacingChanges, Is.Zero, stopped.ToString());
        }

        [UnityTest]
        public IEnumerator RealFramesFollowerTurnsBothWaysAndSettlesAfterReversing()
        {
            Place(new Vector2(-5, -3), new Vector2(-6.2f, -3));
            var follower = demo.GetActor(2);
            follower.SetFacing(true);
            var right = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.right, 90, right);
            Assert.That(right.DistanceTravelled, Is.GreaterThan(1), right.ToString());
            Assert.That(follower.FacingLeft, Is.False, right.ToString());
            Assert.That(right.FacingChanges, Is.EqualTo(1), right.ToString());
            yield return AdvanceRealFrames(Vector2.zero, 45, new FollowerTrace(follower));
            yield return AdvanceRealFrames(Vector2.up, 45, new FollowerTrace(follower));
            var left = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.left, 120, left);
            Assert.That(left.DistanceTravelled, Is.GreaterThan(1), left.ToString());
            Assert.That(follower.FacingLeft, Is.True, left.ToString());
            Assert.That(left.FacingChanges, Is.EqualTo(1), left.ToString());
            yield return AdvanceRealFrames(Vector2.zero, 60, new FollowerTrace(follower));
            var stopped = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.zero, 60, stopped);
            Assert.That(stopped.DistanceTravelled, Is.LessThan(0.02f), stopped.ToString());
            Assert.That(stopped.FacingChanges, Is.Zero, stopped.ToString());
        }

        [UnityTest]
        public IEnumerator RealFramesFollowerNavigatesWallAndStopsWithoutFacingOscillation()
        {
            Place(new Vector2(2, -3.5f), new Vector2(-2, 0));
            var follower = demo.GetActor(2);
            var following = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.zero, 180, following);
            Assert.That(following.DistanceTravelled, Is.GreaterThan(2), following.ToString());
            Assert.That(Vector2.Distance(follower.Point, demo.GetActor(1).Point), Is.LessThan(2));
            Assert.That(following.FacingChanges, Is.LessThanOrEqualTo(2), following.ToString());
            var stopped = new FollowerTrace(follower);
            yield return AdvanceRealFrames(Vector2.zero, 90, stopped);
            Assert.That(stopped.DistanceTravelled, Is.LessThan(0.02f), stopped.ToString());
            Assert.That(stopped.FacingChanges, Is.Zero, stopped.ToString());
        }

        private IEnumerator AdvanceRealFrames(Vector2 input, int frames, FollowerTrace trace)
        {
            for (var frame = 0; frame < frames; frame++)
            {
                Assert.That(demo && demo.GameplayReady && PanelBound(), Is.True,
                    "测试期间 ATBattleDemo 必须保持场景和面板所有权");
                Assert.That(demo.DebugMoveExploration(input, false, 1f / 60), Is.True);
                yield return null;
                trace.Sample();
            }

            TestContext.WriteLine(trace.ToString());
        }

        private sealed class FollowerTrace
        {
            private readonly BattleDemoActor follower;
            private readonly List<string> changes = new List<string>();
            private Vector2 lastPoint;
            private bool facing;
            private bool skeletonFacing;
            private int samples;
            public float DistanceTravelled { get; private set; }
            public int FacingChanges { get; private set; }
            public int SkeletonFacingChanges { get; private set; }

            public FollowerTrace(BattleDemoActor actor)
            {
                follower = actor;
                lastPoint = actor.Point;
                facing = actor.FacingLeft;
                skeletonFacing = actor.View.Animation.Skeleton.FlipX;
            }

            public void Sample()
            {
                var point = follower.Point;
                var moved = point - lastPoint;
                DistanceTravelled += moved.magnitude;
                samples++;
                if (facing != follower.FacingLeft)
                {
                    FacingChanges++;
                    facing = follower.FacingLeft;
                    if (changes.Count < 12)
                    {
                        changes.Add($"frame={Time.frameCount} point={point:F5} moved={moved:F5} left={facing}");
                    }
                }

                if (skeletonFacing != follower.View.Animation.Skeleton.FlipX)
                {
                    SkeletonFacingChanges++;
                    skeletonFacing = follower.View.Animation.Skeleton.FlipX;
                }

                Assert.That(skeletonFacing, Is.EqualTo(facing), ToString());
                lastPoint = point;
            }

            public override string ToString()
            {
                return $"samples={samples} distance={DistanceTravelled:F5} flips={FacingChanges} "
                    + $"spineFlips={SkeletonFacingChanges}; " + string.Join("; ", changes);
            }
        }

        private sealed class AlternatingCornerSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public int PathQueries { get; private set; }

            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                PathQueries++;
                var horizontalCorrection = PathQueries % 2 == 0 ? 0.015 : -0.015;
                return new BattlePathResult(BattlePathStatus.Complete, new[]
                {
                    start,
                    new BattlePoint(start.X + horizontalCorrection, start.Z),
                    destination
                });
            }

            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return true;
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                return true;
            }

            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return true;
            }
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void SmallNavigationCorrectionsDoNotFlipDepthMovementFacing(int frequency)
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -2));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            follower.SetFacing(false);
            var flips = 0;
            var facing = follower.FacingLeft;
            for (var frame = 0; frame < frequency; frame++)
            {
                var velocity = new Vector2(frame % 2 == 0 ? -0.12f : 0.12f, 2.4f);
                Move(steering, follower, velocity / frequency, 1f / frequency);
                CountFacingChanges(follower, ref facing, ref flips);
            }

            Assert.That(flips, Is.Zero, "微小横向纠偏不能触发可见左右切换");
        }

        [Test]
        public void BlockedFollowerDoesNotFaceRequestedMovementThatNeverHappened()
        {
            Place(new Vector2(3, 0), new Vector2(1.37f, 0));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            for (var frame = 0; frame < 10; frame++)
            {
                Move(steering, follower, Vector2.left * 0.1f, 1f / 60);
            }

            follower.SetFacing(false);
            var before = follower.Point;
            Move(steering, follower, Vector2.left * 0.1f, 1f / 60);
            Assert.That(Vector2.Distance(before, follower.Point), Is.LessThan(0.001f));
            Assert.That(follower.FacingLeft, Is.False, "撞墙后的请求向量不是实际朝向");
        }

        [Test]
        public void AlternatingCentimetreCorrectionsKeepFacingButSustainedTravelTurns()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            follower.SetFacing(false);
            for (var frame = 0; frame < 120; frame++)
            {
                var horizontal = frame % 2 == 0 ? -0.015f : 0.015f;
                Move(steering, follower, Vector2.right * horizontal, 1f / 60);
                Assert.That(follower.FacingLeft, Is.False, "厘米级交替纠偏不能触发反复翻面");
                Assert.That(follower.View.Animation.Skeleton.FlipX, Is.False);
            }

            for (var frame = 0; frame < 3; frame++)
            {
                Move(steering, follower, Vector2.left * 0.015f, 1f / 60);
            }

            Assert.That(follower.FacingLeft, Is.True, "持续反向移动必须正常转身");
            Assert.That(follower.View.Animation.Skeleton.FlipX, Is.True);
            Move(steering, follower, Vector2.right * 0.04f, 1f / 60);
            Assert.That(follower.FacingLeft, Is.False);
        }

        [Test]
        public void StopAttackDepthTravelAndLeaderChangesClearPendingTurnDistance()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            System.Action[] interruptions =
            {
                steering.Stop,
                () => Assert.That(steering.TryStartAttack(), Is.True),
                () => Move(steering, follower, Vector2.up * 0.04f, 1f / 60),
                () =>
                {
                    steering.SetLeader(2);
                    steering.SetLeader(1);
                }
            };
            foreach (var interrupt in interruptions)
            {
                follower.SetFacing(false);
                Move(steering, follower, Vector2.left * 0.02f, 1f / 60);
                Assert.That(follower.FacingLeft, Is.False);
                interrupt();
                Move(steering, follower, Vector2.left * 0.02f, 1f / 60);
                Assert.That(follower.FacingLeft, Is.False, "移动中断后不得复用先前的反向累计距离");
                Move(steering, follower, Vector2.left * 0.02f, 1f / 60);
                Assert.That(follower.FacingLeft, Is.True);
                steering.Stop();
            }
        }

        [Test]
        public void GenuineHorizontalTravelStillTurnsImmediatelyInBothDirections()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            Move(steering, follower, Vector2.left * 0.04f, 1f / 60);
            Assert.That(follower.FacingLeft, Is.True);
            Move(steering, follower, Vector2.right * 0.04f, 1f / 60);
            Assert.That(follower.FacingLeft, Is.False);
            var before = follower.Point;
            Move(steering, follower, Vector2.zero, 1f / 60);
            Assert.That(follower.Point, Is.EqualTo(before));
            Assert.That(follower.FacingLeft, Is.False);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void StraightDepthFollowingDoesNotRepeatedlyFlip(int frequency)
        {
            Place(new Vector2(-3, -2), new Vector2(-3, -3.2f));
            var follower = demo.GetActor(2);
            var initialPoint = follower.Point;
            var facing = follower.FacingLeft;
            var flips = 0;
            for (var frame = 0; frame < frequency * 2; frame++)
            {
                Assert.That(demo.DebugMoveExploration(Vector2.up, false, 1f / frequency), Is.True);
                CountFacingChanges(follower, ref facing, ref flips);
            }

            Assert.That(Vector2.Distance(initialPoint, follower.Point), Is.GreaterThan(1));
            Assert.That(flips, Is.LessThanOrEqualTo(1), "前后直行不能被微小横向纠偏反复翻面");
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void StoppingAndReversingKeepsFollowerFacingStableAtArrival(int frequency)
        {
            Place(new Vector2(-3, -3), new Vector2(-4.2f, -3));
            var follower = demo.GetActor(2);
            Advance(Vector2.right, frequency, frequency);
            Advance(Vector2.zero, frequency, frequency);
            Advance(Vector2.left, frequency, frequency);
            var facing = follower.FacingLeft;
            var flips = 0;
            for (var frame = 0; frame < frequency * 2; frame++)
            {
                Assert.That(demo.DebugMoveExploration(Vector2.zero, false, 1f / frequency), Is.True);
                CountFacingChanges(follower, ref facing, ref flips);
            }

            Assert.That(flips, Is.LessThanOrEqualTo(1), "停步到位不能反复横跳");
        }

        private void Advance(Vector2 input, int frames, int frequency)
        {
            for (var frame = 0; frame < frames; frame++)
            {
                Assert.That(demo.DebugMoveExploration(input, false, 1f / frequency), Is.True);
            }
        }

        private BattleDemoExploration CreateSteering(IBattleSpace navigation = null)
        {
            var actors = new Dictionary<int, BattleDemoActor>();
            for (var actorId = 1; actorId <= 4; actorId++)
            {
                actors.Add(actorId, demo.GetActor(actorId));
            }

            return new BattleDemoExploration(config, actors, demo.ViewCamera, navigation,
                (actorId, preemptive) =>
                {
                },
                message =>
                {
                });
        }

        private static void Move(BattleDemoExploration steering, BattleDemoActor follower, Vector2 delta, float deltaTime)
        {
            var move = typeof(BattleDemoExploration).GetMethod("MoveActor", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(move, Is.Not.Null);
            move.Invoke(steering, new object[] { follower, delta, deltaTime });
        }

        private static void CountFacingChanges(BattleDemoActor follower, ref bool facing, ref int flips)
        {
            if (follower.FacingLeft != facing)
            {
                flips++;
                facing = follower.FacingLeft;
            }
        }
    }
}
#endif
