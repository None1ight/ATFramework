#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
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
            while (!(demo = Object.FindAnyObjectByType<BattleDemoController>()) || !demo.GameplayReady)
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

        private BattleDemoExploration CreateSteering()
        {
            var actors = new Dictionary<int, BattleDemoActor>();
            for (var actorId = 1; actorId <= 4; actorId++)
            {
                actors.Add(actorId, demo.GetActor(actorId));
            }

            return new BattleDemoExploration(config, actors, demo.ViewCamera, null,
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
