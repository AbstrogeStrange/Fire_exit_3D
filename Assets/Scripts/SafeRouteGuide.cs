using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using Unity.AI.Navigation;
using UnityEngine.UI;

/// <summary>
/// Shows a route to the nearest reachable exit. The player remains under the
/// first-person controller; this component only draws guidance.
/// </summary>
public sealed class SafeRouteGuide : MonoBehaviour
{
    [SerializeField] private float refreshInterval = 0.8f;
    [SerializeField] private float fallbackGridSpacing = 0.5f;

    private Transform player;
    private Camera minimapCamera;
    private RawImage minimapView;
    private ExitGameFlow exitFlow;
    private MinimapFireSystem fireSystem;
    private NavMeshSurface surface;
    private NavMeshQueryFilter queryFilter;
    private Vector3[] bestRoutePoints;
    private LineRenderer routeLine;
    private TextMeshProUGUI statusText;
    private float nextRefreshAt;
    private float lastRouteUpdatedAt;
    private string routeExitLabel;
    private GridRouteData cachedFallbackGrid;
    private int cachedGridFireRevision = int.MinValue;
    private int lastPlannedFireRevision = int.MinValue;

    public void Configure(Transform playerTransform, Camera mapCamera, RawImage mapView, ExitGameFlow gameFlow)
    {
        player = playerTransform;
        minimapCamera = mapCamera;
        minimapView = mapView;
        exitFlow = gameFlow;
    }

    private void Start()
    {
        if (player == null)
        {
            GameObject playerObject = GameObject.Find("Player");
            if (playerObject != null)
                player = playerObject.transform;
        }

        if (minimapCamera == null)
        {
            Transform cameraTransform = player != null ? player.Find("MinimapCamera") : null;
            if (cameraTransform != null)
                minimapCamera = cameraTransform.GetComponent<Camera>();
        }

        if (exitFlow == null)
            exitFlow = FindFirstObjectByType<ExitGameFlow>();
        fireSystem = GetComponent<MinimapFireSystem>();
        surface = FindAnyObjectByType<NavMeshSurface>();
        queryFilter = new NavMeshQueryFilter
        {
            agentTypeID = surface != null ? surface.agentTypeID : 0,
            areaMask = NavMesh.AllAreas
        };

        CreateRouteLine();
        CreateStatusLabel();
        RefreshRoute();
    }

    private void Update()
    {
        int fireRevision = fireSystem != null ? fireSystem.FireNavigationRevision : 0;
        bool fireChanged = fireRevision != lastPlannedFireRevision;
        if (!fireChanged && Time.time < nextRefreshAt)
            return;

        RefreshRoute();
    }

    private void CreateRouteLine()
    {
        GameObject lineObject = new GameObject("SafeRouteLine");
        routeLine = lineObject.AddComponent<LineRenderer>();
        routeLine.useWorldSpace = true;
        routeLine.loop = false;
        routeLine.widthMultiplier = 0.12f;
        routeLine.numCapVertices = 3;
        routeLine.numCornerVertices = 2;
        routeLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        routeLine.receiveShadows = false;
        routeLine.startColor = HospitalPalette.RouteStart;
        routeLine.endColor = HospitalPalette.RouteEnd;

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader != null)
        {
            Material material = new Material(shader)
            {
                name = "SafeRouteUnlit",
                hideFlags = HideFlags.HideAndDontSave
            };
            routeLine.sharedMaterial = material;
        }

