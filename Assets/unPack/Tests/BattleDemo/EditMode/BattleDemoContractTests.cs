using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEngine;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoContractTests
    {
        [Test]
        public void RelativeTrajectoryClipsBothActorsBeforeTheyCross()
        {
            Assert.That(BattleDemoContact.TryFirstContact(Vector2.zero, new Vector2(4, 0), new Vector2(5, 0),
                new Vector2(-3, 0), 0.8f, out var fraction), Is.True);
            Assert.That(fraction, Is.EqualTo(0.6f).Within(0.00001));
            var leader = Vector2.zero + new Vector2(4, 0) * fraction;
            var enemy = new Vector2(5, 0) + new Vector2(-3, 0) * fraction;
            Assert.That(Vector2.Distance(leader, enemy), Is.EqualTo(0.8f).Within(0.00001));
        }

        [Test]
        public void FailedEncounterCanMoveAwayButCannotMoveIntoStandingVolume()
        {
            Assert.That(BattleDemoContact.TryFirstContact(Vector2.zero, Vector2.left, new Vector2(0.8f, 0),
                Vector2.zero, 0.8f, out _), Is.False);
            Assert.That(BattleDemoContact.TryFirstContact(Vector2.zero, Vector2.right, new Vector2(0.8f, 0),
                Vector2.zero, 0.8f, out var fraction), Is.True);
            Assert.That(fraction, Is.Zero);
        }

        [Test]
        public void ParallelAndTangentialMotionDoNotCreateFalseCrossing()
        {
            Assert.That(BattleDemoContact.TryFirstContact(Vector2.zero, Vector2.right, new Vector2(0, 2),
                Vector2.right, 0.8f, out _), Is.False);
            Assert.That(BattleDemoContact.TryFirstContact(Vector2.zero, new Vector2(4, 0), new Vector2(2, 1),
                Vector2.zero, 0.8f, out _), Is.False);
        }

        [Test]
        public void CapturedDefinitionDoesNotReadMutableAssetAgain()
        {
            var asset = ScriptableObject.CreateInstance<BattleDemoConfiguration>();
            try
            {
                var frozen = asset.CaptureDefinition();
                asset.Actors[1].MovementBudget = 9;
                asset.Actors[1].Speed = 130;
                asset.FireballEp = 3;
                asset.FireballRadius = 5;
                Assert.That(frozen.Actors[1].MovementBudget, Is.EqualTo(4));
                Assert.That(frozen.Actors[1].Speed, Is.EqualTo(90));
                Assert.That(frozen.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(12));
                Assert.That(frozen.GetAbility(BattleAbilityIds.Fireball).Targeting.Radius, Is.EqualTo(2.5));
                var fresh = asset.CaptureDefinition();
                Assert.That(fresh.Actors[1].MovementBudget, Is.EqualTo(9));
                Assert.That(fresh.Actors[1].Speed, Is.EqualTo(130));
                Assert.That(fresh.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(3));
                Assert.That(fresh.GetAbility(BattleAbilityIds.Fireball).Targeting.Radius, Is.EqualTo(5));
                Assert.That(fresh.Actors[0].Radius, Is.EqualTo(0.35));
            }
            finally { Object.DestroyImmediate(asset); }
        }
    }
}
