using UnityEngine;
using UnityEngine.Rendering;

public sealed class TopDownCameraFollow : MonoBehaviour
{
    [SerializeField] private Transform target;
    [SerializeField] private Vector3 offset = new Vector3(0f, 2f, -3f);
    [SerializeField] private float positionSmooth = 10f;
    [SerializeField] private float lookHeight = 0.2f;
    [SerializeField] private float zoomSpeed = 4f;
    [SerializeField] private float minDistance = 1.5f;
    [SerializeField] private float maxDistance = 12f;

    [Header("First Person")]
    [SerializeField] private KeyCode toggleViewKey = KeyCode.Tab;
    [SerializeField] private bool autoHeightFromCharacterController = true;
    [SerializeField] private float firstPersonHeight = 0.89f;
    [SerializeField] private float mouseSensitivity = 2f;
    [SerializeField] private float minimumPitch = -75f;
    [SerializeField] private float maximumPitch = 80f;
    [SerializeField] private bool lockCursorInFirstPerson = true;
    [SerializeField] private bool hideCharacterBody = true;

    private Vector3 viewDirection;
    private float currentDistance;
    private bool isFirstPerson;
    private float firstPersonYaw;
    private float firstPersonPitch;
    private float effectiveFirstPersonHeight;
    private Renderer[] targetRenderers;
    private ShadowCastingMode[] originalShadowModes;

    private void Awake()
    {
        if (target == null)
        {
            var player = FindObjectOfType<SimpleWASDController>();
            if (player != null)
                target = player.transform;
        }

        ResetZoomFromOffset();
        CacheTargetRenderers();
        ReadFirstPersonAnglesFromCamera();
    }

    private void Update()
    {
        if (Input.GetKeyDown(toggleViewKey))
            SetFirstPerson(!isFirstPerson);

        if (!isFirstPerson)
            return;

        firstPersonYaw += Input.GetAxis("Mouse X") * mouseSensitivity;
        firstPersonPitch -= Input.GetAxis("Mouse Y") * mouseSensitivity;
        firstPersonPitch = Mathf.Clamp(
            firstPersonPitch,
            minimumPitch,
            maximumPitch);
    }

    public void SetTarget(Transform newTarget)
    {
        SetBodyFirstPersonState(false);
        target = newTarget;
        CacheTargetRenderers();
        SetBodyFirstPersonState(isFirstPerson);
        SnapToTarget();
    }

    public void SetViewOffset(Vector3 newOffset)
    {
        offset = newOffset;
        ResetZoomFromOffset();
        SnapToTarget();
    }

    private void LateUpdate()
    {
        if (target == null)
            return;

        if (isFirstPerson)
        {
            UpdateFirstPersonCamera();
            return;
        }

        var zoomInput = 0f;
        if (Input.GetKey(KeyCode.Q))
            zoomInput -= 1f;
        if (Input.GetKey(KeyCode.E))
            zoomInput += 1f;
        currentDistance = Mathf.Clamp(
            currentDistance + zoomInput * zoomSpeed * Time.deltaTime,
            minDistance,
            maxDistance);
        offset = viewDirection * currentDistance;

        var desiredPosition = target.position + offset;
        transform.position = Vector3.Lerp(
            transform.position,
            desiredPosition,
            1f - Mathf.Exp(-positionSmooth * Time.deltaTime));
        transform.LookAt(target.position + Vector3.up * lookHeight);
    }

    private void UpdateFirstPersonCamera()
    {
        var yawRotation = Quaternion.Euler(0f, firstPersonYaw, 0f);
        var viewRotation = Quaternion.Euler(
            firstPersonPitch,
            firstPersonYaw,
            0f);

        transform.SetPositionAndRotation(
            target.position + Vector3.up * effectiveFirstPersonHeight,
            viewRotation);

        // Keep the character facing the same horizontal direction as the camera.
        target.rotation = yawRotation;
    }

    public void SetFirstPerson(bool enabled)
    {
        if (isFirstPerson == enabled)
            return;

        isFirstPerson = enabled;
        if (isFirstPerson)
        {
            ReadFirstPersonAnglesFromCamera();
            SetBodyFirstPersonState(true);
        }
        else
        {
            SetBodyFirstPersonState(false);
            SnapToTarget();
        }

        ApplyCursorState();
    }

    private void ReadFirstPersonAnglesFromCamera()
    {
        firstPersonYaw = transform.eulerAngles.y;
        var pitch = transform.eulerAngles.x;
        if (pitch > 180f)
            pitch -= 360f;
        firstPersonPitch = Mathf.Clamp(
            pitch,
            minimumPitch,
            maximumPitch);
    }

    private void CacheTargetRenderers()
    {
        if (target == null)
        {
            targetRenderers = null;
            originalShadowModes = null;
            return;
        }

        targetRenderers = target.GetComponentsInChildren<Renderer>(true);
        originalShadowModes = new ShadowCastingMode[targetRenderers.Length];
        for (var i = 0; i < targetRenderers.Length; i++)
            originalShadowModes[i] = targetRenderers[i].shadowCastingMode;

        effectiveFirstPersonHeight = firstPersonHeight;
        if (autoHeightFromCharacterController &&
            target.TryGetComponent<CharacterController>(out var controller))
        {
            // Place the camera slightly below the capsule top, close to eye level.
            effectiveFirstPersonHeight =
                controller.center.y + controller.height * 0.42f;
        }
    }

    private void SetBodyFirstPersonState(bool firstPerson)
    {
        if (!hideCharacterBody || targetRenderers == null)
            return;

        for (var i = 0; i < targetRenderers.Length; i++)
        {
            if (targetRenderers[i] == null)
                continue;

            targetRenderers[i].shadowCastingMode = firstPerson
                ? ShadowCastingMode.ShadowsOnly
                : originalShadowModes[i];
        }
    }

    private void ApplyCursorState()
    {
        var shouldLock = isFirstPerson && lockCursorInFirstPerson;
        Cursor.lockState = shouldLock
            ? CursorLockMode.Locked
            : CursorLockMode.None;
        Cursor.visible = !shouldLock;
    }

    private void OnDisable()
    {
        SetBodyFirstPersonState(false);
        isFirstPerson = false;
        ApplyCursorState();
    }

    private void ResetZoomFromOffset()
    {
        currentDistance = Mathf.Clamp(
            offset.magnitude,
            minDistance,
            maxDistance);
        viewDirection = offset.sqrMagnitude > 0.0001f
            ? offset.normalized
            : new Vector3(0f, 2f, -3f).normalized;
        offset = viewDirection * currentDistance;
    }

    private void SnapToTarget()
    {
        if (target == null)
            return;
        transform.position = target.position + offset;
        transform.LookAt(target.position + Vector3.up * lookHeight);
    }
}
