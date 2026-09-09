using UnityEngine;

namespace DDDDD.Wardrobe
{
    public sealed class DDDDDTopDownCameraFollow : MonoBehaviour
    {
        [SerializeField] Transform target;
        [SerializeField] Vector3 offset = new Vector3(0f, 1.8f, -2.6f);
        [SerializeField] float lookHeight = 0.75f;
        [SerializeField] float smooth = 10f;
        [SerializeField] float zoomSpeed = 4f;
        [SerializeField] float minDistance = 2f;
        [SerializeField] float maxDistance = 10f;

        Vector3 viewDirection;
        float distance;

        public void Configure(Transform value)
        {
            target = value;
            ResetView();
            Snap();
        }

        void Awake() => ResetView();

        void ResetView()
        {
            distance = Mathf.Clamp(offset.magnitude, minDistance, maxDistance);
            viewDirection = offset.sqrMagnitude > 0.0001f
                ? offset.normalized
                : new Vector3(0f, 1.8f, -2.6f).normalized;
        }

        void LateUpdate()
        {
            if (target == null) return;
            float zoom = 0f;
            if (Input.GetKey(KeyCode.Q)) zoom -= 1f;
            if (Input.GetKey(KeyCode.E)) zoom += 1f;
            distance = Mathf.Clamp(distance + zoom * zoomSpeed * Time.deltaTime, minDistance, maxDistance);
            Vector3 desired = target.position + viewDirection * distance;
            transform.position = Vector3.Lerp(transform.position, desired,
                1f - Mathf.Exp(-smooth * Time.deltaTime));
            transform.LookAt(target.position + Vector3.up * lookHeight);
        }

        void Snap()
        {
            if (target == null) return;
            transform.position = target.position + viewDirection * distance;
            transform.LookAt(target.position + Vector3.up * lookHeight);
        }
    }
}
