using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>一步表现同时声明活动秒预算与执行动作；扩展不能另写一份超时估算。</summary>
    public class BattleDemoPlaybackStep
    {
        public double DurationSeconds { get; }
        public int YieldSegments { get; }
        public float ExtraWaitSeconds { get; }
        public double BudgetSeconds => DurationSeconds + YieldSegments * BattleDemoPlaybackPolicy.MaximumFrameStepSeconds;
        private readonly Action<BattleDemoPlaybackContext> present;

        public BattleDemoPlaybackStep(double durationSeconds, Action<BattleDemoPlaybackContext> onStart = null,
            int yieldSegments = 1, float extraWaitSeconds = BattleDemoPlaybackPolicy.NormalExtraWaitSeconds)
        {
            if (double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds) || durationSeconds < 0 || yieldSegments < 0 ||
                float.IsNaN(extraWaitSeconds) || float.IsInfinity(extraWaitSeconds) || extraWaitSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(durationSeconds), "表现步骤时长和帧余量必须为有限非负值。");
            DurationSeconds = durationSeconds; YieldSegments = yieldSegments; ExtraWaitSeconds = extraWaitSeconds; present = onStart;
        }

        public virtual IEnumerator Play(BattleDemoPlaybackContext context)
        {
            present?.Invoke(context);
            return context.Delay(DurationSeconds);
        }
    }

    internal sealed class BattleDemoMovementStep : BattleDemoPlaybackStep
    {
        private readonly int actorId;
        private readonly IReadOnlyList<BattlePoint> path;
        private readonly bool alreadyPresented;
        internal BattleDemoMovementStep(int id, IReadOnlyList<BattlePoint> points, double duration, bool presented) :
            base(duration, yieldSegments: presented ? 0 : points.Count)
        { actorId = id; path = points; alreadyPresented = presented; }

        public override IEnumerator Play(BattleDemoPlaybackContext context) => context.Move(actorId, path, alreadyPresented);
    }

    /// <summary>只持有视图端口；执行回调没有核心写入口。</summary>
    public sealed class BattleDemoPlaybackContext
    {
        public IDictionary<int, BattleDemoActor> Actors { get; }
        public BattleDemoFeedback Feedback { get; }
        public BattleDefinition Definition { get; }
        private readonly Func<bool> isCurrent, isPaused;
        private readonly float movementSpeed;
        private readonly Action<bool> movementObserved;
        internal BattleDemoPlaybackContext(IDictionary<int, BattleDemoActor> actors, BattleDemoFeedback feedback,
            BattleDefinition definition, float speed, Func<bool> current, Func<bool> paused, Action<bool> onMovement)
        {
            Actors = actors; Feedback = feedback; Definition = definition; movementSpeed = speed;
            isCurrent = current; isPaused = paused; movementObserved = onMovement;
        }
        public BattleDemoActor Actor(int? id) => id.HasValue && Actors.TryGetValue(id.Value, out var actor) ? actor : null;
        public IEnumerator Delay(double seconds)
        {
            double elapsed = 0;
            while (elapsed < seconds && isCurrent())
            {
                if (!isPaused()) elapsed += BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime);
                yield return null;
            }
        }
        internal IEnumerator Move(int actorId, IReadOnlyList<BattlePoint> path, bool alreadyPresented)
        {
            var actor = Actor(actorId);
            if (actor == null) yield break;
            movementObserved?.Invoke(alreadyPresented);
            if (alreadyPresented) yield break;
            actor.Play(CharacterMotion.Walk);
            foreach (var point in path)
            {
                var destination = new Vector2((float)point.X, (float)point.Z);
                actor.Face(destination);
                while (Vector2.Distance(actor.Point, destination) > BattleDemoPlaybackPolicy.MovementArrivalToleranceMetres)
                {
                    if (!isCurrent()) yield break;
                    if (!isPaused()) actor.SetPosition(Vector2.MoveTowards(actor.Point, destination,
                        movementSpeed * BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime)));
                    yield return null;
                }
            }
            actor.Play(CharacterMotion.Idle);
        }
    }

    /// <summary>表现键注册的能力动作。相同效果可选用不同动作、音色和占位特效。</summary>
    public sealed class BattleDemoAbilityPresentation
    {
        public CharacterMotion Motion { get; }
        public float ActionSeconds { get; }
        public float CastSeconds { get; }
        public Action<BattleDemoPlaybackContext, BattleActionPayload> OnAction { get; }
        public Action<BattleDemoPlaybackContext, BattleActionPayload> OnCastStarted { get; }
        public Action<BattleDemoPlaybackContext, BattleActionPayload> OnCastCompleted { get; }
        public BattleDemoAbilityPresentation(CharacterMotion motion, float actionSeconds,
            Action<BattleDemoPlaybackContext, BattleActionPayload> onAction = null,
            Action<BattleDemoPlaybackContext, BattleActionPayload> onCastStarted = null,
            Action<BattleDemoPlaybackContext, BattleActionPayload> onCastCompleted = null,
            float castSeconds = BattleDemoPlaybackPolicy.CastPresentationSeconds)
        {
            if (float.IsNaN(actionSeconds) || float.IsInfinity(actionSeconds) || actionSeconds < 0 ||
                float.IsNaN(castSeconds) || float.IsInfinity(castSeconds) || castSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(actionSeconds));
            Motion = motion; ActionSeconds = actionSeconds; CastSeconds = castSeconds;
            OnAction = onAction; OnCastStarted = onCastStarted; OnCastCompleted = onCastCompleted;
        }
    }

    public sealed class BattleDemoPresentationBuildContext
    {
        public BattleEvent Fact { get; internal set; }
        public BattleDefinition Definition { get; }
        public float MovementSpeed { get; }
        private readonly IDictionary<int, BattlePoint> positions;
        private BattleMovementReceipt receipt;
        private readonly BattleEventBatch batch;
        private readonly long sessionId;
        internal bool Strict { get; }
        internal BattleDemoPresentationBuildContext(BattleDefinition definition, float speed,
            IDictionary<int, BattlePoint> initialPositions, BattleEventBatch events, BattleMovementReceipt movement,
            long session, bool strict)
        {
            Definition = definition; MovementSpeed = speed; positions = new Dictionary<int, BattlePoint>(initialPositions);
            batch = events; receipt = movement; sessionId = session; Strict = strict;
        }
        public bool HasActor(int? actorId) => actorId.HasValue && positions.ContainsKey(actorId.Value);
        public BattleAbilityDefinition Ability(string abilityId) => Definition == null || string.IsNullOrEmpty(abilityId) ? null : Definition.GetAbility(abilityId);
        internal BattleDemoPlaybackStep Movement(BattleMovedPayload payload)
        {
            if (!HasActor(payload.ActorId)) return null;
            var alreadyPresented = receipt != null && receipt.Matches(sessionId, batch, Fact);
            if (alreadyPresented) receipt = null;
            var point = positions[payload.ActorId.Value];
            double seconds = 0;
            foreach (var destination in payload.Path)
            {
                if (!destination.IsFinite) throw new InvalidOperationException("移动事实含非有限路径点。");
                seconds += point.DistanceTo(destination) / MovementSpeed; point = destination;
            }
            positions[payload.ActorId.Value] = payload.After?.Position ?? point;
            return new BattleDemoMovementStep(payload.ActorId.Value, payload.Path, alreadyPresented ? 0 : seconds, alreadyPresented);
        }
        internal void RequireAfter(BattleEventPayload payload)
        {
            if (Strict && payload.After == null) throw new InvalidOperationException(payload.GetType().Name + " 缺少权威 After 快照。");
        }
        internal void ValidateProjection(BattleEventPayload payload)
        {
            var after = payload.After;
            if (after == null) return;
            if (!after.Position.IsFinite || after.Hp < 0 || after.Hp > after.Attributes.MaxHp || after.Ep < 0 || after.Ep > after.Attributes.MaxEp ||
                Strict && !positions.ContainsKey(after.ActorId))
                throw new InvalidOperationException("事实中的权威视图投影无效: " + after.ActorId);
            positions[after.ActorId] = after.Position;
        }
    }

    public sealed class BattleDemoPlaybackPlan
    {
        public IReadOnlyList<BattleDemoPlaybackStep> Steps { get; }
        public double NormalDurationSeconds { get; }
        public float ExtraWaitSeconds { get; }
        internal IReadOnlyList<BattleDemoPresentationEvent> Events { get; }
        internal BattleDemoPlaybackPlan(IReadOnlyList<BattleDemoPresentationEvent> events)
        {
            Events = events;
            Steps = Array.AsReadOnly(events.SelectMany(item => item.Steps).ToArray());
            var normal = (double)BattleDemoPlaybackPolicy.MaximumFrameStepSeconds;
            var extra = BattleDemoPlaybackPolicy.NormalExtraWaitSeconds;
            foreach (var step in Steps)
            {
                normal += step.BudgetSeconds;
                extra = Math.Max(extra, step.ExtraWaitSeconds);
                if (double.IsNaN(normal) || double.IsInfinity(normal) || normal < 0 ||
                    double.IsNaN(normal + extra) || double.IsInfinity(normal + extra))
                    throw new InvalidOperationException("表现步骤的总活动时间预算必须为有限非负值。");
            }
            NormalDurationSeconds = normal; ExtraWaitSeconds = extra;
        }
    }

    internal sealed class BattleDemoPresentationEvent
    {
        internal BattleEvent Fact { get; }
        internal IReadOnlyList<BattleDemoPlaybackStep> Steps { get; }
        internal BattleDemoPresentationEvent(BattleEvent fact, IEnumerable<BattleDemoPlaybackStep> steps)
        { Fact = fact; Steps = Array.AsReadOnly(steps.ToArray()); }
    }

    /// <summary>按不可变事实类型扩展表现；未知可选提示跳过后仍通用投影 After。</summary>
    public sealed class BattleDemoPresentationRegistry
    {
        // 限制外部处理器展开量，防止惰性无限枚举阻塞开播；不限制合法路径的活动秒时长。
        public const int MaximumStepsPerBatch = 4096;
        private readonly Dictionary<Type, Func<BattleDemoPresentationBuildContext, BattleEventPayload, IEnumerable<BattleDemoPlaybackStep>>> builders =
            new Dictionary<Type, Func<BattleDemoPresentationBuildContext, BattleEventPayload, IEnumerable<BattleDemoPlaybackStep>>>();
        private readonly Dictionary<string, BattleDemoAbilityPresentation> abilities = new Dictionary<string, BattleDemoAbilityPresentation>(StringComparer.Ordinal);
        private readonly BattleDemoAbilityPresentation generic = new BattleDemoAbilityPresentation(CharacterMotion.Skill, BattleDemoPlaybackPolicy.OtherActionPresentationSeconds);
        private bool frozen;

        public void Register<TPayload>(Func<BattleDemoPresentationBuildContext, TPayload, IEnumerable<BattleDemoPlaybackStep>> builder)
            where TPayload : BattleEventPayload
        {
            if (frozen) throw new InvalidOperationException("本场表现注册表已经冻结。");
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (builders.ContainsKey(typeof(TPayload))) throw new InvalidOperationException("事实表现重复注册: " + typeof(TPayload).Name);
            builders.Add(typeof(TPayload), (context, payload) => builder(context, (TPayload)payload));
        }
        public void RegisterAbility(string presentationKey, BattleDemoAbilityPresentation presentation)
        {
            if (frozen) throw new InvalidOperationException("本场表现注册表已经冻结。");
            if (string.IsNullOrWhiteSpace(presentationKey) || presentation == null) throw new ArgumentException("表现键与实现不能为空。");
            if (abilities.ContainsKey(presentationKey)) throw new InvalidOperationException("能力表现重复注册: " + presentationKey);
            abilities.Add(presentationKey, presentation);
        }
        private BattleDemoAbilityPresentation Presentation(BattleDemoPresentationBuildContext context, BattleActionPayload payload)
        {
            var key = context.Ability(payload.AbilityId)?.PresentationKey ?? payload.AbilityId;
            return key != null && abilities.TryGetValue(key, out var presentation) ? presentation : generic;
        }
        public BattleDemoPlaybackPlan Build(BattleEventBatch batch, float speed, IDictionary<int, BattlePoint> initialPositions,
            BattleDefinition definition = null, BattleMovementReceipt receipt = null, long sessionId = 0,
            bool validateRequiredProjection = false, Action<string> diagnostic = null)
        {
            if (batch == null) throw new ArgumentNullException(nameof(batch));
            BattleDemoPlaybackPolicy.ValidateMovementSpeed(speed);
            frozen = true;
            var context = new BattleDemoPresentationBuildContext(definition, speed, initialPositions, batch, receipt, sessionId, validateRequiredProjection);
            var events = new List<BattleDemoPresentationEvent>();
            var stepCount = 0;
            foreach (var fact in batch.Events)
            {
                if (fact?.Payload == null) throw new InvalidOperationException("事实缺少类型化载荷。");
                context.Fact = fact;
                IEnumerable<BattleDemoPlaybackStep> steps;
                if (builders.TryGetValue(fact.Payload.GetType(), out var builder)) steps = builder(context, fact.Payload) ?? Array.Empty<BattleDemoPlaybackStep>();
                else
                {
                    diagnostic?.Invoke("跳过未注册的可选表现提示: " + fact.Payload.GetType().Name);
                    steps = Array.Empty<BattleDemoPlaybackStep>();
                }
                var frozenSteps = new List<BattleDemoPlaybackStep>();
                using (var iterator = steps.GetEnumerator())
                    while (iterator.MoveNext())
                    {
                        if (++stepCount > MaximumStepsPerBatch) throw new InvalidOperationException("表现处理器展开超过本批步骤上限。");
                        if (iterator.Current == null) throw new InvalidOperationException("表现处理器返回了空步骤。");
                        frozenSteps.Add(iterator.Current);
                    }
                context.ValidateProjection(fact.Payload);
                events.Add(new BattleDemoPresentationEvent(fact, frozenSteps));
            }
            return new BattleDemoPlaybackPlan(events.AsReadOnly());
        }

        public static BattleDemoPresentationRegistry CreateDefault()
        {
            var registry = new BattleDemoPresentationRegistry();
            registry.RegisterAbility(BattleAbilityIds.Attack, new BattleDemoAbilityPresentation(CharacterMotion.Attack,
                BattleDemoPlaybackPolicy.AttackPresentationSeconds, (context, payload) => context.Feedback?.Swing(context.Actor(payload.ActorId))));
            registry.RegisterAbility(BattleAbilityIds.Defend, new BattleDemoAbilityPresentation(CharacterMotion.Idle, BattleDemoPlaybackPolicy.OtherActionPresentationSeconds));
            registry.RegisterAbility(BattleAbilityIds.Wait, new BattleDemoAbilityPresentation(CharacterMotion.Idle, BattleDemoPlaybackPolicy.OtherActionPresentationSeconds));
            registry.RegisterAbility(BattleAbilityIds.Fireball, AreaPresentation(new Color(1, 0.43f, 0.12f)));
            registry.RegisterAbility("frost", AreaPresentation(new Color(0.4f, 0.8f, 1)));
            registry.RegisterAbility("heal", new BattleDemoAbilityPresentation(CharacterMotion.Skill, BattleDemoPlaybackPolicy.OtherActionPresentationSeconds,
                (context, payload) => context.Feedback?.BeginCast(context.Actor(payload.ActorId), new Color(0.45f, 1, 0.65f))));
            registry.RegisterAbility("status", new BattleDemoAbilityPresentation(CharacterMotion.Skill, BattleDemoPlaybackPolicy.OtherActionPresentationSeconds,
                (context, payload) => context.Feedback?.BeginCast(context.Actor(payload.ActorId), new Color(0.7f, 0.45f, 1))));
            registry.Register<BattleDecisionOpenedPayload>((context, payload) => Array.Empty<BattleDemoPlaybackStep>());
            registry.Register<BattleResourceChangedPayload>((context, payload) => { context.RequireAfter(payload); return Array.Empty<BattleDemoPlaybackStep>(); });
            registry.Register<BattleDefenseChangedPayload>((context, payload) => { context.RequireAfter(payload); return Array.Empty<BattleDemoPlaybackStep>(); });
            registry.Register<BattleBuffChangedPayload>((context, payload) => { context.RequireAfter(payload); return Array.Empty<BattleDemoPlaybackStep>(); });
            registry.Register<BattleMovedPayload>((context, payload) =>
            {
                var step = context.Movement(payload);
                return step == null ? Array.Empty<BattleDemoPlaybackStep>() : new[] { step };
            });
            registry.Register<BattleActionPayload>((context, payload) => registry.BuildAction(context, payload));
            registry.Register<BattleDamageAppliedPayload>((context, payload) =>
            {
                context.RequireAfter(payload);
                return new[] { new BattleDemoPlaybackStep(BattleDemoPlaybackPolicy.DamagePresentationSeconds, playback =>
                {
                    var actor = playback.Actor(payload.After?.ActorId);
                    if (actor != null) { actor.Apply(payload.After, false); actor.Play(actor.IsAlive ? CharacterMotion.Hurt : CharacterMotion.Down, true); }
                    playback.Feedback?.ResourceChanged(payload.After, payload.Amount, false);
                }) };
            });
            registry.Register<BattleHealedPayload>((context, payload) =>
            {
                context.RequireAfter(payload);
                return new[] { new BattleDemoPlaybackStep(BattleDemoPlaybackPolicy.DamagePresentationSeconds,
                    playback => playback.Feedback?.ResourceChanged(payload.After, payload.Amount, true)) };
            });
            registry.Register<BattleActorDiedPayload>((context, payload) =>
            {
                context.RequireAfter(payload);
                return new[] { new BattleDemoPlaybackStep(BattleDemoPlaybackPolicy.DeathPresentationSeconds, playback =>
                {
                    var actor = playback.Actor(payload.After?.ActorId);
                    if (actor != null) { actor.Apply(payload.After, false); actor.Play(CharacterMotion.Down, true); }
                }) };
            });
            registry.Register<BattleStatusChangedPayload>((context, payload) =>
            {
                context.RequireAfter(payload);
                return new[] { new BattleDemoPlaybackStep(BattleDemoPlaybackPolicy.OtherActionPresentationSeconds,
                    playback => playback.Feedback?.StatusChanged(payload)) };
            });
            registry.Register<BattleEndedPayload>((context, payload) => new[]
            {
                new BattleDemoPlaybackStep(BattleDemoPlaybackPolicy.BattleEndPresentationSeconds, playback =>
                {
                    playback.Feedback?.BattleEnded(payload.Outcome.Value);
                    if (payload.Outcome == BattleOutcome.Victory)
                        foreach (var actor in playback.Actors.Values)
                            if (actor.Definition.Team == BattleTeam.Player && actor.IsAlive) actor.Play(CharacterMotion.Victory, true);
                })
            });
            registry.Register<BattleFaultedPayload>((context, payload) => throw new InvalidOperationException(payload.Diagnostic));
            return registry;
        }

        private static BattleDemoAbilityPresentation AreaPresentation(Color color) => new BattleDemoAbilityPresentation(CharacterMotion.Skill,
            BattleDemoPlaybackPolicy.OtherActionPresentationSeconds,
            onCastStarted: (context, payload) => context.Feedback?.BeginCast(context.Actor(payload.ActorId), color),
            onCastCompleted: (context, payload) => context.Feedback?.AreaCast(payload.GroundTarget,
                context.Definition?.GetAbility(payload.AbilityId).Targeting.Radius ?? 0, color));

        private IEnumerable<BattleDemoPlaybackStep> BuildAction(BattleDemoPresentationBuildContext context, BattleActionPayload payload)
        {
            var presentation = Presentation(context, payload);
            if (payload.Kind == BattleEventKind.CastCancelled) return Array.Empty<BattleDemoPlaybackStep>();
            if (payload.Kind == BattleEventKind.ActionStarted && !context.HasActor(payload.ActorId)) return Array.Empty<BattleDemoPlaybackStep>();
            var casting = payload.Kind == BattleEventKind.CastStarted || payload.Kind == BattleEventKind.CastCompleted;
            return new[] { new BattleDemoPlaybackStep(casting ? presentation.CastSeconds : presentation.ActionSeconds, playback =>
            {
                var actor = playback.Actor(payload.ActorId);
                var target = playback.Actor(payload.TargetActorId);
                if (actor != null)
                {
                    if (target != null) actor.Face(target.Point);
                    if (payload.GroundTarget.HasValue) actor.Face(new Vector2((float)payload.GroundTarget.Value.X, (float)payload.GroundTarget.Value.Z));
                    actor.Play(casting ? CharacterMotion.Skill : presentation.Motion, true);
                }
                if (payload.Kind == BattleEventKind.ActionStarted) presentation.OnAction?.Invoke(playback, payload);
                else if (payload.Kind == BattleEventKind.CastStarted) presentation.OnCastStarted?.Invoke(playback, payload);
                else if (payload.Kind == BattleEventKind.CastCompleted) presentation.OnCastCompleted?.Invoke(playback, payload);
            }, extraWaitSeconds: casting ? BattleDemoPlaybackPolicy.FireballExtraWaitSeconds : BattleDemoPlaybackPolicy.NormalExtraWaitSeconds) };
        }
    }
}
