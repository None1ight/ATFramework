using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting.APIUpdating;

namespace ATFramework.Presentation
{
    /// <summary>跟随逻辑脚底的相机空间深度对焦；运行时只修改 Volume 的实例 Profile。</summary>
    [MovedFrom(true, sourceNamespace: "ATFramework.Presentation", sourceAssembly: "ATFramework.Presentation", sourceClassName: "ExplorationDepthOfField")]
    [DisallowMultipleComponent, DefaultExecutionOrder(ExplorationVisualUpdateOrder.DepthOfFieldFocus)]
    public sealed class ExplorationDepthOfFieldFocus : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private Transform target;
        [SerializeField] private Volume volume;
        private VolumeProfile ownedRuntimeProfile;
        private Volume ownedProfileVolume;

        public void Configure(Camera camera, Transform follow, Volume targetVolume)
        {
            ReleaseOwnedProfile();
            viewCamera = camera;
            target = follow;
            volume = targetVolume;
            RefreshFocus();
        }

        private void LateUpdate() => RefreshFocus();

        public void RefreshFocus()
        {
            if (!viewCamera || !target || !volume || !volume.sharedProfile) return;
            if (Application.isPlaying && !volume.HasInstantiatedProfile())
            {
                ownedRuntimeProfile = volume.profile;
                ownedProfileVolume = volume;
            }
            var profile = Application.isPlaying ? volume.profile : volume.sharedProfile;
            if (!profile.TryGet<DepthOfField>(out var depthOfField)) return;
            // Bokeh 使用线性相机深度。径向距离在屏幕边缘会让焦平面偏离角色。
            depthOfField.focusDistance.Override(Mathf.Max(viewCamera.nearClipPlane,
                Vector3.Dot(target.position - viewCamera.transform.position, viewCamera.transform.forward)));
        }

        private void OnDestroy() => ReleaseOwnedProfile();

        private void ReleaseOwnedProfile()
        {
            if (!ownedRuntimeProfile) return;
            // 只释放本组件创建的副本，不接管外部已分配的 Profile。
            if (ownedProfileVolume && ownedProfileVolume.HasInstantiatedProfile() && ownedProfileVolume.profile == ownedRuntimeProfile)
                ownedProfileVolume.profile = null;
            foreach (var component in ownedRuntimeProfile.components) if (component) Destroy(component);
            Destroy(ownedRuntimeProfile);
            ownedRuntimeProfile = null;
            ownedProfileVolume = null;
        }
    }
}
