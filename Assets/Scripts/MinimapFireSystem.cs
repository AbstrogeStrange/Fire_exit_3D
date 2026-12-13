using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed class MinimapFireSystem : MonoBehaviour
{
    [SerializeField] private RawImage minimapView;
    [SerializeField] private Camera minimapCamera;
    [SerializeField] private Sprite fireMarkerSprite;
    [SerializeField] private Material particleMaterial;
    [SerializeField] private Material flameMaterial;
    [SerializeField] private Material smokeMaterial;
    [SerializeField] private int maxFirePatches = 18;
    [SerializeField] private float spreadInterval = 7f;
    [SerializeField] private float spreadStep = 4.2f;

    private readonly List<FireRecord> fires = new List<FireRecord>();
    private readonly HashSet<Collider> wallColliders = new HashSet<Collider>();
    private readonly HashSet<Collider> floorColliders = new HashSet<Collider>();
    private RectTransform minimapFrame;
    private RectTransform playerMarkerRect;
    private Transform playerTransform;
    private RenderTexture smallMapTexture;
    private RenderTexture fullMapTexture;
    private bool fullMapOpen;
    private int fireNavigationRevision;

    private enum FireParticleKind
    {
        Flame,
        Smoke,
        Ember
    }

    public Sprite FireMarkerSprite => fireMarkerSprite;
    public int FireCount => fires.Count;
    public int FireNavigationRevision => fireNavigationRevision;

    private static readonly Vector3[] SpreadDirections =
    {
        Vector3.forward, Vector3.back, Vector3.right, Vector3.left,
        (Vector3.forward + Vector3.right).normalized,
        (Vector3.forward + Vector3.left).normalized,
        (Vector3.back + Vector3.right).normalized,
        (Vector3.back + Vector3.left).normalized
    };

    private sealed class FireRecord
    {
        public GameObject root;
        public ParticleSystem flames;
        public ParticleSystem smoke;
        public ParticleSystem embers;
        public NavMeshObstacle navigationObstacle;
        public Light glow;
        public RectTransform markerRect;
        public float startedAt;
        public float nextSpreadAt;
        public float obstacleRadius;
        public float flickerSeed;
    }

    public void Configure(RawImage view, Camera camera, Sprite markerSprite)
    {
        minimapView = view;
        minimapCamera = camera;
        fireMarkerSprite = markerSprite;
    }

    public void ConfigureParticleMaterial(Material material)
    {
        particleMaterial = material;
    }

    private void Awake()
    {
        if (minimapView == null)
        {
            GameObject view = GameObject.Find("MinimapView");
            if (view != null)
                minimapView = view.GetComponent<RawImage>();
        }

        if (minimapCamera == null)
        {
            GameObject player = GameObject.Find("Player");
            Transform cameraTransform = player != null ? player.transform.Find("MinimapCamera") : null;
            if (cameraTransform != null)
                minimapCamera = cameraTransform.GetComponent<Camera>();
        }

        if (minimapCamera != null)
        {
            // Keep fixture meshes and ceiling hardware out of both the mini and full map.
            minimapCamera.cullingMask &= ~(1 << 2);
        }

        GameObject ceilingRig = GameObject.Find("Hospital Lighting and Ceiling");
        if (ceilingRig != null)
        {
            Light[] ceilingLights = ceilingRig.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < ceilingLights.Length; i++)
                ceilingLights[i].enabled = false;
        }

        GameObject frameObject = GameObject.Find("MinimapFrame");
        minimapFrame = frameObject != null ? frameObject.GetComponent<RectTransform>() : null;
        GameObject playerObject = GameObject.Find("Player");
        playerTransform = playerObject != null ? playerObject.transform : null;
        GameObject playerMarker = GameObject.Find("PlayerMarker");
        playerMarkerRect = playerMarker != null ? playerMarker.GetComponent<RectTransform>() : null;
        smallMapTexture = minimapCamera != null ? minimapCamera.targetTexture : null;

        CacheEnvironmentColliders();

        ExitGameFlow exitFlow = GetComponent<ExitGameFlow>();
        if (exitFlow == null)
            exitFlow = gameObject.AddComponent<ExitGameFlow>();
        exitFlow.Configure(playerTransform, this, minimapCamera, minimapView);

        SafeRouteGuide routeGuide = GetComponent<SafeRouteGuide>();
        if (routeGuide == null)
            routeGuide = gameObject.AddComponent<SafeRouteGuide>();
        routeGuide.Configure(playerTransform, minimapCamera, minimapView, exitFlow);
    }

    public void ResetMapViewForReplay()
    {
        if (fullMapOpen)
            ToggleFullMap();
    }

    public void ClearFirePatches()
    {
        foreach (FireRecord fire in fires)
        {
            if (fire.markerRect != null)
                Destroy(fire.markerRect.gameObject);
            if (fire.root != null)
                Destroy(fire.root);
        }

        fires.Clear();
        fireNavigationRevision++;
    }

    public bool TryGetRandomRoomSpawn(out Vector3 spawnPoint)
    {
        spawnPoint = Vector3.zero;
        if (floorColliders.Count == 0)
            CacheEnvironmentColliders();
        if (floorColliders.Count == 0)
            return false;

        bool hasBounds = false;
        Bounds roomBounds = default;
        foreach (Collider floor in floorColliders)
        {
            if (floor == null)
                continue;

            if (!hasBounds)
            {
                roomBounds = floor.bounds;
                hasBounds = true;
            }
            else
            {
                roomBounds.Encapsulate(floor.bounds);
            }
        }

        if (!hasBounds)
            return false;

        for (int attempt = 0; attempt < 600; attempt++)
        {
            float x = Random.Range(roomBounds.min.x + 0.45f, roomBounds.max.x - 0.45f);
            float z = Random.Range(roomBounds.min.z + 0.45f, roomBounds.max.z - 0.45f);
            if (Mathf.Abs(z - roomBounds.center.z) < roomBounds.extents.z * 0.32f)
                continue;

            if (!TryFindFloor(x, z, out Vector3 candidate) || IsBlockedByWall(candidate) || IsNearExistingFire(candidate))
                continue;

            Collider[] overlaps = Physics.OverlapCapsule(
                candidate + Vector3.up * 0.25f,
                candidate + Vector3.up * 1.45f,
                0.32f,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            bool blocked = false;
            foreach (Collider overlap in overlaps)
            {
                if (overlap == null || floorColliders.Contains(overlap) ||
                    (playerTransform != null && overlap.transform.IsChildOf(playerTransform)))
                    continue;

                blocked = true;
                break;
            }

            if (blocked)
                continue;

            if (playerTransform != null &&
                (new Vector2(playerTransform.position.x - candidate.x, playerTransform.position.z - candidate.z).sqrMagnitude < 36f))
                continue;

            spawnPoint = candidate + Vector3.up * 0.03f;
            return true;
        }

        return false;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.mKey.wasPressedThisFrame)
            ToggleFullMap();

        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && minimapView != null)
        {
            Vector2 screenPosition = mouse.position.ReadValue();
            if (RectTransformUtility.RectangleContainsScreenPoint(minimapView.rectTransform, screenPosition, null))
                TryPlaceFireAtScreenPoint(screenPosition);
        }

        for (int i = 0; i < fires.Count; i++)
        {
            FireRecord fire = fires[i];
            if (fire.root == null)
                continue;

            float age = Time.time - fire.startedAt;
            float growth = Mathf.Min(0.28f + age * 0.065f, 1.45f);

            float safeRadius = 1.3f + growth;
            if (fire.navigationObstacle != null && Mathf.Abs(safeRadius - fire.obstacleRadius) >= 0.12f)
            {
                fire.navigationObstacle.radius = safeRadius;
                fire.obstacleRadius = safeRadius;
                fireNavigationRevision++;
            }

            ParticleSystem.ShapeModule flameShape = fire.flames.shape;
            flameShape.radius = 0.2f + growth * 0.52f;
            ParticleSystem.EmissionModule flameEmission = fire.flames.emission;
            flameEmission.rateOverTime = 16f + Mathf.Min(age * 1.25f, 18f);

            ParticleSystem.ShapeModule smokeShape = fire.smoke.shape;
            smokeShape.radius = 0.16f + growth * 0.42f;
            ParticleSystem.EmissionModule smokeEmission = fire.smoke.emission;
            smokeEmission.rateOverTime = 5f + Mathf.Min(age * 0.5f, 4f);

            ParticleSystem.ShapeModule emberShape = fire.embers.shape;
            emberShape.radius = 0.18f + growth * 0.25f;
            ParticleSystem.EmissionModule emberEmission = fire.embers.emission;
            emberEmission.rateOverTime = 1.2f + Mathf.Min(age * 0.12f, 1.8f);

            if (fire.glow != null)
            {
                float flicker = Mathf.PerlinNoise(age * 7.5f, fire.flickerSeed);
                fire.glow.intensity = 0.06f + flicker * 0.1f;
                fire.glow.range = 1.25f + growth * 0.35f;
            }

            UpdateMapMarker(fire);

            if (Time.time >= fire.nextSpreadAt && fires.Count < maxFirePatches)
            {
                fire.nextSpreadAt = Time.time + spreadInterval;
                TrySpread(fire);
            }
        }

        UpdatePlayerMapMarker();
    }

    private void TryPlaceFireAtScreenPoint(Vector2 screenPosition)
    {
        if (minimapView == null || minimapCamera == null || fires.Count >= maxFirePatches)
            return;

        RectTransform mapRect = minimapView.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                mapRect, screenPosition, null, out Vector2 localPoint))
            return;

        Rect rect = mapRect.rect;
        float u = Mathf.InverseLerp(rect.xMin, rect.xMax, localPoint.x);
        float v = Mathf.InverseLerp(rect.yMin, rect.yMax, localPoint.y);
        Ray ray = minimapCamera.ViewportPointToRay(new Vector3(u, v, 0f));
        Plane floorPlane = new Plane(Vector3.up, Vector3.zero);
        if (!floorPlane.Raycast(ray, out float distance))
            return;

        Vector3 selectedPoint = ray.GetPoint(distance);
        if (TryFindFloor(selectedPoint.x, selectedPoint.z, out Vector3 floorPoint) && !IsBlockedByWall(floorPoint))
            SpawnFire(floorPoint);
    }

    private void CacheEnvironmentColliders()
    {
        GameObject environment = GameObject.Find("Environment");
        if (environment == null)
            return;

        foreach (Renderer renderer in environment.GetComponentsInChildren<Renderer>(true))
        {
            bool isFloor = false;
            bool isWall = false;
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material == null)
                    continue;

                string materialName = material.name;
                isFloor |= materialName.Contains("Hospital Floor") ||
                           materialName.Contains("Hospital vinyl") ||
                           materialName.Contains("Hospital_Floor_Reference") ||
                           renderer.name.StartsWith("Floor finish");
                isWall |= materialName.Contains("Hospital Wall") ||
                          materialName.Contains("Hospital wall") ||
                          materialName.Contains("Hospital_Wall_Textured") ||
                          renderer.name.StartsWith("Partition wall") ||
                          renderer.name.StartsWith("Exterior wall segment");
            }

            Collider collider = renderer.GetComponent<Collider>();
            if (collider == null)
                continue;

            if (isFloor)
                floorColliders.Add(collider);
            if (isWall)
                wallColliders.Add(collider);
        }
    }

    private bool TryFindFloor(float x, float z, out Vector3 point)
    {
        point = Vector3.zero;
        if (floorColliders.Count == 0)
            return false;

        RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, 12f, z), Vector3.down, 24f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearest = float.PositiveInfinity;
        bool found = false;
        foreach (RaycastHit hit in hits)
        {
            if (!floorColliders.Contains(hit.collider) || hit.distance >= nearest)
                continue;

            nearest = hit.distance;
            point = hit.point;
            found = true;
        }

        return found;
    }

    private bool IsBlockedByWall(Vector3 point)
    {
        if (wallColliders.Count == 0)
            return false;

        Collider[] overlaps = Physics.OverlapCapsule(
            point + Vector3.up * 0.2f,
            point + Vector3.up * 1.45f,
            0.18f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        foreach (Collider overlap in overlaps)
        {
            if (wallColliders.Contains(overlap))
                return true;
        }

        return false;
    }

    private bool HasWallBetween(Vector3 from, Vector3 to)
    {
        Vector3 start = from + Vector3.up * 0.65f;
        Vector3 end = to + Vector3.up * 0.65f;
        Vector3 delta = end - start;
        if (delta.sqrMagnitude < 0.001f)
            return false;

        RaycastHit[] hits = Physics.RaycastAll(start, delta.normalized, delta.magnitude,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (RaycastHit hit in hits)
        {
            if (wallColliders.Contains(hit.collider))
                return true;
        }

        return false;
    }

    private bool IsNearExistingFire(Vector3 point)
    {
        foreach (FireRecord fire in fires)
        {
            if (fire.root != null && (fire.root.transform.position - point).sqrMagnitude < 9f)
                return true;
        }

        return false;
    }

    private void TrySpread(FireRecord source)
    {
        int[] order = { 0, 1, 2, 3, 4, 5, 6, 7 };
        for (int i = order.Length - 1; i > 0; i--)
        {
            int swap = Random.Range(0, i + 1);
            int value = order[i];
            order[i] = order[swap];
            order[swap] = value;
        }

        Vector3 sourcePoint = source.root.transform.position;
        foreach (int index in order)
        {
            Vector3 candidate = sourcePoint + SpreadDirections[index] * spreadStep;
            if (!TryFindFloor(candidate.x, candidate.z, out Vector3 floorPoint) ||
                IsBlockedByWall(floorPoint) ||
                HasWallBetween(sourcePoint, floorPoint) ||
                IsNearExistingFire(floorPoint))
                continue;

            SpawnFire(floorPoint);
            return;
        }
    }

    private void SpawnFire(Vector3 floorPoint)
    {
        GameObject root = new GameObject("FirePatch_" + (fires.Count + 1));
        root.transform.position = floorPoint + Vector3.up * 0.04f;

        ParticleSystem flames = CreateParticleSystem(root.transform, "Flames", FireParticleKind.Flame);
        ParticleSystem smoke = CreateParticleSystem(root.transform, "Smoke", FireParticleKind.Smoke);
        ParticleSystem embers = CreateParticleSystem(root.transform, "Embers", FireParticleKind.Ember);

        NavMeshObstacle navigationObstacle = root.AddComponent<NavMeshObstacle>();
        navigationObstacle.shape = NavMeshObstacleShape.Capsule;
        navigationObstacle.center = Vector3.up * 0.9f;
        navigationObstacle.height = 1.8f;
        navigationObstacle.radius = 1.6f;
        navigationObstacle.carving = true;
        navigationObstacle.carveOnlyStationary = false;

        GameObject lightObject = new GameObject("FireGlow");
        lightObject.transform.SetParent(root.transform, false);
        lightObject.transform.localPosition = Vector3.up * 0.45f;
        Light glow = lightObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = HospitalPalette.FireLight;
        glow.intensity = 0.1f;
        glow.range = 1.4f;
        glow.shadows = LightShadows.None;

        RectTransform markerRect = CreateMapMarker();
        FireRecord record = new FireRecord
        {
            root = root,
            flames = flames,
            smoke = smoke,
            embers = embers,
            navigationObstacle = navigationObstacle,
            glow = glow,
            markerRect = markerRect,
            startedAt = Time.time,
            nextSpreadAt = Time.time + spreadInterval,
            obstacleRadius = navigationObstacle.radius,
            flickerSeed = Random.value * 100f
        };
        fires.Add(record);
        fireNavigationRevision++;
        UpdateMapMarker(record);
    }

    private ParticleSystem CreateParticleSystem(Transform parent, string objectName, FireParticleKind kind)
    {
        bool smoke = kind == FireParticleKind.Smoke;
        bool ember = kind == FireParticleKind.Ember;
        GameObject particleObject = new GameObject(objectName);
        particleObject.transform.SetParent(parent, false);
        particleObject.transform.localPosition = Vector3.up * 0.08f;
        // Unity's cone emits along local +Z. Rotate it so flames, smoke and embers rise.
        particleObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem particles = particleObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = smoke ? 90 : ember ? 32 : 140;
        main.startLifetime = smoke
            ? new ParticleSystem.MinMaxCurve(3.5f, 6.5f)
            : ember
                ? new ParticleSystem.MinMaxCurve(0.45f, 1.05f)
                : new ParticleSystem.MinMaxCurve(0.5f, 0.95f);
        main.startSpeed = smoke
            ? new ParticleSystem.MinMaxCurve(0.24f, 0.52f)
            : ember
                ? new ParticleSystem.MinMaxCurve(1.5f, 2.8f)
                : new ParticleSystem.MinMaxCurve(1.05f, 1.8f);
        main.startSize = smoke
            ? new ParticleSystem.MinMaxCurve(0.55f, 0.92f)
            : ember
                ? new ParticleSystem.MinMaxCurve(0.025f, 0.065f)
                : new ParticleSystem.MinMaxCurve(0.32f, 0.58f);
        // Color-over-lifetime supplies the smoke tint, so keep the start tint neutral
        // instead of multiplying the dark gray palette color twice.
        main.startColor = Color.white;
        main.gravityModifier = smoke ? -0.025f : ember ? 0.38f : -0.08f;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = smoke ? 5f : ember ? 1.2f : 18f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = smoke ? 14f : ember ? 28f : 17f;
        shape.radius = smoke ? 0.16f : ember ? 0.18f : 0.2f;
        shape.radiusThickness = 0.8f;

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = particles.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(CreateGradient(kind));

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = particles.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        if (smoke)
        {
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.7f), new Keyframe(0.4f, 1.1f), new Keyframe(1f, 1.8f)));
        }
        else if (ember)
        {
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.9f), new Keyframe(0.2f, 1.15f), new Keyframe(1f, 0f)));
        }
        else
        {
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.2f), new Keyframe(0.28f, 0.85f), new Keyframe(0.68f, 0.55f), new Keyframe(1f, 0f)));
        }

        ParticleSystem.NoiseModule noise = particles.noise;
        noise.enabled = !ember;
        if (!ember)
        {
            noise.strength = smoke
                ? new ParticleSystem.MinMaxCurve(0.22f, 0.5f)
                : new ParticleSystem.MinMaxCurve(0.12f, 0.32f);
            noise.frequency = smoke ? 0.42f : 0.58f;
            noise.scrollSpeed = smoke ? 0.18f : 0.42f;
            noise.damping = true;
            noise.octaveCount = 2;
            noise.octaveMultiplier = 0.5f;
            noise.octaveScale = 2f;
        }

        ParticleSystem.RotationOverLifetimeModule rotation = particles.rotationOverLifetime;
        rotation.enabled = !ember;
        if (!ember)
            rotation.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);

        ParticleSystemRenderer renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        if (smoke && smokeMaterial != null)
            renderer.sharedMaterial = smokeMaterial;
        else if (!smoke && !ember && flameMaterial != null)
            renderer.sharedMaterial = flameMaterial;
        else if (particleMaterial != null)
            renderer.sharedMaterial = particleMaterial;
        particles.Play();
        return particles;
    }

    private static Gradient CreateGradient(FireParticleKind kind)
    {
        Gradient gradient = new Gradient();
        if (kind == FireParticleKind.Smoke)
        {
            gradient.SetKeys(
                new[] { new GradientColorKey(HospitalPalette.Smoke, 0f), new GradientColorKey(HospitalPalette.SmokeFade, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.34f, 0.2f), new GradientAlphaKey(0.27f, 0.7f), new GradientAlphaKey(0f, 1f) });
        }
        else if (kind == FireParticleKind.Ember)
        {
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(HospitalPalette.FireCore, 0f),
                    new GradientColorKey(HospitalPalette.FireMiddle, 0.35f),
                    new GradientColorKey(HospitalPalette.FireTip, 1f)
                },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.75f, 0.3f), new GradientAlphaKey(0f, 1f) });
        }
        else
        {
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(Color.white, 1f)
                },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.96f, 0.1f), new GradientAlphaKey(0.82f, 0.65f), new GradientAlphaKey(0f, 1f) });
        }

        return gradient;
    }

    private RectTransform CreateMapMarker()
    {
        if (minimapView == null || fireMarkerSprite == null)
            return null;

        GameObject markerObject = new GameObject("FireMarker", typeof(RectTransform), typeof(Image));
        markerObject.transform.SetParent(minimapView.transform, false);
        RectTransform rect = markerObject.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(18f, 22f);

        Image image = markerObject.GetComponent<Image>();
        image.sprite = fireMarkerSprite;
        image.raycastTarget = false;
        return rect;
    }

    private void UpdateMapMarker(FireRecord fire)
    {
        if (fire.markerRect == null || minimapCamera == null || minimapView == null)
            return;

        Vector3 viewport = minimapCamera.WorldToViewportPoint(fire.root.transform.position);
        bool visible = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        fire.markerRect.gameObject.SetActive(visible);
        if (!visible)
            return;

        Rect rect = minimapView.rectTransform.rect;
        fire.markerRect.anchoredPosition = new Vector2((viewport.x - 0.5f) * rect.width, (viewport.y - 0.5f) * rect.height);
    }

    private void ToggleFullMap()
    {
        if (minimapView == null || minimapCamera == null || minimapFrame == null || playerTransform == null)
            return;

        fullMapOpen = !fullMapOpen;
        if (fullMapOpen)
        {
            if (smallMapTexture == null)
                smallMapTexture = minimapCamera.targetTexture;

            int width = Mathf.Max(Screen.width, 1024);
            int height = Mathf.Max(Screen.height, 768);
            fullMapTexture = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32)
            {
                name = "FullMapRuntimeTexture",
                antiAliasing = 1
            };
            fullMapTexture.Create();
            minimapCamera.targetTexture = fullMapTexture;
            minimapView.texture = fullMapTexture;

            minimapCamera.transform.SetParent(null, true);
            minimapCamera.transform.position = new Vector3(0f, 32f, 0f);
            minimapCamera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            minimapCamera.orthographicSize = 19f;

            minimapFrame.anchorMin = Vector2.zero;
            minimapFrame.anchorMax = Vector2.one;
            minimapFrame.pivot = new Vector2(0.5f, 0.5f);
            minimapFrame.anchoredPosition = Vector2.zero;
            minimapFrame.sizeDelta = Vector2.zero;
            minimapFrame.offsetMin = Vector2.zero;
            minimapFrame.offsetMax = Vector2.zero;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        else
        {
            minimapCamera.targetTexture = smallMapTexture;
            minimapView.texture = smallMapTexture;
            minimapCamera.transform.SetParent(playerTransform, false);
            minimapCamera.transform.localPosition = new Vector3(0f, 32f, 0f);
            minimapCamera.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            minimapCamera.orthographicSize = 14f;

            minimapFrame.anchorMin = minimapFrame.anchorMax = new Vector2(1f, 0f);
            minimapFrame.pivot = new Vector2(1f, 0f);
            minimapFrame.anchoredPosition = new Vector2(-20f, 20f);
            minimapFrame.sizeDelta = new Vector2(160f, 160f);

            if (fullMapTexture != null)
            {
                fullMapTexture.Release();
                Destroy(fullMapTexture);
                fullMapTexture = null;
            }

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        Canvas.ForceUpdateCanvases();
    }

    private void UpdatePlayerMapMarker()
    {
        if (playerMarkerRect == null || playerTransform == null || minimapCamera == null || minimapView == null)
            return;

        Vector3 viewport = minimapCamera.WorldToViewportPoint(playerTransform.position);
        bool visible = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
        playerMarkerRect.gameObject.SetActive(visible);
        if (!visible)
            return;

        Rect rect = minimapView.rectTransform.rect;
        playerMarkerRect.anchoredPosition = new Vector2((viewport.x - 0.5f) * rect.width, (viewport.y - 0.5f) * rect.height);
        playerMarkerRect.localRotation = Quaternion.Euler(0f, 0f, fullMapOpen ? -playerTransform.eulerAngles.y : 0f);
    }

    private void OnDestroy()
    {
        if (fullMapTexture != null)
        {
            fullMapTexture.Release();
            Destroy(fullMapTexture);
        }
    }
}
