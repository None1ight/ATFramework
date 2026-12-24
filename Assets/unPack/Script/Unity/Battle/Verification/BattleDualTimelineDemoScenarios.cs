using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>
    /// 基于正式 LuBan 导表内容验证“AT 跑条制（demo.2v2）”与“经典大回合制（demo.2v2.round）”双模式实战闭环，
    /// 以及同一冻结配置目录上按 BattleRules.TimelineMode 自动路由与实时切换模式。
    /// </summary>
    public static class BattleDualTimelineDemoScenarios
    {
        private const int MaximumSteps = 128;

        /// <summary>双模式演示验证场景名列表。</summary>
        public static string[] Names => new[]
        {
            "DualTimelineAtModeFromRealTables",
            "DualTimelineRoundModeReorderSignalBuffAndOneMore",
            "DualTimelineSwitchBetweenAtAndRoundOnSameContent"
        };

        /// <summary>执行指定双模式验证场景；任何断言失败直接抛出异常。</summary>
        public static void Run(string name, BattleFrozenContent content)
        {
            switch (name)
            {
                case "DualTimelineAtModeFromRealTables":
                    RunAtMode(content);
                    break;
                case "DualTimelineRoundModeReorderSignalBuffAndOneMore":
                    RunRoundMode(content);
                    break;
                case "DualTimelineSwitchBetweenAtAndRoundOnSameContent":
                    RunRuntimeSwitch(content);
                    break;
                default:
                    throw new ArgumentException("未知双模式场景：" + name, nameof(name));
            }
        }

        /// <summary>
        /// 验证 demo.2v2 按 BattleRules.timelineMode="AT" 自动绑定 AtSchedulePolicy：
        /// 校验按速度折算首动刻度、走位叠加 AT、火球延迟落地及 TimelineTicks Buff 准时过期。
        /// </summary>
        private static void RunAtMode(BattleFrozenContent content)
        {
            var initial = content.CreateInitial("demo.2v2");
            Require(initial.Definition.Rules.TimelineMode == BattleSchedulePolicyRegistry.AtModeId,
                "demo.2v2 规则表应为 AT");

            // 不显式传入策略，验证核心按 Rules.TimelineMode 自动解析为 AtSchedulePolicy。
            var runtime = BattleRuntime.Create(initial, new FlatSpace());
            Require(runtime.SchedulePolicyId == BattleSchedulePolicyRegistry.AtModeId,
                "AT 模式应自动解析为 AtSchedulePolicy");

            // 开局 4 人速度：E01(110)=91、H01(100)=100、E02(95)=106、H02(90)=112。
            var first = AdvanceToDecision(runtime);
            Require(first.DecisionActorId == 3 && first.At == 91,
                "AT 首动应为速度最快的 E01@91，实际为 " + first.DecisionActorId + "@" + first.At);
            SubmitWait(runtime, first);

            var h01Turn = AdvanceToDecision(runtime);
            Require(h01Turn.DecisionActorId == 1 && h01Turn.At == 100,
                "AT 第二动应为 H01@100，实际为 " + h01Turn.DecisionActorId + "@" + h01Turn.At);

            // H01 释放战意（TimelineTicks=360，到期点 100+360=460）。
            var battlecry = SubmitSkill(runtime, h01Turn, "demo.battlecry", h01Turn.GetActor(1).Position);
            Require(battlecry.Accepted, "AT 模式释放 demo.battlecry 失败：" + battlecry.Message);
            Require(runtime.ReadSnapshot().GetActor(1).Attributes.Attack == 39,
                "战意 +30% 攻击应为 39（30 * 1.3）");

            var e02Turn = AdvanceToDecision(runtime);
            Require(e02Turn.DecisionActorId == 4 && e02Turn.At == 106,
                "AT 第三动应为 E02@106");
            SubmitWait(runtime, e02Turn);

            // H02 走位 3 米进入 6m 射程后向 E01 吟唱火球（CastAt=50 -> 112+ceil(5000/90)=168 落地）。
            var h02Turn = AdvanceToDecision(runtime);
            Require(h02Turn.DecisionActorId == 2 && h02Turn.At == 112,
                "AT 第四动应为 H02@112");
            var h02Move = new BattlePoint(h02Turn.GetActor(2).Position.X + 3.0, h02Turn.GetActor(2).Position.Z);
            var e01Pos = h02Turn.GetActor(3).Position;
            var fireball = runtime.Submit(BattleActionIntent.UseAbility(
                2,
                h02Turn.DecisionToken.Value,
                "fireball",
                destination: h02Move,
                groundTarget: e01Pos
            ));
            Require(fireball.Accepted, "AT 模式走位吟唱火球失败：" + fireball.Message);
            Require(fireball.Step.Snapshot.GetActor(2).CastingActionId.HasValue, "火球应进入延迟吟唱状态");

            var castEntry = fireball.Step.Snapshot.TurnOrder.FirstOrDefault(e => e.Kind == BattleTimelineEntryKind.CastComplete);
            Require(castEntry != null && castEntry.Tick == 168,
                "火球应在 AT 168 落地，实际为 " + (castEntry?.Tick.ToString() ?? "null"));
        }

        /// <summary>
        /// 验证 demo.2v2.round 按 BattleRules.timelineMode="Round" 自动绑定 RoundSchedulePolicy：
        /// 1. Round 1 初始按速度序 E01(110) -> H01(100) -> E02(95) -> H02(90)；
        /// 2. H01 给 H02 施加 demo.haste.round（速度 90 -> 130），触发同回合（Tick=1）原地重排，H02 立刻反超 E02；
        /// 3. H02 施加 demo.battlecry.round（TurnEnd 2 次）或吟唱火球，验证 1 More 插队不误扣 TurnEnd 寿命；
        /// 4. 火球在 Round 2 的 CastComplete 抢先落地，且 Buff 在第 2 次常规 TurnEnd 准时过期。
        /// </summary>
        private static void RunRoundMode(BattleFrozenContent content)
        {
            var initial = content.CreateInitial("demo.2v2.round");
            Require(initial.Definition.Rules.TimelineMode == BattleSchedulePolicyRegistry.RoundModeId,
                "demo.2v2.round 规则表应为 Round");

            // 不显式传入策略，验证核心按 Rules.TimelineMode 自动解析为 RoundSchedulePolicy。
            var runtime = BattleRuntime.Create(initial, new FlatSpace());
            Require(runtime.SchedulePolicyId == BattleSchedulePolicyRegistry.RoundModeId,
                "Round 模式应自动解析为 RoundSchedulePolicy");

            // Round 1 第一动：E01 (Speed 110)。
            var turn1 = AdvanceToDecision(runtime);
            Require(turn1.At == 1 && turn1.DecisionActorId == 3,
                "Round 1 首动应为 E01(Speed 110)@R1，实际为 " + turn1.DecisionActorId + "@" + turn1.At);
            Require(turn1.DecisionWindow != null && turn1.DecisionWindow.Label == "Round 1",
                "大回合决策窗口标签应为 Round 1");
            SubmitWait(runtime, turn1);

            // Round 1 第二动：H01 (Speed 100)，对 H02 释放神速（demo.haste.round：Speed +40 -> 130）。
            var turn2 = AdvanceToDecision(runtime);
            Require(turn2.At == 1 && turn2.DecisionActorId == 1,
                "Round 1 第二动应为 H01(Speed 100)@R1");
            var hasteResult = SubmitSkill(runtime, turn2, "demo.haste.round", turn2.GetActor(1).Position, 2);
            Require(hasteResult.Accepted, "Round 模式 H01 释放 demo.haste.round 失败：" + hasteResult.Message);
            Require(runtime.ReadSnapshot().GetActor(2).Attributes.Speed == 130,
                "H02 加速后有效速度应从 90 变为 130");

            // 关键验证：同回合（Tick 仍为 1）内 H02(130) 反超 E02(95) 先行动！
            var turn3 = AdvanceToDecision(runtime);
            Require(turn3.At == 1 && turn3.DecisionActorId == 2,
                "加速后 H02(130) 应在 Round 1 内原地反超 E02(95)，实际为 " + turn3.DecisionActorId + "@" + turn3.At);

            // H02 走位 3 米进入 6m 射程并吟唱火球（大回合下走位不加额外回合代价，火球排至 Round 2 CastComplete 落地）。
            var h02Move = new BattlePoint(turn3.GetActor(2).Position.X + 3.0, turn3.GetActor(2).Position.Z);
            var fireballPreview = runtime.Evaluate(BattleActionIntent.UseAbility(
                2,
                turn3.DecisionToken.Value,
                "fireball",
                destination: h02Move,
                groundTarget: turn3.GetActor(3).Position
            ));
            Require(fireballPreview.IsValid && fireballPreview.MovementAtCost == 0 && fireballPreview.ResolveAt == 2,
                "大回合模式走位不应产生 AT 代价，且火球应在 Round 2 落地");
            var fireballSubmit = runtime.Submit(BattleActionIntent.UseAbility(
                2,
                turn3.DecisionToken.Value,
                "fireball",
                destination: h02Move,
                groundTarget: turn3.GetActor(3).Position
            ));
            Require(fireballSubmit.Accepted, "Round 模式 H02 吟唱火球失败：" + fireballSubmit.Message);

            // H02 回合结束触发 TurnEnd(H02)，demo.haste.round 剩余 1 次；此时为 H01 插入一次 1 More 行动。
            var turn4 = AdvanceToDecision(runtime);
            Require(turn4.At == 1 && turn4.DecisionActorId == 4,
                "Round 1 最后一动应为被反超的 E02(95)");
            SubmitWait(runtime, turn4);

            // 进入 Round 2：推进直到拿到首个决策窗口前，火球应已在 Round 2 CastComplete 落地造成伤害！
            var e01HpBeforeRound2 = runtime.ReadSnapshot().GetActor(3).Hp;
            var round2First = AdvanceToDecision(runtime);
            Require(round2First.At == 2, "应已进入 Round 2，实际 Tick=" + round2First.At);
            Require(round2First.GetActor(3).Hp < e01HpBeforeRound2,
                "Round 1 吟唱的火球应在 Round 2 开场 CastComplete 抢先落地伤害 E01");

            // 找到 Round 2 的 H01 回合，测试 TurnEnd 信号 Buff + 1 More 插队不误扣寿命。
            var h01Round2 = SeekActorDecision(runtime, 1);
            var battlecryRound = SubmitSkill(runtime, h01Round2, "demo.battlecry.round", h01Round2.GetActor(1).Position);
            Require(battlecryRound.Accepted, "H01 释放 demo.battlecry.round 失败：" + battlecryRound.Message);
            Require(runtime.ReadSnapshot().GetActor(1).Attributes.Attack == 39,
                "Round 模式战意 +30% 攻击应与 AT 模式完全一致（39）");
            Require(runtime.ReadSnapshot().GetActor(1).Abilities.Contains("demo.empowered.strike"),
                "Round 模式战意应解锁临时技能 demo.empowered.strike");

            // 给 H01 插入一次 1 More（Priority=0 Immediate），该次额外行动不发 TurnEnd，战意仍保留！
            Require(runtime.TryInsertImmediate(1, tag: "1More"), "Round 模式应支持 1 More 插队");
            var oneMore = AdvanceToDecision(runtime);
            Require(oneMore.DecisionActorId == 1 && oneMore.DecisionWindow != null && oneMore.DecisionWindow.Label == "1More",
                "应立即弹出 H01 的 1More 插队窗口");
            SubmitWait(runtime, oneMore);
            Require(runtime.ReadSnapshot().GetActor(1).Attributes.Attack == 39,
                "1 More 额外再动结束不得误扣 TurnEnd Buff，攻击应仍为 39");

            // 推进到下一次 H01 常规回合结束（第 2 次 TurnEnd），demo.battlecry.round 准时过期并撤销临时技能。
            var h01Round3 = SeekActorDecision(runtime, 1);
            Require(h01Round3.At == h01Round2.At + 1, "应推进至下一大回合");
            SubmitWait(runtime, h01Round3);
            Require(runtime.ReadSnapshot().GetActor(1).Attributes.Attack == 30,
                "第 2 次常规 TurnEnd 后 demo.battlecry.round 应准时过期，攻击恢复 30");
            Require(!runtime.ReadSnapshot().GetActor(1).Abilities.Contains("demo.empowered.strike"),
                "战意过期后应同步撤销临时技能 demo.empowered.strike");
        }

        /// <summary>
        /// 验证在同一份冻结内容目录上，无需重新导表或修改代码，即可直接来回切换 AT 跑条与 Round 大回合模式。
        /// </summary>
        private static void RunRuntimeSwitch(BattleFrozenContent content)
        {
            var atBattle = BattleRuntime.Create(content.CreateInitial("demo.2v2"), new FlatSpace());
            var atDecision = AdvanceToDecision(atBattle);
            Require(atBattle.SchedulePolicyId == BattleSchedulePolicyRegistry.AtModeId && atDecision.At == 91,
                "切换前应运行 AT 模式（E01@91）");

            var roundBattle = BattleRuntime.Create(content.CreateInitial("demo.2v2.round"), new FlatSpace());
            var roundDecision = AdvanceToDecision(roundBattle);
            Require(roundBattle.SchedulePolicyId == BattleSchedulePolicyRegistry.RoundModeId && roundDecision.At == 1,
                "切换后应自动运行 Round 模式（E01@R1）");

            var backToAt = BattleRuntime.Create(content.CreateInitial("demo.2v2"), new FlatSpace());
            var backDecision = AdvanceToDecision(backToAt);
            Require(backToAt.SchedulePolicyId == BattleSchedulePolicyRegistry.AtModeId && backDecision.At == 91,
                "切回 AT 模式后应完全隔离无残留");

            // 校验显式策略覆盖优先级与未知模式快速失败契约。
            Require(ReferenceEquals(
                BattleSchedulePolicyRegistry.Resolve(BattleSchedulePolicyRegistry.RoundModeId, AtSchedulePolicy.Instance),
                AtSchedulePolicy.Instance),
                "显式传入的策略实例必须优先于 Rules.TimelineMode");
            var rejectedUnknown = false;
            try
            {
                BattleSchedulePolicyRegistry.Resolve("UnknownMode");
            }
            catch (BattlePreparationException)
            {
                rejectedUnknown = true;
            }

            Require(rejectedUnknown, "未知内置时间线模式必须抛出 BattlePreparationException");
        }

        private static BattleViewSnapshot AdvanceToDecision(BattleRuntime runtime)
        {
            for (var step = 0; step < MaximumSteps; step++)
            {
                var snapshot = runtime.ReadSnapshot();
                if (snapshot.Phase == BattlePhase.AwaitDecision && snapshot.DecisionActorId.HasValue)
                {
                    return snapshot;
                }

                if (snapshot.Phase == BattlePhase.Ended)
                {
                    throw new InvalidOperationException("等待决策窗口前战斗已结束");
                }

                runtime.Advance();
            }

            throw new InvalidOperationException("超过最大步数仍未到达决策窗口");
        }

        private static BattleViewSnapshot SeekActorDecision(BattleRuntime runtime, int actorId)
        {
            for (var step = 0; step < MaximumSteps; step++)
            {
                var decision = AdvanceToDecision(runtime);
                if (decision.DecisionActorId == actorId)
                {
                    return decision;
                }

                SubmitWait(runtime, decision);
            }

            throw new InvalidOperationException("未能在步数预算内到达角色决策：" + actorId);
        }

        private static void SubmitWait(BattleRuntime runtime, BattleViewSnapshot decision)
        {
            var actorId = decision.DecisionActorId.Value;
            var result = runtime.Submit(BattleActionIntent.UseAbility(
                actorId,
                decision.DecisionToken.Value,
                BattleAbilityIds.Wait,
                destination: decision.GetActor(actorId).Position
            ));
            Require(result.Accepted, "提交 wait 失败：Actor " + actorId + "：" + result.Message);
        }

        private static SubmitResult SubmitSkill(
            BattleRuntime runtime,
            BattleViewSnapshot decision,
            string abilityId,
            BattlePoint movePoint,
            int? targetActorId = null
        )
        {
            return runtime.Submit(BattleActionIntent.UseAbility(
                decision.DecisionActorId.Value,
                decision.DecisionToken.Value,
                abilityId,
                destination: movePoint,
                targetActorId: targetActorId
            ));
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>测试用平坦空间只固定导航条件，战斗数据和效果计算仍走生产运行库。</summary>
        private sealed class FlatSpace : IBattleSpace
        {
            public long MapVersion => 1;

            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
            }

            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return point.IsFinite;
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                return true;
            }

            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return true;
            }
        }
    }
}
