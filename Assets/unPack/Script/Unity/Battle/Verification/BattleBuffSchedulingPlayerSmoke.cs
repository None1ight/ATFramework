using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using UnityEngine;
using RuntimeApplication = UnityEngine.Application;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>在真实 Demo 面板录制离散 AT 加速对照；仅显式启动的开发 Player 创建此入口。</summary>
    public sealed class BattleBuffSchedulingPlayerSmoke : MonoBehaviour
    {
        private const string HasteId = "verification.haste";
        private const string HasteAbilityId = "verification.apply-haste";
        private const int CapturesPerStage = 8;
        private const float CaptureIntervalSeconds = 0.125f;
        /// <summary>逐阶段保存核心 AT、有效速度与实际面板内容，便于第三方对照原始帧。</summary>
        private readonly List<string> observations = new List<string>();
        /// <summary>当前场景的真实控制器，面板和播放仍走现有会话绑定。</summary>
        private BattleDemoController demo;
        /// <summary>本进程独占输出目录，避免覆盖普通烟测。</summary>
        private string output;
        /// <summary>首个失败保留到退出，不让后续成功覆盖。</summary>
        private string failure;
        /// <summary>原始录制帧按连续序号保存；展示停顿不参与战斗 AT 计算。</summary>
        private int frameNumber;

        /// <summary>开发构建与专用参数同时满足才运行，不改变普通游戏启动。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Activate()
        {
            if (Debug.isDebugBuild && Environment.GetCommandLineArgs().Contains("-battle-buff-scheduling-smoke"))
            {
                new GameObject("BattleBuff.SchedulingVerification").AddComponent<BattleBuffSchedulingPlayerSmoke>();
            }
        }

        /// <summary>后台验证沿用普通烟测的恢复方式，失焦暂停不能阻断播放门禁。</summary>
        private void Update()
        {
            if (demo && demo.GameplayReady && (demo.Paused || demo.Session.IsPaused))
            {
                demo.DebugSetPaused(false);
            }
        }

        /// <summary>固定旧排程100，在AT40施加加速；实际就绪仍为100，新待机排程改为150。</summary>
        private IEnumerator Start()
        {
            RuntimeApplication.runInBackground = true;
            RuntimeApplication.logMessageReceived += OnLog;
            var arguments = Environment.GetCommandLineArgs();
            var outputIndex = Array.IndexOf(arguments, "-battle-smoke-output");
            output = outputIndex >= 0 && outputIndex + 1 < arguments.Length
                ? arguments[outputIndex + 1]
                : Path.Combine(RuntimeApplication.persistentDataPath, "BattleBuffScheduling");
            Directory.CreateDirectory(Path.Combine(output, "frames"));
            var deadline = Time.realtimeSinceStartup + 30;
            while (!(demo = FindAnyObjectByType<BattleDemoController>()) || !demo.GameplayReady)
            {
                if (Time.realtimeSinceStartup >= deadline || failure != null)
                {
                    Fail("Demo 未能就绪");
                    Finish();
                    yield break;
                }

                yield return null;
            }

            demo.DebugSetPaused(false);
            var configurationField = typeof(BattleDemoController).GetField("configuration",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var configuration = Instantiate((BattleDemoConfiguration)configurationField.GetValue(demo));
            configuration.UseLubanContent = false;
            demo.Configure(configuration, demo.ViewCamera);
            demo.AutomaticExploration = false;
            Require(demo.DebugStartBattle(), "开始真实 Demo 入场");
            demo.AutomaticEnemyTurns = false;
            demo.AutomaticPump = false;
            while (demo.Mode != BattleDemoMode.Battle && failure == null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (!Prepare())
            {
                Finish();
                yield break;
            }

            while (demo.Mode != BattleDemoMode.Battle && failure == null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            if (failure != null || demo.Mode != BattleDemoMode.Battle)
            {
                Fail("排程夹具入场未完成");
                Finish();
                yield break;
            }

            yield return CaptureStage("01-before-haste");
            Require(demo.Session.Pump(demo.Session.SessionId), "推进至施法者AT40");
            yield return WaitForPlayback();
            Require(demo.Snapshot.At == 40 && demo.Snapshot.DecisionActorId == 2, "AT40由角色2施加加速");
            yield return CaptureStage("02-at40-before-apply");
            Submit(HasteAbilityId, 1);
            yield return WaitForPlayback();
            Require(demo.Snapshot.GetActor(1).Attributes.Speed == 200, "有效速度100变200");
            Require(ReadyAt(1) == 100, "已建立的ReadyAt100保持");
            yield return CaptureStage("03-at40-after-apply");
            Require(demo.Session.Pump(demo.Session.SessionId), "推进至原ReadyAt100");
            yield return WaitForPlayback();
            Require(demo.Snapshot.At == 100 && demo.Snapshot.DecisionActorId == 1, "角色1实际在AT100就绪");
            yield return CaptureStage("04-at100-ready");
            Submit(BattleAbilityIds.Wait, null);
            yield return WaitForPlayback();
            Require(ReadyAt(1) == 150, "新排程按速度200将100AT恢复缩为50AT");
            yield return CaptureStage("05-new-ready150");
            Require(demo.Session.Pump(demo.Session.SessionId), "推进至新ReadyAt150");
            yield return WaitForPlayback();
            Require(demo.Snapshot.At == 150 && demo.Snapshot.DecisionActorId == 1, "角色1实际在AT150再次就绪");
            yield return CaptureStage("06-at150-ready");
            Finish();
        }

        /// <summary>保留现场部署、角色外观与内置能力；仅本进程建立有明确AT的验证局面。</summary>
        private bool Prepare()
        {
            try
            {
                Require(demo.Mode == BattleDemoMode.Battle && demo.Snapshot != null, "入场完成且快照存在");
                var original = demo.Snapshot;
                var actors = original.Actors.Select(actor => new ActorDefinition(
                    actor.ActorId, actor.Definition.DisplayName, actor.Team, actor.Definition.MaxHp,
                    actor.Definition.MaxEp, actor.Definition.Attack, actor.Definition.MagicAttack,
                    actor.Definition.Defense, actor.Definition.MagicDefense, 100,
                    actor.Definition.MovementBudget, actor.Definition.AttackRange,
                    actor.Definition.CanUseFireball, actor.Definition.Radius, actor.Definition.AiStrategy,
                    actor.Definition.Abilities.Concat(actor.ActorId == 2
                        ? new[] { HasteAbilityId }
                        : Array.Empty<string>()))).ToArray();
                var haste = new BattleBuffDefinition(HasteId, BattleBuffDurationKind.Infinite,
                    modifiers: new[]
                    {
                        new BattleAttributeModifier(BattleAttributeId.Speed, BattleModifierOperation.Flat,
                            100, HasteId, "scheduling-verification")
                    });
                var ability = new BattleAbilityDefinition(HasteAbilityId, "加速排程验证",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 100),
                    new BattleTimingDefinition(10000), new[]
                    {
                        BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(HasteId))
                    }, presentationKey: "heal");
                var rules = new BattleRules();
                var waitAbility = new BattleAbilityDefinition(BattleAbilityIds.Wait, "待机",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(100), Array.Empty<BattleEffectDefinition>());
                var builtIns = BattleBuiltInAbilities.Create().Where(item => item.AbilityId != BattleAbilityIds.Wait)
                    .Concat(new[] { waitAbility });
                var definition = new BattleDefinition(actors, "buff-scheduling-player-verification", rules,
                    builtIns.Concat(new[] { ability }),
                    features: new BattleFeatureSet(new BattleBuffCatalog(new[] { haste })));
                var initial = new BattleInitialSnapshot(definition, original.Actors.Select(actor =>
                    new ActorInitialState(actor.ActorId, actor.Position, actor.Hp, actor.Ep,
                        InitialReadyAt(actor.ActorId))), BattleOpening.FixedFixture);
                if (!demo.DebugLoadFixture(initial))
                {
                    Fail("遭遇流程未接纳排程对照局面");
                    return false;
                }

                demo.AutomaticEnemyTurns = false;
                demo.AutomaticPump = false;
                Require(demo.GameplayReady && demo.Session.Phase == ATFramework.Application.BattleSessionPhase.Active
                    && demo.Run == null,
                    "夹具重绑完成并与生产 Run 隔离");
                Require(ReadyAt(1) == 100, "初始界面就绪AT100");
                return failure == null;
            }
            catch (Exception exception)
            {
                Fail(exception.ToString());
                return false;
            }
        }

        /// <summary>读取权威时间轴的角色就绪工作，避免用基础速度反推展示值。</summary>
        private long ReadyAt(int actorId)
        {
            return demo.Snapshot.Timeline.Single(entry => entry.ActorId == actorId
                && entry.Kind == BattleTimelineKind.ActorReady).At;
        }

        /// <summary>角色2先在40AT施法，角色1原排程100AT，其余角色延后以隔离观察。</summary>
        private static long InitialReadyAt(int actorId)
        {
            if (actorId == 1)
            {
                return 100;
            }

            return actorId == 2 ? 40 : 1000;
        }

        /// <summary>经公开会话提交当前真实决策；等待播放完成后才允许下一次推进。</summary>
        private void Submit(string abilityId, int? targetActorId)
        {
            if (failure != null)
            {
                return;
            }

            var snapshot = demo.Snapshot;
            var reply = demo.Session.Submit(demo.Session.SessionId,
                BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
                    abilityId, targetActorId: targetActorId));
            Require(reply.Accepted, "提交" + abilityId + "：" + reply.Reason);
        }

        /// <summary>沿用生产播放确认门禁；超时作为失败保留，不能跳过未完成批次。</summary>
        private IEnumerator WaitForPlayback()
        {
            var deadline = Time.realtimeSinceStartup + 15;
            while (failure == null && demo.Session.PendingBatch != null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Require(demo.Session.PendingBatch == null, "播放批次完成");
        }

        /// <summary>保存实际面板帧和核心观察值；每阶段留一秒供人工观看，不伪装成实时AT。</summary>
        private IEnumerator CaptureStage(string stage)
        {
            demo.Panel.Refresh();
            var snapshot = demo.Snapshot;
            observations.Add(stage + "\tAT=" + snapshot.At + "\tSpeed=" + snapshot.GetActor(1).Attributes.Speed
                + "\tDecision=" + snapshot.DecisionActorId + "\tTimeline="
                + demo.Panel.Timeline.text.Replace("\n", " | "));
            foreach (var entry in snapshot.Timeline.Take(8))
            {
                Require(demo.Panel.Timeline.text.Contains(entry.At.ToString(CultureInfo.InvariantCulture)),
                    "面板显示实际时间轴AT=" + entry.At);
            }

            for (var capture = 0; capture < CapturesPerStage && failure == null; capture++)
            {
                yield return new WaitForEndOfFrame();
                var texture = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(output, "frames", frameNumber.ToString("D4") + ".jpg"),
                    texture.EncodeToJPG(80));
                Destroy(texture);
                frameNumber++;
                yield return new WaitForSecondsRealtime(CaptureIntervalSeconds);
            }
        }

        /// <summary>记录断言首错；成功项也保留原始过程便于重放。</summary>
        private void Require(bool condition, string message)
        {
            if (!condition)
            {
                Fail(message);
            }
            else
            {
                observations.Add("PASS\t" + message);
            }
        }

        /// <summary>真实 Unity 错误同样使验证失败，保留首个调用栈。</summary>
        private void OnLog(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                Fail(message + "\n" + stackTrace);
            }
        }

        /// <summary>仅首个错误决定失败原因。</summary>
        private void Fail(string message)
        {
            failure = failure ?? message;
        }

        /// <summary>输出明确区分离散AT验证和仍需人工体验的玩法选择。</summary>
        private void Finish()
        {
            RuntimeApplication.logMessageReceived -= OnLog;
            File.WriteAllLines(Path.Combine(output, "timeline-observations.txt"), observations);
            File.WriteAllText(Path.Combine(output, "result.txt"), (failure == null ? "PASS" : "FAIL")
                + "\n" + failure + "\nDiscrete AT; visual holds are not wall-clock combat delays.\n");
            RuntimeApplication.Quit(failure == null ? 0 : 1);
        }
    }
}
