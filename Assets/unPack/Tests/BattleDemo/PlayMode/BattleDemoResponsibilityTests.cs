#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using ATFramework.Unity.Battle.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    /// <summary>对象迁移后的真实外观接线与释放隔离；沿用样例场景，不引入旁路提交。</summary>
    public sealed class BattleDemoResponsibilityTests
    {
        private BattleDemoController demo;

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady);
            demo.DebugSetPaused(false);
            demo.DebugResetDemo();
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (demo) UnityEngine.Object.Destroy(demo.gameObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PublicCommandFacadeCommitsTheOwnedDraftOnceThroughTheSession()
        {
            Assert.That(demo.DebugStartBattle(true), Is.True);
            demo.AutomaticEnemyTurns = false;
            yield return Until(() => demo.IsBattleInputReady);
            demo.AutomaticPump = false;
            var interaction = Read<BattleTurnInteraction>(demo, "interaction");
            var session = demo.Session;
            var initial = session.InitialSnapshot;
            var before = demo.Snapshot;
            Assert.That(demo.TurnDraft, Is.SameAs(interaction.TurnDraft));
            Assert.That(demo.TurnDraft, Is.Not.Null);

            Assert.That(demo.ExecuteCommand(BattleDemoSelection.Wait), Is.True);
            Assert.That(demo.ExecuteCommand(BattleDemoSelection.Wait), Is.False, "同帧的第二个终结输入不能重提");
            Assert.That(demo.Session, Is.SameAs(session));
            Assert.That(demo.Snapshot.StateRevision, Is.GreaterThan(before.StateRevision));
            Assert.That(session.InitialSnapshot, Is.SameAs(initial), "公开外观不能另建初态或旁路会话");
            Assert.That(demo.TurnDraft, Is.Null);
            Assert.That(demo.DraftDestination, Is.Null);
        }

        [UnityTest]
        public IEnumerator DisposedInteractionIgnoresCapturedSessionNotificationAndFacadeCommands()
        {
            Assert.That(demo.DebugStartBattle(true), Is.True);
            demo.AutomaticEnemyTurns = false;
            yield return Until(() => demo.IsBattleInputReady);
            demo.AutomaticPump = false;
            var interaction = Read<BattleTurnInteraction>(demo, "interaction");
            var notification = typeof(BattleTurnInteraction).GetMethod("OnSessionChanged", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(notification, Is.Not.Null);
            var lateNotification = (Action)Delegate.CreateDelegate(typeof(Action), interaction, notification);
            var notifications = 0;
            interaction.Changed += () => notifications++;
            var snapshot = demo.Snapshot;
            var sessionId = demo.Session.SessionId;
            var position = demo.GetActor(snapshot.DecisionActorId.Value).Point;

            interaction.Dispose();
            lateNotification();
            interaction.ClearDraft();
            Assert.That(demo.ExecuteCommand(BattleDemoSelection.Wait), Is.False);
            Assert.That(demo.MoveTacticalCursor(Vector2.right, 0.05f), Is.False);
            Assert.That(notifications, Is.Zero, "已捕获的通知也不能重新发布 UI 变化");
            Assert.That(demo.Snapshot, Is.SameAs(snapshot));
            Assert.That(demo.Session.SessionId, Is.EqualTo(sessionId));
            Assert.That(demo.GetActor(snapshot.DecisionActorId.Value).Point, Is.EqualTo(position));
            Assert.That(demo.TurnDraft, Is.Null);
        }

        /// <summary>退出时UI子节点可能先于控制器释放；清理草稿和迟到通知都不能再次刷新它。</summary>
        [UnityTest]
        public IEnumerator ControllerDisposalDoesNotRefreshDestroyedPanelChildren()
        {
            Assert.That(demo.DebugStartBattle(true), Is.True);
            demo.AutomaticEnemyTurns = false;
            yield return Until(() => demo.IsBattleInputReady);
            demo.AutomaticPump = false;
            var interaction = Read<BattleTurnInteraction>(demo, "interaction");
            var panel = Read<BattleDemoPanel>(demo, "panel");
            var refresh = typeof(BattleDemoController).GetMethod("RefreshInteractionView",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var capturedRefresh = (Action)Delegate.CreateDelegate(typeof(Action), demo, refresh);
            Assert.That(interaction.TurnDraft, Is.Not.Null);
            Assert.That(panel.BattleControls, Is.Not.Null);

            UnityEngine.Object.DestroyImmediate(panel.BattleControls);
            UnityEngine.Object.DestroyImmediate(demo.gameObject);
            Assert.That(interaction.TurnDraft, Is.Null);
            Assert.DoesNotThrow(() => capturedRefresh(), "销毁前已捕获的刷新通知也必须忽略");
            yield return null;
        }

        [UnityTest]
        public IEnumerator DisposedEncounterCannotResumeEntryOrUnbindAReplacementSession()
        {
            Assert.That(demo.DebugStartBattle(true), Is.True);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Entering));
            var encounter = Read<BattleEncounterFlow>(demo, "encounter");
            var lateEntry = Read<IEnumerator>(encounter, "entryExecution");
            var session = demo.Session;
            var initial = session.InitialSnapshot;
            var oldBinding = session.BindingId;
            var oldSession = session.SessionId;
            var space = Read<IBattleSpace>(demo, "space");
            var playback = Read<BattleDemoPlayback>(demo, "playback");
            Assert.That(lateEntry, Is.Not.Null);

            encounter.Dispose();
            session.Bind(space, playback);
            Assert.That(session.Begin(initial).Accepted, Is.True);
            var replacementBinding = session.BindingId;
            var replacementSession = session.SessionId;
            var replacementSnapshot = session.Snapshot;
            try
            {
                Assert.That(replacementBinding, Is.Not.EqualTo(oldBinding));
                Assert.That(replacementSession, Is.Not.EqualTo(oldSession));
                Assert.That(lateEntry.MoveNext(), Is.False, "被宿主保留的旧枚举器必须自行识别失效");
                encounter.Dispose();
                Assert.That(encounter.StartEncounter(3, true), Is.False);
                Assert.That(encounter.RetryBattle(), Is.False);
                Assert.That(session.BindingId, Is.EqualTo(replacementBinding));
                Assert.That(session.SessionId, Is.EqualTo(replacementSession));
                Assert.That(session.Snapshot, Is.SameAs(replacementSnapshot));
                Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Active));
            }
            finally
            {
                if (session.BindingId == replacementBinding) session.Unbind();
            }
            yield return null;
        }

        private static T Read<T>(object owner, string field)
        {
            var info = owner.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(info, Is.Not.Null, field);
            return (T)info.GetValue(owner);
        }
        private static IEnumerator Until(Func<bool> ready)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!ready())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), "Demo 未到达目标生命周期");
                yield return null;
            }
        }
    }
}
#endif
