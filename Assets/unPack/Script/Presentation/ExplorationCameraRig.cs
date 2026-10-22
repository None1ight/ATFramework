using UnityEngine;
using UnityEngine.Serialization;

namespace ATFramework.Presentation
{
    /// <summary>固定方向的探索镜头；跟随逻辑脚底，不跟随 Spine 内部动画。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(ExplorationVisualUpdateOrder.CameraFollow)]
    public sealed class ExplorationCameraRig : MonoBehaviour
    {
        [SerializeField] private Transform target;
        private const float MaximumFollowStepSeconds = 0.05f;
        [SerializeField] private ExplorationVisualSettings visualSettings;
        [FormerlySerializedAs("pitch"), SerializeField, Range(15, 50)] private float pitchDegrees = ExplorationVisualSettings.DefaultCameraPitchDegrees;
        [FormerlySerializedAs("verticalFieldOfView"), SerializeField, Range(20, 60)] private float verticalFieldOfViewDegrees = ExplorationVisualSettings.DefaultVerticalFieldOfViewDegrees;
        [FormerlySerializedAs("distance"), SerializeField, Min(4)] private float followDistanceMeters = ExplorationVisualSettings.DefaultFollowDistanceMeters;
        [FormerlySerializedAs("framingOffset"), SerializeField] private Vector3 framingOffsetMeters = ExplorationVisualSettings.DefaultFramingOffsetMeters;
        [FormerlySerializedAs("deadZone"), SerializeField] private Vector2 followDeadZoneMeters = ExplorationVisualSettings.DefaultFollowDeadZoneMeters;
        [FormerlySerializedAs("smoothTime"), SerializeField, Min(0.01f)] private float smoothTimeSeconds = ExplorationVisualSettings.DefaultFollowSmoothTimeSeconds;
        [FormerlySerializedAs("minFocus"), SerializeField] private Vector2 minimumFocusXZ = ExplorationVisualSettings.DefaultMinimumFocusXZ;
        [FormerlySerializedAs("maxFocus"), SerializeField] private Vector2 maximumFocusXZ = ExplorationVisualSettings.DefaultMaximumFocusXZ;
        private Camera viewCamera;
        private Vector3 focus, velocity;
        private bool initialized;
        public Transform Target => target;
        public float Pitch => visualSettings ? visualSettings.CameraPitchDegrees : pitchDegrees;
        private Vector3 FramingOffsetMeters => visualSettings ? visualSettings.FramingOffsetMeters : framingOffsetMeters;
        private Vector2 FollowDeadZoneMeters => visualSettings ? visualSettings.FollowDeadZoneMeters : followDeadZoneMeters;

        public void Configure(Transform follow)
        {
            target = follow;
            SnapToTarget();
        }

        public void Configure(Transform follow, ExplorationVisualSettings settings)
        {
            if (settings) settings.ValidateOrThrow();
            visualSettings = settings;
            Configure(follow);
        }

        private void OnEnable() => initialized = false;
        private void Start()
        {
            if (visualSettings) visualSettings.ValidateOrThrow();
            SnapToTarget();
        }
        private void LateUpdate() => Tick(Time.deltaTime);
        private void OnApplicationFocus(bool focused) { if (!focused) velocity = Vector3.zero; }

        public void SnapToTarget()
        {
            if (!target) return;
            focus = ClampFocus(target.position + FramingOffsetMeters);
            velocity = Vector3.zero;
            initialized = true;
            ApplyPose();
        }

        public void Tick(float deltaTime)
        {
            if (!target || deltaTime <= 0) return;
            if (!initialized) { SnapToTarget(); return; }
            var desired = ClampFocus(target.position + FramingOffsetMeters);
            var followDestination = focus;
            var deadZoneMeters = FollowDeadZoneMeters;
            followDestination.x = desired.x - Mathf.Clamp(desired.x - focus.x, -deadZoneMeters.x, deadZoneMeters.x);
            followDestination.z = desired.z - Mathf.Clamp(desired.z - focus.z, -deadZoneMeters.y, deadZoneMeters.y);
            followDestination.y = desired.y;
            var followSmoothTime = visualSettings ? visualSettings.FollowSmoothTimeSeconds : smoothTimeSeconds;
            focus = Vector3.SmoothDamp(focus, followDestination, ref velocity, followSmoothTime,
                Mathf.Infinity, Mathf.Min(deltaTime, MaximumFollowStepSeconds));
            focus = ClampFocus(focus);
            ApplyPose();
        }

        private Vector3 ClampFocus(Vector3 value)
        {
            var minimum = visualSettings ? visualSettings.MinimumFocusXZ : minimumFocusXZ;
            var maximum = visualSettings ? visualSettings.MaximumFocusXZ : maximumFocusXZ;
            value.x = Mathf.Clamp(value.x, minimum.x, maximum.x);
            value.z = Mathf.Clamp(value.z, minimum.y, maximum.y);
            return value;
        }

        private void ApplyPose()
        {
            if (!viewCamera) viewCamera = GetComponent<Camera>();
            viewCamera.orthographic = false;
            viewCamera.fieldOfView = visualSettings ? visualSettings.VerticalFieldOfViewDegrees : verticalFieldOfViewDegrees;
            transform.rotation = Quaternion.Euler(Pitch, 0, 0);
            var distanceMeters = visualSettings ? visualSettings.FollowDistanceMeters : followDistanceMeters;
            transform.position = focus - transform.forward * distanceMeters;
        }
    }
}
