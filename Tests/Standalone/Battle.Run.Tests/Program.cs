using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;

/// <summary>
/// 通过真实战斗运行时验证局外成长、跨战斗资源回写和失败重试契约。
/// </summary>
internal static class Program
{
    /// <summary>
    /// 独立执行每个场景并汇总失败，使单个契约回归不会遮蔽其余验收结果。
    /// </summary>
    private static int Main()
    {
        var scenarios = new Action[]
        {
            T_U01_TwoRealBattlesAndStableSources,
            T_U02_UpgradeRemoveAndCommandIdentity,
            T_U03_TemporaryHealthClampsAtVictory,
            T_U04_FailureFreezesRetryAndRejectsGrowth,
            T_U05_PrepareAdoptAndStaleCredentials,
            T_U05_LateValidationFailureIsAtomic,
            T_U05_AbandonAllowsGrowthAndInvalidatesRetry,
            T_U06_NoRefillRevivalOrResetRegression,
            FrozenInputAndRejectedPreparation,
            SourceHandlesAreScopedToActors,
            DuplicateSourceHandlesRejectAtomically,
            RunRelicHandleCollisionsAreActorScoped,
            PreloadedRunRelicsRejectAtomically,
            BindingIsolationAndPreparationReentry,
            PostAdoptionNotificationReentry,
            LegacyPartyEntryPointsRemainCompatible
        };
        var failures = 0;
        foreach (var scenario in scenarios)
        {
            try
            {
                scenario();
                Console.WriteLine("PASS " + scenario.Method.Name);
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine("FAIL " + scenario.Method.Name + ": " + exception);
            }
        }

        Console.WriteLine((scenarios.Length - failures) + "/" + scenarios.Length
            + " Run scenarios passed; real BattleRuntime, separate Core/Application assemblies.");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// 连续完成两场战斗，验证遗物只装配一次，角色编号变化后来源身份仍保持稳定。
    /// </summary>
    private static void T_U01_TwoRealBattlesAndStableSources()
    {
        var fixture = new Fixture();
        Accepted(Grow(fixture.Run, "grant", RunGrowthKind.GrantRelic));
        var first = Begin(fixture.Run, 1, "first");
        Equal(30, first.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack, "first attack");
        Equal(20, first.Initial.Definition.Actors[0].Attack, "base attack unchanged");
        Equal(1, first.Initial.Definition.Features.Contributions.Count, "one contribution");
        var handle = first.Initial.Definition.Features.Contributions[0].SourceHandle;
        var firstResult = Win(first, 1, 2, expectedDamage: 30);
        Accepted(fixture.Run.ApplyVictory(first, firstResult));
        var second = Begin(fixture.Run, 2, "second");
        Equal(30, second.Runtime.ReadSnapshot().GetActor(11).Attributes.Attack, "second attack");
        Equal(20, fixture.Party.ReadSnapshot().GetActor("hero").Definition.Attack, "party base unchanged");
        Equal(1, second.Initial.Definition.Features.Contributions.Count, "not assembled twice");
        Equal(handle, second.Initial.Definition.Features.Contributions[0].SourceHandle, "stable source after ActorId change");
        Equal(11, second.Initial.Definition.Features.Contributions[0].ActorId, "mapped actor");
        Accepted(fixture.Run.ApplyVictory(second, Win(second, 11, 12, expectedDamage: 30)));
        Equal(2U, fixture.Run.ReadSnapshot().EncounterOrdinal, "two completed encounters");
        Equal(2, fixture.Run.ReadSnapshot().CompletedEncounters.Count, "one record per victory");
    }

    /// <summary>
    /// 验证升级替换原遗物、移除完整撤销贡献，以及成长命令重放的幂等与冲突拒绝。
    /// </summary>
    private static void T_U02_UpgradeRemoveAndCommandIdentity()
    {
        var fixture = new Fixture();
        var grant = Command(fixture.Run, "grant", RunGrowthKind.GrantRelic);
        var granted = fixture.Run.ApplyGrowth(grant);
        Accepted(granted);
        Same(granted, fixture.Run.ApplyGrowth(grant), "grant returns original result");
        var mismatch = new RunGrowthCommand(grant.CommandId, grant.ExpectedRunRevision,
            grant.ExpectedPartyRevision, grant.Kind, "hero", "sword-1", "sword", 2);
        Rejected(fixture.Run.ApplyGrowth(mismatch));
        var source = fixture.Run.ReadSnapshot().Relics[0].Source.Key;
        var upgraded = Grow(fixture.Run, "upgrade", RunGrowthKind.UpgradeRelic, level: 2);
        Accepted(upgraded);
        Same(upgraded, fixture.Run.ApplyGrowth(upgraded.Command), "upgrade replay");
        Equal(1, fixture.Run.ReadSnapshot().Relics.Count, "upgrade replaces instance");
        Equal(source, fixture.Run.ReadSnapshot().Relics[0].Source.Key, "upgrade preserves source");
        var battle = Begin(fixture.Run, 1, "first");
        Equal(35, battle.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack, "upgraded attack");
        Same(granted, fixture.Run.ApplyGrowth(grant), "accepted replay remains idempotent during battle");
        Accepted(fixture.Run.Abandon(battle));
        var removed = Grow(fixture.Run, "remove", RunGrowthKind.RemoveRelic);
        Accepted(removed);
        Same(removed, fixture.Run.ApplyGrowth(removed.Command), "remove replay");
        var plain = Begin(fixture.Run, 2, "first");
        Equal(20, plain.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack, "removed attack");
        Equal(0, plain.Initial.Definition.Features.Contributions.Count, "source removed completely");
    }

    /// <summary>
    /// 验证临时生命上限只在本场生效，胜利回写按局外上限截断资源且不重复成长。
    /// </summary>
    private static void T_U03_TemporaryHealthClampsAtVictory()
    {
        var fixture = new Fixture();
        Accepted(Grow(fixture.Run, "grant", RunGrowthKind.GrantRelic));
        var battle = Begin(fixture.Run, 1, "first");
        Act(battle.Runtime, "temporary-health", 1);
        var actor = battle.Runtime.ReadSnapshot().GetActor(1);
        Equal(150, actor.Attributes.MaxHp, "temporary max hp");
        Equal(140, actor.Hp, "temporary heal in actual runtime");
        var result = Win(battle, 1, 2);
        Equal(140, ResultActor(result, 1).Hp, "victory retains temporary hp");
        var before = fixture.Party.ReadSnapshot();
        var preparation = fixture.Run.PrepareVictory(battle, result);
        Require(preparation.Accepted, preparation.Reason);
        Same(before, fixture.Party.ReadSnapshot(), "prepare does not write party");
        Equal(100, preparation.Party.GetActor("hero").Hp, "prepared hp clamps to sustained max");
        Accepted(fixture.Run.AdoptVictory(preparation));
        Equal(100, fixture.Party.ReadSnapshot().GetActor("hero").Hp, "party hp clamped");
        var second = Begin(fixture.Run, 2, "second");
        Equal(100, second.Runtime.ReadSnapshot().GetActor(11).Attributes.MaxHp, "temporary max removed");
        Equal(100, second.Runtime.ReadSnapshot().GetActor(11).Hp, "next entry uses persistent hp");
        Equal(1, second.Initial.Definition.Features.Contributions.Count, "only relic source survives");
        Accepted(fixture.Run.ApplyVictory(second, Win(second, 11, 12)));
    }

    /// <summary>
    /// 失败后冻结本场内容、初始状态和随机种子，拒绝成长，并验证重试行动可重现。
    /// </summary>
    private static void T_U04_FailureFreezesRetryAndRejectsGrowth()
    {
        var fixture = new Fixture();
        Accepted(Grow(fixture.Run, "grant", RunGrowthKind.GrantRelic));
        var battle = Begin(fixture.Run, 1, "failure");
        var runBefore = fixture.Run.ReadSnapshot();
        var partyBefore = fixture.Party.ReadSnapshot();
        var initialFingerprint = Fingerprint(battle.Runtime.ReadSnapshot());
        Equal(0L, battle.Runtime.ReadSnapshot().RandomWordsConsumed, "initial RNG consumes no words");
        Act(battle.Runtime, BattleAbilityIds.Attack, 2);
        var actionFingerprint = Fingerprint(battle.Runtime.ReadSnapshot());
        Equal(4L, battle.Runtime.ReadSnapshot().RandomWordsConsumed, "actual runtime reserves four RNG words");
        var defeat = LoseAfterFirstAttack(battle);
        Accepted(fixture.Run.ReportFailure(battle, defeat));
        Same(runBefore, fixture.Run.ReadSnapshot(), "defeat does not advance run");
        Same(partyBefore, fixture.Party.ReadSnapshot(), "defeat does not write resources");
        var rejected = Grow(fixture.Run, "blocked-upgrade", RunGrowthKind.UpgradeRelic, level: 2);
        Rejected(rejected);
        Same(rejected, fixture.Run.ApplyGrowth(rejected.Command), "rejected command also idempotent");
        var replacementCatalog = new RunContentCatalog("re-exported-content",
            new[] { Relic("sword", BattleAttributeId.Attack, 900, 999) }, fixture.Catalog.Encounters);
        Require(replacementCatalog.ContentId != fixture.Run.Catalog.ContentId, "new export has independent identity");
        var uiDraft = new ActorInitialState(1, new BattlePoint(9, 9), 1, 0);
        Equal(1, uiDraft.Hp, "independent UI draft changed");
        var retryReply = fixture.Run.Retry(battle, 2);
        Require(retryReply.Accepted, retryReply.Reason);
        var retry = retryReply.Encounter;
        Require(!ReferenceEquals(retry.Runtime, battle.Runtime), "retry creates a fresh runtime");
        Same(battle.Initial, retry.Initial, "retry keeps exact frozen initial");
        Equal(battle.Seed, retry.Seed, "same seed");
        Equal(battle.ContentId, retry.ContentId, "same content identity");
        Equal(initialFingerprint, Fingerprint(retry.Runtime.ReadSnapshot()), "identical runtime initial state");
        Act(retry.Runtime, BattleAbilityIds.Attack, 2);
        Equal(actionFingerprint, Fingerprint(retry.Runtime.ReadSnapshot()), "identical action and RNG continuation");
        Rejected(fixture.Run.ReportFailure(battle, defeat));
        Rejected(fixture.Run.ApplyVictory(battle, defeat));
        Same(retry, fixture.Run.CurrentEncounter, "old callback leaves new binding intact");
        Same(runBefore, fixture.Run.ReadSnapshot(), "retry has not advanced run");
        Same(partyBefore, fixture.Party.ReadSnapshot(), "retry has not written party");
    }

    /// <summary>
    /// 验证胜利准备不写状态，接纳时校验运行时身份及版本，旧凭证不能覆盖新资源。
    /// </summary>
    private static void T_U05_PrepareAdoptAndStaleCredentials()
    {
        var fixture = new Fixture();
        var battle = Begin(fixture.Run, 1, "first");
        var result = Win(battle, 1, 2);
        var beforeRun = fixture.Run.ReadSnapshot();
        var beforeParty = fixture.Party.ReadSnapshot();
        var foreignRuntime = BattleRuntime.Create(battle.Initial, new FlatSpace());
        var foreignResult = Win(foreignRuntime, 1, 2);
        Require(!fixture.Run.PrepareVictory(battle, foreignResult).Accepted,
            "same initial from another Runtime cannot supply the victory result");
        Same(beforeRun, fixture.Run.ReadSnapshot(), "foreign result leaves Run unchanged");
        Same(beforeParty, fixture.Party.ReadSnapshot(), "foreign result leaves Party unchanged");
        var preparation = fixture.Run.PrepareVictory(battle, result);
        Require(preparation.Accepted, preparation.Reason);
        var foreignRun = new Fixture().Run;
        var foreignAdoption = foreignRun.AdoptVictory(preparation);
        Rejected(foreignAdoption);
        Require(foreignAdoption.Reason.Length != 0, "foreign preparation returns a concrete rejection reason");
        Same(beforeRun, fixture.Run.ReadSnapshot(), "prepare keeps run snapshot");
        Same(beforeParty, fixture.Party.ReadSnapshot(), "prepare keeps party snapshot");
        Require(!fixture.Party.ApplyVictory(1, result).Accepted, "legacy route cannot bypass Run adoption");
        Require(fixture.Party.SetResources(1, 42, 2).Accepted, "external resource edit");
        var changedParty = fixture.Party.ReadSnapshot();
        Rejected(fixture.Run.AdoptVictory(preparation));
        Same(beforeRun, fixture.Run.ReadSnapshot(), "stale party rejects run progress");
        Same(changedParty, fixture.Party.ReadSnapshot(), "stale preparation cannot overwrite newer resources");
        Accepted(fixture.Run.Abandon(battle));
        var fresh = Begin(fixture.Run, 2, "first");
        Rejected(fixture.Run.ApplyVictory(battle, result));
        var freshResult = Win(fresh, 1, 2);
        var notifications = 0;
        fixture.Run.Changed += () =>
        {
            notifications++;
            Equal(1U, fixture.Run.ReadSnapshot().EncounterOrdinal, "observer sees adopted run");
            Equal(42, fixture.Party.ReadSnapshot().GetActor("hero").Hp, "observer sees adopted party");
        };
        var valid = fixture.Run.PrepareVictory(fresh, freshResult);
        Accepted(fixture.Run.AdoptVictory(valid));
        Equal(1, notifications, "one post-adoption notification");
        var completedRun = fixture.Run.ReadSnapshot();
        var completedParty = fixture.Party.ReadSnapshot();
        Rejected(fixture.Run.AdoptVictory(valid));
        Rejected(fixture.Run.ApplyVictory(fresh, freshResult));
        Same(completedRun, fixture.Run.ReadSnapshot(), "duplicate victory does not advance");
        Same(completedParty, fixture.Party.ReadSnapshot(), "duplicate victory does not rewrite");
        Equal(1, notifications, "rejections do not notify");
    }

    /// <summary>仅在负例中暂时破坏真实终局的后续队员资源，验证全量拒绝后恢复原结果。</summary>
    private static void T_U05_LateValidationFailureIsAtomic()
    {
        var fixture = new Fixture(twoMembers: true);
        var battle = Begin(fixture.Run, 1, "first");
        var result = Win(battle, 1, 2);
        var beforeRun = fixture.Run.ReadSnapshot();
        var beforeParty = fixture.Party.ReadSnapshot();
        var secondActor = ResultActor(result, 3);
        var hpField = typeof(ActorViewSnapshot).GetField("<Hp>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        Require(hpField != null, "test can construct a malformed trusted result");
        var hp = secondActor.Hp;
        hpField.SetValue(secondActor, secondActor.Attributes.MaxHp + 1);
        try
        {
            var failed = fixture.Run.PrepareVictory(battle, result);
            Require(!failed.Accepted, "later actor validation must fail");
            Same(beforeRun, fixture.Run.ReadSnapshot(), "late failure leaves run unchanged");
            Same(beforeParty, fixture.Party.ReadSnapshot(), "earlier actor candidate not adopted");
        }
        finally
        {
            hpField.SetValue(secondActor, hp);
        }

        Accepted(fixture.Run.ApplyVictory(battle, result));
    }

    /// <summary>
    /// 验证放弃解除本场冻结并允许后续成长，同时使旧战斗的重试资格失效。
    /// </summary>
    private static void T_U05_AbandonAllowsGrowthAndInvalidatesRetry()
    {
        var fixture = new Fixture();
        Accepted(Grow(fixture.Run, "grant", RunGrowthKind.GrantRelic));
        var battle = Begin(fixture.Run, 1, "failure");
        Act(battle.Runtime, BattleAbilityIds.Attack, 2);
        var defeat = LoseAfterFirstAttack(battle);
        Accepted(fixture.Run.ReportFailure(battle, defeat));
        var party = fixture.Party.ReadSnapshot();
        Accepted(fixture.Run.Abandon(battle));
        Same(party, fixture.Party.ReadSnapshot(), "abandon never refills resources");
        Accepted(Grow(fixture.Run, "upgrade-after-abandon", RunGrowthKind.UpgradeRelic, level: 2));
        var run = fixture.Run.ReadSnapshot();
        var fresh = Begin(fixture.Run, 2, "first");
        Equal(35, fresh.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack, "new entry captures upgraded source");
        Require(fresh.RunRevision > battle.RunRevision, "new revision captured");
        Require(fresh.Credential != battle.Credential, "old credential retired");
        Require(!fixture.Run.Retry(battle, 3).Accepted, "old retry cannot resume");
        Rejected(fixture.Run.ReportFailure(battle, defeat));
        Rejected(fixture.Run.Abandon(battle));
        Same(run, fixture.Run.ReadSnapshot(), "old callbacks leave new run revision");
        Same(fresh, fixture.Run.CurrentEncounter, "old callbacks keep current encounter");
        Accepted(fixture.Run.ApplyVictory(fresh, Win(fresh, 1, 2)));
    }

    /// <summary>
    /// 验证局外上限调整不凭空补充资源或复活，重置仍遵守原有资源与凭证语义。
    /// </summary>
    private static void T_U06_NoRefillRevivalOrResetRegression()
    {
        var fixture = new Fixture(twoMembers: true);
        Require(fixture.Party.SetResources(1, 50, 4).Accepted, "set damaged actor");
        Require(fixture.Party.SetResources(3, 0, 0).Accepted, "set downed member");
        Accepted(Grow(fixture.Run, "health", RunGrowthKind.GrantRelic, relicId: "health", instanceId: "health-1"));
        var grown = fixture.Party.ReadSnapshot().GetActor("hero");
        Equal(150, grown.MaxHp, "persistent max increase");
        Equal(15, grown.MaxEp, "persistent ep increase");
        Equal(50, grown.Hp, "growth does not heal");
        Equal(4, grown.Ep, "growth does not refill ep");
        Accepted(Grow(fixture.Run, "downed-health", RunGrowthKind.GrantRelic,
            relicId: "health", instanceId: "health-2", owner: "companion"));
        Equal(0, fixture.Party.ReadSnapshot().GetActor("companion").Hp, "no revival");
        Require(fixture.Party.SetResources("hero", 140, 12, fixture.Party.ReadSnapshot().Revision).Accepted,
            "explicit exploration resources may exceed base within sustained caps");
        var boosted = Begin(fixture.Run, 1, "first");
        Equal(150, boosted.Runtime.ReadSnapshot().GetActor(1).Attributes.MaxHp, "entry keeps sustained hp cap");
        Equal(140, boosted.Runtime.ReadSnapshot().GetActor(1).Hp, "entry accepts hp above the base cap");
        Equal(12, boosted.Runtime.ReadSnapshot().GetActor(1).Ep, "entry accepts ep above the base cap");
        Accepted(fixture.Run.Abandon(boosted));
        Accepted(Grow(fixture.Run, "remove-health", RunGrowthKind.RemoveRelic, relicId: "health", instanceId: "health-1"));
        Equal(100, fixture.Party.ReadSnapshot().GetActor("hero").Hp, "cap decrease clamps hp");
        Equal(10, fixture.Party.ReadSnapshot().GetActor("hero").Ep, "cap decrease clamps ep");
        Equal(0, fixture.Party.ReadSnapshot().GetActor("companion").Hp, "other growth never revives");
        var battle = Begin(fixture.Run, 2, "first");
        Equal(0, battle.Runtime.ReadSnapshot().GetActor(3).Hp, "downed remains downed in runtime");
        var freshParty = PartyState.Create(new[] { new PartyActorIdentity("hero", fixture.Hero) });
        var newFixture = new Fixture();
        var freshRun = new RunState("fresh-run", 77, newFixture.Catalog, freshParty);
        Equal(0, freshRun.ReadSnapshot().Relics.Count, "new run has no inherited relics");
        Equal(100, freshParty.ReadSnapshot().GetActor("hero").Hp, "new party explicitly created at full health");
        Equal(0, fixture.Party.ReadSnapshot().GetActor("companion").Hp, "old party untouched");
        var legacy = new PartyState(newFixture.Catalog.GetEncounter("first").Initial.Definition);
        Require(legacy.SetResources(1, 0, 0).Accepted, "legacy downed resource change");
        legacy.Reset();
        Equal(100, legacy.ReadSnapshot().GetActor(1).Hp, "legacy Reset explicitly restores base full hp");
        Equal(10, legacy.ReadSnapshot().GetActor(1).Ep, "legacy Reset explicitly restores base full ep");
    }

    /// <summary>
    /// 验证输入快照隔离，以及无效空间、活动战斗和外来凭证导致的准备拒绝。
    /// </summary>
    private static void FrozenInputAndRejectedPreparation()
    {
        var modifiers = new List<BattleAttributeModifier> { Flat(BattleAttributeId.Attack, 10, "frozen") };
        var levels = new List<RunRelicLevelDefinition> { new RunRelicLevelDefinition(1, modifiers) };
        var relic = new RunRelicDefinition("frozen", levels);
        modifiers.Clear();
        levels.Clear();
        Equal(1, relic.Levels.Count, "levels copied");
        Equal(1, relic.GetLevel(1).Modifiers.Count, "modifiers copied");
        var fixture = new Fixture();
        var run = fixture.Run.ReadSnapshot();
        var party = fixture.Party.ReadSnapshot();
        Require(!fixture.Run.BeginEncounter(1, "first", new FlatSpace(false)).Accepted, "invalid map blocks entry");
        Same(run, fixture.Run.ReadSnapshot(), "entry failure leaves run unchanged");
        Same(party, fixture.Party.ReadSnapshot(), "entry failure leaves party unchanged");
        var battle = Begin(fixture.Run, 1, "first");
        Rejected(Grow(fixture.Run, "during-battle", RunGrowthKind.GrantRelic));
        var other = new Fixture();
        Rejected(other.Run.Abandon(battle));
        Require(!fixture.Run.BeginEncounter(2, "second", new FlatSpace()).Accepted, "cannot replace active encounter");
    }

    /// <summary>
    /// 验证队伍绑定不可被其他拥有者抢占，同步空间回调重入后外层准备不得覆盖新状态。
    /// </summary>
    private static void BindingIsolationAndPreparationReentry()
    {
        var fixture = new Fixture();
        var original = Begin(fixture.Run, 1, "first");
        var competitor = new RunState("other-run", 77, fixture.Catalog, fixture.Party);
        Require(!competitor.BeginEncounter(2, "first", new FlatSpace()).Accepted,
            "another Run cannot replace an active Party binding");
        Require(!fixture.Party.BindBattle(3, original.PartyRevision, "foreign").Accepted,
            "new credential overload requires an empty binding");
        Accepted(fixture.Run.ApplyVictory(original, Win(original, 1, 2)));
        var legacyRevision = fixture.Party.ReadSnapshot().Revision;
        Require(fixture.Party.BindBattle(90, legacyRevision).Accepted, "legacy binding remains supported");
        Require(!fixture.Run.BeginEncounter(4, "second", new FlatSpace()).Accepted,
            "Run cannot take over a legacy encounter");
        Require(fixture.Party.CancelBattle(90), "legacy owner retains its binding after rejected entry");

        RunEncounter nested = null;
        var outer = fixture.Run.BeginEncounter(5, "first", new FlatSpace(beforeQuery: () =>
        {
            nested = Begin(fixture.Run, 6, "first");
        }));
        Require(!outer.Accepted && nested != null, "outer preparation detects synchronous entry reentry");
        Same(nested, fixture.Run.CurrentEncounter, "outer preparation does not overwrite nested entry");
        Accepted(fixture.Run.ApplyVictory(nested, Win(nested, 1, 2)));

        var runBefore = fixture.Run.ReadSnapshot();
        var growthReentry = fixture.Run.BeginEncounter(7, "first", new FlatSpace(beforeQuery: () =>
        {
            Accepted(Grow(fixture.Run, "growth-during-entry", RunGrowthKind.GrantRelic));
        }));
        Require(!growthReentry.Accepted, "entry rejects a Run revision changed by its space port");
        Require(fixture.Run.ReadSnapshot().Revision > runBefore.Revision, "reentrant growth remains adopted");
        Equal(RunEncounterPhase.None, fixture.Run.EncounterPhase, "rejected outer entry leaves no binding");
        var current = Begin(fixture.Run, 7, "first");
        Equal(30, current.Runtime.ReadSnapshot().GetActor(1).Attributes.Attack, "fresh capture sees new revision");
    }

    /// <summary>
    /// 验证接纳完成后才通知观察者，通知内开启下一场时旧接纳不会清除其绑定。
    /// </summary>
    private static void PostAdoptionNotificationReentry()
    {
        var fixture = new Fixture();
        var first = Begin(fixture.Run, 1, "first");
        var result = Win(first, 1, 2);
        var prepared = fixture.Run.PrepareVictory(first, result);
        RunEncounter next = null;
        var invoked = false;
        fixture.Run.Changed += () =>
        {
            if (invoked)
            {
                return;
            }

            invoked = true;
            Equal(1U, fixture.Run.ReadSnapshot().EncounterOrdinal, "observer sees completed progress");
            next = Begin(fixture.Run, 2, "second");
        };
        Accepted(fixture.Run.AdoptVictory(prepared));
        Same(next, fixture.Run.CurrentEncounter, "old adoption preserves entry created by notification");
        Rejected(fixture.Run.AdoptVictory(prepared));
        Accepted(fixture.Run.ApplyVictory(next, Win(next, 11, 12)));
    }

    /// <summary>
    /// 对照 Core 入场验证跨角色同名句柄合法，模板贡献与双方遗物各自只装配一次。
    /// </summary>
    private static void SourceHandlesAreScopedToActors()
    {
        var source = BattleSourceIdentity.Environment("party-aura");
        var fixture = new Fixture(twoMembers: true, firstContributions: new[]
        {
            new BattleActorContribution(1, source, "party-aura",
                new[] { Flat(BattleAttributeId.Attack, 3, "hero-aura") }),
            new BattleActorContribution(3, source, "party-aura",
                new[] { Flat(BattleAttributeId.Attack, 7, "companion-aura") })
        });
        var template = fixture.Catalog.GetEncounter("first").Initial;
        var direct = BattleRuntime.Create(template, new FlatSpace()).ReadSnapshot();
        Equal(23, direct.GetActor(1).Attributes.Attack, "Core accepts hero aura");
        Equal(27, direct.GetActor(3).Attributes.Attack, "Core accepts companion aura");
        Accepted(Grow(fixture.Run, "hero-sword", RunGrowthKind.GrantRelic));
        Accepted(Grow(fixture.Run, "companion-sword", RunGrowthKind.GrantRelic,
            instanceId: "sword-2", owner: "companion"));

        var battle = Begin(fixture.Run, 1, "first");
        var view = battle.Runtime.ReadSnapshot();
        Equal(33, view.GetActor(1).Attributes.Attack, "hero receives only own aura and relic");
        Equal(37, view.GetActor(3).Attributes.Attack, "companion receives only own aura and relic");
        Equal(2, template.Definition.Features.Contributions.Count, "template is not changed by assembly");
        Equal(4, battle.Initial.Definition.Features.Contributions.Count, "two auras and two relics assembled once");
        Same(template.Definition.Features.Contributions[0], battle.Initial.Definition.Features.Contributions[0],
            "hero aura identity preserved");
        Same(template.Definition.Features.Contributions[1], battle.Initial.Definition.Features.Contributions[1],
            "companion aura identity preserved");
        var assembled = BattleRuntime.Create(battle.Initial, new FlatSpace()).ReadSnapshot();
        Equal(assembled.GetActor(1).Attributes.Attack, view.GetActor(1).Attributes.Attack, "hero matches direct Core");
        Equal(assembled.GetActor(3).Attributes.Attack, view.GetActor(3).Attributes.Attack, "companion matches direct Core");
    }

    /// <summary>
    /// 同角色同句柄即使来源身份不同仍与 Core 一致拒绝，且不通知、不绑定或消耗会话凭证。
    /// </summary>
    private static void DuplicateSourceHandlesRejectAtomically()
    {
        var source = BattleSourceIdentity.Environment("party-aura");
        var fixture = new Fixture(twoMembers: true, firstContributions: new[]
        {
            new BattleActorContribution(1, source, "party-aura"),
            new BattleActorContribution(3, source, "party-aura"),
            new BattleActorContribution(1, BattleSourceIdentity.Environment("another-aura"), "party-aura")
        });
        var rejectedByCore = false;
        try
        {
            BattleRuntime.Create(fixture.Catalog.GetEncounter("first").Initial, new FlatSpace());
        }
        catch (BattlePreparationException exception)
        {
            rejectedByCore = exception.Message.Contains(".SourceHandle");
        }

        Require(rejectedByCore, "Core rejects the duplicate actor and source handle");
        Accepted(Grow(fixture.Run, "grant-before-rejection", RunGrowthKind.GrantRelic));
        var beforeRun = fixture.Run.ReadSnapshot();
        var beforeParty = fixture.Party.ReadSnapshot();
        var notifications = 0;
        fixture.Run.Changed += () => notifications++;
        var reply = fixture.Run.BeginEncounter(1, "first", new FlatSpace());
        Require(!reply.Accepted && reply.Reason.StartsWith("PreparationFailed:", StringComparison.Ordinal),
            "Run rejects the duplicate during preparation");
        Require(reply.Encounter == null && fixture.Run.CurrentEncounter == null, "failed entry creates no encounter");
        Equal(RunEncounterPhase.None, fixture.Run.EncounterPhase, "failed entry keeps growth gate open");
        Same(beforeRun, fixture.Run.ReadSnapshot(), "duplicate does not change run or relics");
        Same(beforeParty, fixture.Party.ReadSnapshot(), "duplicate does not change party resources or revision");
        Equal(0, notifications, "failed entry sends no notification");

        var valid = Begin(fixture.Run, 1, "second");
        Require(valid.Credential.EndsWith(":1", StringComparison.Ordinal), "failed entry consumes no credential");
        Equal(30, valid.Runtime.ReadSnapshot().GetActor(11).Attributes.Attack, "relic remains available after rejection");
        Equal(1, notifications, "only successful entry notifies");
    }

    /// <summary>
    /// 模板句柄与 Run 遗物句柄仅在同角色时冲突，跨角色同名仍可完成装配。
    /// </summary>
    private static void RunRelicHandleCollisionsAreActorScoped()
    {
        var relicSource = BattleSourceIdentity.Relic("hero", "sword-1");
        foreach (var actorId in new[] { 1, 3 })
        {
            var fixture = new Fixture(twoMembers: true, firstContributions: new[]
            {
                new BattleActorContribution(actorId, BattleSourceIdentity.Environment("template-aura"),
                    relicSource.Key, new[] { Flat(BattleAttributeId.Attack, 5, "template-aura") })
            });
            var direct = BattleRuntime.Create(fixture.Catalog.GetEncounter("first").Initial, new FlatSpace());
            Equal(25, direct.ReadSnapshot().GetActor(actorId).Attributes.Attack, "template is valid in Core");
            Accepted(Grow(fixture.Run, "grant", RunGrowthKind.GrantRelic));
            var beforeRun = fixture.Run.ReadSnapshot();
            var beforeParty = fixture.Party.ReadSnapshot();
            var reply = fixture.Run.BeginEncounter(1, "first", new FlatSpace());
            if (actorId == 1)
            {
                Require(!reply.Accepted && reply.Reason.Contains("Run 来源重复"), "same actor relic handle must reject");
                Same(beforeRun, fixture.Run.ReadSnapshot(), "relic collision keeps run snapshot");
                Same(beforeParty, fixture.Party.ReadSnapshot(), "relic collision keeps party snapshot");
                Equal(RunEncounterPhase.None, fixture.Run.EncounterPhase, "relic collision keeps entry gate open");
                Require(fixture.Run.CurrentEncounter == null, "relic collision binds no encounter");
                Begin(fixture.Run, 1, "second");
            }
            else
            {
                Require(reply.Accepted, reply.Reason);
                var view = reply.Encounter.Runtime.ReadSnapshot();
                Equal(30, view.GetActor(1).Attributes.Attack, "relic affects its owner");
                Equal(25, view.GetActor(3).Attributes.Attack, "same named template affects another actor");
                Equal(2, reply.Encounter.Initial.Definition.Features.Contributions.Count, "both contributions retained");
                var assembled = BattleRuntime.Create(reply.Encounter.Initial, new FlatSpace()).ReadSnapshot();
                Equal(30, assembled.GetActor(1).Attributes.Attack, "assembled relic matches Core");
                Equal(25, assembled.GetActor(3).Attributes.Attack, "assembled template matches Core");
            }
        }
    }

    /// <summary>
    /// Core 允许的遗物来源仍不得由遭遇模板预装，拒绝时保留 Run 与 Party 原快照。
    /// </summary>
    private static void PreloadedRunRelicsRejectAtomically()
    {
        var fixture = new Fixture(firstContributions: new[]
        {
            new BattleActorContribution(1, BattleSourceIdentity.Relic("hero", "preloaded"), "preloaded")
        });
        BattleRuntime.Create(fixture.Catalog.GetEncounter("first").Initial, new FlatSpace());
        var beforeRun = fixture.Run.ReadSnapshot();
        var beforeParty = fixture.Party.ReadSnapshot();
        var reply = fixture.Run.BeginEncounter(1, "first", new FlatSpace());
        Require(!reply.Accepted && reply.Reason.Contains("不能预装 Run 遗物"), "preloaded relic remains forbidden");
        Same(beforeRun, fixture.Run.ReadSnapshot(), "preloaded relic rejection keeps run snapshot");
        Same(beforeParty, fixture.Party.ReadSnapshot(), "preloaded relic rejection keeps party snapshot");
        Equal(RunEncounterPhase.None, fixture.Run.EncounterPhase, "preloaded relic rejection keeps entry gate open");
        Require(fixture.Run.CurrentEncounter == null, "preloaded relic rejection binds no encounter");
        Begin(fixture.Run, 1, "second");
    }

    /// <summary>
    /// 验证旧队伍入口仍可捕获、绑定和回写战斗，重复胜利及重置后的旧凭证继续被拒绝。
    /// </summary>
    private static void LegacyPartyEntryPointsRemainCompatible()
    {
        var fixture = new Fixture();
        var initial = fixture.Catalog.GetEncounter("first").Initial;
        var legacy = new PartyState(initial.Definition);
        Require(legacy.SetResources(1, 73, 6).Accepted, "legacy resources");
        var captured = legacy.CaptureInitial(initial);
        var runtime = BattleRuntime.Create(captured, new FlatSpace());
        Require(legacy.BindBattle(10, legacy.ReadSnapshot().Revision).Accepted, "legacy bind");
        var result = Win(runtime, 1, 2);
        Require(legacy.ApplyVictory(10, result).Accepted, "legacy victory");
        Equal(73, legacy.ReadSnapshot().GetActor(1).Hp, "legacy result writeback");
        Require(!legacy.ApplyVictory(10, result).Accepted, "legacy duplicate rejected");
        legacy.Reset();
        Require(!legacy.BindBattle(10, legacy.ReadSnapshot().Revision).Accepted, "reset does not forget used victory");
        Equal(100, legacy.ReadSnapshot().GetActor(1).Hp, "legacy reset unchanged");
    }

    /// <summary>
    /// 使用可通行空间启动指定遭遇，并立即断言本场准备已经被接纳。
    /// </summary>
    private static RunEncounter Begin(RunState run, long sessionId, string encounterId)
    {
        var reply = run.BeginEncounter(sessionId, encounterId, new FlatSpace());
        Require(reply.Accepted, reply.Reason);
        return reply.Encounter;
    }

    /// <summary>
    /// 按当前版本生成并执行成长命令，供场景检查接受、拒绝和幂等结果。
    /// </summary>
    private static RunGrowthResult Grow(
        RunState run, string id, RunGrowthKind kind, int level = 1,
        string relicId = "sword", string instanceId = "sword-1", string owner = "hero")
    {
        return run.ApplyGrowth(Command(run, id, kind, level, relicId, instanceId, owner));
    }

    /// <summary>
    /// 捕获当前局外与队伍版本，创建指向固定测试角色及遗物实例的成长命令。
    /// </summary>
    private static RunGrowthCommand Command(
        RunState run, string id, RunGrowthKind kind, int level = 1,
        string relicId = "sword", string instanceId = "sword-1", string owner = "hero")
    {
        return new RunGrowthCommand(id, run.ReadSnapshot().Revision, run.Party.ReadSnapshot().Revision,
            kind, owner, instanceId, relicId, level);
    }

    /// <summary>
    /// 通过遭遇所拥有的真实运行时推进胜利，不伪造战果或绕过伤害结算。
    /// </summary>
    private static BattleResult Win(RunEncounter encounter, int hero, int enemy, int? expectedDamage = null)
    {
        return Win(encounter.Runtime, hero, enemy, expectedDamage);
    }

    /// <summary>
    /// 在有界行动次数内推进真实战斗；需要时逐次断言攻击伤害并要求最终取得胜利。
    /// </summary>
    private static BattleResult Win(BattleRuntime runtime, int hero, int enemy, int? expectedDamage = null)
    {
        for (var step = 0; step < 40; step++)
        {
            var view = Decision(runtime);
            if (view.Result != null)
            {
                Equal(BattleOutcome.Victory, view.Result.Outcome, "victory expected");
                return view.Result;
            }

            Equal(hero, view.DecisionActorId.Value, "fixture should let designated hero act");
            var before = view.GetActor(enemy).Hp;
            Act(runtime, BattleAbilityIds.Attack, enemy);
            if (expectedDamage.HasValue)
            {
                Equal(Math.Min(before, expectedDamage.Value), before - runtime.ReadSnapshot().GetActor(enemy).Hp,
                    "core damage reads effective attack");
            }
        }

        throw new InvalidOperationException("battle did not finish within bounded scenario");
    }

    /// <summary>
    /// 在首轮攻击之后执行敌方致命能力，取得同一运行时签发的失败战果。
    /// </summary>
    private static BattleResult LoseAfterFirstAttack(RunEncounter encounter)
    {
        var view = Decision(encounter.Runtime);
        Equal(2, view.DecisionActorId.Value, "enemy is ready after first player attack");
        Act(encounter.Runtime, "annihilate", 1);
        var result = encounter.Runtime.ReadSnapshot().Result;
        Require(result != null, "defeat result");
        Equal(BattleOutcome.Defeat, result.Outcome, "defeat expected");
        return result;
    }

    /// <summary>
    /// 等待决策点并经评估、提交入口执行行动，避免测试直接写战斗状态。
    /// </summary>
    private static void Act(BattleRuntime runtime, string abilityId, int target)
    {
        var view = Decision(runtime);
        Require(view.DecisionActorId.HasValue && view.DecisionToken.HasValue, "current decision required");
        var submission = runtime.Submit(BattleActionIntent.UseAbility(
            view.DecisionActorId.Value, view.DecisionToken.Value, abilityId, targetActorId: target));
        Require(submission.Accepted, "ability rejected: " + abilityId + "/" + submission.Message);
    }

    /// <summary>
    /// 有界推进时间轴直到可决策状态，异常结束或无法推进时立即报告场景失败。
    /// </summary>
    private static BattleViewSnapshot Decision(BattleRuntime runtime)
    {
        for (var step = 0; step < 40; step++)
        {
            var view = runtime.ReadSnapshot();
            if (view.Phase != BattlePhase.CanAdvance)
            {
                return view;
            }

            runtime.Advance();
        }

        throw new InvalidOperationException("decision did not arrive");
    }

    /// <summary>
    /// 从最终战果中查找角色，缺失时报告失败，防止使用运行中快照替代回写依据。
    /// </summary>
    private static ActorViewSnapshot ResultActor(BattleResult result, int actorId)
    {
        foreach (var actor in result.Actors)
        {
            if (actor.ActorId == actorId)
            {
                return actor;
            }
        }

        throw new InvalidOperationException("missing result actor");
    }

    /// <summary>
    /// 序列化本场状态、随机消耗、角色和时间轴的测试观察值，用于比较重试隔离性。
    /// </summary>
    private static string Fingerprint(BattleViewSnapshot view)
    {
        var fingerprint = new StringBuilder();
        fingerprint.Append(view.Phase).Append('|').Append(view.At).Append('|').Append(view.StateRevision)
            .Append('|').Append(view.DecisionActorId).Append('|').Append(view.DecisionToken)
            .Append('|').Append(view.RandomState).Append('|').Append(view.RandomIncrement)
            .Append('|').Append(view.RandomWordsConsumed).Append('|').Append(view.RandomContextsReserved);
        foreach (var actor in view.Actors)
        {
            fingerprint.Append('|').Append(actor.ActorId).Append('/').Append(actor.Hp).Append('/').Append(actor.Ep)
                .Append('/').Append(actor.Position).Append('/').Append(actor.ReadyAt).Append('/').Append(actor.Attributes.Attack);
        }

        foreach (var item in view.Timeline)
        {
            fingerprint.Append('|').Append(item.Kind).Append('/').Append(item.ActorId).Append('/').Append(item.At)
                .Append('/').Append(item.CreationSequence).Append('/').Append(item.StatusInstanceId);
        }

        return fingerprint.ToString();
    }

    /// <summary>
    /// 构建具有两个等级的测试遗物，以验证升级替换与稳定来源身份。
    /// </summary>
    private static RunRelicDefinition Relic(string id, BattleAttributeId attribute, int first, int second)
    {
        return new RunRelicDefinition(id, new[]
        {
            new RunRelicLevelDefinition(1, new[] { Flat(attribute, first, id + "/1") }),
            new RunRelicLevelDefinition(2, new[] { Flat(attribute, second, id + "/2") })
        });
    }

    /// <summary>
    /// 创建固定整数加法修饰，隔离局外生命周期测试与复杂属性计算的职责。
    /// </summary>
    private static BattleAttributeModifier Flat(BattleAttributeId attribute, int amount, string id)
    {
        return new BattleAttributeModifier(attribute, BattleModifierOperation.Flat, amount, id, "definition");
    }

    /// <summary>
    /// 断言成长命令被接纳，并在失败时保留实际拒绝原因。
    /// </summary>
    private static void Accepted(RunGrowthResult result)
    {
        Require(result.Accepted, result.Reason);
    }

    /// <summary>
    /// 断言局外状态迁移被接纳，并在失败时保留实际拒绝原因。
    /// </summary>
    private static void Accepted(RunChangeResult result)
    {
        Require(result.Accepted, result.Reason);
    }

    /// <summary>
    /// 断言无效成长命令被拒绝，防止负例意外改变局外状态。
    /// </summary>
    private static void Rejected(RunGrowthResult result)
    {
        Require(!result.Accepted, "growth must reject");
    }

    /// <summary>
    /// 断言无效状态迁移被拒绝，防止旧战斗或外来凭证获得写入资格。
    /// </summary>
    private static void Rejected(RunChangeResult result)
    {
        Require(!result.Accepted, "change must reject");
    }

    /// <summary>
    /// 以场景语义抛出断言失败，让独立测试入口继续执行其他场景。
    /// </summary>
    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>
    /// 使用默认相等比较器检查观察值，并保留预期值与实际值。
    /// </summary>
    private static void Equal<T>(T expected, T actual, string message)
    {
        Require(EqualityComparer<T>.Default.Equals(expected, actual),
            message + ": expected " + expected + ", actual " + actual);
    }

    /// <summary>
    /// 验证快照或结果保留同一对象身份，用于检查无写入、幂等和绑定所有权。
    /// </summary>
    private static void Same(object expected, object actual, string message)
    {
        Require(ReferenceEquals(expected, actual), message);
    }

    /// <summary>
    /// 提供确定性的测试空间，并允许首次落点查询触发同步重入回调。
    /// </summary>
    private sealed class FlatSpace : IBattleSpace
    {
        /// <summary>
        /// 控制落点和路径是否合法，以构造入场准备失败的负例。
        /// </summary>
        private readonly bool walkable;
        /// <summary>
        /// 首次查询前调用并清空的回调，避免重入查询再次触发自身。
        /// </summary>
        private Action beforeQuery;
        public long MapVersion => 1;

        /// <summary>
        /// 固定通行结果和一次性重入回调，每个场景独立持有空间状态。
        /// </summary>
        internal FlatSpace(bool walkable = true, Action beforeQuery = null)
        {
            this.walkable = walkable;
            this.beforeQuery = beforeQuery;
        }

        /// <summary>
        /// 返回直达路径，保持局外契约测试不依赖导航实现。
        /// </summary>
        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
        {
            return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
        }

        /// <summary>
        /// 先解除回调再执行重入，并按本空间设置检查有限落点。
        /// </summary>
        public bool IsPointWalkable(BattlePoint point, double actorRadius)
        {
            var callback = beforeQuery;
            beforeQuery = null;
            callback?.Invoke();
            return walkable && point.IsFinite;
        }

        /// <summary>
        /// 使用固定通行结果检查路径，使失败位置由场景显式控制。
        /// </summary>
        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
        {
            return walkable;
        }

        /// <summary>
        /// 保持视线通畅，避免遮挡规则干扰局外生命周期断言。
        /// </summary>
        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            return true;
        }
    }

    /// <summary>
    /// 为各场景构建独立持久队伍、两场普通遭遇及失败遭遇，避免测试间共享可变状态。
    /// </summary>
    private sealed class Fixture
    {
        internal ActorDefinition Hero { get; }
        internal RunContentCatalog Catalog { get; }
        internal PartyState Party { get; }
        internal RunState Run { get; }

        /// <summary>
        /// 创建局外资源与遗物目录；双成员模式用于验证后续成员校验失败时的原子性。
        /// </summary>
        internal Fixture(bool twoMembers = false, IEnumerable<BattleActorContribution> firstContributions = null)
        {
            Hero = Player(1);
            var members = new List<PartyActorIdentity> { new PartyActorIdentity("hero", Hero) };
            if (twoMembers)
            {
                members.Add(new PartyActorIdentity("companion", Player(3)));
            }

            Party = PartyState.Create(members);
            var health = new RunRelicDefinition("health", new[]
            {
                new RunRelicLevelDefinition(1, new[]
                {
                    Flat(BattleAttributeId.MaxHp, 50, "health/hp/1"),
                    Flat(BattleAttributeId.MaxEp, 5, "health/ep/1")
                }),
                new RunRelicLevelDefinition(2, new[]
                {
                    Flat(BattleAttributeId.MaxHp, 100, "health/hp/2"),
                    Flat(BattleAttributeId.MaxEp, 10, "health/ep/2")
                })
            });
            Catalog = new RunContentCatalog("run-fixture-v1", new[] { Relic("sword", BattleAttributeId.Attack, 10, 15), health },
                new[] { Encounter("first", 1, 2, twoMembers, contributions: firstContributions),
                    Encounter("second", 11, 12, twoMembers),
                    Encounter("failure", 1, 2, twoMembers, failure: true) });
            Run = new RunState("fixture-run", 0x1234UL, Catalog, Party);
        }

        /// <summary>
        /// 创建基础属性固定的玩家定义，使遗物和临时增益只通过有效属性体现。
        /// </summary>
        private static ActorDefinition Player(int actorId)
        {
            return new ActorDefinition(actorId, "hero", BattleTeam.Player, 100, 10, 20, 10,
                0, 0, 100, 4, 5, abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Wait, "temporary-health" });
        }

        /// <summary>
        /// 构建具有真实伤害和临时生命增益的遭遇，并显式绑定持久角色与本场编号。
        /// </summary>
        private static RunEncounterDefinition Encounter(
            string id, int heroId, int enemyId, bool twoMembers, bool failure = false,
            IEnumerable<BattleActorContribution> contributions = null)
        {
            var enemy = new ActorDefinition(enemyId, "enemy", BattleTeam.Enemy, 60, 0, 1, 0,
                0, 0, 100, 4, 5, abilities: new[] { BattleAbilityIds.Attack, "annihilate" });
            var actors = new List<ActorDefinition> { Player(heroId), enemy };
            var initial = new List<ActorInitialState>
            {
                new ActorInitialState(heroId, new BattlePoint(0, 0), 1, 0, 0),
                new ActorInitialState(enemyId, new BattlePoint(2, 0), 60, 0, failure ? 1 : 1000000)
            };
            var bindings = new List<RunPartyActorBinding> { new RunPartyActorBinding("hero", heroId) };
            if (twoMembers)
            {
                actors.Add(Player(heroId + 2));
                initial.Add(new ActorInitialState(heroId + 2, new BattlePoint(0, 3), 1, 0, 1000000));
                bindings.Add(new RunPartyActorBinding("companion", heroId + 2));
            }

            var abilities = new[]
            {
                new BattleAbilityDefinition(BattleAbilityIds.Attack, "attack",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(100), new[] { BattleEffectDefinition.PhysicalDamage() }),
                new BattleAbilityDefinition(BattleAbilityIds.Wait, "wait",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(100), Array.Empty<BattleEffectDefinition>()),
                new BattleAbilityDefinition("temporary-health", "temporary-health",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Self),
                    new BattleTimingDefinition(10), new[]
                    {
                        BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("temporary-health")),
                        BattleEffectDefinition.Heal(40)
                    }),
                new BattleAbilityDefinition("annihilate", "annihilate",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(100), new[] { BattleEffectDefinition.DirectDamage(1000) })
            };
            var buffs = new BattleBuffCatalog(new[]
            {
                new BattleBuffDefinition("temporary-health", modifiers: new[] { Flat(BattleAttributeId.MaxHp, 50, "temporary-health/hp") })
            });
            var definition = new BattleDefinition(actors, "run-fixture-v1", abilities: abilities,
                features: new BattleFeatureSet(buffs, contributions));
            return new RunEncounterDefinition(id,
                new BattleInitialSnapshot(definition, initial, BattleOpening.FixedFixture, heroId), bindings);
        }
    }
}
