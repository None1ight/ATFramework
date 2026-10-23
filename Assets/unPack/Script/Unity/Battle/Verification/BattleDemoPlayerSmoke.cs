using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine.UI;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using UnityEngine;
using RuntimeApplication = UnityEngine.Application;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>Opt-in Development Player evidence. Never runs during normal play.</summary>
    public sealed class BattleDemoPlayerSmoke : MonoBehaviour
    {
        private BattleDemoController demo;
        private string output;
        private string error;
        private readonly List<string> steps = new List<string>();
        private float deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Activate()
        {
            if (!Debug.isDebugBuild || !Environment.GetCommandLineArgs().Contains("-battle-smoke")) return;
            new GameObject("BattleDemo.PlayerVerification").AddComponent<BattleDemoPlayerSmoke>();
        }

        private void Awake()
        {
            // The opt-in automation may run behind the user's working window. Normal gameplay
            // keeps its ordinary focus policy; only this verification session owns the override.
            RuntimeApplication.runInBackground = true;
            RuntimeApplication.logMessageReceived += OnLog;
            Debug.Log("[BattlePlayerSmoke] activated; development Player with real graphics");
        }

        private void Update()
        {
            // 仅在失焦导致暂停时恢复；每帧重复调用会使输入确认锁一直失效。
            if (demo && demo.GameplayReady && (demo.Paused || demo.Session.IsPaused)) demo.DebugSetPaused(false);
        }

        private IEnumerator Start()
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, "-battle-smoke-output");
            output = index >= 0 && index + 1 < args.Length ? args[index + 1] : Path.Combine(RuntimeApplication.persistentDataPath, "BattleSmoke");
            Directory.CreateDirectory(output);
            deadline = Time.realtimeSinceStartup + 240;
            yield return Wait(() => (demo = FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady, 30, "GameplayReady");
            if (!Check()) yield break;
            demo.DebugSetPaused(false);
            yield return Capture("01-exploration.png");
            if (args.Contains("-battle-extension-smoke"))
            {
                yield return VerifyAbilityExtensions();
                if (!Check()) yield break;
            }
            foreach (var preemptive in new[] { false, true })
            {
                var opening = preemptive ? "Preemptive" : "Normal";
                demo.DebugResetDemo();
                Require(demo.DebugStartBattle(preemptive), "start " + (preemptive ? "preemptive" : "normal"));
                yield return Wait(() => demo.Mode == BattleDemoMode.Battle, 10, "battle entry");
                if (!Check()) yield break;
                if (preemptive) { yield return Wait(() => demo.CanAcceptBattleInput, 10, "preemptive decision"); yield return Capture("02-preemptive-decision.png"); }
                yield return Drive(false);
                if (!Check()) yield break;
                Require(demo.Snapshot.Result.Outcome == BattleOutcome.Victory, "victory: " + opening);
                if (!preemptive) yield return Capture("03-victory.png");
                Require(demo.ContinueAfterVictory(), "victory writeback: " + opening);
                demo.DebugResetDemo();
                Require(demo.DebugSetPlayerResources(1, 1, 0) && demo.DebugSetPlayerResources(2, 1, 60), "defeat resources");
                Require(demo.DebugStartBattle(preemptive), "start defeat: " + opening);
                yield return Wait(() => demo.Mode == BattleDemoMode.Battle, 10, "defeat entry");
                yield return Drive(true);
                if (!Check()) yield break;
                Require(demo.Snapshot.Result.Outcome == BattleOutcome.Defeat, "defeat: " + opening);
                var oldId = demo.Session.SessionId;
                Require(demo.RetryBattle(), "retry: " + opening);
                Require(demo.Session.SessionId != oldId && demo.Snapshot.GetActor(1).Hp == 1 && demo.Snapshot.GetActor(2).Ep == 60,
                    "original initial snapshot: " + opening);
                yield return Wait(() => demo.Mode == BattleDemoMode.Battle, 10, "retry entry");
                if (!Check()) yield break;
            }
            demo.DebugResetDemo();
            Finish(true);
        }

        /// <summary>显式验证目录与真实 UI；只在传入扩展烟测参数时临时替换调参，结束后恢复原配置。</summary>
        private IEnumerator VerifyAbilityExtensions()
        {
            var field = typeof(BattleDemoController).GetField("configuration", BindingFlags.Instance | BindingFlags.NonPublic);
            var original = (BattleDemoConfiguration)field.GetValue(demo);
            var extended = Instantiate(original);
            extended.Actors[0].MaxEp = 60;
            extended.Actors[0].AdditionalAbilityIds = new[] { "frost", "heal", "poison", "external.restore" };
            extended.ConfigureDefinitions(new[]
            {
                new BattleAbilityDefinition("external.restore", "外部恢复",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor,
                        BattleTargetRelation.Self | BattleTargetRelation.Ally, range: 6),
                    new BattleTimingDefinition(50), new[] { BattleEffectDefinition.Heal(7) }, presentationKey: "heal")
            });
            demo.Configure(extended, demo.ViewCamera);
            demo.AutomaticExploration = false;
            Require(demo.DebugSetPlayerResources(2, 70, 60), "extension initial party resources");
            Require(demo.DebugStartBattle(true), "extension encounter");
            yield return Wait(() => demo.IsBattleInputReady, 10, "extension decision ready");
            if (!Check()) yield break;
            demo.AutomaticEnemyTurns = demo.AutomaticPump = false;
            Require(demo.OpenMagicList(), "extension list opened");
            demo.Panel.Refresh(); Canvas.ForceUpdateCanvases();
            Require(demo.Panel.AbilityButtonCount == 4, "four granted abilities discovered");
            var bounds = new List<Rect>();
            foreach (var id in extended.Actors[0].AdditionalAbilityIds)
            {
                var button = demo.Panel.GetAbilityButton(id);
                Require(button && button.gameObject.activeInHierarchy, "visible ability " + id);
                if (!button) continue;
                var rect = ScreenRect((RectTransform)button.transform);
                Require(rect.xMin >= 0 && rect.xMax <= Screen.width && rect.yMin >= 0 && rect.yMax <= Screen.height,
                    "ability inside viewport " + id);
                Require(bounds.All(other => !other.Overlaps(rect)), "ability buttons do not overlap " + id);
                bounds.Add(rect);
            }
            yield return Capture("04-ability-list.png");
            demo.Panel.GetAbilityButton("heal").onClick.Invoke();
            Require(demo.SelectTarget(2) && demo.CanConfirm, "friendly heal target accepted");
            Require(demo.ConfirmSelection(), "heal submitted through public session");
            yield return Wait(() => demo.Session.PendingBatch == null, 10, "heal playback complete");
            Require(demo.Snapshot.GetActor(2).Hp == 105 && demo.Snapshot.GetActor(1).Ep == 54, "heal core HP and EP");
            Require(demo.GetActor(2).Hp == 105 && demo.PartySnapshot.GetActor(2).Hp == 70, "view projected while party remains frozen");
            yield return Capture("05-heal-result.png");
            demo.Configure(original, demo.ViewCamera);
            demo.DebugResetDemo();
            Destroy(extended);
        }

        private static Rect ScreenRect(RectTransform transform)
        {
            var corners = new Vector3[4]; transform.GetWorldCorners(corners);
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in corners)
            {
                var point = RectTransformUtility.WorldToScreenPoint(null, corner);
                min = Vector2.Min(min, point); max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private IEnumerator Drive(bool waitOnly)
        {
            var until = Mathf.Min(deadline, Time.realtimeSinceStartup + 65);
            while (error == null && demo.Mode != BattleDemoMode.Result && Time.realtimeSinceStartup < until)
            {
                if (demo.Mode == BattleDemoMode.Fault) { error = demo.LastMessage; break; }
                if (demo.CanAcceptBattleInput)
                {
                    var state = demo.Snapshot;
                    var intent = waitOnly ? new BattleActionIntent(state.DecisionActorId.Value, state.DecisionToken.Value, BattleCommandKind.Wait) : SelectAction();
                    var result = demo.Session.Submit(demo.Session.SessionId, intent);
                    if (!result.Accepted) { error = "public submit rejected: " + result.Reason; break; }
                }
                yield return null;
            }
            Require(demo.Mode == BattleDemoMode.Result, "battle result reached");
        }

        private BattleActionIntent SelectAction()
        {
            var state = demo.Snapshot; var actor = state.GetActor(state.DecisionActorId.Value); var token = state.DecisionToken.Value;
            var enemies = state.Actors.Where(a => a.IsAlive && a.Team != actor.Team).OrderBy(a => a.Hp).ThenBy(a => a.ActorId).ToArray();
            if (actor.Definition.CanUseFireball && actor.Ep >= state.Definition.Rules.FireballEp)
                foreach (var enemy in enemies)
                {
                    var cast = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Fireball, groundTarget: enemy.Position);
                    var preview = demo.Session.Evaluate(demo.Session.SessionId, cast).Preview;
                    if (preview != null && preview.IsValid && preview.PredictedHits.Count > 0) return cast;
                }
            foreach (var enemy in enemies)
            {
                var candidates = new List<BattlePoint> { actor.Position };
                for (var ring = 1; ring <= 4; ring++) for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Math.PI / 4; var distance = actor.Definition.MovementBudget * ring / 4;
                    candidates.Add(new BattlePoint(actor.Position.X + distance * Math.Cos(angle), actor.Position.Z + distance * Math.Sin(angle)));
                }
                for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Math.PI / 4; var distance = actor.Definition.AttackRange - 0.01;
                    candidates.Add(new BattlePoint(enemy.Position.X + distance * Math.Cos(angle), enemy.Position.Z + distance * Math.Sin(angle)));
                }
                BattleActionIntent best = null; var bestLength = double.MaxValue;
                foreach (var point in candidates)
                {
                    var intent = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Attack, point, enemy.ActorId);
                    var preview = demo.Session.Evaluate(demo.Session.SessionId, intent).Preview;
                    if (preview != null && preview.IsValid && preview.PathLength < bestLength) { best = intent; bestLength = preview.PathLength; }
                }
                if (best != null) return best;
            }
            return new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Defend);
        }

        private IEnumerator Wait(Func<bool> predicate, float seconds, string label)
        {
            var until = Mathf.Min(deadline, Time.realtimeSinceStartup + seconds);
            while (error == null && !predicate() && Time.realtimeSinceStartup < until) yield return null;
            Require(predicate(), label);
        }
        private IEnumerator Capture(string name)
        {
            // Let the panel observe the completed batch before capturing the same business state.
            yield return null;
            if (demo && demo.Panel) demo.Panel.Refresh();
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(output, name));
            yield return null;
        }
        private void Require(bool condition, string label)
        {
            if (!condition) { if (error == null) error = label; }
            else { steps.Add(label); Debug.Log("[BattlePlayerSmoke] " + label); }
        }
        private bool Check() { if (error == null) return true; Finish(false); return false; }
        private void OnLog(string message, string stack, LogType type)
        { if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) error = message + "\n" + stack; }
        private void Finish(bool passed)
        {
            File.WriteAllText(Path.Combine(output, "result.txt"), (passed && error == null ? "PASS" : "FAIL") + "\n" + error + "\n" + string.Join("\n", steps));
            if (demo && demo.Session != null) File.WriteAllText(Path.Combine(output, "battle-diagnostics.txt"), demo.Session.ExportDiagnostics());
            RuntimeApplication.logMessageReceived -= OnLog;
            RuntimeApplication.Quit(passed && error == null ? 0 : 1);
        }
    }
}
