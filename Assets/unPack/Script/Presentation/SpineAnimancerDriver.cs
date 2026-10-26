using System;
using System.Collections.Generic;
using Animancer;
using Spine;
using Spine.Unity;
using UnityEngine;
using UnityEngine.Playables;

namespace ATFramework.Presentation
{
    /// <summary>角色拥有的 C# 播放器：Animancer 控制图时间和过渡，Spine 只应用时间线与生成网格。</summary>
    public sealed class SpineAnimancerDriver : IDisposable
    {
        public const float MaximumAnimationStepSeconds = 0.05f;
        private const float MinimumVisibleWeight = 0.0001f;
        private readonly SkeletonAnimation renderer;
        private readonly CharacterAnimationProfile profile;
        private readonly Dictionary<CharacterMotion, SpineAnimancerState> states = new Dictionary<CharacterMotion, SpineAnimancerState>();
        private readonly List<SpineAnimancerState> samplingOrder = new List<SpineAnimancerState>();
        private readonly bool previousRendererEnabled;
        private readonly Animator animator;
        private readonly bool ownsAnimator;
        private readonly bool previousRootMotion;
        private readonly AnimatorCullingMode previousCullingMode;
        private AnimancerPlayable graph;
        private long sequence;
        private bool disposed, paused;
        private float previousEventTime;
        private readonly ExposedList<Spine.Event> spineEvents = new ExposedList<Spine.Event>();
        public event Action<CharacterAnimationPlayback> VisualImpact;
        public event Action<CharacterAnimationPlayback, Spine.Event> AnimationEvent;
        public SpineAnimancerState CurrentState { get; private set; }
        public CharacterAnimationPlayback CurrentPlayback { get; private set; }
        public AnimancerPlayable Graph => graph;
        public bool IsPaused => paused;
        public float PlaybackSpeed { get; set; } = 1;

        public SpineAnimancerDriver(GameObject owner, SkeletonAnimation skeleton, CharacterAnimationProfile configuration)
        {
            if (!owner) throw new ArgumentNullException(nameof(owner));
            renderer = skeleton ? skeleton : throw new ArgumentNullException(nameof(skeleton));
            profile = configuration ? configuration : throw new ArgumentNullException(nameof(configuration));
            renderer.Initialize(false);
            if (renderer.Skeleton == null) throw new InvalidOperationException("角色骨骼尚未初始化。");
            ValidateConfiguration();
            previousRendererEnabled = renderer.enabled;
            animator = owner.GetComponent<Animator>();
            ownsAnimator = !animator;
            if (!animator) animator = owner.AddComponent<Animator>();
            if (animator.runtimeAnimatorController) throw new InvalidOperationException("Animancer 角色不能同时绑定 Animator Controller。");
            previousRootMotion = animator.applyRootMotion;
            previousCullingMode = animator.cullingMode;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            try
            {
                graph = AnimancerPlayable.Create();
                graph.CreateOutput(animator, null);
                graph.UpdateMode = DirectorUpdateMode.Manual;
                graph.PauseGraph();
            }
            catch
            {
                Dispose();
                throw;
            }
            renderer.AnimationState.ClearTracks();
            renderer.enabled = false; // 禁止旧 AnimationState 自动推进和再次覆盖姿态。
        }

