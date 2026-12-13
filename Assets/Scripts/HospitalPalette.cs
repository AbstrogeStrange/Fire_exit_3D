using UnityEngine;

/// <summary>Shared colors for the hospital evacuation game.</summary>
public static class HospitalPalette
{
    public static readonly Color Panel = new Color(0.035f, 0.055f, 0.08f, 0.96f);
    public static readonly Color PromptPanel = new Color(0.025f, 0.04f, 0.06f, 0.9f);
    public static readonly Color GameOverPanel = new Color(0.015f, 0.025f, 0.04f, 0.86f);
    public static readonly Color RoutePanel = new Color(0.025f, 0.055f, 0.065f, 0.88f);
    public static readonly Color PrimaryText = new Color(0.94f, 0.96f, 0.99f, 1f);
    public static readonly Color ButtonText = new Color(0.08f, 0.09f, 0.11f, 1f);

    public static readonly Color Amber = new Color(1f, 0.69f, 0.22f, 1f);
    public static readonly Color AmberHighlight = new Color(1f, 0.82f, 0.45f, 1f);
    public static readonly Color AmberPressed = new Color(0.86f, 0.49f, 0.12f, 1f);
    public static readonly Color AmberSelected = new Color(1f, 0.78f, 0.35f, 1f);
    public static readonly Color ExitRed = new Color(0.95f, 0.12f, 0.08f, 1f);

    public static readonly Color RouteStart = new Color(0.18f, 1f, 0.54f, 1f);
    public static readonly Color RouteEnd = new Color(0.53f, 1f, 0.74f, 1f);
    public static readonly Color RouteStatus = new Color(0.68f, 1f, 0.81f, 1f);
    public static readonly Color RouteHazard = new Color(1f, 0.72f, 0.42f, 1f);

    public static readonly Color FireLight = new Color(1f, 0.72f, 0.12f, 1f);
    public static readonly Color FireCore = new Color(1f, 1f, 0.55f, 1f);
    public static readonly Color FireMiddle = new Color(1f, 0.82f, 0.12f, 1f);
    public static readonly Color FireTip = new Color(1f, 0.42f, 0.04f, 1f);
    public static readonly Color Smoke = new Color(0.18f, 0.18f, 0.19f, 1f);
    public static readonly Color SmokeFade = new Color(0.32f, 0.31f, 0.3f, 1f);

    public static readonly Color WallAmbient = new Color(0.58f, 0.64f, 0.69f, 1f);
    public static readonly Color FloorAmbient = new Color(0.42f, 0.47f, 0.54f, 1f);
    public static readonly Color GroundAmbient = new Color(0.17f, 0.2f, 0.25f, 1f);
    public static readonly Color Ceiling = new Color(0.9f, 0.89f, 0.84f, 1f);
    public static readonly Color CeilingLight = new Color(1f, 0.94f, 0.82f, 1f);
}
