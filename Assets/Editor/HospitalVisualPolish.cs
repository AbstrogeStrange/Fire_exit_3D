using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class HospitalVisualPolish
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string ProfilePath = "Assets/Settings/SampleSceneProfile.asset";
    private const string DesktopPipelinePath = "Assets/Settings/PC_RPAsset.asset";
    private const string GeneratedFolder = "Assets/Environment/Generated";
    private const string CeilingMeshPath = GeneratedFolder + "/HospitalCeiling.mesh.asset";
    private const string CeilingMaterialPath = GeneratedFolder + "/HospitalCeiling.mat";
    private const string FixtureMaterialPath = GeneratedFolder + "/HospitalCeilingLight.mat";
    private const string LightingRootName = "Hospital Lighting and Ceiling";
    private const int MapHiddenLayer = 2;

    [MenuItem("Tools/Hospital Evacuation/Apply Visual Quality Pass")]
    private static void ApplyVisualQualityPass()
    {
        if (EditorSceneManager.GetActiveScene().path != ScenePath)
        {
            EditorUtility.DisplayDialog("Hospital Visual Polish", "Open SampleScene before applying this pass.", "OK");
            return;
        }

        ApplyPlayerCameraAndMap();
        ApplyVolumeProfile();
        ApplyIndoorAmbient();
        ApplyDesktopRenderingQuality();
        BuildCeilingAndFixtureLights();

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
    }

    private static void ApplyPlayerCameraAndMap()
    {
        GameObject playerCameraObject = GameObject.Find("PlayerCamera");
        Camera playerCamera = playerCameraObject != null ? playerCameraObject.GetComponent<Camera>() : null;
        if (playerCamera != null)
        {
            UniversalAdditionalCameraData cameraData = playerCamera.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData == null)
                cameraData = playerCamera.gameObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
            EditorUtility.SetDirty(cameraData);
        }

        GameObject mapCameraObject = GameObject.Find("MinimapCamera");
        Camera mapCamera = mapCameraObject != null ? mapCameraObject.GetComponent<Camera>() : null;
        if (mapCamera != null)
        {
            mapCamera.cullingMask &= ~(1 << MapHiddenLayer);
            EditorUtility.SetDirty(mapCamera);
        }
    }

    private static void ApplyVolumeProfile()
    {
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (profile == null)
            return;

        if (profile.TryGet(out ColorAdjustments colorAdjustments))
        {
            colorAdjustments.active = true;
        }
        else
        {
            colorAdjustments = profile.Add<ColorAdjustments>(true);
            AssetDatabase.AddObjectToAsset(colorAdjustments, profile);
        }

        colorAdjustments.postExposure.overrideState = true;
        colorAdjustments.postExposure.value = 0.12f;
        colorAdjustments.contrast.overrideState = true;
        colorAdjustments.contrast.value = 6f;
        colorAdjustments.saturation.overrideState = true;
        colorAdjustments.saturation.value = 4f;

        if (profile.TryGet(out Bloom bloom))
        {
            bloom.active = true;
            bloom.threshold.overrideState = true;
            bloom.threshold.value = 1.1f;
            bloom.intensity.overrideState = true;
            bloom.intensity.value = 0.22f;
            EditorUtility.SetDirty(bloom);
        }

        if (profile.TryGet(out Vignette vignette))
        {
            vignette.active = true;
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0.12f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.42f;
            EditorUtility.SetDirty(vignette);
        }

        EditorUtility.SetDirty(colorAdjustments);
        EditorUtility.SetDirty(profile);
    }

    private static void ApplyIndoorAmbient()
    {
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = HospitalPalette.WallAmbient;
        RenderSettings.ambientEquatorColor = HospitalPalette.FloorAmbient;
        RenderSettings.ambientGroundColor = HospitalPalette.GroundAmbient;
        RenderSettings.ambientEquatorColor = new Color(0.72f, 0.76f, 0.8f, 1f);
        RenderSettings.ambientIntensity = 0.95f;
    }

    private static void ApplyDesktopRenderingQuality()
    {
        UniversalRenderPipelineAsset pipelineAsset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(DesktopPipelinePath);
        if (pipelineAsset == null)
            return;
        SerializedObject pipeline = new SerializedObject(pipelineAsset);
        SerializedProperty msaa = pipeline.FindProperty("m_MSAA");
        if (msaa != null)
            msaa.intValue = 4;
        SerializedProperty additionalLights = pipeline.FindProperty("m_AdditionalLightsPerObjectLimit");
        if (additionalLights != null)
            additionalLights.intValue = 8;
        pipeline.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void BuildCeilingAndFixtureLights()
    {
        GameObject environment = GameObject.Find("Environment");
        if (environment == null)
            return;

        Renderer[] renderers = environment.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return;

        ConvertUnsupportedImportedLights(environment);

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        if (bounds.size.x < 20f || bounds.size.z < 16f || bounds.size.y < 1.8f)
            return;

        EnsureGeneratedFolder();
        Material ceilingMaterial = LoadOrCreateMaterial(CeilingMaterialPath, HospitalPalette.Ceiling, false);
        Material fixtureMaterial = LoadOrCreateMaterial(FixtureMaterialPath, new Color(0.52f, 0.5f, 0.44f, 1f), true);

        GameObject oldRoot = GameObject.Find(LightingRootName);
        if (oldRoot != null)
            Object.DestroyImmediate(oldRoot);

        GameObject root = new GameObject(LightingRootName);
        root.transform.position = bounds.center;

        float ceilingY = bounds.max.y + 0.02f;
        List<Vector3> lightPositions = CreateFixturePositions(bounds);
        Mesh ceilingMesh = CreateOrUpdateCeilingMesh(bounds, ceilingY);

        GameObject ceiling = new GameObject("Ceiling Panels", typeof(MeshFilter), typeof(MeshRenderer));
        ceiling.layer = MapHiddenLayer;
        ceiling.transform.SetParent(root.transform, false);
        ceiling.transform.localPosition = Vector3.zero;
        ceiling.GetComponent<MeshFilter>().sharedMesh = ceilingMesh;
        MeshRenderer ceilingRenderer = ceiling.GetComponent<MeshRenderer>();
        ceilingRenderer.sharedMaterial = ceilingMaterial;
        ceilingRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ceilingRenderer.receiveShadows = true;

        for (int i = 0; i < lightPositions.Count; i++)
        {
            GameObject fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fixture.name = "Ceiling Light " + (i + 1).ToString("00");
            fixture.layer = MapHiddenLayer;
            Collider fixtureCollider = fixture.GetComponent<Collider>();
            if (fixtureCollider != null)
                Object.DestroyImmediate(fixtureCollider);
            fixture.transform.SetParent(root.transform, true);
            fixture.transform.position = new Vector3(lightPositions[i].x, ceilingY - 0.05f, lightPositions[i].z);
            fixture.transform.localScale = new Vector3(1.05f, 0.045f, 0.25f);
            MeshRenderer fixtureRenderer = fixture.GetComponent<MeshRenderer>();
            fixtureRenderer.sharedMaterial = fixtureMaterial;
            fixtureRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fixtureRenderer.receiveShadows = false;

            GameObject source = new GameObject("Ceiling Spot " + (i + 1).ToString("00"), typeof(Light));
            source.layer = MapHiddenLayer;
            source.transform.SetParent(root.transform, true);
            source.transform.position = new Vector3(lightPositions[i].x, ceilingY - 0.1f, lightPositions[i].z);
            source.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            Light spot = source.GetComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = HospitalPalette.CeilingLight;
            spot.intensity = 0.08f;
            spot.range = 6f;
            spot.innerSpotAngle = 45f;
            spot.spotAngle = 65f;
            // Keep the ceiling fixtures visible, but prevent bright pools on the
            // corridor floor from washing out the route guidance and minimap.
            spot.enabled = false;
            spot.shadows = LightShadows.None;
        }
    }

    private static void ConvertUnsupportedImportedLights(GameObject environment)
    {
        Light[] importedLights = environment.GetComponentsInChildren<Light>(true);
        for (int i = 0; i < importedLights.Length; i++)
        {
            Light importedLight = importedLights[i];
            bool unsupportedAreaLight = importedLight.type == LightType.Rectangle;
            bool namedAmbientFill = importedLight.name.IndexOf("Soft ambient area fill", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (!unsupportedAreaLight && !namedAmbientFill)
                continue;

            importedLight.type = LightType.Spot;
            importedLight.color = HospitalPalette.CeilingLight;
            importedLight.intensity = 0.12f;
            importedLight.range = 6f;
            importedLight.innerSpotAngle = 45f;
            importedLight.spotAngle = 65f;
            importedLight.shadows = LightShadows.None;
            importedLight.enabled = false;
            EditorUtility.SetDirty(importedLight);
        }
    }

    private static List<Vector3> CreateFixturePositions(Bounds bounds)
    {
        List<Vector3> result = new List<Vector3>(12);
        float[] xFractions = { 0.12f, 0.38f, 0.62f, 0.88f };
        float[] zFractions = { 0.14f, 0.5f, 0.86f };

        for (int z = 0; z < zFractions.Length; z++)
        {
            for (int x = 0; x < xFractions.Length; x++)
            {
                float px = bounds.min.x + bounds.size.x * xFractions[x];
                float pz = bounds.min.z + bounds.size.z * zFractions[z];
                if (IsCourtyard(bounds, px, pz))
                    continue;
                result.Add(new Vector3(px, bounds.max.y + 0.02f, pz));
            }
        }

        return result;
    }

    private static bool IsCourtyard(Bounds bounds, float x, float z)
    {
        float xFraction = (x - bounds.min.x) / bounds.size.x;
        float zFraction = (z - bounds.min.z) / bounds.size.z;
        bool westCourtyard = xFraction >= 0.31f && xFraction <= 0.5f && zFraction >= 0.22f && zFraction <= 0.54f;
        bool eastCourtyard = xFraction >= 0.53f && xFraction <= 0.68f && zFraction >= 0.59f && zFraction <= 0.91f;
        return westCourtyard || eastCourtyard;
    }

    private static Mesh CreateOrUpdateCeilingMesh(Bounds bounds, float ceilingY)
    {
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(CeilingMeshPath);
        if (mesh == null)
        {
            mesh = new Mesh { name = "Hospital Ceiling Panels" };
            AssetDatabase.CreateAsset(mesh, CeilingMeshPath);
        }
        else
        {
            mesh.Clear();
        }

        List<Vector3> vertices = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> triangles = new List<int>();
        const float tileSize = 1.5f;
        float minX = bounds.min.x + 0.08f;
        float maxX = bounds.max.x - 0.08f;
        float minZ = bounds.min.z + 0.08f;
        float maxZ = bounds.max.z - 0.08f;

        for (float z0 = minZ; z0 < maxZ; z0 += tileSize)
        {
            float z1 = Mathf.Min(z0 + tileSize, maxZ);
            for (float x0 = minX; x0 < maxX; x0 += tileSize)
            {
                float x1 = Mathf.Min(x0 + tileSize, maxX);
                float centerX = (x0 + x1) * 0.5f;
                float centerZ = (z0 + z1) * 0.5f;
                if (IsCourtyard(bounds, centerX, centerZ))
                    continue;

                int start = vertices.Count;
                vertices.Add(new Vector3(x0 - bounds.center.x, ceilingY - bounds.center.y, z0 - bounds.center.z));
                vertices.Add(new Vector3(x0 - bounds.center.x, ceilingY - bounds.center.y, z1 - bounds.center.z));
                vertices.Add(new Vector3(x1 - bounds.center.x, ceilingY - bounds.center.y, z1 - bounds.center.z));
                vertices.Add(new Vector3(x1 - bounds.center.x, ceilingY - bounds.center.y, z0 - bounds.center.z));
                uv.Add(new Vector2(0f, 0f));
                uv.Add(new Vector2(0f, 1f));
                uv.Add(new Vector2(1f, 1f));
                uv.Add(new Vector2(1f, 0f));
                triangles.Add(start);
                triangles.Add(start + 2);
                triangles.Add(start + 1);
                triangles.Add(start);
                triangles.Add(start + 3);
                triangles.Add(start + 2);
            }
        }

        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    private static Material LoadOrCreateMaterial(string path, Color color, bool emissive)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            material = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(material, path);
        }

        if (material.HasProperty("_BaseColor"))
            material.SetColor("_BaseColor", color);
        else if (material.HasProperty("_Color"))
            material.SetColor("_Color", color);
        if (material.HasProperty("_Smoothness"))
            material.SetFloat("_Smoothness", emissive ? 0.4f : 0.12f);
        if (emissive && material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", new Color(0.006f, 0.0055f, 0.0045f, 1f));
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    private static void EnsureGeneratedFolder()
    {
        if (!AssetDatabase.IsValidFolder(GeneratedFolder))
            AssetDatabase.CreateFolder("Assets/Environment", "Generated");
    }
}
