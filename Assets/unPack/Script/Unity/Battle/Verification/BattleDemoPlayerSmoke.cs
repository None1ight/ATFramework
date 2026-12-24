using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine.UI;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Content;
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
            deadline = Time.realtimeSinceStartup + (args.Contains("-battle-buff-smoke") ? 480 : 240);
            yield return Wait(() => (demo = FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady, 30, "GameplayReady");
            if (!Check()) yield break;
            demo.DebugSetPaused(false);
            yield return Capture("01-exploration.png");
            if (args.Contains("-battle-buff-smoke"))
            {
                try
                {
                    var content = BattleContentResources.Load();
                    foreach (var name in BattleContentRunScenarios.Names)
                    {
                        try
                        {
                            BattleContentRunScenarios.Run(name, content);
                            steps.Add("PASS BuffRun " + name + " content=" + content.ContentHash);
                        }
                        catch (Exception exception)
                        {
                            error = name + ": " + exception;
                            break;
                        }
                    }
                }
                catch (Exception exception)
                {
                    error = "BuffRun content load: " + exception;
                }

                if (!Check()) yield break;
                yield return VerifyProductionRun();
                if (!Check()) yield break;
            }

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
            extended.UseLubanContent = false;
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

        /// <summary>从真实控制器连续完成两场，检查来源装配、临时上限显示和一次跨场交接。</summary>
        private IEnumerator VerifyProductionRun()
        {
            demo.DebugResetDemo();
            var run = demo.Run;
            Require(run != null, "default Demo uses frozen LuBan Run");
            if (!Check()) yield break;
            var initialRun = run.ReadSnapshot();
            var initialParty = run.Party.ReadSnapshot();
            var persistentActorId = initialParty.GetActor(1).PersistentActorId;
            var grant = run.ApplyGrowth(new RunGrowthCommand("player-smoke-relic", initialRun.Revision,
                initialParty.Revision, RunGrowthKind.GrantRelic, persistentActorId, "player-smoke-charm", "attack.charm"));
            Require(grant.Accepted, "production Run grants table relic: " + grant.Reason);
            var baseAttack = run.Catalog.GetEncounter("demo.2v2").Initial.Definition.Actors.Single(actor => actor.ActorId == 1).Attack;
            for (var battleNumber = 1; battleNumber <= 2 && error == null; battleNumber++)
            {
                if (battleNumber > 1)
                {
                    Require(demo.DebugPrepareNextEncounter(), "prepare next encounter with persistent Run");
                }

                Require(demo.DebugStartBattle(), "production same-Run battle " + battleNumber);
                yield return Wait(() => demo.Mode == BattleDemoMode.Battle, 10, "production Run entry");
                if (!Check()) yield break;
                var attempt = demo.Session.RunEncounter;
                Require(ReferenceEquals(demo.Run, run) && attempt != null
                    && ReferenceEquals(demo.Session.InitialSnapshot, attempt.Initial), "same frozen Run owns session attempt");
                Require(demo.Snapshot.GetActor(1).Attributes.Attack == baseAttack + 10,
                    "relic contributes once in production battle " + battleNumber);
                Require(demo.Snapshot.GetActor(2).Attributes.MaxHp == initialParty.GetActor(2).MaxHp
                    && demo.Snapshot.GetActor(2).Buffs.Count == 0, "entry has persistent MaxHp and no old temporary Buff");
                yield return Drive(false, battleNumber == 1);
                if (!Check()) yield break;
                Require(demo.Snapshot.Result.Outcome == BattleOutcome.Victory, "production Run victory " + battleNumber);
                Require(demo.Snapshot.StateRevision == attempt.Runtime.ReadSnapshot().StateRevision,
                    "session advances Run-owned Runtime");
                Require(demo.ContinueAfterVictory(), "production Run atomic victory adoption " + battleNumber);
                Require(!demo.ContinueAfterVictory(), "production repeated Continue cannot adopt twice");
                Require(run.ReadSnapshot().EncounterOrdinal == battleNumber, "one ordinal per successful battle");
                Require(run.Party.ReadSnapshot().GetActor(2).MaxHp == initialParty.GetActor(2).MaxHp,
                    "temporary MaxHp does not persist");
                demo.Panel.Refresh();
                var member = run.Party.ReadSnapshot().GetActor(2);
                Require(demo.Panel.ActorHealthTexts.Any(label => label && label.text.Contains(member.Hp + "/" + member.MaxHp)),
                    "exploration HUD displays persistent HP limit");
                yield return Capture("buff-run-after-battle-" + battleNumber + ".png");
            }

            if (!Check()) yield break;
            Require(demo.DebugPrepareNextEncounter() && demo.DebugStartBattle(), "start active attempt before Reset");
            yield return Wait(() => demo.Mode == BattleDemoMode.Battle, 10, "active Reset entry");
            if (!Check()) yield break;
            var abandonedAttempt = demo.Session.RunEncounter;
            Require(abandonedAttempt != null && run.EncounterPhase == RunEncounterPhase.Active,
                "Reset precondition owns an active credential");
            if (!Check()) yield break;
            demo.DebugResetDemo();
            Require(!ReferenceEquals(demo.Run, run) && run.EncounterPhase == RunEncounterPhase.None,
                "Reset creates a new Run and abandons the active old attempt");
            Require(run.Abandon(abandonedAttempt).Reason == "StaleEncounter"
                && run.PrepareVictory(abandonedAttempt, null).Reason == "StaleEncounter",
                "old credential is rejected after Reset");
            Require(!demo.Session.Pump(abandonedAttempt.SessionId), "old session cannot advance after Reset");
        }

        private IEnumerator Drive(bool waitOnly, bool applyVigorOnce = false)
        {
            var until = Mathf.Min(deadline, Time.realtimeSinceStartup + 65);
            var vigorApplied = false;
            while (error == null && demo.Mode != BattleDemoMode.Result && Time.realtimeSinceStartup < until)
            {
                if (demo.Mode == BattleDemoMode.Fault) { error = demo.LastMessage; break; }
                if (demo.CanAcceptBattleInput)
                {
                    var state = demo.Snapshot;
                    var useVigor = applyVigorOnce && !vigorApplied && state.DecisionActorId == 2;
                    var intent = useVigor
                        ? BattleActionIntent.UseAbility(2, state.DecisionToken.Value, "vigor")
                        : waitOnly ? new BattleActionIntent(state.DecisionActorId.Value, state.DecisionToken.Value, BattleCommandKind.Wait) : SelectAction();
                    var result = demo.Session.Submit(demo.Session.SessionId, intent);
                    if (!result.Accepted) { error = "public submit rejected: " + result.Reason; break; }
                    if (useVigor)
                    {
                        vigorApplied = true;
                        var mage = demo.Snapshot.GetActor(2);
                        Require(mage.Attributes.MaxHp == mage.Definition.MaxHp + 50, "production temporary MaxHp applies");
                        // HUD 随已提交事件的表现投影更新；暂缓下一根推进，在本批播放完成后检查同一 Buff。
                        var previousAutomaticPump = demo.AutomaticPump;
                        demo.AutomaticPump = false;
                        try
                        {
                            yield return Wait(() => demo.Session.Phase != BattleSessionPhase.Playing, 12,
                                "temporary Buff playback complete");
                            if (!Check())
                            {
                                yield break;
                            }

                            mage = demo.Snapshot.GetActor(2);
                            Require(mage.Attributes.MaxHp == mage.Definition.MaxHp + 50,
                                "temporary MaxHp remains active after playback");
                            demo.Panel.Refresh();
                            Require(demo.Panel.ActorHealthTexts.Any(label => label
                                && label.text.Contains(mage.Hp + "/" + mage.Attributes.MaxHp)),
                                "battle HUD displays temporary HP limit");
                            yield return Capture("buff-run-temporary-maxhp.png");
                        }
                        finally
                        {
                            demo.AutomaticPump = previousAutomaticPump;
                        }
                    }
                }
                yield return null;
            }
            Require(demo.Mode == BattleDemoMode.Result, "battle result reached");
            Require(!applyVigorOnce || vigorApplied, "requested production Buff actually submitted");
        }

        private BattleActionIntent SelectAction()
        {
            var state = demo.Snapshot; var actor = state.GetActor(state.DecisionActorId.Value); var token = state.DecisionToken.Value;
            var enemies = state.Actors.Where(a => a.IsAlive && a.Team != actor.Team).OrderBy(a => a.Hp).ThenBy(a => a.ActorId).ToArray();
            if (actor.Definition.CanUseFireball && actor.Ep >= state.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost)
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
                    var angle = direction * Math.PI / 4; var distance = actor.Attributes.MovementBudget * ring / 4;
                    candidates.Add(new BattlePoint(actor.Position.X + distance * Math.Cos(angle), actor.Position.Z + distance * Math.Sin(angle)));
                }
                for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Math.PI / 4; var distance = actor.Attributes.AttackRange - 0.01;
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
