using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;

namespace ATFramework.Battle.Tests
{
    /// <summary>
    /// Phase 2 通用时间线架构契约测试：
    /// 1) 完整大回合制 2v2（含同回合变速重排、TurnEnd/RoundEnd 信号 Buff、信号蓄力、1 More 插队不误扣寿命、AI 兼容）；
    /// 2) 模式 B（ImmediateContinuous）阵营持续多动窗口与主动 EndWindow 切阶段；
    /// 3) 模式 C（CollectBatch）2v2 同步盲选暂存、先制+速度排序、先手击杀作废后手与戏法空间 SortKey 反转。
    /// 以上 3 组场景均在零修改 BattleWorld 核心代码的前提下通过可插拔策略完成。
    /// </summary>
    public static class BattleTimelinePolicyScenarios
    {
        /// <summary>
        /// 验证同一套 BattleWorld + 技能 + Buff + AI 换装 RoundSchedulePolicy 后，
        /// 能完整跑通大回合制 2v2，并验证同回合变速重排、TurnEnd/RoundEnd Buff 寿命、1 More 插队与信号蓄力。
        /// </summary>
        public static void P2_RoundSchedule_TwoVersusTwo_SpeedReorder_SignalBuffs_And_OneMore()
        {
            var hasteBuff = new BattleBuffDefinition(
                "round.haste",
                durationKind: BattleBuffDurationKind.Infinite,
                stackPolicy: BattleBuffStackPolicy.Refresh,
                maxLayers: 1,
                modifiers: new[]
                {
                    new BattleAttributeModifier(
                        BattleAttributeId.Speed,
                        BattleModifierOperation.Flat,
                        60,
                        "round.haste.spd",
                        "buff:round.haste"
                    )
                },
                duration: BattleDuration.FromSignal(BattleLifecycleSignalKind.RoundEnd, 2)
            );
            var turnEndPowerBuff = new BattleBuffDefinition(
                "round.turn-focus",
                durationKind: BattleBuffDurationKind.Infinite,
                stackPolicy: BattleBuffStackPolicy.Refresh,
                maxLayers: 1,
                modifiers: new[]
                {
                    new BattleAttributeModifier(
                        BattleAttributeId.Attack,
                        BattleModifierOperation.Flat,
                        15,
                        "round.focus.atk",
                        "buff:round.turn-focus"
                    )
                },
                duration: BattleDuration.FromSignal(BattleLifecycleSignalKind.TurnEnd, 2)
            );
            var roundEndRegenBuff = new BattleBuffDefinition(
                "round.regen",
                durationKind: BattleBuffDurationKind.Infinite,
                stackPolicy: BattleBuffStackPolicy.Refresh,
                maxLayers: 1,
                tickCount: 2,
                tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                duration: BattleDuration.FromSignal(BattleLifecycleSignalKind.RoundEnd, 2),
                tickSchedule: BattleDuration.FromSignal(BattleLifecycleSignalKind.RoundEnd, 1),
                tickParameters: new BattleEffectParameters(baseValue: 10)
            );

            var attack = new BattleAbilityDefinition(
                BattleAbilityIds.Attack,
                "普攻",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 5),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattlePhysicalDamageSpec()) }
            );
            var defend = new BattleAbilityDefinition(
                BattleAbilityIds.Defend,
                "防御",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleDefendSpec()) }
            );
            var wait = new BattleAbilityDefinition(
                BattleAbilityIds.Wait,
                "待机",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(0),
                Array.Empty<BattleEffectDefinition>()
            );
            var castHaste = new BattleAbilityDefinition(
                "round.cast-haste",
                "加速术",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 10),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("round.haste")) }
            );
            var selfFocusAndRegen = new BattleAbilityDefinition(
                "round.focus-regen",
                "双轨护体",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(0),
                new[]
                {
                    BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("round.turn-focus")),
                    BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("round.regen"))
                }
            );
            var signalChargeShot = new BattleAbilityDefinition(
                "round.charge-shot",
                "蓄力光弹",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 10),
                new BattleTimingDefinition(
                    BattleDuration.FromTicks(0),
                    BattleDuration.FromSignal(BattleLifecycleSignalKind.RoundStart, 1)
                ),
                new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                parameters: new BattleEffectParameters(baseValue: 25)
            );

            var actors = new[]
            {
                new ActorDefinition(
                    1,
                    "H01",
                    BattleTeam.Player,
                    120,
                    40,
                    28,
                    20,
                    12,
                    10,
                    120,
                    8,
                    2.5,
                    radius: 0.5,
                    abilities: new[]
                    {
                        BattleAbilityIds.Attack,
                        BattleAbilityIds.Defend,
                        BattleAbilityIds.Wait,
                        "round.cast-haste",
                        "round.focus-regen"
                    }
                ),
                new ActorDefinition(
                    2,
                    "H02",
                    BattleTeam.Player,
                    110,
                    40,
                    24,
                    20,
                    12,
                    10,
                    80,
                    8,
                    2.5,
                    radius: 0.5,
                    abilities: new[]
                    {
                        BattleAbilityIds.Attack,
                        BattleAbilityIds.Defend,
                        BattleAbilityIds.Wait,
                        "round.charge-shot"
                    }
                ),
                new ActorDefinition(
                    3,
                    "E01",
                    BattleTeam.Enemy,
                    90,
                    20,
                    16,
                    10,
                    8,
                    8,
                    100,
                    8,
                    2.5,
                    radius: 0.5,
                    abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait }
                ),
                new ActorDefinition(
                    4,
                    "E02",
                    BattleTeam.Enemy,
                    90,
                    20,
                    16,
                    10,
                    8,
                    8,
                    90,
                    8,
                    2.5,
                    radius: 0.5,
                    abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait }
                )
            };
            var definition = new BattleDefinition(
                actors,
                version: "round-2v2",
                rules: new BattleRules(),
                abilities: new[] { attack, defend, wait, castHaste, selfFocusAndRegen, signalChargeShot },
                features: new BattleFeatureSet(
                    buffs: new BattleBuffCatalog(new[] { hasteBuff, turnEndPowerBuff, roundEndRegenBuff }),
                    runSeed: 20260401,
                    encounterOrdinal: 1,
                    encounterId: "round-2v2"
                )
            );
            var initial = new BattleInitialSnapshot(
                definition,
                new[]
                {
                    new ActorInitialState(1, new BattlePoint(0, 0), 100, 40, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(2, new BattlePoint(0, 2), 110, 40, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(3, new BattlePoint(3, 0), 90, 20, facing: new BattlePoint(-1, 0)),
                    new ActorInitialState(4, new BattlePoint(3, 2), 90, 20, facing: new BattlePoint(-1, 0))
                },
                BattleOpening.Normal,
                leaderActorId: 1,
                at: 0,
                snapshotId: "round-2v2-init"
            );

            var runtime = BattleRuntime.Create(initial, new SimpleOpenSpace(), schedulePolicy: RoundSchedulePolicy.Instance);
            Equal("Round", runtime.SchedulePolicyId, "挂载大回合排程策略");

            // Round 1 开局：推进 RoundStart 后应由速度最高的 H01(120) 率先行动，而非 E01(100) 或 H02(80)。
            var snap = AdvanceToDecision(runtime);
            Equal(1L, snap.At, "Round 1 主刻度为 1");
            Equal(1, snap.DecisionActorId.Value, "Round 1 速度最高者 H01 先手");
            Require(snap.TurnOrder.Count >= 3 && snap.TurnOrder[0].DisplayLabel == "R1", "TurnOrder 预览使用 R1 标签");

            // H01 给 H02(80) 施放疾风(+60 速度 -> 140)：同回合 H02 必须通过 SortKey 立刻重排到 E01(100) 与 E02(90) 之前，且 Tick 不倒退！
            var hasteSubmit = runtime.Submit(
                BattleActionIntent.UseAbility(1, snap.DecisionToken.Value, "round.cast-haste", targetActorId: 2)
            );
            Require(hasteSubmit.Accepted, "H01 施放疾风加速 H02");
            Equal(1L, hasteSubmit.Step.Snapshot.At, "变速重排后主刻度保持 1 不倒退");

            // 下一个进入决策的角色必须是变速后的 H02（Speed 140 > E01 100 > E02 90）！
            snap = AdvanceToDecision(runtime);
            Equal(1L, snap.At, "H02 仍在 Round 1 内行动");
            Equal(2, snap.DecisionActorId.Value, "同回合变速后 H02 立即插到 E01 之前");
            Equal(140, snap.GetActor(2).Attributes.Speed, "H02 有效速度提升至 140");

            // H02 施放信号驱动蓄力光弹（需等待 1 次 RoundStart 落地）。
            var chargeSubmit = runtime.Submit(
                BattleActionIntent.UseAbility(2, snap.DecisionToken.Value, "round.charge-shot", targetActorId: 3)
            );
            Require(chargeSubmit.Accepted, "H02 开始信号蓄力");
            Require(chargeSubmit.Step.Snapshot.GetActor(2).CastingActionId.HasValue, "H02 进入蓄力状态");

            // E01(100) 与 E02(90) 随后依次在 Round 1 行动。
            snap = AdvanceToDecision(runtime);
            Equal(1L, snap.At, "E01 在 Round 1 行动");
            Equal(3, snap.DecisionActorId.Value, "速度 100 的 E01 第三个行动");
            Require(runtime.Submit(BattleActionIntent.UseAbility(3, snap.DecisionToken.Value, BattleAbilityIds.Wait)).Accepted, "E01 待机");

            snap = AdvanceToDecision(runtime);
            Equal(1L, snap.At, "E02 在 Round 1 行动");
            Equal(4, snap.DecisionActorId.Value, "速度 90 的 E02 第四个行动");
            Require(runtime.Submit(BattleActionIntent.UseAbility(4, snap.DecisionToken.Value, BattleAbilityIds.Wait)).Accepted, "E02 待机");

            // Round 1 结束 → Round 2 开始：RoundStart 触发 H02 的蓄力光弹落地，对 E01 造成 25 点直伤！
            var sawChargeLand = false;
            var guard = 0;
            while (runtime.ReadSnapshot().Phase == BattlePhase.CanAdvance && guard++ < 16)
            {
                var step = runtime.Advance();
                if (step.Batch != null && step.Batch.Events.Any(e => e.Kind == BattleEventKind.DamageApplied && e.TargetActorId == 3 && e.Amount == 25))
                {
                    sawChargeLand = true;
                }
            }

            snap = runtime.ReadSnapshot();
            Require(sawChargeLand, "Round 2 的 RoundStart 触发信号驱动蓄力光弹落地");
            Equal(2L, snap.At, "进入 Round 2 主刻度 2");
            Equal(65, snap.GetActor(3).Hp, "E01 受到蓄力光弹 25 点伤害");
            Require(!snap.GetActor(2).CastingActionId.HasValue, "H02 蓄力已完成");
            // Round 2 开始时 H02 仍持有疾风（剩余 1 回合），速度 140 > H01 120，所以 H02 先动！
            Equal(2, snap.DecisionActorId.Value, "Round 2 疾风中的 H02(140) 先于 H01(120) 行动");
            Require(runtime.Submit(BattleActionIntent.UseAbility(2, snap.DecisionToken.Value, BattleAbilityIds.Wait)).Accepted, "H02 待机");

            // H01 在 Round 2 给自己挂上双轨 Buff：聚气(TurnEnd x2) + 回合再生(RoundEnd 周期 1 / 寿命 2)。
            snap = AdvanceToDecision(runtime);
            Equal(1, snap.DecisionActorId.Value, "Round 2 H01 行动");
            var buffSubmit = runtime.Submit(BattleActionIntent.UseAbility(1, snap.DecisionToken.Value, "round.focus-regen"));
            Require(buffSubmit.Accepted, "H01 施放双轨护体");
            // H01 常规回合结束广播 TurnEnd(1) -> 聚气剩余次数从 2 变为 1；回合再生仍是 2（未到 RoundEnd）。
            var h1AfterTurn = buffSubmit.Step.Snapshot.GetActor(1);
            Equal(1L, h1AfterTurn.Buffs.Single(b => b.BuffId == "round.turn-focus").RemainingSignalDuration.Value, "常规 TurnEnd 扣减 1 次 TurnEnd Buff");
            Equal(2L, h1AfterTurn.Buffs.Single(b => b.BuffId == "round.regen").RemainingSignalDuration.Value, "常规 TurnEnd 不扣减 RoundEnd Buff");

            // 触发 1 More 紧急插队：H01 在 Round 2 内立刻再动一次！验证插队行动既不误扣 TurnEnd 也不误扣 RoundEnd Buff！
            Require(runtime.TryInsertImmediate(1, tag: "1More"), "成功插入 H01 的 1 More 行动");
            snap = AdvanceToDecision(runtime);
            Equal(2L, snap.At, "1 More 插队保持在 Round 2 主刻度 2");
            Equal(1, snap.DecisionActorId.Value, "1 More 立刻授予 H01 决策权");
            Equal("1More", snap.DecisionWindow.Label, "决策窗口展示 1More 标签");
            var oneMoreSubmit = runtime.Submit(
                BattleActionIntent.UseAbility(1, snap.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: 3)
            );
            Require(oneMoreSubmit.Accepted, "1 More 普攻提交成功");
            var h1AfterOneMore = oneMoreSubmit.Step.Snapshot.GetActor(1);
            Equal(1L, h1AfterOneMore.Buffs.Single(b => b.BuffId == "round.turn-focus").RemainingSignalDuration.Value, "1 More 再动不误扣 TurnEnd Buff");
            Equal(2L, h1AfterOneMore.Buffs.Single(b => b.BuffId == "round.regen").RemainingSignalDuration.Value, "1 More 再动不误扣 RoundEnd Buff");

            // 推进完 Round 2（E01/E02 待机 -> RoundEnd 2）：验证 RoundEnd 触发 H01 再生回血 +10，且再生剩余 1 回合、疾风到期！
            snap = AdvanceToDecision(runtime);
            Equal(3, snap.DecisionActorId.Value, "Round 2 E01 行动");
            Require(runtime.Submit(BattleActionIntent.UseAbility(3, snap.DecisionToken.Value, BattleAbilityIds.Wait)).Accepted, "E01 待机");
            snap = AdvanceToDecision(runtime);
            Equal(4, snap.DecisionActorId.Value, "Round 2 E02 行动");
            Require(runtime.Submit(BattleActionIntent.UseAbility(4, snap.DecisionToken.Value, BattleAbilityIds.Wait)).Accepted, "E02 待机");

            snap = AdvanceToDecision(runtime);
            Equal(3L, snap.At, "进入 Round 3");
            Equal(110, snap.GetActor(1).Hp, "Round 2 结束触发回合再生 +10 HP（100 -> 110）");
            Equal(1L, snap.GetActor(1).Buffs.Single(b => b.BuffId == "round.regen").RemainingSignalDuration.Value, "RoundEnd 后再生剩余 1 回合");
            Require(!snap.GetActor(2).Buffs.Any(b => b.BuffId == "round.haste"), "Round 2 结束后疾风 2 回合到期移除");
            Equal(80, snap.GetActor(2).Attributes.Speed, "疾风到期后 H02 恢复基础速度 80");

            // 余下战斗交给常规操作 + BattleAiPlanner（敌方 AI）自动打完，验证 AI 与大回合策略完全兼容！
            var steps = 0;
            while (runtime.ReadSnapshot().Phase != BattlePhase.Ended && steps++ < 120)
            {
                var current = runtime.ReadSnapshot();
                if (current.Phase == BattlePhase.CanAdvance)
                {
                    runtime.Advance();
                    continue;
                }

                if (current.Phase == BattlePhase.AwaitDecision)
                {
                    var actorId = current.DecisionActorId.Value;
                    var actor = current.GetActor(actorId);
                    if (actor.Team == BattleTeam.Enemy)
                    {
                        var plan = BattleAiPlanner.Plan(runtime, new FakeClock());
                        Require(plan.Intent != null, "大回合制下 AI 规划出合法意图");
                        var res = BattleAiPlanner.Submit(runtime, plan);
                        Require(res.Accepted, "AI 意图在大回合制下合法提交");
                    }
                    else
                    {
                        var enemy = current.Actors.First(a => a.IsAlive && a.Team == BattleTeam.Enemy);
                        var res = runtime.Submit(
                            BattleActionIntent.UseAbility(actorId, current.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: enemy.ActorId)
                        );
                        Require(res.Accepted, "我方继续普攻推进大回合战斗");
                    }
                }
            }

            var finalSnap = runtime.ReadSnapshot();
            Equal(BattlePhase.Ended, finalSnap.Phase, "大回合 2v2 正常分出胜负");
            Equal(BattleOutcome.Victory, finalSnap.Result.Outcome, "我方赢得大回合 2v2");
        }

        /// <summary>
        /// 验证模式 B（ImmediateContinuous）持续多动窗口契约：
        /// 单阵营阶段内多名角色可按任意顺序自由行动并连续消耗 AP，提交后立即结算但不关窗；
        /// 主动提交 EndWindow 后关窗并广播 PhaseEnd，驱动订阅 PhaseEnd 的 Buff 生效并切换敌方阶段。
        /// </summary>
        public static void P2_ModeB_ImmediateContinuous_FactionPhase_And_EndWindow()
        {
            var phaseDotBuff = new BattleBuffDefinition(
                "phase.burn",
                durationKind: BattleBuffDurationKind.Infinite,
                stackPolicy: BattleBuffStackPolicy.Refresh,
                maxLayers: 1,
                tickCount: 2,
                tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                duration: BattleDuration.FromSignal(BattleLifecycleSignalKind.PhaseEnd, 2),
                tickSchedule: BattleDuration.FromSignal(BattleLifecycleSignalKind.PhaseEnd, 1),
                tickParameters: new BattleEffectParameters(baseValue: 8)
            );
            var attack = new BattleAbilityDefinition(
                BattleAbilityIds.Attack,
                "普攻",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 5),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                parameters: new BattleEffectParameters(baseValue: 12)
            );
            var ignite = new BattleAbilityDefinition(
                "phase.ignite",
                "灼烧术",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 5),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("phase.burn")) }
            );
            var wait = new BattleAbilityDefinition(
                BattleAbilityIds.Wait,
                "待机",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(0),
                Array.Empty<BattleEffectDefinition>()
            );

            var actors = new[]
            {
                new ActorDefinition(1, "H01", BattleTeam.Player, 100, 20, 20, 10, 10, 10, 100, 8, 2.5, radius: 0.5, abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Wait, "phase.ignite" }),
                new ActorDefinition(2, "H02", BattleTeam.Player, 100, 20, 20, 10, 10, 10, 90, 8, 2.5, radius: 0.5, abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Wait }),
                new ActorDefinition(3, "E01", BattleTeam.Enemy, 100, 20, 15, 10, 8, 8, 80, 8, 2.5, radius: 0.5, abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Wait })
            };
            var definition = new BattleDefinition(
                actors,
                version: "mode-b-faction",
                rules: new BattleRules(),
                abilities: new[] { attack, ignite, wait },
                features: new BattleFeatureSet(buffs: new BattleBuffCatalog(new[] { phaseDotBuff }), runSeed: 20260402)
            );
            var initial = new BattleInitialSnapshot(
                definition,
                new[]
                {
                    new ActorInitialState(1, new BattlePoint(0, 0), 100, 20, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(2, new BattlePoint(0, 2), 100, 20, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(3, new BattlePoint(3, 1), 100, 20, facing: new BattlePoint(-1, 0))
                },
                BattleOpening.Normal,
                leaderActorId: 1,
                at: 0,
                snapshotId: "mode-b-init"
            );

            var policy = new FactionPhaseTestPolicy(apPerActor: 2);
            var runtime = BattleRuntime.Create(initial, new SimpleOpenSpace(), schedulePolicy: policy);
            Equal("TestFactionPhase", runtime.SchedulePolicyId, "挂载模式 B 阵营阶段测试策略");

            // 推进进入玩家阶段持续窗口：同时允许 H01 和 H02 任意顺序行动，且允许主动 EndWindow。
            var snap = AdvanceToDecision(runtime);
            Require(snap.DecisionWindow != null, "开放决策窗口");
            Equal(BattleWindowCommitMode.ImmediateContinuous, snap.DecisionWindow.CommitMode, "窗口提交模式为 ImmediateContinuous");
            Require(snap.DecisionWindow.AllowEndWindow, "允许显式结束阶段");
            Require(snap.DecisionWindow.AllowsActor(1) && snap.DecisionWindow.AllowsActor(2), "玩家阶段允许全我方成员");
            Require(!snap.DecisionWindow.AllowsActor(3), "玩家阶段不允许敌方成员");

            // 敌方非法提交被拒绝且窗口不关闭。
            var wrongTeam = runtime.Submit(BattleActionIntent.UseAbility(3, snap.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: 1));
            Require(!wrongTeam.Accepted && wrongTeam.RejectCode == BattleRejectCode.WrongActor, "玩家阶段拒绝敌方提交");

            // Evaluate 预览不消耗私有状态 AP，也不改写正式 HP。
            var preview = runtime.Evaluate(BattleActionIntent.UseAbility(2, snap.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: 3));
            Require(preview.IsValid, "模式 B 预览有效");
            Equal(100, runtime.ReadSnapshot().GetActor(3).Hp, "预览不改动敌方血量");

            // 连续提交 1：先让 H02 普攻 E01（100 -> 88），立刻结算但窗口保持开放！
            var s1 = runtime.Submit(BattleActionIntent.UseAbility(2, snap.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: 3));
            Require(s1.Accepted, "H02 第一次行动立刻结算");
            Equal(88, s1.Step.Snapshot.GetActor(3).Hp, "H02 第一次攻击立刻扣血");
            Equal(BattlePhase.AwaitDecision, s1.Step.Snapshot.Phase, "提交后持续窗口保持开放");
            Require(s1.Step.Snapshot.DecisionToken != snap.DecisionToken, "窗口刷新后递增新决策令牌");

            // 连续提交 2：切到 H01 给 E01 挂 PhaseEnd 灼烧 Buff。
            var s2 = runtime.Submit(BattleActionIntent.UseAbility(1, s1.Step.Snapshot.DecisionToken.Value, "phase.ignite", targetActorId: 3));
            Require(s2.Accepted, "H01 在同一阶段窗口内紧接行动");
            Equal(BattlePhase.AwaitDecision, s2.Step.Snapshot.Phase, "H01 行动后持续窗口仍开放");
            Require(s2.Step.Snapshot.GetActor(3).Buffs.Any(b => b.BuffId == "phase.burn"), "E01 已挂上阶段灼烧 Buff");

            // 连续提交 3：H02 使用第 2 点 AP 再次攻击 E01（88 -> 76），此时 H02 AP 耗尽移出窗口，但 H01 仍有 1 AP 窗口继续开放！
            var s3 = runtime.Submit(BattleActionIntent.UseAbility(2, s2.Step.Snapshot.DecisionToken.Value, BattleAbilityIds.Attack, targetActorId: 3));
            Require(s3.Accepted, "H02 消耗第 2 点 AP 再次攻击");
            Equal(76, s3.Step.Snapshot.GetActor(3).Hp, "H02 第二次攻击立刻扣血");
            Equal(BattlePhase.AwaitDecision, s3.Step.Snapshot.Phase, "H01 仍有 AP 故窗口继续开放");
            Require(!s3.Step.Snapshot.DecisionWindow.AllowsActor(2), "AP 耗尽的 H02 已退出本阶段可操作列表");
            Require(s3.Step.Snapshot.DecisionWindow.AllowsActor(1), "剩余 1 AP 的 H01 仍在可操作列表中");

            // 主动提交 EndWindow 放弃 H01 剩余 AP，提前结束玩家阶段 → 广播 PhaseEnd(Player) 并切到敌方阶段！
            var endRes = runtime.Submit(BattleActionIntent.EndWindow(1, s3.Step.Snapshot.DecisionToken.Value));
            Require(endRes.Accepted, "显式 EndWindow 提交成功");
            Equal(BattlePhase.CanAdvance, endRes.Step.Snapshot.Phase, "EndWindow 关闭窗口进入可推进阶段");

            // 推进进入敌方阶段：敌方待机后提交 EndWindow 广播 PhaseEnd(Enemy) -> E01 身上的 PhaseEnd 灼烧触发扣血 8 点（76 -> 68）！
            var enemySnap = AdvanceToDecision(runtime);
            Equal(BattleWindowCommitMode.ImmediateContinuous, enemySnap.DecisionWindow.CommitMode, "切换至敌方持续窗口");
            Require(enemySnap.DecisionWindow.AllowsActor(3) && !enemySnap.DecisionWindow.AllowsActor(1), "敌方阶段只允许 E01");
            var enemyEnd = runtime.Submit(BattleActionIntent.EndWindow(3, enemySnap.DecisionToken.Value));
            Require(enemyEnd.Accepted, "敌方主动结束阶段");
            Equal(68, enemyEnd.Step.Snapshot.GetActor(3).Hp, "敌方阶段结束广播 PhaseEnd(Enemy) 触发 E01 灼烧 -8 HP");
            Equal(1L, enemyEnd.Step.Snapshot.GetActor(3).Buffs.Single(b => b.BuffId == "phase.burn").RemainingSignalDuration.Value, "阶段灼烧剩余 1 次 PhaseEnd");
        }

        /// <summary>
        /// 验证模式 C（CollectBatch）同步盲选契约：
        /// 1) 2v2 全员盲选逐一提交仅暂存、不改血量、拒绝重复提交；
        /// 2) 集齐后按 先制权重 + 速度 统一排入 BatchAction 执行，先制招式先于高速普通招式；
        /// 3) 先手击杀优雅作废后手已排队行动，不触发故障；
        /// 4) 戏法空间反转 SortKey，慢速角色在同一主刻度优先于高速角色行动且 Tick 不倒退。
        /// </summary>
        public static void P2_ModeC_CollectBatch_BlindSelect_TrickRoom_And_FasterKillCancelsSlower()
        {
            var normalStrike = new BattleAbilityDefinition(
                "batch.strike",
                "普通打击",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 10),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                parameters: new BattleEffectParameters(baseValue: 40)
            );
            var quickStrike = new BattleAbilityDefinition(
                "batch.quick",
                "先制电光",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 10),
                new BattleTimingDefinition(0),
                new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                parameters: new BattleEffectParameters(baseValue: 60)
            );
            var trickRoomAbility = new BattleAbilityDefinition(
                "batch.trick-room",
                "戏法空间",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(0),
                Array.Empty<BattleEffectDefinition>()
            );

            var actors = new[]
            {
                new ActorDefinition(1, "H01", BattleTeam.Player, 100, 20, 20, 10, 10, 10, 120, 8, 2.5, radius: 0.5, abilities: new[] { "batch.strike", "batch.trick-room" }),
                new ActorDefinition(2, "H02", BattleTeam.Player, 100, 20, 20, 10, 10, 10, 60, 8, 2.5, radius: 0.5, abilities: new[] { "batch.strike", "batch.quick" }),
                new ActorDefinition(3, "E01", BattleTeam.Enemy, 50, 20, 20, 10, 10, 10, 90, 8, 2.5, radius: 0.5, abilities: new[] { "batch.strike" }),
                new ActorDefinition(4, "E02", BattleTeam.Enemy, 120, 20, 20, 10, 10, 10, 110, 8, 2.5, radius: 0.5, abilities: new[] { "batch.strike" })
            };
            var definition = new BattleDefinition(
                actors,
                version: "mode-c-batch",
                rules: new BattleRules(),
                abilities: new[] { normalStrike, quickStrike, trickRoomAbility },
                features: new BattleFeatureSet(runSeed: 20260403)
            );
            var initial = new BattleInitialSnapshot(
                definition,
                new[]
                {
                    new ActorInitialState(1, new BattlePoint(0, 0), 100, 20, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(2, new BattlePoint(0, 2), 100, 20, facing: new BattlePoint(1, 0)),
                    new ActorInitialState(3, new BattlePoint(3, 0), 50, 20, facing: new BattlePoint(-1, 0)),
                    new ActorInitialState(4, new BattlePoint(3, 2), 120, 20, facing: new BattlePoint(-1, 0))
                },
                BattleOpening.Normal,
                leaderActorId: 1,
                at: 0,
                snapshotId: "mode-c-init"
            );

            var policy = new BlindBatchTestPolicy();
            var runtime = BattleRuntime.Create(initial, new SimpleOpenSpace(), schedulePolicy: policy);
            Equal("TestBlindBatch", runtime.SchedulePolicyId, "挂载模式 C 同步盲选测试策略");

            // Round 1 盲选窗口：全员 [1, 2, 3, 4] 提交意图。
            var snap = AdvanceToDecision(runtime);
            Equal(1L, snap.At, "Round 1 主刻度为 1");
            Equal(BattleWindowCommitMode.CollectBatch, snap.DecisionWindow.CommitMode, "窗口模式为 CollectBatch");
            Equal(4, snap.DecisionWindow.AllowedActorIds.Count, "全员 4 人进入盲选窗口");

            // 1) H02(Speed 60) 选先制电光打 E01(50 HP) —— 先制 +1 应最先出手并秒杀 E01！
            var b1 = runtime.Submit(BattleActionIntent.UseAbility(2, snap.DecisionToken.Value, "batch.quick", targetActorId: 3));
            Require(b1.Accepted, "H02 盲选暂存成功");
            Equal(50, b1.Step.Snapshot.GetActor(3).Hp, "盲选收集阶段不扣血");
            Equal(BattlePhase.AwaitDecision, b1.Step.Snapshot.Phase, "尚未集齐，窗口继续开放");
            Require(b1.Step.Snapshot.DecisionWindow.HasSubmitted(2), "窗口记录 H02 已提交");

            // 重复提交同一角色被拒绝。
            var dup = runtime.Submit(BattleActionIntent.UseAbility(2, b1.Step.Snapshot.DecisionToken.Value, "batch.strike", targetActorId: 4));
            Require(!dup.Accepted && dup.RejectCode == BattleRejectCode.WrongActor, "盲选窗口拒绝同一角色重复提交");

            // 2) E01(Speed 90) 盲选打 H02（待会儿将被先制秒杀而优雅作废！）。
            var b2 = runtime.Submit(BattleActionIntent.UseAbility(3, b1.Step.Snapshot.DecisionToken.Value, "batch.strike", targetActorId: 2));
            Require(b2.Accepted, "E01 盲选暂存成功");

            // 3) E02(Speed 110) 盲选打 H01。
            var b3 = runtime.Submit(BattleActionIntent.UseAbility(4, b2.Step.Snapshot.DecisionToken.Value, "batch.strike", targetActorId: 1));
            Require(b3.Accepted, "E02 盲选暂存成功");

            // 4) H01(Speed 120) 盲选开启戏法空间（让下一回合反转速度 SortKey！）—— 全员交齐，窗口关闭并一次性排入 4 条 BatchAction！
            var b4 = runtime.Submit(BattleActionIntent.UseAbility(1, b3.Step.Snapshot.DecisionToken.Value, "batch.trick-room"));
            Require(b4.Accepted, "最后一人 H01 提交后集齐");
            Equal(BattlePhase.CanAdvance, b4.Step.Snapshot.Phase, "全员集齐后关闭窗口准备逐条执行");
            Equal(50, b4.Step.Snapshot.GetActor(3).Hp, "刚集齐尚未 Advance 时仍未扣血");

            // 逐条 Advance 执行 Round 1 的批量行动，记录实际行动发起顺序！
            var round1ExecutionOrder = new List<int>();
            while (runtime.ReadSnapshot().Phase == BattlePhase.CanAdvance)
            {
                var step = runtime.Advance();
                if (step.Batch != null)
                {
                    foreach (var ev in step.Batch.Events)
                    {
                        if (ev.Kind == BattleEventKind.ActionStarted && ev.ActorId.HasValue)
                        {
                            round1ExecutionOrder.Add(ev.ActorId.Value);
                        }
                    }
                }
            }

            // 预期顺序：
            // 1. H02 (先制 +1, Speed 60) -> 秒杀 E01 (50 -> 0)！
            // 2. H01 (先制 0, Speed 120) -> 开启戏法空间！
            // 3. E02 (先制 0, Speed 110) -> 攻击 H01 (100 -> 60)！
            // 4. E01 (已死!) -> 优雅跳过，绝不攻击 H02，也不触发故障！
            Equal("2,1,4", string.Join(",", round1ExecutionOrder), "Round 1 按先制+速度执行，且被先手击杀的 E01 优雅作废");
            var r2Snap = runtime.ReadSnapshot();
            Equal(BattlePhase.AwaitDecision, r2Snap.Phase, "无故障进入 Round 2 盲选窗口");
            Equal(2L, r2Snap.At, "进入 Round 2 主刻度 2");
            Require(!r2Snap.GetActor(3).IsAlive, "E01 已被先制击杀");
            Equal(100, r2Snap.GetActor(2).Hp, "H02 未受到已死亡 E01 的攻击");
            Equal(60, r2Snap.GetActor(1).Hp, "H01 受到 E02 的 40 点伤害");
            Equal(3, r2Snap.DecisionWindow.AllowedActorIds.Count, "Round 2 仅剩 3 名存活角色进入盲选");

            // Round 2（戏法空间已生效）：全员选普通打击（同先制 0），验证慢速 H02(60) 先于 E02(110) 先于 H01(120)！
            var r2a = runtime.Submit(BattleActionIntent.UseAbility(1, r2Snap.DecisionToken.Value, "batch.strike", targetActorId: 4));
            Require(r2a.Accepted, "Round 2 H01 提交");
            var r2b = runtime.Submit(BattleActionIntent.UseAbility(4, r2a.Step.Snapshot.DecisionToken.Value, "batch.strike", targetActorId: 2));
            Require(r2b.Accepted, "Round 2 E02 提交");
            var r2c = runtime.Submit(BattleActionIntent.UseAbility(2, r2b.Step.Snapshot.DecisionToken.Value, "batch.strike", targetActorId: 4));
            Require(r2c.Accepted, "Round 2 H02 提交集齐");
            Equal(BattlePhase.CanAdvance, r2c.Step.Snapshot.Phase, "Round 2 集齐关闭窗口");

            var round2ExecutionOrder = new List<int>();
            var maxTick = 2L;
            while (runtime.ReadSnapshot().Phase == BattlePhase.CanAdvance)
            {
                var step = runtime.Advance();
                Require(step.Snapshot.At >= maxTick, "戏法空间反转 SortKey 时 Tick 严格单调不倒退");
                maxTick = step.Snapshot.At;
                if (step.Batch != null)
                {
                    foreach (var ev in step.Batch.Events)
                    {
                        if (ev.Kind == BattleEventKind.ActionStarted && ev.ActorId.HasValue)
                        {
                            round2ExecutionOrder.Add(ev.ActorId.Value);
                        }
                    }
                }
            }

            // 戏法空间下：Speed 60 (H02) < Speed 110 (E02) < Speed 120 (H01) -> 执行顺序 2, 4, 1！
            Equal("2,4,1", string.Join(",", round2ExecutionOrder), "戏法空间反转 SortKey：慢速 H02(60) 先于 E02(110) 先于 H01(120)");
            Equal(40, runtime.ReadSnapshot().GetActor(4).Hp, "E02 受到 H02 与 H01 两次 40 点打击（120 -> 40）");
            Equal(60, runtime.ReadSnapshot().GetActor(2).Hp, "H02 受到 E02 40 点打击（100 -> 60）");
        }

        /// <summary>推进至下一个等待决策状态，防无限循环。</summary>
        private static BattleViewSnapshot AdvanceToDecision(BattleRuntime runtime, int limit = 32)
        {
            var steps = 0;
            while (runtime.ReadSnapshot().Phase == BattlePhase.CanAdvance && steps++ < limit)
            {
                runtime.Advance();
            }

            var snapshot = runtime.ReadSnapshot();
            Require(snapshot.Phase == BattlePhase.AwaitDecision, "预期进入 AwaitDecision，实际阶段为 " + snapshot.Phase);
            return snapshot;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception("断言失败: " + message);
            }
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception("断言失败 [" + message + "]: expected=" + expected + ", actual=" + actual);
            }
        }

        /// <summary>测试用极简规划时钟。</summary>
        private sealed class FakeClock : IBattlePlanningClock
        {
            public double ElapsedMilliseconds => 0;
        }

        /// <summary>测试用开放空间，无障碍物与视线阻挡。</summary>
        private sealed class SimpleOpenSpace : IBattleSpace
        {
            public long MapVersion => 1;

            public bool IsPointWalkable(BattlePoint point, double radius) => point.IsFinite;

            public BattlePathResult FindPath(BattlePoint from, BattlePoint to, double radius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { from, to });
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) => path != null && path.Count > 0;

            public bool HasLineOfSight(BattlePoint from, BattlePoint to) => true;
        }

        // ==================== 模式 B 测试专用极简阵营阶段策略 ====================

        private sealed class FactionPhaseState : IBattleScheduleState
        {
            public int PhaseNumber;
            public BattleTeam ActiveTeam;
            public Dictionary<int, int> RemainingAp = new Dictionary<int, int>();

            public IBattleScheduleState Clone()
            {
                var copy = new FactionPhaseState
                {
                    PhaseNumber = PhaseNumber,
                    ActiveTeam = ActiveTeam
                };
                foreach (var pair in RemainingAp)
                {
                    copy.RemainingAp[pair.Key] = pair.Value;
                }

                return copy;
            }
        }

        private sealed class FactionPhaseTestPolicy : IBattleSchedulePolicy
        {
            private readonly int _apPerActor;

            public FactionPhaseTestPolicy(int apPerActor)
            {
                _apPerActor = apPerActor;
            }

            public string PolicyId => "TestFactionPhase";

            public IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial)
            {
                return new FactionPhaseState();
            }

            public void Initialize(IBattleScheduleExecutionContext context)
            {
                SchedulePhaseStart(context, BattleTeam.Player);
            }

            public BattleSchedulePreview PreviewAction(
                IBattleScheduleReadContext context,
                ActorViewSnapshot actor,
                BattleAbilityDefinition ability,
                double pathLengthMetres
            )
            {
                return new BattleSchedulePreview(0, null, context.CurrentTick + 1, 0, "Phase");
            }

            public void OnActorReady(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
            {
            }

            public void OnImmediateAction(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
            {
            }

            public void OnActionCommitted(
                IBattleScheduleExecutionContext context,
                int actorId,
                BattleAbilityDefinition ability,
                long actionId,
                double pathLengthMetres,
                BattleSchedulePreview preview
            )
            {
                var state = (FactionPhaseState)context.ScheduleState;
                if (state.RemainingAp.TryGetValue(actorId, out var ap))
                {
                    state.RemainingAp[actorId] = Math.Max(0, ap - 1);
                }

                var eligible = EligibleActors(context, state);
                if (eligible.Count > 0)
                {
                    context.OpenDecisionWindow(
                        BattleWindowCommitMode.ImmediateContinuous,
                        eligible,
                        allowEndWindow: true,
                        label: state.ActiveTeam + " Phase"
                    );
                }
                else
                {
                    FinishActivePhase(context, state);
                }
            }

            public void OnWindowEnded(IBattleScheduleExecutionContext context, int actorId)
            {
                var state = (FactionPhaseState)context.ScheduleState;
                FinishActivePhase(context, state);
            }

            public void OnBatchIntentCollected(
                IBattleScheduleExecutionContext context,
                BattleActionIntent intent,
                BattleAbilityDefinition ability
            )
            {
                throw new InvalidOperationException("模式 B 不使用批量收集");
            }

            public void OnSignalEmitted(IBattleScheduleExecutionContext context, BattleLifecycleSignal signal)
            {
                var state = (FactionPhaseState)context.ScheduleState;
                if (signal.Kind == BattleLifecycleSignalKind.PhaseStart && signal.Team.HasValue)
                {
                    state.ActiveTeam = signal.Team.Value;
                    state.RemainingAp.Clear();
                    foreach (var actor in context.Actors())
                    {
                        if (actor.IsAlive && actor.Team == state.ActiveTeam)
                        {
                            state.RemainingAp[actor.ActorId] = _apPerActor;
                        }
                    }

                    var eligible = EligibleActors(context, state);
                    if (eligible.Count > 0)
                    {
                        context.OpenDecisionWindow(
                            BattleWindowCommitMode.ImmediateContinuous,
                            eligible,
                            allowEndWindow: true,
                            label: state.ActiveTeam + " Phase"
                        );
                    }
                    else
                    {
                        FinishActivePhase(context, state);
                    }
                }
                else if (signal.Kind == BattleLifecycleSignalKind.PhaseEnd && signal.Team.HasValue)
                {
                    var nextTeam = signal.Team.Value == BattleTeam.Player ? BattleTeam.Enemy : BattleTeam.Player;
                    SchedulePhaseStart(context, nextTeam);
                }
            }

            public void OnActorAttributeChanged(IBattleScheduleExecutionContext context, int actorId)
            {
            }

            public void OnActorDied(IBattleScheduleExecutionContext context, int actorId)
            {
                var state = (FactionPhaseState)context.ScheduleState;
                state.RemainingAp.Remove(actorId);
            }

            public bool TryInsertImmediate(
                IBattleScheduleExecutionContext context,
                int actorId,
                long? actionId = null,
                string tag = ""
            )
            {
                return false;
            }

            public bool TryAdjustProgress(IBattleScheduleExecutionContext context, int actorId, long deltaOrBp)
            {
                return false;
            }

            public IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(
                IBattleScheduleReadContext context,
                int maxEntries = 32
            )
            {
                return Array.Empty<BattleTurnOrderEntry>();
            }

            private static void SchedulePhaseStart(IBattleScheduleExecutionContext context, BattleTeam team)
            {
                var state = (FactionPhaseState)context.ScheduleState;
                state.PhaseNumber++;
                var nextTick = Math.Max(context.CurrentTick + 1, state.PhaseNumber);
                context.ScheduleSignal(
                    nextTick,
                    BattleTimelinePriority.Signal,
                    0,
                    new BattleLifecycleSignal(BattleLifecycleSignalKind.PhaseStart, team: team, round: state.PhaseNumber)
                );
            }

            private static void FinishActivePhase(IBattleScheduleExecutionContext context, FactionPhaseState state)
            {
                context.CloseDecisionWindow();
                state.RemainingAp.Clear();
                context.EmitSignal(
                    new BattleLifecycleSignal(BattleLifecycleSignalKind.PhaseEnd, team: state.ActiveTeam, round: state.PhaseNumber)
                );
            }

            private static List<int> EligibleActors(IBattleScheduleReadContext context, FactionPhaseState state)
            {
                var result = new List<int>();
                foreach (var actor in context.Actors())
                {
                    if (actor.IsAlive
                        && actor.Team == state.ActiveTeam
                        && state.RemainingAp.TryGetValue(actor.ActorId, out var ap)
                        && ap > 0)
                    {
                        result.Add(actor.ActorId);
                    }
                }

                return result;
            }
        }

        // ==================== 模式 C 测试专用极简同步盲选策略 ====================

        private sealed class BlindBatchEntry
        {
            public long BatchIntentId;
            public int ActorId;
            public string AbilityId;
        }

        private sealed class BlindBatchState : IBattleScheduleState
        {
            public int CurrentRound;
            public bool TrickRoom;
            public List<int> ExpectedActors = new List<int>();
            public List<BlindBatchEntry> Collected = new List<BlindBatchEntry>();

            public IBattleScheduleState Clone()
            {
                var copy = new BlindBatchState
                {
                    CurrentRound = CurrentRound,
                    TrickRoom = TrickRoom
                };
                copy.ExpectedActors.AddRange(ExpectedActors);
                foreach (var item in Collected)
                {
                    copy.Collected.Add(
                        new BlindBatchEntry
                        {
                            BatchIntentId = item.BatchIntentId,
                            ActorId = item.ActorId,
                            AbilityId = item.AbilityId
                        }
                    );
                }

                return copy;
            }
        }

        private sealed class BlindBatchTestPolicy : IBattleSchedulePolicy
        {
            private const long MovePriorityWeight = 100000L;

            public string PolicyId => "TestBlindBatch";

            public IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial)
            {
                return new BlindBatchState();
            }

            public void Initialize(IBattleScheduleExecutionContext context)
            {
                ScheduleNextBlindRound(context);
            }

            public BattleSchedulePreview PreviewAction(
                IBattleScheduleReadContext context,
                ActorViewSnapshot actor,
                BattleAbilityDefinition ability,
                double pathLengthMetres
            )
            {
                return new BattleSchedulePreview(0, null, context.CurrentTick + 1, 0, "Batch");
            }

            public void OnActorReady(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
            {
            }

            public void OnImmediateAction(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
            {
            }

            public void OnActionCommitted(
                IBattleScheduleExecutionContext context,
                int actorId,
                BattleAbilityDefinition ability,
                long actionId,
                double pathLengthMetres,
                BattleSchedulePreview preview
            )
            {
            }

            public void OnWindowEnded(IBattleScheduleExecutionContext context, int actorId)
            {
                context.CloseDecisionWindow();
            }

            public void OnBatchIntentCollected(
                IBattleScheduleExecutionContext context,
                BattleActionIntent intent,
                BattleAbilityDefinition ability
            )
            {
                var state = (BlindBatchState)context.ScheduleState;
                var batchIntentId = context.StoreBatchIntent(intent, ability);
                state.Collected.Add(
                    new BlindBatchEntry
                    {
                        BatchIntentId = batchIntentId,
                        ActorId = intent.ActorId,
                        AbilityId = ability.AbilityId
                    }
                );

                if (state.Collected.Count < state.ExpectedActors.Count)
                {
                    var submitted = state.Collected.Select(c => c.ActorId).ToArray();
                    context.OpenDecisionWindow(
                        BattleWindowCommitMode.CollectBatch,
                        state.ExpectedActors,
                        allowEndWindow: false,
                        submittedActorIds: submitted,
                        label: "Round " + state.CurrentRound + " Blind"
                    );
                    return;
                }

                // 全员交齐：关窗并一次性把排序后的 BatchAction 与 RoundEnd 信号排入当前主刻度！
                context.CloseDecisionWindow();
                var willToggleTrickRoom = false;
                foreach (var item in state.Collected)
                {
                    var actor = context.Actor(item.ActorId);
                    var movePriority = item.AbilityId == "batch.quick" ? 1L : 0L;
                    if (item.AbilityId == "batch.trick-room")
                    {
                        willToggleTrickRoom = true;
                    }

                    // 正常速度序：-Speed；戏法空间反转：+Speed；同一主刻度绝不倒退 Tick。
                    var speedKey = state.TrickRoom ? (long)actor.Attributes.Speed : -(long)actor.Attributes.Speed;
                    var sortKey = checked(-movePriority * MovePriorityWeight + speedKey);
                    context.ScheduleBatchAction(
                        item.ActorId,
                        context.CurrentTick,
                        sortKey,
                        item.BatchIntentId,
                        tag: item.AbilityId
                    );
                }

                state.Collected.Clear();
                context.ScheduleSignal(
                    context.CurrentTick,
                    BattleTimelinePriority.Signal,
                    0,
                    new BattleLifecycleSignal(
                        BattleLifecycleSignalKind.RoundEnd,
                        round: state.CurrentRound,
                        tag: willToggleTrickRoom ? "ToggleTrickRoom" : ""
                    )
                );
            }

            public void OnSignalEmitted(IBattleScheduleExecutionContext context, BattleLifecycleSignal signal)
            {
                var state = (BlindBatchState)context.ScheduleState;
                if (signal.Kind == BattleLifecycleSignalKind.RoundStart)
                {
                    state.ExpectedActors.Clear();
                    state.Collected.Clear();
                    foreach (var actor in context.Actors())
                    {
                        if (actor.IsAlive)
                        {
                            state.ExpectedActors.Add(actor.ActorId);
                        }
                    }

                    if (state.ExpectedActors.Count > 0)
                    {
                        context.OpenDecisionWindow(
                            BattleWindowCommitMode.CollectBatch,
                            state.ExpectedActors,
                            allowEndWindow: false,
                            label: "Round " + state.CurrentRound + " Blind"
                        );
                    }
                }
                else if (signal.Kind == BattleLifecycleSignalKind.RoundEnd)
                {
                    if (signal.Tag == "ToggleTrickRoom")
                    {
                        state.TrickRoom = !state.TrickRoom;
                    }

                    if (context.Phase != BattlePhase.Ended)
                    {
                        ScheduleNextBlindRound(context);
                    }
                }
            }

            public void OnActorAttributeChanged(IBattleScheduleExecutionContext context, int actorId)
            {
            }

            public void OnActorDied(IBattleScheduleExecutionContext context, int actorId)
            {
                context.DiscardBatchIntentsForActor(actorId);
            }

            public bool TryInsertImmediate(
                IBattleScheduleExecutionContext context,
                int actorId,
                long? actionId = null,
                string tag = ""
            )
            {
                return false;
            }

            public bool TryAdjustProgress(IBattleScheduleExecutionContext context, int actorId, long deltaOrBp)
            {
                return false;
            }

            public IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(
                IBattleScheduleReadContext context,
                int maxEntries = 32
            )
            {
                return Array.Empty<BattleTurnOrderEntry>();
            }

            private static void ScheduleNextBlindRound(IBattleScheduleExecutionContext context)
            {
                var state = (BlindBatchState)context.ScheduleState;
                state.CurrentRound++;
                var nextTick = Math.Max(context.CurrentTick + 1, state.CurrentRound);
                context.ScheduleSignal(
                    nextTick,
                    5,
                    0,
                    new BattleLifecycleSignal(BattleLifecycleSignalKind.RoundStart, round: state.CurrentRound)
                );
            }
        }
    }
}
