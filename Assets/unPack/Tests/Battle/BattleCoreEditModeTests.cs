using NUnit.Framework;

namespace ATFramework.Battle.Tests
{
    public sealed class BattleCoreEditModeTests
    {
        [Test] public void C01_ConfigurationAndIsolation() => BattleCoreScenarios.C01_ConfigurationAndIsolation();
        [Test] public void C02_PreviewDoesNotMutate() => BattleCoreScenarios.C02_PreviewDoesNotMutate();
        [Test] public void C03_AtomicRejectionAndTokens() => BattleCoreScenarios.C03_AtomicRejectionAndTokens();
        [Test] public void C04_AtFormulasAndOrdering() => BattleCoreScenarios.C04_AtFormulasAndOrdering();
        [Test] public void C05_DelayedFireballFixtures() => BattleCoreScenarios.C05_DelayedFireballFixtures();
        [Test] public void C06_DeathAndSameTickCancellation() => BattleCoreScenarios.C06_DeathAndSameTickCancellation();
        [Test] public void C07_BatchesDefenseAndBoundaries() => BattleCoreScenarios.C07_BatchesDefenseAndBoundaries();
        [Test] public void C08_AiChoiceBudgetsAndFallback() => BattleCoreScenarios.C08_AiChoiceBudgetsAndFallback();
        [Test] public void C09_OldFallbackPlansDoNotFault() => BattleCoreScenarios.C09_OldFallbackPlansDoNotFault();
        [Test] public void C10_ExplicitAiStrategySurvivesRangeChanges() => BattleCoreScenarios.C10_ExplicitAiStrategySurvivesRangeChanges();
        [Test] public void C11_ConfiguredRulesAndPreparationBounds() => BattleCoreScenarios.C11_ConfiguredRulesAndPreparationBounds();
        [Test] public void InternalErrorsFaultAndOrdinarySpaceRejectionsDoNot() => BattleCoreScenarios.InternalErrorsFaultAndOrdinarySpaceRejectionsDoNot();
        [Test] public void C12_CompleteTwoVersusTwo() => BattleCoreScenarios.C12_CompleteStandaloneTwoVersusTwo();
        [Test] public void C13_DefinitionAbilitiesAndFiniteStatus() => BattleCoreScenarios.C13_DefinitionAbilitiesAndFiniteStatus();
        [Test] public void C14_StagedFailuresAndTypedPayloadSchemas() => BattleCoreScenarios.C14_StagedFailuresAndTypedPayloadSchemas();
        [Test] public void C15_FrozenCatalogAndPreparationValidation() => BattleCoreScenarios.C15_FrozenCatalogAndPreparationValidation();
        [Test] public void C16_TargetRelationsStayConsistentAcrossPreviewAndSubmit() => BattleCoreScenarios.C16_TargetRelationsStayConsistentAcrossPreviewAndSubmit();
        [Test] public void C17_WorldIsolationAcrossContinuousTransactions() => BattleCoreScenarios.C17_WorldIsolationAcrossContinuousTransactions();
        [Test] public void C18_FailedCompletionPreservesCastAndExistingStatus() => BattleCoreScenarios.C18_FailedCompletionPreservesCastAndExistingStatus();
        [Test] public void P2_RoundSchedule_TwoVersusTwo_SpeedReorder_SignalBuffs_And_OneMore() => BattleTimelinePolicyScenarios.P2_RoundSchedule_TwoVersusTwo_SpeedReorder_SignalBuffs_And_OneMore();
        [Test] public void P2_ModeB_ImmediateContinuous_FactionPhase_And_EndWindow() => BattleTimelinePolicyScenarios.P2_ModeB_ImmediateContinuous_FactionPhase_And_EndWindow();
        [Test] public void P2_ModeC_CollectBatch_BlindSelect_TrickRoom_And_FasterKillCancelsSlower() => BattleTimelinePolicyScenarios.P2_ModeC_CollectBatch_BlindSelect_TrickRoom_And_FasterKillCancelsSlower();
    }
}
