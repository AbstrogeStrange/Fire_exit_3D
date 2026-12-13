using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed class ExitGameFlow : MonoBehaviour
{
    private sealed class ExitPoint
    {
        public string label;
        public Vector3 position;
        public RawImage mapMarker;
    }

    private static readonly Color PanelColor = HospitalPalette.Panel;
    private static readonly Color AccentColor = HospitalPalette.Amber;
    private static readonly Color PrimaryTextColor = HospitalPalette.PrimaryText;

    [SerializeField] private float exitUseDistance = 2.6f;
    [SerializeField] private float exitPromptDistance = 5.5f;

    private Transform player;
    private MinimapFireSystem fireSystem;
    private Camera minimapCamera;
    private RawImage minimapView;
    private readonly List<ExitPoint> exits = new List<ExitPoint>();
    private Canvas canvas;
    private GameObject promptRoot;
    private TextMeshProUGUI promptText;
    private GameObject gameOverRoot;
    private TextMeshProUGUI gameOverMessage;
    private Button playAgainButton;
    private Texture2D exitDotTexture;
    private bool configured;
    private bool gameOver;
    private ExitPoint nearestExit;

    public int ExitCount => exits.Count;
    public float ExitUseDistance => exitUseDistance;

    public bool TryGetExit(int index, out string label, out Vector3 position)
    {
        if (index >= 0 && index < exits.Count)
        {
            label = exits[index].label;
            position = exits[index].position;
            return true;
        }

        label = string.Empty;
        position = Vector3.zero;
        return false;
    }

    public void Configure(Transform playerTransform, MinimapFireSystem system, Camera mapCamera, RawImage mapView)
    {
        player = playerTransform;
        fireSystem = system;
        minimapCamera = mapCamera;
        minimapView = mapView;
        configured = true;
    }

    private void Start()
    {
        if (!configured)
            return;

        EnsureEventSystem();
        BuildInterface();
        CacheExitDoors();
    }

    private void Update()
    {
        if (!configured || gameOver)
            return;

        UpdateExitMarkers();
        nearestExit = FindNearestExit();
        bool canPrompt = nearestExit != null && FlatDistance(player.position, nearestExit.position) <= exitPromptDistance;
        if (promptRoot != null)
            promptRoot.SetActive(canPrompt);

        Keyboard keyboard = Keyboard.current;
        if (canPrompt && keyboard != null && keyboard.fKey.wasPressedThisFrame &&
            FlatDistance(player.position, nearestExit.position) <= exitUseDistance)
            CompleteEscape();
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current != null)
            return;

        GameObject eventSystem = new GameObject("ExitFlowEventSystem");
        eventSystem.AddComponent<EventSystem>();
        eventSystem.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
    }

    private void BuildInterface()
    {
        GameObject canvasObject = new GameObject("ExitFlowCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        CreateExitPrompt();
        CreateGameOverScreen();
    }

    private void CreateExitPrompt()
    {
        promptRoot = CreateRect("ExitPrompt", canvas.transform);
        RectTransform promptRect = promptRoot.GetComponent<RectTransform>();
        promptRect.anchorMin = promptRect.anchorMax = new Vector2(0.5f, 0f);
        promptRect.pivot = new Vector2(0.5f, 0f);
        promptRect.anchoredPosition = new Vector2(0f, 52f);
        promptRect.sizeDelta = new Vector2(440f, 78f);
        CreateBackground(promptRoot, HospitalPalette.PromptPanel);

        promptText = CreateText("PromptText", promptRoot.transform, 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        SetStretch(promptText.rectTransform, new Vector2(18f, 8f), new Vector2(-18f, -8f));
        promptText.text = "EXIT DOOR\nPress <color=#FFB83F>[ F ]</color> to escape";
        promptRoot.SetActive(false);
    }

    private void CreateGameOverScreen()
    {
        gameOverRoot = CreateRect("GameOverScreen", canvas.transform);
        RectTransform overlayRect = gameOverRoot.GetComponent<RectTransform>();
        SetStretch(overlayRect, Vector2.zero, Vector2.zero);
        CreateBackground(gameOverRoot, HospitalPalette.GameOverPanel);

        GameObject card = CreateRect("GameOverCard", gameOverRoot.transform);
        RectTransform cardRect = card.GetComponent<RectTransform>();
        cardRect.anchorMin = cardRect.anchorMax = new Vector2(0.5f, 0.5f);
        cardRect.pivot = new Vector2(0.5f, 0.5f);
        cardRect.anchoredPosition = Vector2.zero;
        cardRect.sizeDelta = new Vector2(620f, 390f);
        CreateBackground(card, PanelColor);

        TextMeshProUGUI title = CreateText("GameOverTitle", card.transform, 52f, FontStyles.Bold, TextAlignmentOptions.Center);
        title.color = AccentColor;
        SetAnchored(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -62f), new Vector2(540f, 78f));
        title.text = "Exited";

        gameOverMessage = CreateText("GameOverMessage", card.transform, 22f, FontStyles.Normal, TextAlignmentOptions.Center);
        gameOverMessage.color = PrimaryTextColor;
        SetAnchored(gameOverMessage.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 24f), new Vector2(520f, 100f));
        gameOverMessage.text = "You escaped the burning hospital.";

        GameObject buttonObject = CreateRect("PlayAgainButton", card.transform);
        RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
        SetAnchored(buttonRect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 54f), new Vector2(270f, 66f));
        RawImage buttonImage = CreateBackground(buttonObject, AccentColor);
        buttonImage.raycastTarget = true;
        playAgainButton = buttonObject.AddComponent<Button>();
        playAgainButton.targetGraphic = buttonImage;
        ColorBlock colors = playAgainButton.colors;
        colors.normalColor = AccentColor;
        colors.highlightedColor = HospitalPalette.AmberHighlight;
        colors.pressedColor = HospitalPalette.AmberPressed;
        colors.selectedColor = HospitalPalette.AmberSelected;
        colors.fadeDuration = 0.14f;
        playAgainButton.colors = colors;
        playAgainButton.onClick.AddListener(PlayAgain);

        TextMeshProUGUI buttonText = CreateText("PlayAgainText", buttonObject.transform, 22f, FontStyles.Bold, TextAlignmentOptions.Center);
        buttonText.color = HospitalPalette.ButtonText;
        SetStretch(buttonText.rectTransform, Vector2.zero, Vector2.zero);
        buttonText.text = "PLAY AGAIN";

        gameOverRoot.SetActive(false);
    }

    private void CacheExitDoors()
    {
        AddExitDoor("Main Exit", "Main exit door right", new Vector3(-11.01f, 0.02f, 15f));
        AddExitDoor("Northwest Exit", "Open door · interior 1.001", new Vector3(-3.44f, 0.02f, 14.9f));
        AddExitDoor("North Center Exit", "Open door · interior 1.002", new Vector3(3.14f, 0.02f, 14.9f));
        AddExitDoor("East Exit", "Open door · interior 30.001", new Vector3(23.89f, 0.02f, 13.15f));
        AddExitDoor("Southeast Exit", "Open door · west room 1.001", new Vector3(16.13f, 0.02f, -14.74f));
        AddExitDoor("South Exit", "Exterior exit door 3", new Vector3(-15.65f, 0.02f, -15f));
    }

    private void AddExitDoor(string label, string objectName, Vector3 fallbackPosition)
    {
        GameObject door = GameObject.Find(objectName);
        Vector3 position = door != null ? door.transform.position : fallbackPosition;
        ExitPoint exit = new ExitPoint { label = label, position = position };
        exits.Add(exit);

        if (minimapView == null)
            return;

        GameObject marker = CreateRect(label.Replace(" ", "") + "MapMarker", minimapView.transform);
        RectTransform markerRect = marker.GetComponent<RectTransform>();
        markerRect.anchorMin = markerRect.anchorMax = new Vector2(0.5f, 0.5f);
        markerRect.pivot = new Vector2(0.5f, 0.5f);
        markerRect.sizeDelta = new Vector2(9f, 9f);
        exit.mapMarker = CreateBackground(marker, HospitalPalette.ExitRed);
        if (exitDotTexture == null)
            exitDotTexture = CreateExitDotTexture();
        exit.mapMarker.texture = exitDotTexture;
        exit.mapMarker.raycastTarget = false;
    }

    private static Texture2D CreateExitDotTexture()
    {
        const int size = 16;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "ExitMapDot",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };

        Color32[] pixels = new Color32[size * size];
        Vector2 center = new Vector2((size - 1) * 0.5f, (size - 1) * 0.5f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(7.5f - distance + 0.5f) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    private void UpdateExitMarkers()
    {
        if (minimapCamera == null || minimapView == null)
            return;

        Rect rect = minimapView.rectTransform.rect;
        foreach (ExitPoint exit in exits)
        {
            if (exit.mapMarker == null)
                continue;

            Vector3 viewport = minimapCamera.WorldToViewportPoint(exit.position);
            bool visible = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
            exit.mapMarker.gameObject.SetActive(visible);
            if (visible)
                exit.mapMarker.rectTransform.anchoredPosition = new Vector2((viewport.x - 0.5f) * rect.width, (viewport.y - 0.5f) * rect.height);
        }
    }

    private ExitPoint FindNearestExit()
    {
        ExitPoint closest = null;
        float closestDistance = float.PositiveInfinity;
        foreach (ExitPoint exit in exits)
        {
            float distance = FlatDistance(player.position, exit.position);
            if (distance < closestDistance)
            {
                closest = exit;
                closestDistance = distance;
            }
        }

        return closest;
    }

    private void CompleteEscape()
    {
        gameOver = true;
        if (promptRoot != null)
            promptRoot.SetActive(false);
        if (gameOverMessage != null)
            gameOverMessage.text = "You escaped through the " + nearestExit.label.ToLowerInvariant() + ".\nYour run is complete.";

        if (fireSystem != null)
            fireSystem.ResetMapViewForReplay();
        FirstPersonController controller = player != null ? player.GetComponent<FirstPersonController>() : null;
        if (controller != null)
            controller.SetCursorCaptureEnabled(false);
        Time.timeScale = 0f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        gameOverRoot.SetActive(true);
        if (EventSystem.current != null && playAgainButton != null)
            EventSystem.current.SetSelectedGameObject(playAgainButton.gameObject);
    }

    private void PlayAgain()
    {
        if (fireSystem == null || player == null || !fireSystem.TryGetRandomRoomSpawn(out Vector3 spawnPoint))
        {
            if (gameOverMessage != null)
                gameOverMessage.text = "Could not find a clear room. Please try again.";
            return;
        }

        Time.timeScale = 1f;
        fireSystem.ClearFirePatches();
        fireSystem.ResetMapViewForReplay();

        CharacterController characterController = player.GetComponent<CharacterController>();
        if (characterController != null)
            characterController.enabled = false;
        player.position = spawnPoint;
        player.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        if (characterController != null)
            characterController.enabled = true;

        FirstPersonController controller = player.GetComponent<FirstPersonController>();
        if (controller != null)
        {
            controller.ResetAfterTeleport();
            controller.SetCursorCaptureEnabled(true);
        }

        gameOver = false;
        nearestExit = null;
        if (gameOverRoot != null)
            gameOverRoot.SetActive(false);
        if (promptRoot != null)
            promptRoot.SetActive(false);
        if (controller == null)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    private void OnDestroy()
    {
        if (gameOver)
            Time.timeScale = 1f;
        if (exitDotTexture != null)
            Destroy(exitDotTexture);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return new Vector2(a.x - b.x, a.z - b.z).magnitude;
    }

    private static GameObject CreateRect(string objectName, Transform parent)
    {
        GameObject result = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer));
        result.transform.SetParent(parent, false);
        return result;
    }

    private static RawImage CreateBackground(GameObject target, Color color)
    {
        RawImage image = target.AddComponent<RawImage>();
        image.texture = Texture2D.whiteTexture;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TextMeshProUGUI CreateText(string objectName, Transform parent, float fontSize, FontStyles style, TextAlignmentOptions alignment)
    {
        GameObject textObject = CreateRect(objectName, parent);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.font = TMP_Settings.defaultFontAsset;
        text.fontSize = fontSize;
        text.fontStyle = style;
        text.alignment = alignment;
        text.color = PrimaryTextColor;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    private static void SetStretch(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    private static void SetAnchored(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
