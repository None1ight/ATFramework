using System;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.Space;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class CrConfigurationTests
    {
        private BattleDemoConfiguration config;
        [SetUp] public void Setup() => config = ScriptableObject.CreateInstance<BattleDemoConfiguration>();
        [TearDown] public void Cleanup() => UnityEngine.Object.DestroyImmediate(config);

        [TestCase(nameof(BattleDemoConfiguration.EntryDuration), float.PositiveInfinity)]
        [TestCase(nameof(BattleDemoConfiguration.EntryDuration), 0f)]
        [TestCase(nameof(BattleDemoConfiguration.PlaybackSpeed), float.NaN)]
        [TestCase(nameof(BattleDemoConfiguration.PlaybackSpeed), 0f)]
        [TestCase(nameof(BattleDemoConfiguration.ContactDistance), 0.5f)]
        [TestCase(nameof(BattleDemoConfiguration.EnemySpeed), -1f)]
        [TestCase(nameof(BattleDemoConfiguration.EnemySpeed), float.PositiveInfinity)]
        [TestCase(nameof(BattleDemoConfiguration.AttackDuration), 0f)]
        [TestCase(nameof(BattleDemoConfiguration.AttackWindowStart), -0.1f)]
        [TestCase(nameof(BattleDemoConfiguration.AttackWindowEnd), 0.7f)]
        [TestCase(nameof(BattleDemoConfiguration.AttackWindowEnd), 0.1f)]
        public void InvalidDemoTuningReportsFieldBeforePreparation(string field, float value)
        {
            typeof(BattleDemoConfiguration).GetField(field).SetValue(config, value);
            var error = Assert.Throws<BattlePreparationException>(() => config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo()));
            Assert.That(error.Message, Does.Contain(field));
        }

        [TestCase(float.Epsilon)]
        [TestCase(0.00001f)]
        [TestCase(0.099999f)]
        public void PlaybackSpeedBelowSupportedMinimumReportsConfigurationPath(float speed)
        {
            config.PlaybackSpeed = speed;
            var error = Assert.Throws<BattlePreparationException>(() => config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo()));
            Assert.That(error.Message, Does.StartWith(nameof(BattleDemoConfiguration.PlaybackSpeed) + ":"));
        }

        [Test]
        public void PlaybackSpeedAtSupportedMinimumCanPrepare()
        {
            config.PlaybackSpeed = BattleDemoPlaybackPolicy.MinimumMovementSpeedMetresPerActiveSecond;
            Assert.DoesNotThrow(() => config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo()));
        }

        [Test]
        public void CoreStatsAndDerivedDamageAreValidatedBeforeExploration()
        {
            config.Actors[1].Speed = 0;
            Assert.That(Assert.Throws<BattlePreparationException>(() => config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo())).Message,
                Does.Contain("Actors[1].Speed"));
            config.Actors[1].Speed = 90; config.Actors[1].MagicAttack = int.MaxValue;
            Assert.That(Assert.Throws<BattlePreparationException>(() => config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo())).Message,
                Does.Contain("Actors[1].MagicAttack"));
        }

        [Test]
        public void MissingResourcesReportTheirPath()
        {
            Assert.That(Assert.Throws<BattlePreparationException>(() => config.ValidateResources(null)).Message, Does.Contain("ViewCamera"));
        }

        [Test]
        public void DefaultsAndNewRulesCaptureWithoutChangingOldBehaviour()
        {
            config.ValidateTuning(UnityBattleSpaceConfiguration.CreateDemo());
            Assert.That(config.CaptureDefinition().Actors[3].AiStrategy, Is.EqualTo(BattleAiStrategy.StationaryFirst));
            var frozen = config.CaptureDefinition();
            config.MovementAtPerMetre = 7; config.FireballBaseDamage = 17; config.FireballMagicNumerator = 3;
            config.FireballMagicDenominator = 2; config.DefenseDamageDivisor = 3;
            var next = config.CaptureDefinition();
            Assert.That(frozen.Rules.MovementAtPerMetre, Is.EqualTo(10));
            Assert.That(frozen.GetAbility(BattleAbilityIds.Fireball).Parameters.BaseValue, Is.EqualTo(10));
            Assert.That(next.Rules.MovementAtPerMetre, Is.EqualTo(7));
            Assert.That(next.GetAbility(BattleAbilityIds.Fireball).Parameters.BaseValue, Is.EqualTo(17));
            Assert.That(next.GetAbility(BattleAbilityIds.Fireball).Parameters.ScaleBp, Is.EqualTo(15000));
            Assert.That(next.Rules.DefenseDamageDivisor, Is.EqualTo(3));
        }

        [TestCase(0.05f)]
        [TestCase(0.01f)]
        public void RelativeAttackDetectsLateWindowEntryAtEitherTickSize(float step)
        {
            var elapsed = 0.28f;
            var enemy = new Vector2(1.81f, 0);
            var found = false; var absoluteHit = 0f;
            for (var index = 0; index < 5 && elapsed <= 0.30f; index++)
            {
                if (BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, enemy, Vector2.left * (2 * step),
                    Vector2.right, 1.8f, 60, elapsed, step, 0.18f, 0.30f, _ => true, null, out var fraction))
                { found = true; absoluteHit = elapsed + fraction * step; break; }
                enemy += Vector2.left * (2 * step); elapsed += step;
            }
            Assert.That(found, Is.True);
            Assert.That(absoluteHit, Is.EqualTo(0.285f).Within(0.00001f));
        }

        [Test]
        public void SectorEdgeAndVisibilityBoundariesAreContinuousCandidates()
        {
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, new Vector2(1, 2), Vector2.down,
                Vector2.right, 3, 60, 0, 1, 0, 1, _ => true, null, out var edge), Is.True);
            Assert.That(edge, Is.EqualTo(2 - Mathf.Sqrt(3)).Within(0.00001f));
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, Vector2.right, Vector2.zero,
                Vector2.right, 2, 60, 0, 1, 0, 1, at => at >= 0.6f, new[] { 0.6f }, out var visible), Is.True);
            Assert.That(visible, Is.EqualTo(0.6f).Within(0.00001f));
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, Vector2.right, Vector2.zero,
                Vector2.right, 2, 60, 0, 1, 0, 1, _ => false, null, out _), Is.False, "隔墙不能先制");
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, Vector2.left, Vector2.zero,
                Vector2.right, 2, 60, 0, 1, 0, 1, _ => true, null, out _), Is.False, "背面不能命中");
        }

        [Test]
        public void RelativeTranslationDoesNotChangeSectorHitAndExpiredWindowCannotHit()
        {
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.right * 0.03f, new Vector2(1.81f, 0),
                Vector2.left * 0.07f, Vector2.right, 1.8f, 60, 0.28f, 0.05f, 0.18f, 0.30f,
                _ => true, null, out var moving), Is.True);
            Assert.That(moving, Is.EqualTo(0.1f).Within(0.00001f));
            Assert.That(BattleDemoContact.TryFirstSectorHit(Vector2.zero, Vector2.zero, Vector2.right, Vector2.zero,
                Vector2.right, 2, 60, 0.31f, 0.05f, 0.18f, 0.30f, _ => true, null, out _), Is.False);
        }

        [Test]
        public void ContactBeforeWindowInterruptsAndEqualTimeHitWins()
        {
            Assert.That(BattleDemoContact.HitPrecedesContact(0.8f, 0.1f, 0.16f, 0.05f, 0.18f), Is.False);
            Assert.That(BattleDemoContact.HitPrecedesContact(0.5f, 0.5f, 0.18f, 0.05f, 0.18f), Is.True);
            Assert.That(BattleDemoContact.HitPrecedesContact(0.7f, 0.5f, 0.18f, 0.05f, 0.18f), Is.False);
        }

        [Test]
        public void SharedNavigationRadiusWorksWithRealSpacePointPathAndWholePathQueries()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            UnityBattleSpace space = null;
            try
            {
                space = new UnityBattleSpace(UnityBattleSpaceConfiguration.CreateDemo());
                SceneManager.MoveGameObjectToScene(space.Root, scene);
                Physics.SyncTransforms();
                var start = new BattlePoint(-3, 3); var destination = new BattlePoint(-2, 3);
                Assert.That(BattleDemoGeometry.NavigationRadius, Is.EqualTo(UnityBattleSpaceConfiguration.SupportedActorRadius));
                Assert.That(space.IsPointWalkable(start, BattleDemoGeometry.NavigationRadius), Is.True);
                var path = space.FindPath(start, destination, BattleDemoGeometry.NavigationRadius);
                Assert.That(path.Status, Is.EqualTo(BattlePathStatus.Complete), path.Diagnostic);
                Assert.That(space.IsPathWalkable(path.Points, BattleDemoGeometry.NavigationRadius), Is.True);
                // 该断言锁定适配器的精确半径契约，防止再次把 float 视图半径传进规则查询。
                var widenedViewRadius = (double)BattleDemoGeometry.ActorRadius;
                Assert.That(widenedViewRadius, Is.Not.EqualTo(BattleDemoGeometry.NavigationRadius));
                Assert.That(space.FindPath(start, destination, widenedViewRadius).Diagnostic, Is.EqualTo("radius.unsupported"));
            }
            finally
            {
                space?.Dispose();
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void GroundBoundsAndSeparationComeFromSharedGeometry()
        {
            var geometry = new BattleDemoGeometry(new UnityBattleSpaceConfiguration(new Rect(-2, -2, 4, 4),
                new[] { new Rect(-3, -3, 6, 6) }, Array.Empty<Bounds>(), ruleWallLayer: 29));
            Assert.That(geometry.ContainsGround(new Vector2(2.6f, 0)), Is.True);
            Assert.That(geometry.ContainsGround(new Vector2(2.7f, 0)), Is.False);
            Assert.That(BattleDemoGeometry.MinimumSeparation,
                Is.EqualTo(UnityBattleSpaceConfiguration.SupportedActorRadius * 2 - BattleRuleConstants.OccupancyToleranceMetres).Within(0.000001));
        }
    }
}
