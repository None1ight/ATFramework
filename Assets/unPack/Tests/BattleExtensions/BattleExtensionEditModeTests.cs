using NUnit.Framework;

namespace ATFramework.Tests.BattleExtensions
{
    public sealed class BattleExtensionEditModeTests
    {
        [Test] public void RegisteredDamageAndHeal() => BattleExtensionScenarios.RegisteredDamageAndHeal();
        [Test] public void PeriodicStatusHasFiniteLifetime() => BattleExtensionScenarios.PeriodicStatusHasFiniteLifetime();
        [Test] public void ExternalHandlerUsesControlledMutation() => BattleExtensionScenarios.ExternalHandlerUsesControlledMutation();
        [Test] public void FaultDoesNotPublishPartialEffects() => BattleExtensionScenarios.FaultDoesNotPublishPartialEffects();
        [Test] public void ContentAndGrantsAreFrozen() => BattleExtensionScenarios.ContentAndGrantsAreFrozen();
        [Test] public void BadCatalogsFailBeforePlay() => BattleExtensionScenarios.BadCatalogsFailBeforePlay();
        [Test] public void DelayedPluginFaultKeepsStateAtomic() => BattleExtensionScenarios.DelayedPluginFaultKeepsStateAtomic();
        [Test] public void TypedProcessorUsesExternalAssembly() => BattleExtensionScenarios.TypedProcessorUsesExternalAssembly();
        [Test] public void TypedRegistrationsRejectMissingAndDuplicate() => BattleExtensionScenarios.TypedRegistrationsRejectMissingAndDuplicate();
        [Test] public void TypedSpecMismatchFailsBeforeSpace() => BattleExtensionScenarios.TypedSpecMismatchFailsBeforeSpace();
        [Test] public void TypedBatchKeepsSnapshotAndDeathOrder() => BattleExtensionScenarios.TypedBatchKeepsSnapshotAndDeathOrder();
        [Test] public void LegacyHandlerCanOverrideProjectedBuiltIn() => BattleExtensionScenarios.LegacyHandlerCanOverrideProjectedBuiltIn();
        [Test] public void HostParameterizedEffectsAndValidation() => BattleExtensionScenarios.HostParameterizedEffectsAndValidation();
        [Test] public void OrderedPostPipeline() => BattlePostProcessorScenarios.OrderedPipelineKeepsReadOnlyInputsAndPreviewParity();
        [Test] public void PostContextCriticalOrder() => BattlePostProcessorScenarios.PostProcessingPrecedesContextAndCriticalWithoutChangingRandomStream();
        [Test] public void BuffKeyPostDispatch() => BattlePostProcessorScenarios.ExistingBuffKeySelectsOnlyMatchingConfiguration();
        [Test] public void CustomAndLegacyPostPipeline() => BattlePostProcessorScenarios.CustomTypedAndLegacyProcessorsUsePostPipeline();
        [Test] public void PostPreparationValidation() => BattlePostProcessorScenarios.InvalidRegistrationsAndConfigurationFailBeforeSpace();
        [Test] public void PostStageValidationAndRollback() => BattlePostProcessorScenarios.EveryStageRejectsInvalidResultsAtomically();
        [Test] public void PostWaveOutcomeLimit() => BattlePostProcessorScenarios.WholeWaveOutcomeLimitCannotBeBypassed();
        [Test] public void BuffAndStatusPostPipeline() => BattlePostProcessorScenarios.BuffLifecycleAndLegacyStatusSharePipeline();
        [Test] public void ReactionPostPipeline() => BattlePostProcessorScenarios.EventAmountReactionSharesPipelineAndAttribution();
        [Test] public void PostTickFaultRollback() => BattlePostProcessorScenarios.DelayedPostProcessorFaultRollsBackTick();
        [Test] public void PostCancelledOutcome() => BattlePostProcessorScenarios.CancelledOutcomeDoesNotCreateFacts();
    }
}
