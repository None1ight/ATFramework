using System;
using System.Collections;
using ATFramework.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Object = UnityEngine.Object;

namespace ATFramework.Tests
{
    public sealed class SpineAnimancerTests
    {
        private GameObject instance;
        private SpineCharacterView view;
        private CharacterAnimationProfile profile;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
#if UNITY_EDITOR
            instance = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Load/Characters/PrincessConnect/怜_100361/怜.prefab"));
            view = instance.GetComponent<SpineCharacterView>();
            profile = Object.Instantiate(view.Profile);
            profile.MixDuration = 0;
            view.Configure(profile, view.Animation);
            yield return null;
#else
            Assert.Ignore("使用 Editor 角色资源进行桥接检查。");
            yield break;
#endif
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (instance) Object.Destroy(instance);
            if (profile) Object.Destroy(profile);
            yield return null;
        }

        [Test]
        public void RealAnimancerGraphOwnsTimeSpeedAndSpinePose()
        {
            var driver = view.Driver;
            var rootPosition = instance.transform.position;
            view.Play(CharacterMotion.Attack);
            var state = driver.CurrentState;
            Assert.That(state.GetType().BaseType.FullName, Is.EqualTo("Animancer.AnimancerState"));
            Assert.That(driver.Graph.IsValid, Is.True);
            Assert.That(driver.Graph.UpdateMode, Is.EqualTo(DirectorUpdateMode.Manual));
            Assert.That(instance.GetComponent<Animator>().runtimeAnimatorController, Is.Null);
            Assert.That(view.Animation.enabled, Is.False);
            Assert.That(view.Animation.AnimationState.GetCurrent(0), Is.Null, "Spine AnimationState 不得与 Animancer 同时驱动。");
            state.Speed = 2;
            driver.Tick(0.1f);
            Assert.That(state.Time, Is.EqualTo(0.2f).Within(0.002));
            var expected = new Spine.Skeleton(view.Animation.Skeleton.Data);
            state.SpineAnimation.Apply(expected, 0, state.Time, false, null, 1, Spine.MixPose.Setup, Spine.MixDirection.In);
            expected.UpdateWorldTransform();
            for (var index = 0; index < expected.Bones.Count; index++)
            {
                Assert.That(view.Animation.Skeleton.Bones.Items[index].WorldX, Is.EqualTo(expected.Bones.Items[index].WorldX).Within(0.001));
                Assert.That(view.Animation.Skeleton.Bones.Items[index].WorldY, Is.EqualTo(expected.Bones.Items[index].WorldY).Within(0.001));
            }
            Assert.That(instance.transform.position, Is.EqualTo(rootPosition));
        }

        [Test]
        public void PauseAndAnimancerFadeRetainTimeAndNormalizedWeights()
        {
            view.Play(CharacterMotion.Idle);
            var idle = view.Driver.CurrentState;
            profile.MixDuration = 0.2f;
            view.Play(CharacterMotion.Walk);
            var walk = view.Driver.CurrentState;
            view.Driver.Tick(0.1f);
            Assert.That(walk.Weight, Is.InRange(0.2f, 0.8f));
            Assert.That(idle.Weight + walk.Weight, Is.EqualTo(1).Within(0.001));
            view.SetPaused(true);
            var before = walk.Time;
            var weight = walk.Weight;
            view.Driver.Tick(1);
            Assert.That(walk.Time, Is.EqualTo(before));
            Assert.That(walk.Weight, Is.EqualTo(weight));
            view.SetPaused(false);
            view.Driver.Tick(0.3f);
            Assert.That(walk.Weight, Is.EqualTo(1).Within(0.001));
            Assert.That(idle.Weight, Is.EqualTo(0).Within(0.001));
        }

