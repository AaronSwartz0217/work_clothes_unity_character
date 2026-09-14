using UnityEngine;

namespace DDDDD.Wardrobe
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class DDDDDPlayerController : MonoBehaviour
    {
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int JumpId = Animator.StringToHash("Jump");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");
        static readonly int JumpPlaybackSpeedId = Animator.StringToHash("JumpPlaybackSpeed");

        [SerializeField] float moveSpeed = 3.5f;
        [SerializeField] float sprintMultiplier = 1.7f;
        [SerializeField] float turnSpeed = 720f;
        [SerializeField] float gravity = -20f;
        [SerializeField] float jumpHeight = 1.2f;
        [SerializeField] float jumpAnimationDuration = 1.9f;
        [SerializeField] Transform cameraTransform;

        CharacterController controller;
        Animator animator;
        float verticalVelocity;

        public void Configure(Transform view) => cameraTransform = view;

        void Awake()
        {
            controller = GetComponent<CharacterController>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            RefreshAnimator(gameObject);
        }

        public void RefreshAnimator(GameObject visual)
        {
            animator = visual != null ? visual.GetComponentInChildren<Animator>(true) : null;
        }

        void Update()
        {
            Vector2 input = Vector2.ClampMagnitude(new Vector2(
                Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")), 1f);
            Vector3 forward = cameraTransform != null
                ? Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized
                : Vector3.forward;
            Vector3 right = cameraTransform != null
                ? Vector3.ProjectOnPlane(cameraTransform.right, Vector3.up).normalized
                : Vector3.right;
            Vector3 direction = Vector3.ClampMagnitude(forward * input.y + right * input.x, 1f);

            if (direction.sqrMagnitude > 0.001f)
            {
                Quaternion target = Quaternion.LookRotation(direction);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * Time.deltaTime);
            }

            bool grounded = controller.isGrounded;
            if (grounded && verticalVelocity < 0f) verticalVelocity = -2f;
            if (grounded && Input.GetKeyDown(KeyCode.Space))
            {
                verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
                if (animator != null && animator.runtimeAnimatorController != null)
                {
                    float flightDuration = gravity < -0.001f
                        ? 2f * verticalVelocity / -gravity
                        : jumpAnimationDuration;
                    animator.SetFloat(JumpPlaybackSpeedId,
                        Mathf.Max(0.01f, jumpAnimationDuration / Mathf.Max(0.01f, flightDuration)));
                    animator.SetTrigger(JumpId);
                }
            }
            verticalVelocity += gravity * Time.deltaTime;

            float speed = moveSpeed * (Input.GetKey(KeyCode.LeftShift) ? sprintMultiplier : 1f);
            Vector3 velocity = direction * speed;
            velocity.y = verticalVelocity;
            controller.Move(velocity * Time.deltaTime);

            if (animator == null || animator.runtimeAnimatorController == null) return;
            animator.SetFloat(SpeedId, input.magnitude, 0.1f, Time.deltaTime);
            animator.SetBool(GroundedId, controller.isGrounded);
            animator.SetFloat(VerticalSpeedId, verticalVelocity);
        }
    }
}
