using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Battle.Content;
using ATFramework.Unity.Battle.Content;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>共享 Standalone 与 Unity 的真实字节目录、Run 和完整核心集成场景。</summary>
    public static class BattleContentRunScenarios
    {
        /// <summary>必须由实际 LuBan 多表目录提供的双人遭遇。</summary>
        private const string EncounterId = "demo.2v2";
        /// <summary>包含接近、等待及攻击的驱动上限，超过后明确失败。</summary>
        private const int MaximumActions = 3000;

        /// <summary>供 Standalone、Unity 测试与 Development Player 共用的场景名称。</summary>
        public static string[] Names => new[]
        {
            "ActualTablesTwoBattlesKeepRelicAndRemoveTemporaryHp",
            "ActualTableBuffPreviewMatchesRecomputedSubmit",
            "ActualTableFailureRetryKeepsFrozenInputAndRandom"
        };

        /// <summary>使用调用者已验证哈希的真实字节目录执行指定场景，断言失败直接抛出。</summary>
        public static void Run(string name, BattleFrozenContent content)
        {
            if (name == Names[0])
            {
                TwoBattles(content);
            }
            else if (name == Names[1])
            {
                Preview(content);
            }
            else if (name == Names[2])
            {
                Retry(content);
            }
            else
            {
                throw new ArgumentException("未知集成场景", nameof(name));
            }
        }

        /// <summary>验证遗物持续两场、临时上限和治疗只作用本场、胜利夹取与一次回写。</summary>
        private static void TwoBattles(BattleFrozenContent content)
        {
            var run = CreateRun(content);
            var grant = new RunGrowthCommand("grant", 0, 0, RunGrowthKind.GrantRelic,
                "hero.front", "attack-one", "attack.charm");
            Require(run.ApplyGrowth(grant).Accepted, "真实表遗物授予成功");
            var first = Begin(run, 1);
            var baseAttack = content.CreateInitial(EncounterId).Definition.Actors.Single(actor => actor.ActorId == 1).Attack;
            Require(first.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack == baseAttack + 10, "入场只装配一次遗物");
            var result = Drive(first.Runtime, BattleTeam.Player, true);
            var mage = result.Actors.Single(actor => actor.ActorId == 2);
            Require(mage.Attributes.MaxHp == 160 && mage.Hp == 145, "实际临时上限160，治疗后生命145");
            Require(run.Party.ReadSnapshot().GetActor("hero.mage").Hp == 110, "战斗中不回写持久资源");
            var preparation = run.PrepareVictory(first, result);
            Require(preparation.Accepted, preparation.Reason);
            Require(preparation.Party.GetActor("hero.mage").Hp == 110, "准备结果夹取到持续上限110");
            Require(run.AdoptVictory(preparation).Accepted, "双方原子接纳胜利");
            Require(!run.AdoptVictory(preparation).Accepted, "重复凭证不能再写回");
            var second = Begin(run, 2);
            var snapshot = second.Runtime.ReadSnapshot();
            Require(snapshot.GetActor(1).Attributes.Attack == baseAttack + 10, "第二场遗物仍只计算一次");
            Require(snapshot.GetActor(2).Attributes.MaxHp == 110 && snapshot.GetActor(2).Buffs.Count == 0,
                "第二场不存在临时上限及其Buff实例");
            Require(run.ApplyVictory(second, Drive(second.Runtime, BattleTeam.Player, false)).Accepted, "真实第二场胜利回写");
            Require(run.ReadSnapshot().EncounterOrdinal == 2, "两场各推进一次场次");
        }

        /// <summary>比较真实配表 Buff 的重复完整预览、权威不变和提交重算随机结果。</summary>
        private static void Preview(BattleFrozenContent content)
        {
            var run = CreateRun(content);
            var encounter = Begin(run, 3);
            var before = SeekActor(encounter.Runtime, 2);
            var actor = before.GetActor(2);
            var intent = BattleActionIntent.UseAbility(2, before.DecisionToken.Value, "fury");
            var first = encounter.Runtime.Evaluate(intent);
            var second = encounter.Runtime.Evaluate(intent);
            Require(first.IsValid && first.Candidate.IsAvailable && second.Candidate.IsAvailable, "真实表Buff完整候选可用");
            Require(first.Candidate.Snapshot.GetActor(2).Attributes.Attack == actor.Attributes.Attack + 10,
                "完整预览包含Buff有效属性");
            Require(first.Candidate.Snapshot.GetActor(2).Buffs.Count == 1, "完整预览包含实际Buff实例");
            var unchanged = encounter.Runtime.ReadSnapshot();
            Require(unchanged.GetActor(2).Buffs.Count == 0 && unchanged.StateRevision == before.StateRevision,
                "反复预览不写权威状态");
            Require(unchanged.RandomWordsConsumed == before.RandomWordsConsumed, "反复预览不消耗主随机流");
            var submitted = encounter.Runtime.Submit(intent);
            Require(submitted.Accepted, submitted.Message);
            var actual = encounter.Runtime.ReadSnapshot();
            Require(actual.GetActor(2).Attributes.Attack == first.Candidate.Snapshot.GetActor(2).Attributes.Attack,
                "提交重算得到相同属性");
            Require(actual.RandomState == first.Candidate.Snapshot.RandomState
                && actual.RandomWordsConsumed == first.Candidate.Snapshot.RandomWordsConsumed,
                "提交重算得到相同随机推进");
            Require(run.Abandon(encounter).Accepted, "结束预览集成场景");
        }

        /// <summary>由真实攻击产生失败后，核对重试冻结内容、资源、站位、排程及随机。</summary>
        private static void Retry(BattleFrozenContent content)
        {
            var run = CreateRun(content);
            var encounter = Begin(run, 4);
            var beforeRun = run.ReadSnapshot();
            var beforeParty = run.Party.ReadSnapshot();
            var before = encounter.Runtime.ReadSnapshot();
            var defeat = Drive(encounter.Runtime, BattleTeam.Enemy, false);
            Require(defeat.Outcome == BattleOutcome.Defeat, "真实核心产生失败");
            Require(run.ReportFailure(encounter, defeat).Accepted, "失败进入冻结重试阶段");
            var growth = new RunGrowthCommand("blocked", beforeRun.Revision, beforeParty.Revision,
                RunGrowthKind.GrantRelic, "hero.front", "late", "attack.charm");
            Require(!run.ApplyGrowth(growth).Accepted, "失败待重试阶段禁止成长");
            var replacementContent = content.CreateInitial(EncounterId);
            Require(!ReferenceEquals(replacementContent, encounter.Initial), "重新取表初态不覆盖本场捕获");
            var retry = run.Retry(encounter, 5);
            Require(retry.Accepted, retry.Reason);
            Require(ReferenceEquals(encounter.Initial, retry.Encounter.Initial), "重试复用同一冻结初态");
            var actual = retry.Encounter.Runtime.ReadSnapshot();
            Require(actual.RandomState == before.RandomState && actual.RandomWordsConsumed == before.RandomWordsConsumed,
                "重试重建相同随机根状态");
            foreach (var actor in before.Actors)
            {
                var restored = actual.GetActor(actor.ActorId);
                Require(restored.Hp == actor.Hp && restored.Ep == actor.Ep && restored.ReadyAt == actor.ReadyAt
                    && restored.Position.Equals(actor.Position), "重试保留资源站位排程");
            }

            Require(ReferenceEquals(beforeRun, run.ReadSnapshot()) && ReferenceEquals(beforeParty, run.Party.ReadSnapshot()),
                "失败和重试不回写双方持久快照");
            Require(run.Abandon(retry.Encounter).Accepted, "显式放弃解除冻结");
        }

        /// <summary>以表中 TemplateId 作为持久角色身份，将冻结目录接入纯 C# Run。</summary>
        private static RunState CreateRun(BattleFrozenContent content)
        {
            var initial = content.CreateInitial(EncounterId);
            var catalog = BattleRunContentAdapter.Create(content,
                (encounterId, actorId) => content.ActorIdentities[encounterId][actorId].TemplateId);
            var party = PartyState.Create(initial.Definition.Actors.Where(actor => actor.Team == BattleTeam.Player)
                .Select(actor => new PartyActorIdentity(content.ActorIdentities[EncounterId][actor.ActorId].TemplateId, actor)));
            return new RunState("actual-table-run", 20261110, catalog, party);
        }

        /// <summary>在确定的平面空间中创建并取得 Run 所拥有的唯一运行时。</summary>
        private static RunEncounter Begin(RunState run, long sessionId)
        {
            var reply = run.BeginEncounter(sessionId, EncounterId, new FlatSpace());
            Require(reply.Accepted, reply.Reason);
            return reply.Encounter;
        }

        /// <summary>有界驱动真实决策；指定阵营移动并攻击，另一阵营等待，按需验证临时上限。</summary>
        private static BattleResult Drive(BattleRuntime runtime, BattleTeam attackingTeam, bool temporaryHp)
        {
            var mageActions = 0;
            for (var index = 0; index < MaximumActions; index++)
            {
                var view = Decision(runtime);
                if (view.Result != null)
                {
                    return view.Result;
                }

                var actor = view.GetActor(view.DecisionActorId.Value);
                BattleActionIntent intent;
                if (temporaryHp && actor.ActorId == 2 && mageActions < 2)
                {
                    intent = mageActions == 0
                        ? BattleActionIntent.UseAbility(2, view.DecisionToken.Value, "vigor")
                        : BattleActionIntent.UseAbility(2, view.DecisionToken.Value, "heal", targetActorId: 2);
                    mageActions++;
                }
                else
                {
                    intent = actor.Team == attackingTeam ? Attack(runtime, view, actor) : Wait(view, actor.ActorId);
                }

                var submission = runtime.Submit(intent);
                Require(submission.Accepted, "真实战斗命令拒绝：" + submission.Message);
            }

            throw new InvalidOperationException("集成战斗超过有界行动数");
        }

        /// <summary>按实际有效移动预算和射程接近最近敌人，仅提交核心确认合法的指令。</summary>
        private static BattleActionIntent Attack(BattleRuntime runtime, BattleViewSnapshot view, ActorViewSnapshot actor)
        {
            foreach (var target in view.Actors.Where(candidate => candidate.IsAlive && candidate.Team != actor.Team)
                .OrderBy(candidate => actor.Position.DistanceTo(candidate.Position)))
            {
                var distance = actor.Position.DistanceTo(target.Position);
                var stoppingDistance = Math.Max(actor.Definition.Radius + target.Definition.Radius + 0.1,
                    actor.Attributes.AttackRange * 0.9);
                var movement = Math.Min(actor.Attributes.MovementBudget * 0.9, Math.Max(0, distance - stoppingDistance));
                var destination = distance == 0 ? actor.Position : new BattlePoint(
                    actor.Position.X + (target.Position.X - actor.Position.X) * movement / distance,
                    actor.Position.Z + (target.Position.Z - actor.Position.Z) * movement / distance);
                var ability = destination.DistanceTo(target.Position) <= actor.Attributes.AttackRange
                    ? BattleAbilityIds.Attack : BattleAbilityIds.Wait;
                var intent = BattleActionIntent.UseAbility(actor.ActorId, view.DecisionToken.Value, ability,
                    destination: destination, targetActorId: ability == BattleAbilityIds.Attack ? target.ActorId : (int?)null);
                if (runtime.Evaluate(intent).IsValid)
                {
                    return intent;
                }
            }

            return Wait(view, actor.ActorId);
        }

        /// <summary>通过其他角色真实等待取得指定角色的决策，不直接修改核心行动权。</summary>
        private static BattleViewSnapshot SeekActor(BattleRuntime runtime, int actorId)
        {
            for (var index = 0; index < 40; index++)
            {
                var view = Decision(runtime);
                if (view.DecisionActorId == actorId)
                {
                    return view;
                }

                Require(runtime.Submit(Wait(view, view.DecisionActorId.Value)).Accepted, "推进指定施法者");
            }

            throw new InvalidOperationException("未等到指定施法者");
        }

        /// <summary>使用当前决策令牌建立等待命令。</summary>
        private static BattleActionIntent Wait(BattleViewSnapshot view, int actorId)
        {
            return BattleActionIntent.UseAbility(actorId, view.DecisionToken.Value, BattleAbilityIds.Wait);
        }

        /// <summary>推进已到期排程，直到决策或终局；故障及无法推进均立即失败。</summary>
        private static BattleViewSnapshot Decision(BattleRuntime runtime)
        {
            for (var index = 0; index < 40; index++)
            {
                var view = runtime.ReadSnapshot();
                if (view.Phase != BattlePhase.CanAdvance)
                {
                    Require(view.Result != null || view.DecisionActorId.HasValue, "核心无故障且能继续");
                    return view;
                }

                runtime.Advance();
            }

            throw new InvalidOperationException("未在有界推进内得到决策或终局");
        }

        /// <summary>将场景断言转换为带上下文的异常，交由各宿主保存失败证据。</summary>
        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>集成测试专用无障碍直线空间，角色碰撞仍由核心占位校验负责。</summary>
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