        public CharacterAnimationPlayback Play(CharacterMotion motion, bool restart = false)
        {
            ThrowIfDisposed();
            if (!restart && CurrentState != null && CurrentState.Motion == motion) return CurrentPlayback;
            ValidateConfiguration();
            if (!states.TryGetValue(motion, out var state))
            {
                var binding = profile.Find(motion) ?? throw new InvalidOperationException(profile.DisplayName + " 未配置 " + motion);
                if (float.IsNaN(binding.Speed) || float.IsInfinity(binding.Speed) || binding.Speed <= 0)
                    throw new InvalidOperationException(profile.DisplayName + " 动画速度须为有限正数。");
                var animation = renderer.Skeleton.Data.FindAnimation(binding.Animation) ??
                    throw new InvalidOperationException(profile.DisplayName + " 缺少 Spine 动画 " + binding.Animation);
                if (float.IsNaN(animation.Duration) || float.IsInfinity(animation.Duration) || animation.Duration <= 0)
                    throw new InvalidOperationException(profile.DisplayName + " 动作时长须为有限正秒数：" + binding.Animation);
                state = new SpineAnimancerState(binding, animation);
                states.Add(motion, state);
            }
            var previous = CurrentPlayback;
            CurrentState = state;
            var startedPlayback = new CharacterAnimationPlayback(++sequence, motion);
            CurrentPlayback = startedPlayback;
            graph.Play(state, profile.MixDuration);
            state.Events.Clear(); // 本播放器独占事件，不受第三方全局 AutomaticallyClearEvents 开关影响。
            state.Time = 0;
            state.Speed = profile.Find(motion).Speed;
            previousEventTime = -1;
            if (!state.IsLooping)
                state.Events.OnEnd = () =>
                {
                    if (ReferenceEquals(CurrentPlayback, startedPlayback))
                    {
                        state.Events.OnEnd = null; // Animancer 的结束事件默认逐帧触发，句柄只结束一次。
                        startedPlayback.Finish(CharacterAnimationPlaybackStatus.Completed);
                    }
                };
            var impact = profile.Find(motion).VisualImpactNormalizedTime;
            if (impact >= 0)
                state.Events.Add(impact, () =>
                {
                    if (ReferenceEquals(CurrentPlayback, startedPlayback) && !startedPlayback.IsFinished)
                        VisualImpact?.Invoke(startedPlayback);
                });
            samplingOrder.Remove(state);
            samplingOrder.Add(state);
            graph.Evaluate(0);
            ApplyPose();
            previous?.Finish(CharacterAnimationPlaybackStatus.Interrupted);
            return startedPlayback;
        }

        public void SetPaused(bool value) { ThrowIfDisposed(); paused = value; }

        public void Tick(float deltaTime)
        {
            ThrowIfDisposed();
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime < 0 || float.IsNaN(PlaybackSpeed) || float.IsInfinity(PlaybackSpeed) || PlaybackSpeed < 0)
                throw new InvalidOperationException("动画时钟和倍率必须为有限非负值。");
            if (paused || CurrentState == null || deltaTime == 0 || PlaybackSpeed == 0) return;
            var elapsed = deltaTime * PlaybackSpeed;
            if (float.IsNaN(elapsed) || float.IsInfinity(elapsed))
                throw new InvalidOperationException("动画步长与倍率相乘后必须为有限秒数。");
            renderer.Skeleton.Update(elapsed); // 附件时间与 Animancer 共用时钟，不推进旧 AnimationState。
            graph.Evaluate(elapsed);
            if (disposed) return; // 动画事件可能同步销毁或重配播放器。
            ApplyPose();
            EmitSpineEvents();
        }

        private void EmitSpineEvents()
        {
            if (CurrentState == null) return;
            var state = CurrentState;
            var playback = CurrentPlayback;
            var time = state.IsLooping ? state.Time : Mathf.Min(state.Time, state.Length);
            spineEvents.Clear();
            foreach (var timeline in state.SpineAnimation.Timelines)
                if (timeline is EventTimeline)
                {
                    // Spine 自带的事件区间／循环规则仍保留；只发当前状态，淡出旧状态不重发事件。
                    var last = previousEventTime;
                    if (state.IsLooping && state.Length > 0)
                    {
                        // 完整保留跨圈事件；仅对取模后的两端采样会漏掉一次 Tick 跨过的整圈。
                        var firstCycle = Mathf.FloorToInt(Mathf.Max(0, last) / state.Length);
                        var lastCycle = Mathf.FloorToInt(time / state.Length);
                        for (var cycle = firstCycle; cycle <= lastCycle; cycle++)
                        {
                            var from = cycle == firstCycle ? (last < 0 ? -1 : last - cycle * state.Length) : -1;
                            var to = cycle == lastCycle ? time - cycle * state.Length : state.Length;
                            timeline.Apply(renderer.Skeleton, from, to, spineEvents, 1, MixPose.Current, MixDirection.In);
                        }
                    }
                    else timeline.Apply(renderer.Skeleton, last, time, spineEvents, 1, MixPose.Current, MixDirection.In);
                }
            previousEventTime = time;
            // 先复制区间，事件回调允许重入 Play；重入后停止发送旧代剩余事件。
            if (spineEvents.Count == 0) return;
            var events = spineEvents.ToArray();
            foreach (var item in events)
            {
                if (disposed || !ReferenceEquals(playback, CurrentPlayback)) break;
                AnimationEvent?.Invoke(playback, item);
            }
        }

