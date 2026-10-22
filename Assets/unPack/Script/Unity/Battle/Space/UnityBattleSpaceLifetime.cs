using UnityEngine;

namespace ATFramework.Unity.Battle.Space
{
    /// <summary>Scene unload also releases only the navigation data owned by this space.</summary>
    [ExecuteAlways]
    [AddComponentMenu("")]
    public sealed class UnityBattleSpaceLifetime : MonoBehaviour
    {
        private UnityBattleSpace owner;
        internal void Initialize(UnityBattleSpace value) => owner = value;
        private void OnDestroy()
        {
            var previousOwner = owner;
            owner = null;
            previousOwner?.ReleaseAfterRootDestroyed();
        }
    }
}
