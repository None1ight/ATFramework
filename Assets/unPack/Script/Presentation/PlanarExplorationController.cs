using UnityEngine;
using UnityEngine.InputSystem;

namespace ATFramework.Presentation
{
    /// <summary>3C 试走入口。仅平面移动、避障与动作；不处理遇敌和战斗规则。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(CharacterController))]
    public sealed class PlanarExplorationController : MonoBehaviour
    {
        [SerializeField] private Camera viewCamera;
        [SerializeField] private SpineCharacterView character;
        [SerializeField, Min(0)] private float walkSpeed = 2.5f;
        [SerializeField, Min(0)] private float runSpeed = 4;
        [SerializeField] private Vector2 minPosition = new Vector2(-11.55f, -7.55f);
        [SerializeField] private Vector2 maxPosition = new Vector2(11.55f, 7.55f);
        [SerializeField] private bool acceptKeyboardInput = true;
        private CharacterController body;
        private CharacterMotion currentMotion = CharacterMotion.Idle;
        private bool focused = true;
        public Vector3 LastMovement { get; private set; }
        public bool AcceptKeyboardInput { get => acceptKeyboardInput; set => acceptKeyboardInput = value; }

        public void Configure(Camera camera, SpineCharacterView view)
        {
            viewCamera = camera;
            character = view;
            body = GetComponent<CharacterController>();
        }

        private void Update()
        {
            if (!acceptKeyboardInput) return;
            var keys = Keyboard.current;
            if (!focused || keys == null) { UpdateMotion(Vector3.zero, false); return; }
            var input = new Vector2((keys.dKey.isPressed ? 1 : 0) - (keys.aKey.isPressed ? 1 : 0),
                (keys.wKey.isPressed ? 1 : 0) - (keys.sKey.isPressed ? 1 : 0));
            Move(input, keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed, Time.deltaTime);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            focused = hasFocus;
            if (!hasFocus) { LastMovement = Vector3.zero; UpdateMotion(Vector3.zero, false); }
        }

        public static Vector3 GroundDirection(Camera camera, Vector2 input)
        {
            if (!camera) return Vector3.zero;
            var right = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
            var forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
            return right * Vector2.ClampMagnitude(input, 1).x + forward * Vector2.ClampMagnitude(input, 1).y;
        }

        public void Move(Vector2 input, bool running, float deltaTime)
        {
            if (!body) body = GetComponent<CharacterController>();
            if (!body.enabled || !viewCamera || deltaTime <= 0) return;
            var direction = GroundDirection(viewCamera, input);
            var dt = Mathf.Min(deltaTime, 0.05f);
            var desired = transform.position + direction * ((running ? runSpeed : walkSpeed) * dt);
            desired.x = Mathf.Clamp(desired.x, minPosition.x, maxPosition.x);
            desired.z = Mathf.Clamp(desired.z, minPosition.y, maxPosition.y);
            var before = transform.position;
            // Move 不自动处理重力，给恒定贴地速度；逻辑根保持竖直。
            body.Move(new Vector3(desired.x - before.x, -2 * dt, desired.z - before.z));
            LastMovement = Vector3.ProjectOnPlane(transform.position - before, Vector3.up);
            UpdateMotion(LastMovement, running);
        }

        private void UpdateMotion(Vector3 movement, bool running)
        {
            if (!character) return;
            var horizontal = viewCamera ? Vector3.Dot(movement, viewCamera.transform.right) : 0;
            if (Mathf.Abs(horizontal) > 0.0001f) character.SetFacing(horizontal < 0);
            var next = movement.sqrMagnitude < 0.000001f ? CharacterMotion.Idle :
                running ? CharacterMotion.Run : CharacterMotion.Walk;
            if (next == currentMotion) return;
            character.Play(next);
            currentMotion = next;
        }
    }
}
