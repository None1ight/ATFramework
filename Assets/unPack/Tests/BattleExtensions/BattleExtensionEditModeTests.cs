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
    }
}
