using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Keeps the sample's Spine visual plane parallel to its camera without tilting the logic root.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(110)]
    public sealed class BattleDemoSpineFacing : MonoBehaviour
    {
        private Camera viewCamera;
        private Transform visualPivot;
        public void Configure(Camera camera, Transform pivot) { viewCamera = camera; visualPivot = pivot; Refresh(); }
        private void LateUpdate() => Refresh();
        private void Refresh()
        {
            if (!viewCamera || !visualPivot) return;
            visualPivot.rotation = viewCamera.transform.rotation;
            visualPivot.localScale = Vector3.one;
        }
    }
}
