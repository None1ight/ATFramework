#if UNITY_EDITOR
using System.Collections;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoHealthBarTests
    {
        private BattleDemoController demo;

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            var deadline = Time.realtimeSinceStartup + 20;
            while (!(demo = Object.FindAnyObjectByType<BattleDemoController>())
                || !demo.GameplayReady || !demo.Panel || !demo.Panel.IsBoundTo(demo))
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline));
                yield return null;
            }

            demo.AutomaticExploration = false;
            demo.DebugSetPaused(false);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void HealthBarMeshTracksPersistentDamageAndHealing(int actorId)
        {
            var actor = demo.GetActor(actorId);
            var fill = demo.Panel.ActorHealthFills[actorId - 1];
            demo.Panel.UpdateActorLabel(actorId - 1, actor, demo.ViewCamera);
            var fullWidth = RenderedWidth(fill);
            foreach (var fraction in new[] { 1f, 0.5f, 0.25f, 0f, 0.51f, 0.75f, 1f })
            {
                var hp = Mathf.RoundToInt(actor.MaxHp * fraction);
                Assert.That(demo.DebugSetPlayerResources(actorId, hp, actor.Ep), Is.True);
                demo.Panel.UpdateActorLabel(actorId - 1, actor, demo.ViewCamera);
                Assert.That(actor.Hp, Is.EqualTo(hp));
                AssertActorReadout(actorId, hp, actor.MaxHp);
                AssertRenderedFraction(fill, (float)hp / actor.MaxHp, fullWidth);
            }
        }

        [TestCase(3)]
        [TestCase(4)]
        public void EnemyHealthBarMeshTracksProjectedResources(int actorId)
        {
            var actor = demo.GetActor(actorId);
            var leaderPoint = demo.GetActor(1).Point;
            Assert.That(demo.DebugPlaceExplorationActor(actorId,
                new ATFramework.Battle.BattlePoint(leaderPoint.x, leaderPoint.y)), Is.True);
            var fill = demo.Panel.ActorHealthFills[actorId - 1];
            demo.Panel.UpdateActorLabel(actorId - 1, actor, demo.ViewCamera);
            var fullWidth = RenderedWidth(fill);
            foreach (var fraction in new[] { 1f, 0.5f, 0.13f, 0f, 0.75f, 1f })
            {
                var hp = Mathf.RoundToInt(actor.MaxHp * fraction);
                actor.SetResources(actor.Definition, hp, actor.Ep);
                demo.Panel.UpdateActorLabel(actorId - 1, actor, demo.ViewCamera);
                AssertActorReadout(actorId, hp, actor.MaxHp);
                AssertRenderedFraction(fill, (float)hp / actor.MaxHp, fullWidth);
            }
        }

        [UnityTest]
        public IEnumerator HealthReadoutAndMeshRefreshOnTheNextFrameWithoutManualRefresh()
        {
            demo.DebugSetPaused(true);
            var actor = demo.GetActor(3);
            var leaderPoint = demo.GetActor(1).Point;
            Assert.That(demo.DebugPlaceExplorationActor(actor.ActorId,
                new ATFramework.Battle.BattlePoint(leaderPoint.x, leaderPoint.y)), Is.True);
            var fill = demo.Panel.ActorHealthFills[actor.ActorId - 1];
            var originalHp = actor.Hp;
            var originalEp = actor.Ep;
            actor.SetResources(actor.Definition, actor.MaxHp, actor.Ep);
            yield return null;
            var fullWidth = RenderedWidth(fill);
            var otherFill = demo.Panel.ActorHealthFills[0];
            var otherFraction = otherFill.fillAmount;
            var otherReadout = demo.Panel.ActorHealthTexts[0].text;
            try
            {
                foreach (var fraction in new[] { 0.37f, 0f, 0.82f })
                {
                    var hp = Mathf.RoundToInt(actor.MaxHp * fraction);
                    actor.SetResources(actor.Definition, hp, actor.Ep);
                    yield return null;
                    AssertActorReadout(actor.ActorId, hp, actor.MaxHp);
                    AssertRenderedFraction(fill, (float)hp / actor.MaxHp, fullWidth);
                    Assert.That(otherFill.fillAmount, Is.EqualTo(otherFraction));
                    Assert.That(demo.Panel.ActorHealthTexts[0].text, Is.EqualTo(otherReadout));
                }
            }
            finally
            {
                actor.SetResources(actor.Definition, originalHp, originalEp);
                demo.DebugSetPaused(false);
            }
        }

        private void AssertActorReadout(int actorId, int hp, int maximumHp)
        {
            var name = demo.Panel.ActorLabels[actorId - 1];
            var health = demo.Panel.ActorHealthTexts[actorId - 1];
            Assert.That(health, Is.Not.Null);
            Assert.That(health, Is.Not.SameAs(name));
            Assert.That(health.text, Is.EqualTo(hp + "/" + maximumHp));
            Assert.That(name.text, Does.Not.Match(@"^[HE]\d{2}(\s|$)"));
            Assert.That(name.text, Does.Contain(demo.GetActor(actorId).View.Profile.DisplayName));
            Assert.That(name.text, Does.Not.Contain(hp + "/" + maximumHp));
            Assert.That(health.transform.parent, Is.SameAs(name.transform.parent));
            Assert.That(demo.Panel.ActorStateLabels[actorId - 1].text.Contains("倒下"), Is.EqualTo(hp == 0));
        }

        private static void AssertRenderedFraction(Image fill, float expectedFraction, float fullWidth)
        {
            Assert.That(fill.fillAmount, Is.EqualTo(expectedFraction).Within(0.001f));
            Assert.That(fullWidth, Is.GreaterThan(0));
            Assert.That(RenderedWidth(fill), Is.EqualTo(fullWidth * expectedFraction).Within(0.1f),
                "血条实际渲染宽度必须随血量变化，不能只检查 fillAmount 数值");
        }

        private static float RenderedWidth(Image fill)
        {
            Canvas.ForceUpdateCanvases();
            fill.Rebuild(CanvasUpdate.PreRender);
            var mesh = fill.canvasRenderer.GetMesh();
            mesh.RecalculateBounds();
            return mesh.bounds.size.x;
        }
    }
}
#endif