        public void RenderMesh()
        {
            if (!disposed && renderer) renderer.LateUpdate();
        }

        private void ApplyPose()
        {
            var skeleton = renderer.Skeleton;
            skeleton.SetToSetupPose();
            float accumulatedWeight = 0;
            for (var index = 0; index < samplingOrder.Count; index++)
            {
                var state = samplingOrder[index];
                var weight = state.Weight;
                if (weight <= MinimumVisibleWeight) continue;
                accumulatedWeight += weight;
                // 按累计权重归一化，避免将 setup 姿态也作为额外的一份动画混入。
                var alpha = weight / accumulatedWeight;
                var time = state.IsLooping ? state.Time : Mathf.Min(state.Time, state.Length);
                state.SpineAnimation.Apply(skeleton, time, time, state.IsLooping, null, alpha,
                    MixPose.Current, MixDirection.In);
            }
            skeleton.UpdateWorldTransform();
        }

        public void Dispose() => Dispose(true);

        internal void Dispose(bool destroyOwnedAnimator)
        {
            if (disposed) return;
            disposed = true;
            if (graph != null && graph.IsValid) graph.DestroyGraph();
            graph = null;
            if (renderer) renderer.enabled = previousRendererEnabled;
            if (animator)
            {
                animator.applyRootMotion = previousRootMotion;
                animator.cullingMode = previousCullingMode;
                if (destroyOwnedAnimator && ownsAnimator)
                {
                    if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(animator);
                    else UnityEngine.Object.DestroyImmediate(animator);
                }
            }
            CurrentPlayback?.Finish(CharacterAnimationPlaybackStatus.Cancelled);
            VisualImpact = null;
            AnimationEvent = null;
        }

        private void ThrowIfDisposed()
        { if (disposed) throw new ObjectDisposedException(nameof(SpineAnimancerDriver)); }

        private void ValidateConfiguration()
        {
            if (float.IsNaN(profile.MixDuration) || float.IsInfinity(profile.MixDuration) || profile.MixDuration < 0)
                throw new InvalidOperationException(profile.DisplayName + " 混合时长须为有限非负秒数。");
            if (profile.Motions == null || profile.Motions.Length == 0)
                throw new InvalidOperationException(profile.DisplayName + " 未配置动作。");
            var configured = new HashSet<CharacterMotion>();
            foreach (var binding in profile.Motions)
            {
                if (binding == null || !configured.Add(binding.Motion))
                    throw new InvalidOperationException(profile.DisplayName + " 动作配置为空或语义重复。");
                // 动画存在性在实际选中动作时检查，保留 BattleDemoActor 对缺失动作的显式降级策略。
                if (float.IsNaN(binding.Speed) || float.IsInfinity(binding.Speed) || binding.Speed <= 0 ||
                    float.IsNaN(binding.VisualImpactNormalizedTime) || float.IsInfinity(binding.VisualImpactNormalizedTime) ||
                    (binding.VisualImpactNormalizedTime != -1 && (binding.VisualImpactNormalizedTime < 0 || binding.VisualImpactNormalizedTime > 1)))
                    throw new InvalidOperationException(profile.DisplayName + " 动作速度或视觉提示时标非法：" + binding.Motion);
            }
        }
    }
}
