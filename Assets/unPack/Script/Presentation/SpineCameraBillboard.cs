using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

namespace ATFramework.Presentation
{
    /// <summary>表现面平行于相机成像面，保持原始比例；逻辑根、脚底与碰撞体独立。</summary>
    [MovedFrom(true, sourceNamespace: "ATFramework.Presentation", sourceAssembly: "ATFramework.Presentation", sourceClassName: "SpineExplorationFacing")]
    [DisallowMultipleComponent, DefaultExecutionOrder(ExplorationVisualUpdateOrder.CharacterBillboard)]
    public sealed class SpineCameraBillboard : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Transform visualPivot;

        public void Configure(Camera camera, Transform pivot)
        {
            viewCamera = camera;
            visualPivot = pivot;
            AlignToCamera();
        }

        private void LateUpdate() => AlignToCamera();

        public void AlignToCamera()
        {
            if (!viewCamera || !visualPivot) return;
            // 使用相机方向而非逐角色 LookAt，避免画面边缘出现不同的面片转角。
            visualPivot.rotation = viewCamera.transform.rotation;
            visualPivot.localScale = Vector3.one;
        }
    }
}
