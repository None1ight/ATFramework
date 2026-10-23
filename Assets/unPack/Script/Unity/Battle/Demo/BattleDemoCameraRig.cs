using UnityEngine;
using ATFramework.Presentation;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Fixed low-angle sample camera. Its focus can expand to the in-place battle party.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Camera)), DefaultExecutionOrder(100)]
    public sealed class BattleDemoCameraRig : MonoBehaviour
    {
        [SerializeField, Range(15, 50)] private float pitch = 22;
        [SerializeField, Range(20, 60)] private float verticalFieldOfView = 25;
        [SerializeField, Min(4)] private float distance = 22.8f;
        [SerializeField] private Vector3 framingOffset = new Vector3(0, 0.65f, 1.1f);
        [SerializeField] private Vector2 deadZone = new Vector2(0.65f, 0.4f);
        [SerializeField, Min(0.01f)] private float smoothTime = 0.22f;
        [SerializeField] private Vector2 minFocus = new Vector2(-8, -4.5f);
        [SerializeField] private Vector2 maxFocus = new Vector2(8, 4.5f);
        [SerializeField] private ExplorationVisualSettings visualSettings;
        private Transform target;
        private Camera viewCamera;
        private Vector3 focus, velocity;
        private bool initialized;

        public float Pitch => visualSettings ? visualSettings.CameraPitchDegrees : pitch;
        public float VerticalFieldOfView => visualSettings ? visualSettings.VerticalFieldOfViewDegrees : verticalFieldOfView;
        public float FollowSmoothTimeSeconds => visualSettings ? visualSettings.FollowSmoothTimeSeconds : smoothTime;
        public float Distance => visualSettings ? visualSettings.FollowDistanceMeters : distance;
        private Vector3 FramingOffset => visualSettings ? visualSettings.FramingOffsetMeters : framingOffset;
        private Vector2 DeadZone => visualSettings ? visualSettings.FollowDeadZoneMeters : deadZone;

        public void SetVisualSettings(ExplorationVisualSettings settings)
        { settings.ValidateOrThrow(); visualSettings = settings; }

        public void Configure(Transform follow)
        {
            target = follow;
            SnapToTarget();
        }

        private void OnEnable() => initialized = false;
        private void Start() => SnapToTarget();
        private void LateUpdate() => Tick(Time.deltaTime);
        private void OnApplicationFocus(bool focused) { if (!focused) velocity = Vector3.zero; }

        public void SnapToTarget()
        {
            if (!target) return;
            focus = ClampFocus(target.position + FramingOffset);
            velocity = Vector3.zero;
            initialized = true;
            ApplyPose();
        }

        public void Tick(float deltaTime)
        {
            if (!target || deltaTime <= 0) return;
            if (!initialized) { SnapToTarget(); return; }
            var desired = ClampFocus(target.position + FramingOffset);
            var outside = focus;
            outside.x = desired.x - Mathf.Clamp(desired.x - focus.x, -DeadZone.x, DeadZone.x);
            outside.z = desired.z - Mathf.Clamp(desired.z - focus.z, -DeadZone.y, DeadZone.y);
            outside.y = desired.y;
            focus = Vector3.SmoothDamp(focus, outside, ref velocity, visualSettings ? visualSettings.FollowSmoothTimeSeconds : smoothTime,
                Mathf.Infinity, Mathf.Min(deltaTime, 0.05f));
            focus = ClampFocus(focus);
            ApplyPose();
        }

        private Vector3 ClampFocus(Vector3 value)
        {
            var minimum = visualSettings ? visualSettings.MinimumFocusXZ : minFocus;
            var maximum = visualSettings ? visualSettings.MaximumFocusXZ : maxFocus;
            value.x = Mathf.Clamp(value.x, minimum.x, maximum.x);
            value.z = Mathf.Clamp(value.z, minimum.y, maximum.y);
            return value;
        }

        private void ApplyPose()
        {
            if (!viewCamera) viewCamera = GetComponent<Camera>();
            viewCamera.orthographic = false;
            viewCamera.fieldOfView = VerticalFieldOfView;
            transform.rotation = Quaternion.Euler(Pitch, 0, 0);
            transform.position = focus - transform.forward * Distance;
        }
    }
}
