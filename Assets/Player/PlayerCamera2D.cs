using UnityEngine;

public sealed class PlayerCamera2D : MonoBehaviour
{
    [SerializeField, Min(1f)] private float orthographicSize = 4.5f;
    [SerializeField, Min(0f)] private float smoothTime = 0.12f;

    private Camera gameCamera;
    private Vector3 followVelocity;

    private void Start()
    {
        gameCamera = Camera.main;
        if (gameCamera == null)
        {
            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            gameCamera = cameraObject.AddComponent<Camera>();
        }

        gameCamera.orthographic = true;
        gameCamera.orthographicSize = orthographicSize;
        gameCamera.transform.SetPositionAndRotation(TargetPosition(), Quaternion.identity);
    }

    private void LateUpdate()
    {
        if (gameCamera == null)
        {
            return;
        }

        Vector3 target = TargetPosition();
        Vector3 current = gameCamera.transform.position;
        if ((target - current).sqrMagnitude > orthographicSize * orthographicSize)
        {
            followVelocity = Vector3.zero;
            gameCamera.transform.position = target;
            return;
        }

        gameCamera.transform.position = Vector3.SmoothDamp(current, target, ref followVelocity, smoothTime);
    }

    private Vector3 TargetPosition() => transform.position + new Vector3(0f, 0.35f, -10f);
}
