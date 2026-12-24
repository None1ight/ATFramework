#if UNITY_EDITOR
using System.Collections;
using System;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoRegionTravelTests
    {
        private BattleDemoController demo;

        [UnityTest]
        public IEnumerator RepeatedTravelPreservesRunResourcesAndInvestigationAndResetStartsFreshJourney()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return Ready("forest");
            var run = demo.Run;
            Assert.That(run, Is.Not.Null);
            Assert.That(demo.DebugSetPlayerResources(1, 91, 0), Is.True);
            Assert.That(demo.DebugSetPlayerResources(2, 67, 23), Is.True);
            demo.DebugPlaceExplorationActor(1, new BattlePoint(-8, -4));
            Assert.That(demo.DebugInvestigate(), Is.True);
            demo.CloseModal();
            Assert.That(demo.TryTravelToExit(), Is.False, "出口外拒绝切图");

            for (var round = 0; round < 2; round++)
            {
                yield return Travel(0, "town");
                Assert.That(demo.Run, Is.SameAs(run));
                Assert.That(demo.PartySnapshot.GetActor(1).Hp, Is.EqualTo(91));
                Assert.That(demo.PartySnapshot.GetActor(2).Hp, Is.EqualTo(67));
                Assert.That(demo.PartySnapshot.GetActor(2).Ep, Is.EqualTo(23));
                yield return Travel(1, "ruins");
                Assert.That(demo.Run, Is.SameAs(run));
                yield return Travel(0, "town");
                yield return Travel(0, "forest");
                Assert.That(demo.InvestigationRead, Is.True);
            }

            demo.DebugResetDemo();
            Assert.That(demo.Run, Is.Not.SameAs(run));
            Assert.That(demo.InvestigationRead, Is.False);
            var nextRun = demo.Run;
            yield return Travel(0, "town");
            Assert.That(demo.Run, Is.SameAs(nextRun));
            Assert.That(demo.PartySnapshot.GetActor(1).Hp, Is.EqualTo(demo.PartySnapshot.GetActor(1).MaxHp));
        }

        [UnityTest]
        public IEnumerator BattleAndFieldAttackRejectTravel()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return Ready("forest");
            demo.DebugPlaceExplorationActor(1, new BattlePoint(10, -3));
            demo.DebugSetPaused(true);
            Assert.That(demo.TryTravelToExit(), Is.False);
            demo.DebugSetPaused(false);
            Assert.That(demo.DebugBeginFieldAttack(), Is.True);
            Assert.That(demo.TryTravelToExit(), Is.False);
            demo.DebugResetDemo();
            Assert.That(demo.DebugStartBattle(), Is.True);
            Assert.That(demo.TryTravelToExit(), Is.False);
        }

        [UnityTest]
        public IEnumerator NewRegionEncountersEnterBattleAndVictoryRemainsClearedAfterReturning()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return Ready("forest");
            yield return Travel(0, "town");
            Assert.That(demo.DebugStartBattle(true), Is.True);
            yield return BattleReady();
            demo.DebugResetDemo();
            yield return Travel(1, "ruins");
            Assert.That(demo.DebugStartBattle(true), Is.True);
            yield return BattleReady();
            var deadline = Time.realtimeSinceStartup + 70;
            var submittedToken = -1L;
            while (demo.Mode != BattleDemoMode.Result)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), demo.LastMessage);
                Assert.That(demo.Mode, Is.Not.EqualTo(BattleDemoMode.Fault), demo.LastMessage);
                if (demo.CanAcceptBattleInput && demo.Snapshot.DecisionToken != submittedToken)
                {
                    submittedToken = demo.Snapshot.DecisionToken.Value;
                    var reply = demo.Session.Submit(demo.Session.SessionId, PlayerIntent());
                    Assert.That(reply.Accepted, Is.True, reply.Reason);
                }

                yield return null;
            }

            Assert.That(demo.Snapshot.Result.Outcome, Is.EqualTo(BattleOutcome.Victory));
            Assert.That(demo.ContinueAfterVictory(), Is.True);
            var run = demo.Run;
            var hp = demo.PartySnapshot.GetActor(1).Hp;
            yield return Travel(0, "town");
            yield return Travel(1, "ruins");
            Assert.That(demo.Run, Is.SameAs(run));
            Assert.That(demo.PartySnapshot.GetActor(1).Hp, Is.EqualTo(hp));
            Assert.That(demo.RegionEnemiesCleared, Is.True);
            Assert.That(demo.GetActor(3).Root.activeSelf, Is.False);
            Assert.That(demo.GetActor(4).Root.activeSelf, Is.False);
            Assert.That(demo.DebugStartBattle(), Is.False);
        }

        private IEnumerator BattleReady()
        {
            var deadline = Time.realtimeSinceStartup + 8;
            while (demo.Mode != BattleDemoMode.Battle)
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), demo.LastMessage);
                yield return null;
            }
        }

        private BattleActionIntent PlayerIntent()
        {
            var state = demo.Snapshot;
            var actor = state.GetActor(state.DecisionActorId.Value);
            var token = state.DecisionToken.Value;
            var targets = state.Actors.Where(target => target.IsAlive && target.Team != actor.Team).OrderBy(target => target.Hp);
            foreach (var target in targets)
            {
                if (actor.Definition.CanUseFireball && actor.Ep >= state.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost)
                {
                    var cast = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Fireball, groundTarget: target.Position);
                    var preview = demo.Session.Evaluate(demo.Session.SessionId, cast).Preview;
                    if (preview != null && preview.IsValid && preview.PredictedHits.Count > 0)
                    {
                        return cast;
                    }
                }

                for (var ring = 0; ring <= 4; ring++)
                {
                    for (var direction = 0; direction < 8; direction++)
                    {
                        var angle = direction * Math.PI / 4;
                        var radius = actor.Definition.MovementBudget * ring / 4;
                        var point = new BattlePoint(actor.Position.X + Math.Cos(angle) * radius,
                            actor.Position.Z + Math.Sin(angle) * radius);
                        var intent = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Attack, point, target.ActorId);
                        var preview = demo.Session.Evaluate(demo.Session.SessionId, intent).Preview;
                        if (preview != null && preview.IsValid)
                        {
                            return intent;
                        }
                    }
                }
            }

            return new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Defend);
        }

        private IEnumerator Travel(int exitIndex, string destination)
        {
            var position = demo.Region.Exits[exitIndex].Position;
            Assert.That(demo.DebugPlaceExplorationActor(1, new BattlePoint(position.x, position.y)), Is.True);
            var deadline = Time.realtimeSinceStartup + 5;
            while (!demo.TryTravelToExit())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), demo.LastMessage);
                yield return null;
            }

            yield return Ready(destination);
        }

        private IEnumerator Ready(string regionId)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            do
            {
                yield return null;
                demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>();
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
            }
            while (!demo || !demo.GameplayReady || demo.IsTravelling || demo.Region.RegionId != regionId);
            demo.AutomaticExploration = false;
            demo.DebugSetPaused(false);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
        }
    }
}
#endif
