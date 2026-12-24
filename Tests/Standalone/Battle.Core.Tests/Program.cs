using System;
using ATFramework.Battle.Tests;

internal static class Program
{
    private static int Main()
    {
        var failures = 0;
        var scenarios = new Action[]
        {
            BattleCoreScenarios.C01_ConfigurationAndIsolation,
            BattleCoreScenarios.C02_PreviewDoesNotMutate,
            BattleCoreScenarios.C03_AtomicRejectionAndTokens,
            BattleCoreScenarios.C04_AtFormulasAndOrdering,
            BattleCoreScenarios.C05_DelayedFireballFixtures,
            BattleCoreScenarios.C06_DeathAndSameTickCancellation,
            BattleCoreScenarios.C07_BatchesDefenseAndBoundaries,
            BattleCoreScenarios.C08_AiChoiceBudgetsAndFallback,
            BattleCoreScenarios.C09_OldFallbackPlansDoNotFault,
            BattleCoreScenarios.C10_ExplicitAiStrategySurvivesRangeChanges,
            BattleCoreScenarios.C11_ConfiguredRulesAndPreparationBounds,
            BattleCoreScenarios.InternalErrorsFaultAndOrdinarySpaceRejectionsDoNot,
            BattleCoreScenarios.C12_CompleteStandaloneTwoVersusTwo,
            BattleCoreScenarios.C13_DefinitionAbilitiesAndFiniteStatus,
            BattleCoreScenarios.C14_StagedFailuresAndTypedPayloadSchemas,
            BattleCoreScenarios.C15_FrozenCatalogAndPreparationValidation,
            BattleCoreScenarios.C16_TargetRelationsStayConsistentAcrossPreviewAndSubmit,
            BattleCoreScenarios.C17_WorldIsolationAcrossContinuousTransactions,
            BattleCoreScenarios.C18_FailedCompletionPreservesCastAndExistingStatus,
            BattleTimelinePolicyScenarios.P2_RoundSchedule_TwoVersusTwo_SpeedReorder_SignalBuffs_And_OneMore,
            BattleTimelinePolicyScenarios.P2_ModeB_ImmediateContinuous_FactionPhase_And_EndWindow,
            BattleTimelinePolicyScenarios.P2_ModeC_CollectBatch_BlindSelect_TrickRoom_And_FasterKillCancelsSlower
        };
        foreach (var scenario in scenarios)
        {
            try { scenario(); Console.WriteLine("PASS " + scenario.Method.Name); }
            catch (Exception exception) { failures++; Console.Error.WriteLine("FAIL " + scenario.Method.Name + ": " + exception); }
        }
        Console.WriteLine((scenarios.Length - failures) + "/" + scenarios.Length + " scenarios passed; no Unity process or NuGet test package required.");
        return failures == 0 ? 0 : 1;
    }
}
