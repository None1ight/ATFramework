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
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoFollowerTests
    {
        private const float FacingConfirmationSeconds = 0.12f;
        private const float FacingConfirmationDistanceMetres = 0.03f;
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
        public IEnumerator AutomaticExplorationKeyboardUpdatesMoveDefaultSpawnsWithoutRepeatedFacingChanges()
        {
            var inputSettings = InputSystem.settings;
            var previousBackgroundBehavior = inputSettings.backgroundBehavior;
            var previousEditorInputBehavior = inputSettings.editorInputBehaviorInPlayMode;
            var previousUpdateMode = inputSettings.updateMode;
            var previousKeyboard = Keyboard.current;
            var disabledKeyboards = new List<Keyboard>();
            var previousAutomatic = demo.AutomaticExploration;
            var previousPaused = demo.Paused;
            var previousFrameRate = UnityEngine.Application.targetFrameRate;
            var previousVSyncCount = QualitySettings.vSyncCount;
            var previousCaptureDelta = Time.captureDeltaTime;
            Keyboard keyboard = null;
            BattleDemoConfiguration runtimeConfiguration = null;
            try
            {
                inputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                inputSettings.editorInputBehaviorInPlayMode =
                    InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                inputSettings.updateMode = InputSettings.UpdateMode.ProcessEventsInDynamicUpdate;
                foreach (var device in InputSystem.devices)
                {
                    if (device is Keyboard existingKeyboard && existingKeyboard.enabled)
                    {
                        disabledKeyboards.Add(existingKeyboard);
                        InputSystem.DisableDevice(existingKeyboard);
                    }
                }

                keyboard = InputSystem.AddDevice<Keyboard>();
                keyboard.MakeCurrent();
                UnityEngine.Application.targetFrameRate = 60;
                QualitySettings.vSyncCount = 0;
                Time.captureDeltaTime = 0;
                runtimeConfiguration = Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>(
                    "Assets/Load/Configs/Battle/ATBattleDemo.asset"));
                demo.Configure(runtimeConfiguration, demo.ViewCamera);
                demo.DebugSetPaused(false);
                demo.AutomaticExploration = true;
                Assert.That(Vector2.Distance(demo.GetActor(1).Point, runtimeConfiguration.LeaderSpawn),
                    Is.LessThan(0.001f));
                Assert.That(Vector2.Distance(demo.GetActor(2).Point, runtimeConfiguration.FollowerSpawn),
                    Is.LessThan(0.001f));
                Assert.That(runtimeConfiguration.EnemySpeed, Is.GreaterThan(0), "真实输入用例恢复默认移动敌人配置");

                var keys = new[] { Key.W, Key.D, Key.W, Key.A, Key.S };
                var directions = new[] { Vector2.up, Vector2.right, Vector2.up, Vector2.left, Vector2.down };
                for (var segment = 0; segment < keys.Length; segment++)
                {
                    yield return AdvanceKeyboardDirection(keyboard, keys[segment], directions[segment]);
                }

                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                var releasedPoint = demo.GetActor(1).Point;
                for (var frame = 0; frame < 3; frame++)
                {
                    yield return null;
                    Assert.That(keyboard.anyKey.isPressed, Is.False, "松键事件必须由正常输入更新消费");
                    Assert.That(Vector2.Distance(demo.GetActor(1).Point, releasedPoint), Is.LessThan(0.001f));
                }
            }
            finally
            {
                try
                {
                    if (demo)
                    {
                        demo.AutomaticExploration = false;
                        if (runtimeConfiguration)
                        {
                            demo.Configure(config, demo.ViewCamera);
                        }
                    }
                }
                finally
                {
                    if (demo)
                    {
                        demo.DebugSetPaused(previousPaused);
                        demo.AutomaticExploration = previousAutomatic;
                    }

                    Time.captureDeltaTime = previousCaptureDelta;
                    UnityEngine.Application.targetFrameRate = previousFrameRate;
                    QualitySettings.vSyncCount = previousVSyncCount;
                    if (keyboard != null && keyboard.added)
                    {
                        InputSystem.RemoveDevice(keyboard);
                    }

                    foreach (var disabledKeyboard in disabledKeyboards)
                    {
                        if (disabledKeyboard.added)
                        {
                            InputSystem.EnableDevice(disabledKeyboard);
                        }
                    }

                    if (previousKeyboard != null && previousKeyboard.added)
                    {
                        previousKeyboard.MakeCurrent();
                    }

                    inputSettings.backgroundBehavior = previousBackgroundBehavior;
                    inputSettings.editorInputBehaviorInPlayMode = previousEditorInputBehavior;
                    inputSettings.updateMode = previousUpdateMode;

                    if (runtimeConfiguration)
                    {
                        Object.Destroy(runtimeConfiguration);
                    }
                }
            }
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

        private IEnumerator AdvanceKeyboardDirection(Keyboard keyboard, Key key, Vector2 direction)
        {
            var leader = demo.GetActor(1);
            var follower = demo.GetActor(2);
            var leaderOrigin = leader.Point;
            var leaderFacing = key == Key.A || key != Key.D && leader.FacingLeft;
            var leaderTrace = new FollowerTrace(leader);
            var followerTrace = new FollowerTrace(follower);
            FollowerTrace stableTrace = null;
            var elapsed = 0f;
            var frames = 0;
            var deadline = Time.realtimeSinceStartup + 20;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            while (elapsed < 1f)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), $"{key} 输入方向推进超时");
                Assert.That(frames++, Is.LessThan(600), $"{key} 输入方向没有获得有效时间步长");
                yield return null;
                Assert.That(Keyboard.current, Is.SameAs(keyboard));
                Assert.That(keyboard[key].isPressed, Is.True, $"{key} StateEvent 必须进入运行时键盘状态");
                Assert.That(demo.AutomaticExploration && demo.GameplayReady && PanelBound(), Is.True);
                Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration), "默认出生路径不得进入遭遇");
                Assert.That(leader.FacingLeft, Is.EqualTo(leaderFacing));
                leaderTrace.Sample();
                followerTrace.Sample();
                elapsed += Mathf.Clamp(Time.unscaledDeltaTime, 0, 0.05f);
                if (elapsed >= 0.5f)
                {
                    stableTrace ??= new FollowerTrace(follower);
                    stableTrace.Sample();
                }
            }

            Assert.That(Vector2.Dot(leader.Point - leaderOrigin, direction), Is.GreaterThan(1f),
                $"{key} 必须经 AutomaticExploration Update 产生对应方向的实际位移");
            Assert.That(followerTrace.DistanceTravelled, Is.GreaterThan(0.5f), followerTrace.ToString());
            Assert.That(leaderTrace.FacingChanges, Is.LessThanOrEqualTo(1), leaderTrace.ToString());
            Assert.That(stableTrace, Is.Not.Null);
            Assert.That(stableTrace.DistanceTravelled, Is.GreaterThan(0.2f), stableTrace.ToString());
            Assert.That(stableTrace.FacingChanges, Is.LessThanOrEqualTo(1), $"{key}: {stableTrace}");
            Assert.That(stableTrace.SkeletonFacingChanges, Is.LessThanOrEqualTo(1), $"{key}: {stableTrace}");
            if (key == Key.A || key == Key.D)
            {
                Assert.That(follower.FacingLeft, Is.EqualTo(key == Key.A),
                    $"{key} 持续移动后跟随者必须完成对应方向转向");
                Assert.That(follower.View.Animation.Skeleton.FlipX, Is.EqualTo(key == Key.A));
            }

            TestContext.WriteLine($"key={key} frames={frames} elapsed={elapsed:F4}; {followerTrace}");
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

        [TestCase(20)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        [TestCase(0)]
        public void AlternatingFourCentimetreCorrectionsKeepFacingUntilSustainedTravel(int frequency)
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            follower.SetFacing(false);
            Move(steering, follower, Vector2.zero, FacingStepSeconds(frequency, 0));
            for (var frame = 0; frame < 120; frame++)
            {
                var horizontal = frame % 2 == 0 ? -0.04f : 0.04f;
                var before = follower.Point;
                Move(steering, follower, Vector2.right * horizontal, FacingStepSeconds(frequency, frame));
                Assert.That(follower.Point.x - before.x, Is.EqualTo(horizontal).Within(0.0001f),
                    "大幅交替纠偏必须实际移动，不能以碰撞阻挡造成假稳定");
                Assert.That(follower.FacingLeft, Is.False, "单帧超过旧 3cm 门槛仍不能反复翻面");
                Assert.That(follower.View.Animation.Skeleton.FlipX, Is.False);
            }

            AssertSustainedTurn(steering, follower, Vector2.left, frequency);
            AssertSustainedTurn(steering, follower, Vector2.right, frequency);
        }

        [Test]
        public void StopAttackSameDirectionDepthAndLeaderChangesClearPendingTurnTimeAndDistance()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            System.Action[] interruptions =
            {
                () => Move(steering, follower, Vector2.zero, 0.05f),
                () => Move(steering, follower, Vector2.right * 0.04f, 0.05f),
                steering.Stop,
                () => Assert.That(steering.TryStartAttack(), Is.True),
                () => Move(steering, follower, Vector2.up * 0.04f, 0.05f),
                () =>
                {
                    steering.SetLeader(2);
                    steering.SetLeader(1);
                }
            };
            foreach (var interrupt in interruptions)
            {
                for (var phase = 0; phase < 2; phase++)
                {
                    steering.Stop();
                    follower.SetFacing(false);
                    var primingDistance = phase == 0 ? 0.04f : 0.01f;
                    for (var frame = 0; frame < 2; frame++)
                    {
                        Move(steering, follower, Vector2.left * primingDistance, 0.05f);
                        Assert.That(follower.FacingLeft, Is.False, "累计 0.10s 尚未达到转向时间门槛");
                    }

                    interrupt();
                    var resumedDistance = phase == 0 ? 0.04f : 0.004f;
                    for (var frame = 0; frame < 3; frame++)
                    {
                        Move(steering, follower, Vector2.left * resumedDistance, 0.05f);
                        var shouldTurn = phase == 0 && frame == 2;
                        Assert.That(follower.FacingLeft, Is.EqualTo(shouldTurn),
                            "移动中断后不得复用此前累计的反向时间或距离");
                        Assert.That(follower.View.Animation.Skeleton.FlipX, Is.EqualTo(follower.FacingLeft));
                    }

                    if (phase == 1)
                    {
                        Move(steering, follower, Vector2.left * 0.02f, 0.05f);
                        Assert.That(follower.FacingLeft, Is.True, "中断后重新满足时间和距离才允许翻面");
                    }
                }
            }
        }

        [Test]
        public void SustainedHorizontalTravelRequiresBothTurnTimeAndDistance()
        {
            Place(new Vector2(-3, 2), new Vector2(-3, -3));
            var steering = CreateSteering();
            var follower = demo.GetActor(2);
            foreach (var direction in new[] { Vector2.left, Vector2.right })
            {
                steering.Stop();
                var initialFacing = follower.FacingLeft;
                var origin = follower.Point;
                for (var frame = 0; frame < 3; frame++)
                {
                    Move(steering, follower, direction * 0.004f, 0.05f);
                    Assert.That(follower.FacingLeft, Is.EqualTo(initialFacing),
                        "持续超过 0.12s，但反向位移不足 3cm 时仍应保持朝向");
                }

                Assert.That(Vector2.Distance(origin, follower.Point), Is.InRange(0.011f, 0.013f));
                Move(steering, follower, direction * 0.02f, 0.05f);
                Assert.That(Vector2.Distance(origin, follower.Point),
                    Is.GreaterThanOrEqualTo(FacingConfirmationDistanceMetres));
                Assert.That(follower.FacingLeft, Is.EqualTo(direction.x < 0));
                Assert.That(follower.View.Animation.Skeleton.FlipX, Is.EqualTo(follower.FacingLeft));
            }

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

        [TestCase(90)]
        [TestCase(120)]
        public void HighFrequencyContinuousTrailTurnsFollowerLeftAfterRightAndDepthTravel(int frequency)
        {
            var follower = demo.GetActor(2);
            Advance(Vector2.right, frequency * 2, frequency);
            Assert.That(follower.FacingLeft, Is.False);
            Advance(Vector2.up, frequency, frequency);
            var beforeLeft = follower.Point;
            Advance(Vector2.left, Mathf.RoundToInt(frequency * 1.2f), frequency);
            Assert.That(beforeLeft.x - follower.Point.x, Is.GreaterThan(1f),
                "高帧率下跟随者必须沿连续尾段实际左移超过 1m");
            Assert.That(follower.FacingLeft, Is.True,
                "连续反向移动不得被采样尾点间的停帧反复清空转向计时");
            Assert.That(follower.View.Animation.Skeleton.FlipX, Is.True);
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

        private static float FacingStepSeconds(int frequency, int frame)
        {
            if (frequency > 0)
            {
                return 1f / frequency;
            }

            var variableSteps = new[] { 1f / 120, 1f / 20, 1f / 60, 1f / 30, 0.011f, 0.043f };
            return variableSteps[frame % variableSteps.Length];
        }

        private static void AssertSustainedTurn(BattleDemoExploration steering, BattleDemoActor follower,
            Vector2 direction, int frequency)
        {
            var initialFacing = follower.FacingLeft;
            var trace = new FollowerTrace(follower);
            var elapsed = 0f;
            var frame = 0;
            while (elapsed < 0.2f)
            {
                var deltaTime = FacingStepSeconds(frequency, frame++);
                var before = follower.Point;
                Move(steering, follower, direction * 0.04f, deltaTime);
                Assert.That(Vector2.Dot(follower.Point - before, direction),
                    Is.EqualTo(0.04f).Within(0.0001f));
                elapsed += deltaTime;
                if (elapsed < FacingConfirmationSeconds - 0.000001f)
                {
                    Assert.That(follower.FacingLeft, Is.EqualTo(initialFacing), "持续反向时间不足时不得提前翻面");
                }
                else if (elapsed > FacingConfirmationSeconds + 0.000001f)
                {
                    Assert.That(follower.FacingLeft, Is.EqualTo(direction.x < 0), "满足双门槛后必须正常转向");
                }

                trace.Sample();
            }

            Assert.That(trace.DistanceTravelled, Is.GreaterThan(FacingConfirmationDistanceMetres));
            Assert.That(trace.FacingChanges, Is.EqualTo(1), trace.ToString());
            Assert.That(trace.SkeletonFacingChanges, Is.EqualTo(1), trace.ToString());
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