        [Test]
        public void HandlesAndImpactEventsFinishOnceAndOldPlayCannotAffectNewPlay()
        {
            var binding = profile.Find(CharacterMotion.Attack);
            binding.VisualImpactNormalizedTime = 0.5f;
            var impacts = 0;
            view.Driver.VisualImpact += _ => impacts++;
            var attack = view.Play(CharacterMotion.Attack, true);
            var finished = 0;
            attack.Finished += _ => finished++;
            view.Driver.Tick(view.Driver.CurrentState.Length * 0.6f);
            Assert.That(impacts, Is.EqualTo(1));
            var walk = view.Play(CharacterMotion.Walk, true);
            Assert.That(attack.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Interrupted));
            Assert.That(finished, Is.EqualTo(1));
            view.Driver.Tick(2);
            Assert.That(impacts, Is.EqualTo(1));
            Assert.That(walk.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Playing));
            attack = view.Play(CharacterMotion.Attack, true);
            view.Driver.Tick(view.Driver.CurrentState.Length + 0.1f);
            Assert.That(attack.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Completed));
            view.Driver.Tick(1);
            Assert.That(impacts, Is.EqualTo(2));
        }

        [Test]
        public void SpineEventsSurviveMultipleLoopsAndStopAfterReentrantPlay()
        {
            var timeline = new Spine.EventTimeline(2);
            timeline.SetFrame(0, new Spine.Event(0.1f, new Spine.EventData("footstep")));
            timeline.SetFrame(1, new Spine.Event(0.8f, new Spine.EventData("footstep")));
            var timelines = new Spine.ExposedList<Spine.Timeline>();
            timelines.Add(timeline);
            var animation = new Spine.Animation("test_loop_events", timelines, 1);
            var data = view.Animation.Skeleton.Data;
            data.Animations.Add(animation);
            try
            {
                profile.Find(CharacterMotion.Walk).Animation = animation.Name;
                var count = 0;
                var interruptOnNextEvent = false;
                view.Driver.AnimationEvent += (handle, item) =>
                {
                    count++;
                    if (interruptOnNextEvent) view.Play(CharacterMotion.Idle);
                };
                view.Play(CharacterMotion.Walk);
                view.AdvanceAnimation(2.2f);
                Assert.That(count, Is.EqualTo(5), "跨两圈和本圈的事件都应保留。");
                var before = view.Animation.Skeleton.Time;
                interruptOnNextEvent = true;
                view.AdvanceAnimation(1);
                Assert.That(count, Is.EqualTo(6), "事件中重入播放后不得继续发旧动作事件。");
                Assert.That(view.Driver.CurrentState.Motion, Is.EqualTo(CharacterMotion.Idle));
                Assert.That(view.Animation.Skeleton.Time, Is.EqualTo(before + 1).Within(0.001));
            }
            finally { data.Animations.Remove(animation); }
        }

        [Test]
        public void ReconfigurationReleasesOldGraphAndInvalidParametersFailBeforePlayback()
        {
            var handle = view.Play(CharacterMotion.Walk, true);
            var graph = view.Driver.Graph.Graph;
            var replacement = Object.Instantiate(profile);
            try
            {
                view.Configure(replacement, view.Animation);
                Assert.That(graph.IsValid(), Is.False);
                Assert.That(handle.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Cancelled));
                replacement.MixDuration = float.NaN;
                Assert.Throws<InvalidOperationException>(() => view.Play(CharacterMotion.Idle));
                replacement.MixDuration = 0;
                view.Play(CharacterMotion.Idle);
                Assert.That(view.Driver.Graph.IsValid, Is.True);
                Assert.That(instance.GetComponents<Animator>().Length, Is.EqualTo(1));
                Assert.Throws<InvalidOperationException>(() => view.AdvanceAnimation(float.NaN));
                Assert.Throws<InvalidOperationException>(() => view.AdvanceAnimation(-1));
                replacement.Find(CharacterMotion.Skill).Animation = "missing_optional_skill";
                Assert.DoesNotThrow(() => view.Play(CharacterMotion.Idle));
                Assert.Throws<InvalidOperationException>(() => view.Play(CharacterMotion.Skill));
                Assert.That(view.Driver.CurrentState.Motion, Is.EqualTo(CharacterMotion.Idle), "缺失可选动作不能破坏仍可用的待机或上层降级策略。");
                replacement.Find(CharacterMotion.Attack).VisualImpactNormalizedTime = -0.5f;
                Assert.Throws<InvalidOperationException>(() => view.Play(CharacterMotion.Attack));
                Assert.That(view.Driver.CurrentState.Motion, Is.EqualTo(CharacterMotion.Idle));
            }
            finally { view.Configure(profile, view.Animation); Object.Destroy(replacement); }
        }

        [UnityTest]
        public IEnumerator DestroyingCharacterDestroysGraphAndCancelsCurrentHandle()
        {
            var handle = view.Play(CharacterMotion.Walk, true);
            var graph = view.Driver.Graph.Graph;
            Object.Destroy(instance);
            yield return null;
            Assert.That(graph.IsValid(), Is.False);
            Assert.That(handle.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Cancelled));
        }

        [Test]
        public void ManualAdvanceAllowsReconfigurationInsideImpactCallback()
        {
            profile.Find(CharacterMotion.Attack).VisualImpactNormalizedTime = 0.25f;
            var replacement = Object.Instantiate(profile);
            try
            {
                view.Driver.VisualImpact += _ => view.Configure(replacement, view.Animation);
                var handle = view.Play(CharacterMotion.Attack, true);
                var graph = view.Driver.Graph.Graph;
                var advance = view.CurrentAnimationDurationSeconds * 0.5f;
                Assert.DoesNotThrow(() => view.AdvanceAnimation(advance));
                Assert.That(graph.IsValid(), Is.False);
                Assert.That(handle.Status, Is.EqualTo(CharacterAnimationPlaybackStatus.Cancelled));
                Assert.That(view.CurrentAnimationName, Is.Null);
                view.Play(CharacterMotion.Idle);
                Assert.That(view.Driver.Graph.IsValid, Is.True);
            }
            finally { view.Configure(profile, view.Animation); Object.Destroy(replacement); }
        }

        [Test]
        public void FiniteArgumentsMustNotOverflowTheAnimationClock()
        {
            view.Play(CharacterMotion.Walk);
            var driver = view.Driver;
            var stateTime = driver.CurrentState.Time;
            var skeletonTime = view.Animation.Skeleton.Time;
            view.PlaybackSpeed = float.MaxValue;
            try
            {
                Assert.Throws<InvalidOperationException>(() => view.AdvanceAnimation(2));
                Assert.That(driver.CurrentState.Time, Is.EqualTo(stateTime));
                Assert.That(view.Animation.Skeleton.Time, Is.EqualTo(skeletonTime));
            }
            finally { view.PlaybackSpeed = 1; }
        }
    }
}
