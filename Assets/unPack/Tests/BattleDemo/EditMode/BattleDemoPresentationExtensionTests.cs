using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEngine;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoPresentationExtensionTests
    {
        // 新事实无需占用中心 Kind 分支；复用现有 Kind 也必须按真实类型分派。
        private sealed class ExtensionCue : BattleEventPayload
        { public ExtensionCue() : base(BattleEventKind.ActionStarted) { } }

        [Test]
        public void ExternalTypedHandlerBuildsTheStepsThatOwnNormalBudget()
        {
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.Register<ExtensionCue>((context, cue) => new[] { new BattleDemoPlaybackStep(0.7) });
            var plan = registry.Build(Batch(new ExtensionCue()), 1, new Dictionary<int, BattlePoint>());
            Assert.That(plan.Steps.Count, Is.EqualTo(1));
            Assert.That(plan.NormalDurationSeconds,
                Is.EqualTo(plan.Steps.Sum(step => step.BudgetSeconds) + BattleDemoPlaybackPolicy.MaximumFrameStepSeconds).Within(0.000001));
            Assert.Throws<InvalidOperationException>(() => registry.Register<ExtensionCue>((context, cue) => Array.Empty<BattleDemoPlaybackStep>()));
        }

        [Test]
        public void UnknownOptionalCueSkipsWithDiagnosticAndNoInventedDuration()
        {
            var diagnostics = new List<string>();
            var plan = BattleDemoPresentationRegistry.CreateDefault().Build(Batch(new ExtensionCue()), 1,
                new Dictionary<int, BattlePoint>(), diagnostic: diagnostics.Add);
            Assert.That(plan.Steps, Is.Empty);
            Assert.That(plan.NormalDurationSeconds, Is.EqualTo(BattleDemoPlaybackPolicy.MaximumFrameStepSeconds));
            Assert.That(diagnostics.Single(), Does.Contain(nameof(ExtensionCue)));
        }

        [Test]
        public void ExternalStepExpansionAndAccumulatedBudgetAreBounded()
        {
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            var expanded = 0;
            IEnumerable<BattleDemoPlaybackStep> Unlimited()
            {
                while (true) { expanded++; yield return new BattleDemoPlaybackStep(0); }
            }
            registry.Register<ExtensionCue>((context, cue) => Unlimited());
            Assert.Throws<InvalidOperationException>(() => registry.Build(Batch(new ExtensionCue()), 1, new Dictionary<int, BattlePoint>()));
            Assert.That(expanded, Is.EqualTo(BattleDemoPresentationRegistry.MaximumStepsPerBatch + 1));
            var excessiveBudget = BattleDemoPresentationRegistry.CreateDefault();
            excessiveBudget.Register<ExtensionCue>((context, cue) => new[]
            { new BattleDemoPlaybackStep(double.MaxValue), new BattleDemoPlaybackStep(double.MaxValue) });
            Assert.Throws<InvalidOperationException>(() => excessiveBudget.Build(Batch(new ExtensionCue()), 1, new Dictionary<int, BattlePoint>()));
        }

        [Test]
        public void AbilityPresentationKeySelectsRegisteredActionAndDuration()
        {
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "扩展角色", BattleTeam.Player, 100, 20, 10, 10, 0, 0, 100, 5, 2,
                    abilities: new[] { "external" }),
                new ActorDefinition(2, "扩展敌人", BattleTeam.Enemy, 100, 20, 10, 10, 0, 0, 100, 5, 2,
                    abilities: new[] { "external" })
            }, abilities: new[]
            {
                new BattleAbilityDefinition("external", "扩展技能", new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(20), new[] { BattleEffectDefinition.Heal(4) }, presentationKey: "external.motion")
            });
            var runtime = BattleRuntime.Create(new BattleInitialSnapshot(definition,
                new[] { new ActorInitialState(1, new BattlePoint(0, 0), 80, 20),
                    new ActorInitialState(2, new BattlePoint(3, 0), 100, 20) }), new OpenSpace());
            var actor = runtime.ReadSnapshot().GetActor(1);
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.RegisterAbility("external.motion", new BattleDemoAbilityPresentation(CharacterMotion.Skill, 0.83f));
            var plan = registry.Build(Batch(new BattleActionPayload(BattleEventKind.ActionStarted, 1, "external", actor, actor)), 1,
                new Dictionary<int, BattlePoint> { { 1, actor.Position } }, definition);
            Assert.That(plan.Steps.Single().DurationSeconds, Is.EqualTo(0.83f).Within(0.00001));
        }

        [Test]
        public void ConfigurationFreezesArbitraryCatalogAndGrantedAbilityIds()
        {
            var config = ScriptableObject.CreateInstance<BattleDemoConfiguration>();
            try
            {
                var ids = new[] { "external" };
                config.Actors[0].AdditionalAbilityIds = ids;
                config.ConfigureDefinitions(new[]
                {
                    new BattleAbilityDefinition("external", "自定义恢复", new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                        new BattleTimingDefinition(50), new[] { BattleEffectDefinition.Heal(7) }, presentationKey: "heal")
                });
                var frozen = config.CaptureDefinition();
                ids[0] = "changed";
                config.ConfigureDefinitions(Array.Empty<BattleAbilityDefinition>());
                Assert.That(frozen.GetAbility("external").DisplayName, Is.EqualTo("自定义恢复"));
                Assert.That(frozen.Actors[0].Abilities, Does.Contain("external"));
                Assert.That(frozen.Actors[0].Abilities, Does.Not.Contain("changed"));
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        /// <summary>构造表现测试的事件批次；显式传入空战斗事实，匹配当前内部构造契约。</summary>
        private static BattleEventBatch Batch(BattleEventPayload payload)
        {
            var fact = (BattleEvent)Activator.CreateInstance(typeof(BattleEvent), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, payload }, null);
            return (BattleEventBatch)Activator.CreateInstance(typeof(BattleEventBatch), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, null, 0L, new[] { fact }, null }, null);
        }

        private sealed class OpenSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint from, BattlePoint to, double radius) =>
                new BattlePathResult(BattlePathStatus.Complete, new[] { from, to });
            public bool IsPointWalkable(BattlePoint point, double radius) => point.IsFinite;
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) => true;
            public bool HasLineOfSight(BattlePoint from, BattlePoint to) => true;
        }
    }
}
