#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoPlaybackCrHost : MonoBehaviour { }

    /// <summary>直接驱动真实 Unity 协程和角色视图，隔离 Controller 自动推进行为。</summary>
    public sealed class BattleDemoPlaybackCrTests
    {
        private GameObject root;
        private BattleDemoPlayback playback;
        private BattleDemoActor actor;
        private readonly Dictionary<int, BattleDemoActor> actors = new Dictionary<int, BattleDemoActor>();

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("PlaybackCrTests");
            playback = new BattleDemoPlayback(root.AddComponent<BattleDemoPlaybackCrHost>(), actors, 1, null);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            playback.Cancel();
            actors.Clear();
            UnityEngine.Object.Destroy(root);
            yield return null;
        }

        [TestCase(float.Epsilon)]
        [TestCase(0.00001f)]
        [TestCase(0.099999f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void ConstructionAndReconfigurationRejectUnsupportedMovementSpeed(float speed)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BattleDemoPlaybackPolicy.ValidateMovementSpeed(speed));
            Assert.Throws<ArgumentOutOfRangeException>(() => playback.UpdateSettings(speed));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleDemoPlayback(
                root.GetComponent<BattleDemoPlaybackCrHost>(), actors, speed, null));
        }

        [Test]
        public void MinimumSupportedSpeedRetainsActualPathDurationInBudget()
        {
            var speed = BattleDemoPlaybackPolicy.MinimumMovementSpeedMetresPerActiveSecond;
            Assert.DoesNotThrow(() => playback.UpdateSettings(speed));
            var budget = BattleDemoPlaybackPolicy.NormalDurationSeconds(
                Batch(Event(BattleEventKind.Moved, new[] { new BattlePoint(5, 0) })), speed,
                new Dictionary<int, BattlePoint> { { 1, new BattlePoint(0, 0) } });
            Assert.That(budget, Is.EqualTo(5d / speed + 3 * BattleDemoPlaybackPolicy.MaximumFrameStepSeconds).Within(0.00001));
        }

        [Test]
        public void BudgetIncludesPolylineAndSerialStagesAndPreservesExtraWaitLimits()
        {
            var batch = Batch(
                Event(BattleEventKind.Moved, new[] { new BattlePoint(3, 0), new BattlePoint(3, 4) }),
                Event(BattleEventKind.ActionStarted, command: BattleCommandKind.Attack),
                Event(BattleEventKind.DamageApplied), Event(BattleEventKind.ActorDied),
                Event(BattleEventKind.CastStarted), Event(BattleEventKind.CastCompleted),
                Event(BattleEventKind.BattleEnded));
            var expected = 7 + BattleDemoPlaybackPolicy.AttackPresentationSeconds +
                BattleDemoPlaybackPolicy.DamagePresentationSeconds + BattleDemoPlaybackPolicy.DeathPresentationSeconds +
                2 * BattleDemoPlaybackPolicy.CastPresentationSeconds + BattleDemoPlaybackPolicy.BattleEndPresentationSeconds;
            var budget = BattleDemoPlaybackPolicy.NormalDurationSeconds(batch, 1,
                new Dictionary<int, BattlePoint> { { 1, new BattlePoint(0, 0) } });
            Assert.That(budget, Is.GreaterThan(expected), "每段帧取整余量必须在开播时一起冻结");
            Assert.That(BattleDemoPlaybackPolicy.ExtraWaitSeconds(Batch()), Is.EqualTo(3));
            Assert.That(BattleDemoPlaybackPolicy.ExtraWaitSeconds(batch), Is.EqualTo(5));
            Assert.That(BattleDemoPlaybackPolicy.FrameStepSeconds(0.5f), Is.EqualTo(0.05f), "低帧率仍与移动共用活动时间上限");
        }

        [UnityTest]
        public IEnumerator FiveMetresAtOneMetrePerSecondCompletesWithoutThreeSecondCutoff()
        {
            CreateActor();
            BattlePlaybackStatus? status = null;
            var observed = 0;
            playback = new BattleDemoPlayback(root.GetComponent<BattleDemoPlaybackCrHost>(), actors, 1, _ => observed++);
            playback.Play(1, Batch(Event(BattleEventKind.Moved, new[] { new BattlePoint(5, 0) })), value => status = value);
            Assert.That(playback.CurrentNormalDurationSeconds, Is.GreaterThan(5));
            Assert.That(playback.CurrentTimeoutSeconds, Is.GreaterThan(8));
            yield return ActiveDelay(3.2f);
            Assert.That(status, Is.Null, "合法五秒移动不能在普通三秒余量处被截断");
            Assert.That(actor.Point.x, Is.LessThan(5));
            yield return Until(() => status.HasValue, 8);
            Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Completed));
            Assert.That(actor.Point.x, Is.EqualTo(5).Within(0.002));
            Assert.That(observed, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator PauseCancelReconfigureAndReuseDoesNotConsumeBudgetOrCompleteNewGeneration()
        {
            CreateActor();
            var oldStatuses = new List<BattlePlaybackStatus>();
            BattlePlaybackStatus? newStatus = null;
            playback.Play(1, Batch(Event(BattleEventKind.Moved, new[] { new BattlePoint(5, 0) })), oldStatuses.Add);
            yield return null;
            playback.SetPaused(true);
            var position = actor.Point;
            var timeout = playback.CurrentTimeoutSeconds;
            // 先验证移动冻结；下面的丢回调测试会暂停超过整个三秒等待余量。
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(actor.Point, Is.EqualTo(position));
            Assert.That(oldStatuses, Is.Empty);
            Assert.That(playback.CurrentTimeoutSeconds, Is.EqualTo(timeout));
            Assert.Throws<InvalidOperationException>(() => playback.UpdateSettings(2));
            playback.Cancel();
            playback.UpdateSettings(2);
            // 会话绑定负责强制同步暂停值；这里模拟下一场的绑定入口。
            playback.SetPaused(false);
            playback.Play(2, Batch(Event(BattleEventKind.Moved,
                new[] { new BattlePoint(position.x + 0.2, position.y) })), value => newStatus = value);
            Assert.That(playback.CurrentNormalDurationSeconds, Is.LessThan(0.3));
            var newBudget = playback.CurrentTimeoutSeconds;
            Assert.That(playback.DeliverOldCallback(1), Is.True);
            Assert.That(newStatus, Is.Null);
            Assert.That(playback.CurrentTimeoutSeconds, Is.EqualTo(newBudget));
            yield return Until(() => newStatus.HasValue, 2);
            Assert.That(newStatus, Is.EqualTo(BattlePlaybackStatus.Completed));
            Assert.That(oldStatuses, Is.EqualTo(new[] { BattlePlaybackStatus.Cancelled, BattlePlaybackStatus.Completed }));
            Assert.That(actor.Point.x, Is.EqualTo(position.x + 0.2f).Within(0.002));
        }

        [UnityTest]
        public IEnumerator LostNormalCompletionRetainsThreeExtraActiveSecondsAndPausesWatchdog()
        {
            BattlePlaybackStatus? status = null;
            playback.SuppressNextCompletion = true;
            playback.Play(1, Batch(), value => status = value);
            Assert.That(playback.CurrentTimeoutSeconds - playback.CurrentNormalDurationSeconds, Is.EqualTo(3));
            playback.SetPaused(true);
            yield return new WaitForSecondsRealtime(3.2f);
            Assert.That(status, Is.Null, "暂停现实时间不得触发独立看门狗");
            playback.SetPaused(false);
            yield return Until(() => status.HasValue, 7);
            Assert.That(status, Is.EqualTo(BattlePlaybackStatus.TimedOut));
        }

        [UnityTest]
        public IEnumerator LostFireballCompletionRetainsFiveExtraActiveSeconds()
        {
            CreateActor();
            BattlePlaybackStatus? status = null;
            playback.SuppressNextCompletion = true;
            playback.Play(1, Batch(Event(BattleEventKind.CastCompleted, command: BattleCommandKind.Fireball)), value => status = value);
            Assert.That(playback.CurrentTimeoutSeconds - playback.CurrentNormalDurationSeconds, Is.EqualTo(5));
            yield return ActiveDelay(3.2f);
            Assert.That(status, Is.Null, "技能的额外等待上限不能退化为普通三秒");
            yield return Until(() => status.HasValue, 7);
            Assert.That(status, Is.EqualTo(BattlePlaybackStatus.TimedOut));
        }

        private void CreateActor()
        {
            var config = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset");
            Assert.That(config, Is.Not.Null);
            actor = new BattleDemoActor(1, config.ActorPrefabs[0], root.transform, null, config.MarkerMaterial);
            actor.SetResources(config.Actors[0].Capture(), config.Actors[0].MaxHp, 0);
            actor.SetPosition(Vector2.zero);
            actors.Add(1, actor);
        }

        // 由真实核心生成合法快照，再构造强类型事实；不再用空载荷绕过事件契约。
        private static BattleEvent Event(BattleEventKind kind, BattlePoint[] path = null, BattleCommandKind? command = null)
        {
            var before = RuntimeAt(new BattlePoint(0, 0)).ReadSnapshot().GetActor(1);
            BattleEventPayload payload;
            switch (kind)
            {
                case BattleEventKind.Moved:
                    var points = new List<BattlePoint> { before.Position };
                    points.AddRange(path ?? Array.Empty<BattlePoint>());
                    var after = RuntimeAt(points[points.Count - 1]).ReadSnapshot().GetActor(1);
                    payload = new BattleMovedPayload(1, before, after, points);
                    break;
                case BattleEventKind.ActionStarted:
                    var ability = command == BattleCommandKind.Fireball ? BattleAbilityIds.Fireball : BattleAbilityIds.Attack;
                    payload = new BattleActionPayload(kind, 1, ability, null, before);
                    break;
                case BattleEventKind.DamageApplied:
                    payload = new BattleDamageAppliedPayload(1, 1, before, before, 0);
                    break;
                case BattleEventKind.ActorDied:
                    payload = new BattleActorDiedPayload(1, before, RuntimeAt(before.Position, 0).ReadSnapshot().GetActor(1));
                    break;
                case BattleEventKind.CastStarted:
                case BattleEventKind.CastCompleted:
                    var runtime = RuntimeAt(before.Position);
                    runtime.Advance();
                    var state = runtime.ReadSnapshot();
                    var cast = runtime.Submit(BattleActionIntent.UseAbility(1, state.DecisionToken.Value,
                        BattleAbilityIds.Fireball, groundTarget: new BattlePoint(3, 0)));
                    Assert.That(cast.Accepted, Is.True);
                    return kind == BattleEventKind.CastStarted ? cast.Step.Batch.Events.Single(item => item.Kind == kind) :
                        runtime.Advance().Batch.Events.Single(item => item.Kind == kind);
                case BattleEventKind.BattleEnded:
                    payload = new BattleEndedPayload(BattleOutcome.Victory);
                    break;
                default: throw new ArgumentException("未定义的测试事实", nameof(kind));
            }
            return (BattleEvent)Activator.CreateInstance(typeof(BattleEvent), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, payload }, null);
        }

        private static BattleRuntime RuntimeAt(BattlePoint position, int hp = 100)
        {
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "Caster", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 10, 5, true),
                new ActorDefinition(2, "Enemy", BattleTeam.Enemy, 1000, 0, 20, 0, 5, 4, 100, 5, 5)
            });
            return BattleRuntime.Create(new BattleInitialSnapshot(definition, new[]
            {
                new ActorInitialState(1, position, hp, 60),
                new ActorInitialState(2, new BattlePoint(10, 0), 1000, 0)
            }, BattleOpening.Preemptive), new PlaybackFixtureSpace());
        }
        private sealed class PlaybackFixtureSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint a, BattlePoint b, double radius) => new BattlePathResult(BattlePathStatus.Complete, new[] { a, b });
            public bool IsPointWalkable(BattlePoint p, double radius) => p.IsFinite;
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) => true;
            public bool HasLineOfSight(BattlePoint a, BattlePoint b) => true;
        }

        /// <summary>
        /// 构造表现测试事件批次；反射调用需显式提供第五个可选参数 combatFacts，传空值表示无附加战斗事实。
        /// </summary>
        private static BattleEventBatch Batch(params BattleEvent[] events)
        {
            return (BattleEventBatch)Activator.CreateInstance(
                typeof(BattleEventBatch), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, null, 0L, events, null }, null);
        }

        [UnityTest]
        public IEnumerator MatchedMovementReceiptSkipsOnlyItsSegmentAndIsConsumedOnce()
        {
            CreateActor();
            var runtime = BattleRuntime.Create(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive), new ReceiptOpenSpace());
            runtime.Advance(); var state = runtime.ReadSnapshot();
            var end = new BattlePoint(-1, -4);
            var request = new BattlePresentedMovement(77, state.DecisionToken.Value, state.StateRevision, 1, state.GetActor(1).Position, end);
            var result = runtime.Submit(new BattleActionIntent(1, state.DecisionToken.Value, BattleCommandKind.Wait, end));
            Assert.That(result.Accepted, Is.True);
            var receipt = BattleMovementReceipt.Bind(77, request, result.Step.Batch);
            actor.SetPosition(end);
            var positions = new Dictionary<int, BattlePoint> { { 1, end } };
            var full = BattleDemoPlaybackPolicy.NormalDurationSeconds(result.Step.Batch, 6, positions);
            var reduced = BattleDemoPlaybackPolicy.NormalDurationSeconds(result.Step.Batch, 6, positions, receipt, 77);
            Assert.That(full - reduced, Is.GreaterThan(1), "只移除已呈现的回拉及路径时间");
            BattlePlaybackStatus? status = null; var observed = 0;
            playback = new BattleDemoPlayback(root.GetComponent<BattleDemoPlaybackCrHost>(), actors, 6, _ => observed++);
            playback.BindPresentedMovement(receipt);
            playback.Play(77, result.Step.Batch, value => status = value);
            while (!status.HasValue) { Assert.That(Vector2.Distance(actor.Point, new Vector2(-1,-4)), Is.LessThan(0.001f)); yield return null; }
            Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Completed));
            Assert.That(observed, Is.EqualTo(result.Step.Batch.Events.Count));
            Assert.That(playback.PresentedMovementCount, Is.EqualTo(1));
            playback.BindPresentedMovement(receipt);
            playback.Play(77, result.Step.Batch, value => status = value);
            yield return null; yield return null;
            Assert.That(playback.AnimatedMovementCount, Is.EqualTo(1), "未认证/其他会话的移动仍播放");
            Assert.That(playback.CurrentNormalDurationSeconds, Is.GreaterThan(reduced));
            playback.Cancel();
        }
        private sealed class ReceiptOpenSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint a, BattlePoint b, double r) => new BattlePathResult(BattlePathStatus.Complete, new[] { a, b });
            public bool IsPointWalkable(BattlePoint p, double r) => p.IsFinite;
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> p, double r) => true;
            public bool HasLineOfSight(BattlePoint a, BattlePoint b) => true;
        }

        private static IEnumerator ActiveDelay(float seconds)
        {
            double elapsed = 0;
            var deadline = Time.realtimeSinceStartup + seconds * 4 + 2;
            while (elapsed < seconds && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                elapsed += BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime);
            }
            Assert.That(elapsed, Is.GreaterThanOrEqualTo(seconds), "测试活动时钟没有前进");
        }

        private static IEnumerator Until(Func<bool> predicate, float realSeconds)
        {
            var deadline = Time.realtimeSinceStartup + realSeconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, "表现未在现实时间上限内完成");
        }
    }
}
#endif