        routeLine.enabled = false;
    }

    private void CreateStatusLabel()
    {
        GameObject canvasObject = new GameObject("SafeRouteCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 90;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = new GameObject("SafeRouteStatus", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(canvas.transform, false);
        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(0f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(22f, -22f);
        panelRect.sizeDelta = new Vector2(540f, 58f);
        Image panelImage = panel.GetComponent<Image>();
        panelImage.color = HospitalPalette.RoutePanel;
        panelImage.raycastTarget = false;

        GameObject textObject = new GameObject("SafeRouteText", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(panel.transform, false);
        RectTransform textRect = textObject.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(14f, 4f);
        textRect.offsetMax = new Vector2(-14f, -4f);
        statusText = textObject.GetComponent<TextMeshProUGUI>();
        statusText.fontSize = 20f;
        statusText.fontStyle = FontStyles.Bold;
        statusText.color = HospitalPalette.RouteStatus;
        statusText.alignment = TextAlignmentOptions.MidlineLeft;
        statusText.raycastTarget = false;
    }

    private void RefreshRoute()
    {
        nextRefreshAt = Time.time + Mathf.Max(0.2f, refreshInterval);
        bool found = TryFindBestRoute(out Vector3[] candidate, out string label);
        lastPlannedFireRevision = fireSystem != null ? fireSystem.FireNavigationRevision : 0;
        if (found)
        {
            bestRoutePoints = candidate;
            routeExitLabel = label;
            lastRouteUpdatedAt = Time.time;
            DrawRoute(bestRoutePoints);
        }
        else
        {
            bestRoutePoints = null;
            routeExitLabel = null;
            if (routeLine != null)
                routeLine.enabled = false;
        }

        UpdateStatusLabel();
    }

    private bool TryFindBestRoute(out Vector3[] selectedPoints, out string selectedLabel)
    {
        selectedPoints = null;
        selectedLabel = null;
        if (player == null || exitFlow == null || surface == null || surface.navMeshData == null)
            return false;

        if (!NavMesh.SamplePosition(player.position, out NavMeshHit startHit, 2.5f, queryFilter))
            return false;

        List<ExitCandidate> candidates = new List<ExitCandidate>();
        for (int i = 0; i < exitFlow.ExitCount; i++)
        {
            if (exitFlow.TryGetExit(i, out string label, out Vector3 exitPosition))
                candidates.Add(new ExitCandidate(label, exitPosition,
                    FlatDistance(player.position, exitPosition)));
        }
        candidates.Sort((a, b) => a.distance.CompareTo(b.distance));

        int fireRevision = fireSystem != null ? fireSystem.FireNavigationRevision : 0;
        if (cachedFallbackGrid == null || cachedGridFireRevision != fireRevision)
        {
            if (!TryBuildFallbackGrid(out cachedFallbackGrid))
            {
                cachedGridFireRevision = fireRevision;
                return false;
            }

            cachedGridFireRevision = fireRevision;
        }

        foreach (ExitCandidate exit in candidates)
        {
            float approachRadius = Mathf.Max(0.5f, exitFlow.ExitUseDistance - 0.15f);
            if (NavMesh.SamplePosition(exit.position, out NavMeshHit exitHit, approachRadius, queryFilter) &&
                FlatDistance(exit.position, exitHit.position) <= exitFlow.ExitUseDistance - 0.15f)
            {
                NavMeshPath candidate = new NavMeshPath();
                if (NavMesh.CalculatePath(startHit.position, exitHit.position, queryFilter, candidate) &&
                    candidate.status == NavMeshPathStatus.PathComplete &&
                    !HasWallIntersection(candidate) &&
                    !HasFireIntersection(candidate.corners, cachedFallbackGrid.fireHazards))
                {
                    selectedPoints = candidate.corners;
                    selectedLabel = exit.label;
                    return selectedPoints.Length > 1;
                }
            }

            // Some doors sit on a disconnected NavMesh island in this imported level.
            // A floor-grid search bridges only short, collider-clear gaps such as open doors.
            if (TryFindGridRoute(cachedFallbackGrid, startHit.position, exit.position,
                    exitFlow.ExitUseDistance - 0.15f, out selectedPoints))
            {
                selectedLabel = exit.label;
                return true;
            }
        }

        return false;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
    }

    private bool TryBuildFallbackGrid(out GridRouteData grid)
    {
        const float minX = -24f;
        const float maxX = 24f;
        const float minZ = -15f;
        const float maxZ = 15f;
        grid = null;

        float spacing = Mathf.Clamp(fallbackGridSpacing, 0.35f, 0.8f);
        int columns = Mathf.CeilToInt((maxX - minX) / spacing) + 1;
        int rows = Mathf.CeilToInt((maxZ - minZ) / spacing) + 1;
        Vector3[] points = new Vector3[columns * rows];
        bool[] walkable = new bool[points.Length];
        NavMeshObstacle[] allObstacles = FindObjectsByType<NavMeshObstacle>();
        List<FireHazard> fireHazards = new List<FireHazard>();
        foreach (NavMeshObstacle obstacle in allObstacles)
        {
            if (obstacle == null || !obstacle.isActiveAndEnabled ||
                !obstacle.gameObject.name.StartsWith("FirePatch_"))
                continue;

            fireHazards.Add(new FireHazard(obstacle.transform.position,
                obstacle.radius + 0.4f));
        }

        int walkableCount = 0;
        float sampleDistance = spacing * 0.48f;
        for (int z = 0; z < rows; z++)
        {
            for (int x = 0; x < columns; x++)
            {
                int index = z * columns + x;
                Vector3 query = new Vector3(minX + x * spacing, 0f, minZ + z * spacing);
                if (!NavMesh.SamplePosition(query, out NavMeshHit hit, sampleDistance, queryFilter) ||
                    FlatDistance(query, hit.position) > sampleDistance ||
                    IsInsideFireBuffer(hit.position, fireHazards))
                    continue;

                points[index] = hit.position;
                walkable[index] = true;
                walkableCount++;
            }
        }

        if (walkableCount == 0)
            return false;

        List<int>[] neighbors = new List<int>[points.Length];
        grid = new GridRouteData(minX, minZ, spacing, columns, rows, points, walkable, fireHazards, neighbors);
        for (int z = 0; z < rows; z++)
        {
            for (int x = 0; x < columns; x++)
            {
                int index = z * columns + x;
                if (!walkable[index])
                    continue;

                for (int dz = -2; dz <= 2; dz++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        if (dx == 0 && dz == 0)
                            continue;

                        float stepCost = spacing * Mathf.Sqrt(dx * dx + dz * dz);
                        if (stepCost > 1.1f)
                            continue;

                        int nx = x + dx;
                        int nz = z + dz;
                        if (nx < 0 || nx >= columns || nz < 0 || nz >= rows)
                            continue;

                        int next = nz * columns + nx;
                        if (!walkable[next] || !IsGridSegmentClear(grid, points[index], points[next]))
                            continue;

                        if (neighbors[index] == null)
                            neighbors[index] = new List<int>(8);
                        neighbors[index].Add(next);
                    }
                }
            }
        }

        return true;
    }

    private bool TryFindGridRoute(GridRouteData grid, Vector3 start, Vector3 exit,
        float interactionRange, out Vector3[] route)
    {
        route = null;
        int startIndex = -1;
        float closestStart = float.PositiveInfinity;
        for (int i = 0; i < grid.points.Length; i++)
        {
            if (!grid.walkable[i])
                continue;

            float distance = FlatDistance(start, grid.points[i]);
            if (distance > grid.spacing * 1.6f || distance >= closestStart ||
                !IsGridSegmentClear(grid, start, grid.points[i]))
                continue;

            startIndex = i;
            closestStart = distance;
        }

        if (startIndex < 0)
            return false;

        int[] previous = new int[grid.points.Length];
        float[] cost = new float[grid.points.Length];
        for (int i = 0; i < previous.Length; i++)
        {
            previous[i] = -1;
            cost[i] = float.PositiveInfinity;
        }

        MinHeap open = new MinHeap();
        cost[startIndex] = 0f;
        open.Push(startIndex, GridHeuristic(grid.points[startIndex], exit, interactionRange));
        int goalIndex = -1;

        while (open.Count > 0)
        {
            HeapEntry current = open.Pop();
            float expected = cost[current.index] + GridHeuristic(grid.points[current.index], exit, interactionRange);
            if (current.priority > expected + 0.001f)
                continue;

            if (FlatDistance(grid.points[current.index], exit) <= interactionRange &&
                IsGridSegmentClear(grid, grid.points[current.index], exit, true))
            {
                goalIndex = current.index;
                break;
            }

            List<int> adjacent = grid.neighbors[current.index];
            if (adjacent == null)
                continue;
            foreach (int next in adjacent)
            {
                float candidateCost = cost[current.index] + Vector3.Distance(grid.points[current.index], grid.points[next]);
                if (candidateCost >= cost[next])
                    continue;

                cost[next] = candidateCost;
                previous[next] = current.index;
                open.Push(next, candidateCost + GridHeuristic(grid.points[next], exit, interactionRange));
            }
        }

        if (goalIndex < 0)
            return false;

        List<Vector3> reverse = new List<Vector3>();
        for (int index = goalIndex; index >= 0; index = previous[index])
        {
            reverse.Add(grid.points[index]);
            if (index == startIndex)
                break;
        }

        if (reverse.Count == 0 || reverse[reverse.Count - 1] != grid.points[startIndex])
            return false;

        reverse.Reverse();
        reverse[0] = start;
        route = SmoothGridRoute(grid, reverse);
        return route.Length > 1;
    }

    private Vector3[] SmoothGridRoute(GridRouteData grid, List<Vector3> points)
    {
        List<Vector3> smooth = new List<Vector3> { points[0] };
        int anchor = 0;
        while (anchor < points.Count - 1)
        {
            int next = points.Count - 1;
            while (next > anchor + 1 && !IsGridSegmentClear(grid, points[anchor], points[next]))
                next--;
            smooth.Add(points[next]);
            anchor = next;
        }

        return smooth.ToArray();
    }

    private bool IsGridSegmentClear(GridRouteData grid, Vector3 from, Vector3 to, bool allowExitTouch = false)
    {
        Vector3 flatFrom = new Vector3(from.x, 0f, from.z);
        Vector3 flatTo = new Vector3(to.x, 0f, to.z);
        foreach (FireHazard hazard in grid.fireHazards)
        {
            if (DistanceToSegment(hazard.position, flatFrom, flatTo) <= hazard.radius)
                return false;
        }

        Vector3 rayStart = from + Vector3.up * 0.55f;
        Vector3 rayEnd = to + Vector3.up * 0.55f;
        Vector3 delta = rayEnd - rayStart;
        float length = delta.magnitude;
        if (length <= 0.05f)
            return true;

        foreach (RaycastHit hit in Physics.RaycastAll(rayStart, delta / length, length,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider == null ||
                (player != null && (hit.collider.transform == player || hit.collider.transform.IsChildOf(player))))
                continue;
            if (allowExitTouch && length - hit.distance <= 0.18f)
                continue;
            return false;
        }

        return true;
    }

    private static bool IsInsideFireBuffer(Vector3 point, List<FireHazard> hazards)
    {
        foreach (FireHazard hazard in hazards)
        {
            if (FlatDistance(point, hazard.position) <= hazard.radius)
                return true;
        }
        return false;
    }

    private static float DistanceToSegment(Vector3 point, Vector3 start, Vector3 end)
    {
        Vector2 p = new Vector2(point.x, point.z);
        Vector2 a = new Vector2(start.x, start.z);
        Vector2 b = new Vector2(end.x, end.z);
        Vector2 delta = b - a;
        float t = delta.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, delta) / delta.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + delta * t);
    }

    private static float GridHeuristic(Vector3 point, Vector3 exit, float interactionRange)
    {
        return Mathf.Max(0f, FlatDistance(point, exit) - interactionRange);
    }

    private bool HasWallIntersection(NavMeshPath path)
    {
        Vector3[] corners = path.corners;
        for (int i = 1; i < corners.Length; i++)
        {
            Vector3 start = corners[i - 1] + Vector3.up * 0.55f;
            Vector3 end = corners[i] + Vector3.up * 0.55f;
            Vector3 delta = end - start;
            float length = delta.magnitude;
            if (length <= 0.05f)
                continue;

            RaycastHit[] hits = Physics.RaycastAll(
                start,
                delta / length,
                length,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null ||
                    (player != null && (hit.collider.transform == player || hit.collider.transform.IsChildOf(player))))
                    continue;

                // Touching the destination collider at the last few centimeters does not
                // mean the route crosses a wall; intersections along the segment do.
                if (length - hit.distance <= 0.12f)
                    continue;

                return true;
            }
        }

        return false;
    }

    private static bool HasFireIntersection(Vector3[] points, List<FireHazard> fireHazards)
    {
        if (points == null || points.Length < 2)
            return false;

        for (int segment = 1; segment < points.Length; segment++)
        {
            foreach (FireHazard hazard in fireHazards)
            {
                if (DistanceToSegment(hazard.position, points[segment - 1], points[segment]) <= hazard.radius)
                    return true;
            }
        }

        return false;
    }

    private void DrawRoute(Vector3[] corners)
    {
        if (routeLine == null || corners == null)
            return;

        routeLine.positionCount = corners.Length;
        for (int i = 0; i < corners.Length; i++)
            routeLine.SetPosition(i, corners[i] + Vector3.up * 0.13f);
        routeLine.enabled = corners.Length > 1;
    }

    private void UpdateStatusLabel()
    {
        if (statusText == null)
            return;

        if (string.IsNullOrEmpty(routeExitLabel))
        {
            statusText.color = HospitalPalette.RouteHazard;
            statusText.text = "NO SAFE EXIT ROUTE  ·  Move away from the fire";
            return;
        }

        float secondsSinceUpdate = Mathf.Max(0f, Time.time - lastRouteUpdatedAt);
        int fireCount = fireSystem != null ? fireSystem.FireCount : 0;
        statusText.color = HospitalPalette.RouteStatus;
        statusText.text = "SAFE ROUTE  →  " + routeExitLabel.ToUpperInvariant() +
                          "    ·    " + fireCount + " FIRE ZONES    ·    UPDATED " +
                          secondsSinceUpdate.ToString("0.0") + "s AGO";
    }

    private sealed class ExitCandidate
    {
        public readonly string label;
        public readonly Vector3 position;
        public readonly float distance;

        public ExitCandidate(string label, Vector3 position, float distance)
        {
            this.label = label;
            this.position = position;
            this.distance = distance;
        }
    }

    private sealed class GridRouteData
    {
        public readonly float minX;
        public readonly float minZ;
        public readonly float spacing;
        public readonly int columns;
        public readonly int rows;
        public readonly Vector3[] points;
        public readonly bool[] walkable;
        public readonly List<FireHazard> fireHazards;
        public readonly List<int>[] neighbors;

        public GridRouteData(float minX, float minZ, float spacing, int columns, int rows,
            Vector3[] points, bool[] walkable, List<FireHazard> fireHazards, List<int>[] neighbors)
        {
            this.minX = minX;
            this.minZ = minZ;
            this.spacing = spacing;
            this.columns = columns;
            this.rows = rows;
            this.points = points;
            this.walkable = walkable;
            this.fireHazards = fireHazards;
            this.neighbors = neighbors;
        }
    }

    private readonly struct FireHazard
    {
        public readonly Vector3 position;
        public readonly float radius;

        public FireHazard(Vector3 position, float radius)
        {
            this.position = position;
            this.radius = radius;
        }
    }

    private struct HeapEntry
    {
        public int index;
        public float priority;
    }

    private sealed class MinHeap
    {
        private readonly List<HeapEntry> entries = new List<HeapEntry>();
        public int Count => entries.Count;

        public void Push(int index, float priority)
        {
            HeapEntry entry = new HeapEntry { index = index, priority = priority };
            entries.Add(entry);
            int child = entries.Count - 1;
            while (child > 0)
            {
                int parent = (child - 1) / 2;
                if (entries[parent].priority <= entry.priority)
                    break;
                entries[child] = entries[parent];
                child = parent;
            }
            entries[child] = entry;
        }

        public HeapEntry Pop()
        {
            HeapEntry root = entries[0];
            HeapEntry last = entries[entries.Count - 1];
            entries.RemoveAt(entries.Count - 1);
            if (entries.Count == 0)
                return root;

            int parent = 0;
            while (true)
            {
                int left = parent * 2 + 1;
                if (left >= entries.Count)
                    break;
                int right = left + 1;
                int child = right < entries.Count && entries[right].priority < entries[left].priority ? right : left;
                if (entries[child].priority >= last.priority)
                    break;
                entries[parent] = entries[child];
                parent = child;
            }
            entries[parent] = last;
            return root;
        }
    }
}
