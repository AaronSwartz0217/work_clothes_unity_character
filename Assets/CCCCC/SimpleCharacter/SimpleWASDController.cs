using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public sealed class SimpleWASDController : MonoBehaviour
{
    [SerializeField] private float moveSpeed = 3.5f;
    [SerializeField] private float turnSpeed = 720f;
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpHeight = 1.2f;
    [SerializeField] private float jumpAnimationDuration = 1.9f;
    [SerializeField] private Transform cameraTransform;

    [Header("Sprint")]
    [SerializeField] private KeyCode sprintKey = KeyCode.LeftShift;
    [SerializeField] private float sprintSpeedMultiplier = 1.7f;

    [Header("Sprint Trail")]
    [SerializeField] private bool enableSprintTrail = true;
    [SerializeField] private Color trailColor = new Color(0.12f, 0.65f, 1f, 0.65f);
    [SerializeField] private float trailLifetime = 0.28f;
    [SerializeField] private float trailWidth = 0.38f;
    [SerializeField] private float trailMinVertexDistance = 0.04f;
    [SerializeField] private Vector3 trailLocalOffset = new Vector3(0f, 0.45f, -0.05f);

    private static readonly int SpeedId = Animator.StringToHash("Speed");
    private static readonly int JumpId = Animator.StringToHash("Jump");
    private static readonly int GroundedId = Animator.StringToHash("Grounded");
    private static readonly int VerticalSpeedId =
        Animator.StringToHash("VerticalSpeed");
    private static readonly int JumpPlaybackSpeedId =
        Animator.StringToHash("JumpPlaybackSpeed");

    private CharacterController characterController;
    private Animator animator;
    private float verticalVelocity;
    private float groundedGraceTimer;
    private float jumpBufferTimer;
    private CollisionFlags lastCollisionFlags;
    private TrailRenderer sprintTrail;
    private Material sprintTrailMaterial;

    private const float GroundedGraceTime = 0.15f;
    private const float JumpBufferTime = 0.2f;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        RefreshCharacterVisual();
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
        if (enableSprintTrail)
            CreateSprintTrail();
    }

    /// <summary>换装替换视觉角色后，重新绑定新角色的 Animator。</summary>
    public void RefreshCharacterVisual()
    {
        animator = GetComponentInChildren<Animator>();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
            jumpBufferTimer = JumpBufferTime;
        else
            jumpBufferTimer = Mathf.Max(
                0f,
                jumpBufferTimer - Time.deltaTime);

        var input = new Vector2(
            Input.GetAxisRaw("Horizontal"),
            Input.GetAxisRaw("Vertical"));
        input = Vector2.ClampMagnitude(input, 1f);

        var forward = cameraTransform != null
            ? Vector3.ProjectOnPlane(
                cameraTransform.forward,
                Vector3.up).normalized
            : Vector3.forward;
        var right = cameraTransform != null
            ? Vector3.ProjectOnPlane(
                cameraTransform.right,
                Vector3.up).normalized
            : Vector3.right;
        var direction = Vector3.ClampMagnitude(
            forward * input.y + right * input.x,
            1f);

        var isSprinting =
            Input.GetKey(sprintKey) &&
            input.sqrMagnitude > 0.01f;

        if (sprintTrail != null)
            sprintTrail.emitting = enableSprintTrail && isSprinting;

        if (direction.sqrMagnitude > 0.001f)
        {
            var targetRotation = Quaternion.LookRotation(direction);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                targetRotation,
                turnSpeed * Time.deltaTime);
        }

        var grounded =
            characterController.isGrounded ||
            (lastCollisionFlags & CollisionFlags.Below) != 0;
        if (grounded)
            groundedGraceTimer = GroundedGraceTime;
        else
            groundedGraceTimer = Mathf.Max(
                0f,
                groundedGraceTimer - Time.deltaTime);

        if (grounded && verticalVelocity < 0f)
            verticalVelocity = -2f;

        if (jumpBufferTimer > 0f && groundedGraceTimer > 0f)
        {
            var launchVelocity = Mathf.Sqrt(
                Mathf.Max(0f, jumpHeight * -2f * gravity));
            verticalVelocity = launchVelocity;
            jumpBufferTimer = 0f;
            groundedGraceTimer = 0f;
            if (animator != null)
            {
                var flightDuration = gravity < -0.001f
                    ? 2f * launchVelocity / -gravity
                    : jumpAnimationDuration;
                animator.SetFloat(
                    JumpPlaybackSpeedId,
                    Mathf.Max(
                        0.01f,
                        jumpAnimationDuration /
                        Mathf.Max(0.01f, flightDuration)));
                animator.SetTrigger(JumpId);
            }
            grounded = false;
        }

        verticalVelocity += gravity * Time.deltaTime;
        var currentMoveSpeed = isSprinting
            ? moveSpeed * sprintSpeedMultiplier
            : moveSpeed;
        var velocity = direction * currentMoveSpeed;
        velocity.y = verticalVelocity;
        lastCollisionFlags =
            characterController.Move(velocity * Time.deltaTime);
        if ((lastCollisionFlags & CollisionFlags.Below) != 0 &&
            verticalVelocity < 0f)
            verticalVelocity = -2f;

        if (animator != null)
        {
            animator.SetFloat(
                SpeedId,
                input.magnitude,
                0.1f,
                Time.deltaTime);
            animator.SetBool(
                GroundedId,
                characterController.isGrounded);
            animator.SetFloat(VerticalSpeedId, verticalVelocity);
        }
    }

    private void CreateSprintTrail()
    {
        var trailObject = new GameObject("Sprint Trail");
        trailObject.transform.SetParent(transform, false);
        trailObject.transform.localPosition = trailLocalOffset;

        sprintTrail = trailObject.AddComponent<TrailRenderer>();
        sprintTrail.time = trailLifetime;
        sprintTrail.minVertexDistance = trailMinVertexDistance;
        sprintTrail.alignment = LineAlignment.View;
        sprintTrail.textureMode = LineTextureMode.Stretch;
        sprintTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sprintTrail.receiveShadows = false;
        sprintTrail.emitting = false;
        sprintTrail.autodestruct = false;
        sprintTrail.numCornerVertices = 2;
        sprintTrail.numCapVertices = 2;

        sprintTrail.widthCurve = new AnimationCurve(
            new Keyframe(0f, trailWidth),
            new Keyframe(0.35f, trailWidth * 0.65f),
            new Keyframe(1f, 0f));

        var transparentColor = trailColor;
        transparentColor.a = 0f;
        sprintTrail.colorGradient = new Gradient
        {
            colorKeys = new[]
            {
                new GradientColorKey(trailColor, 0f),
                new GradientColorKey(trailColor * 0.65f, 1f)
            },
            alphaKeys = new[]
            {
                new GradientAlphaKey(trailColor.a, 0f),
                new GradientAlphaKey(trailColor.a * 0.35f, 0.55f),
                new GradientAlphaKey(transparentColor.a, 1f)
            }
        };

        var trailShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (trailShader == null)
            trailShader = Shader.Find("Sprites/Default");

        if (trailShader != null)
        {
            sprintTrailMaterial = new Material(trailShader)
            {
                name = "Runtime Sprint Trail Material",
                hideFlags = HideFlags.DontSave
            };
            sprintTrail.material = sprintTrailMaterial;
        }
    }

    private void OnDisable()
    {
        if (sprintTrail != null)
        {
            sprintTrail.emitting = false;
            sprintTrail.Clear();
        }
    }

    private void OnDestroy()
    {
        if (sprintTrailMaterial != null)
            Destroy(sprintTrailMaterial);
    }
}
