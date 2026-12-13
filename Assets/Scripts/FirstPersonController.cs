using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public sealed class FirstPersonController : MonoBehaviour
{
    [SerializeField] private Transform cameraPivot;
    [SerializeField] private float moveSpeed = 4.5f;
    [SerializeField] private float mouseSensitivity = 0.08f;
    [SerializeField] private float gravity = -20f;

    private CharacterController characterController;
    private float pitch;
    private float verticalVelocity;
    private bool cursorCaptureEnabled = true;

    private void Awake()
    {
        characterController = GetComponent<CharacterController>();
        if (cameraPivot == null)
        {
            Camera childCamera = GetComponentInChildren<Camera>();
            if (childCamera != null)
                cameraPivot = childCamera.transform;
        }

        LockCursor();
    }

    private void Update()
    {
        if (!cursorCaptureEnabled || Time.timeScale <= 0f)
            return;

        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        if (keyboard.escapeKey.wasPressedThisFrame)
        {
            UnlockCursor();
            return;
        }

        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
        {
            GameObject minimapObject = GameObject.Find("MinimapView");
            RectTransform minimapRect = minimapObject != null ? minimapObject.GetComponent<RectTransform>() : null;
            bool clickedMinimap = minimapRect != null && RectTransformUtility.RectangleContainsScreenPoint(
                minimapRect, mouse.position.ReadValue(), null);
            if (!clickedMinimap)
                LockCursor();
        }

        if (mouse != null && cameraPivot != null && Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 look = mouse.delta.ReadValue();
            transform.Rotate(Vector3.up, look.x * mouseSensitivity, Space.World);
            pitch = Mathf.Clamp(pitch - look.y * mouseSensitivity, -85f, 85f);
            cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        Vector2 input = Vector2.zero;
        if (keyboard.aKey.isPressed) input.x -= 1f;
        if (keyboard.dKey.isPressed) input.x += 1f;
        if (keyboard.sKey.isPressed) input.y -= 1f;
        if (keyboard.wKey.isPressed) input.y += 1f;
        if (Cursor.lockState != CursorLockMode.Locked)
            input = Vector2.zero;
        input = Vector2.ClampMagnitude(input, 1f);

        Vector3 horizontal = (transform.right * input.x + transform.forward * input.y) * moveSpeed;
        if (characterController.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;

        Vector3 velocity = horizontal;
        velocity.y = verticalVelocity;
        characterController.Move(velocity * Time.deltaTime);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus && cursorCaptureEnabled && Time.timeScale > 0f)
            LockCursor();
    }

    public void SetCursorCaptureEnabled(bool enabled)
    {
        cursorCaptureEnabled = enabled;
        if (enabled)
            LockCursor();
        else
            UnlockCursor();
    }

    public void ResetAfterTeleport()
    {
        verticalVelocity = 0f;
        pitch = 0f;
        if (cameraPivot != null)
            cameraPivot.localRotation = Quaternion.identity;
    }

    private void OnDisable()
    {
        UnlockCursor();
    }

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }
}
