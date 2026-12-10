using System.Collections.Generic;
using System.Reflection;
using ProjectAlice;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public static class AliceMapGenerator
{
    private const string RootName = "--- ALICE_GENERATED_MAP ---";
    private const string GeneratedFolder = "Assets/ALICE_Generated";
    private const string MaterialsFolder = GeneratedFolder + "/Materials";
    private const float ArenaSize = 40f;
    private const float WallHeight = 3f;
    private const float WallThickness = 1f;

    private struct BuildingSpec
    {
        public Vector3 Center;
        public Vector3 Size;
        public BuildingSpec(float x, float z, float sx, float h, float sz)
        {
            Center = new Vector3(x, h * 0.5f, z);
            Size = new Vector3(sx, h, sz);
        }
    }

    private static readonly BuildingSpec[] Buildings =
    {
        new BuildingSpec(-10f, -10f, 6f, 4f, 6f),
        new BuildingSpec(10f, -10f, 5f, 6f, 8f),
        new BuildingSpec(-10f, 10f, 8f, 3f, 5f),
        new BuildingSpec(10f, 10f, 6f, 5f, 6f),
        new BuildingSpec(0f, 0f, 4f, 8f, 4f),
        new BuildingSpec(14f, 0f, 3f, 3f, 6f),
    };

    private static readonly Vector3[] ResourcePositions =
    {
        new Vector3(-16f, 0f, -3f),
        new Vector3(4f, 0f, -16f),
        new Vector3(16f, 0f, 15f),
        new Vector3(-4f, 0f, 16f),
    };

    private static readonly Vector3[] PatrolPositions =
    {
        new Vector3(-16f, 0f, -16f), new Vector3(0f, 0f, -16f), new Vector3(16f, 0f, -16f),
        new Vector3(17f, 0f, 6f), new Vector3(16f, 0f, 16f), new Vector3(0f, 0f, 17f),
        new Vector3(-17f, 0f, 16f), new Vector3(-17f, 0f, 0f), new Vector3(-5f, 0f, 0f),
        new Vector3(5f, 0f, 5f),
    };

    private struct NpcSpec
    {
        public string Id;
        public string Role;
        public Vector3 Position;
        public Color Color;
    }

    private static readonly NpcSpec[] Npcs =
    {
        new NpcSpec { Id = "npc_01", Role = "Scout", Position = new Vector3(-15f, 0f, -15f), Color = new Color(0.25f, 0.55f, 1f) },
        new NpcSpec { Id = "npc_02", Role = "Collector", Position = new Vector3(16f, 0f, -6f), Color = new Color(0.15f, 0.35f, 0.9f) },
        new NpcSpec { Id = "npc_03", Role = "Guard", Position = new Vector3(-16f, 0f, 16f), Color = new Color(0.1f, 0.2f, 0.65f) },
    };

    [MenuItem("Project ALICE/Generate Training Arena")]
    public static void GenerateTrainingArena()
    {
        EnsureTag(AliceNpcBrain.ResourceTag);
        EnsureFolder("Assets", "ALICE_Generated");
        EnsureFolder(GeneratedFolder, "Materials");
        AllowHttpForLanServer();

        DeleteExistingRoot();

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Generate ALICE Training Arena");

        var groundMat = GetOrCreateMaterial("Alice_Ground", new Color(0.55f, 0.62f, 0.52f));
        var wallMat = GetOrCreateMaterial("Alice_Wall", new Color(0.45f, 0.45f, 0.48f));
        var buildingMat = GetOrCreateMaterial("Alice_Building", new Color(0.7f, 0.7f, 0.72f));
        var resourceMat = GetOrCreateMaterial("Alice_Resource", new Color(1f, 0.85f, 0.1f));
        var eyeMat = GetOrCreateMaterial("Alice_NpcEye", new Color(0.05f, 0.05f, 0.08f));

        var environment = CreateChild("Environment", root.transform);
        CreateGround(environment.transform, groundMat);
        CreateWalls(environment.transform, wallMat);
        CreateBuildings(environment.transform, buildingMat);

        NavMeshData navMesh = BakeNavMesh(environment.transform);

        CreateResources(root.transform, resourceMat);
        Transform[] patrolPoints = CreatePatrolPoints(root.transform);
        SetupLighting(root.transform);
        SetupCamera(root.transform);
        CreateNpcs(root.transform, eyeMat, navMesh, patrolPoints);

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Selection.activeGameObject = root;
        Debug.Log("[ALICE] Training arena generated. Save the scene (Ctrl+S) and press Play.");
    }

    // ------------------------------------------------------------- Helpers

    private static void EnsureTag(string tag)
    {
        foreach (var existing in InternalEditorUtility.tags)
            if (existing == tag)
                return;

        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var tags = tagManager.FindProperty("tags");
        tags.InsertArrayElementAtIndex(tags.arraySize);
        tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
        tagManager.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();
    }

    // The ALICE server is reached over plain http on the LAN; Unity 6 blocks http by default.
    private static void AllowHttpForLanServer()
    {
        if (PlayerSettings.insecureHttpOption == InsecureHttpOption.AlwaysAllowed)
            return;
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        Debug.Log("[ALICE] Player Settings: 'Allow downloads over HTTP' set to 'Always allowed' for the LAN ALICE server.");
    }

    private static void EnsureFolder(string parent, string name)
    {
        if (!AssetDatabase.IsValidFolder($"{parent}/{name}"))
            AssetDatabase.CreateFolder(parent, name);
    }

    private static void DeleteExistingRoot()
    {
        foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == RootName)
                Undo.DestroyObjectImmediate(go);
    }

    private static Material GetOrCreateMaterial(string name, Color color)
    {
        string path = $"{MaterialsFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit")
                            ?? Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Standard");
            mat = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(mat, path);
        }

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", color);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    private static GameObject CreateChild(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static GameObject CreatePrimitive(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Material mat, bool isStatic)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        if (isStatic)
            GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return go;
    }

    // --------------------------------------------------------- Environment

    private static void CreateGround(Transform parent, Material mat)
    {
        var ground = CreatePrimitive(PrimitiveType.Cube, "Ground", parent,
            new Vector3(0f, -0.5f, 0f), new Vector3(ArenaSize, 1f, ArenaSize), mat, true);
        ground.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    private static void CreateWalls(Transform parent, Material mat)
    {
        var walls = CreateChild("Walls", parent).transform;
        float half = ArenaSize * 0.5f - WallThickness * 0.5f;
        float y = WallHeight * 0.5f;
        CreatePrimitive(PrimitiveType.Cube, "Wall_North", walls, new Vector3(0f, y, half), new Vector3(ArenaSize, WallHeight, WallThickness), mat, true);
        CreatePrimitive(PrimitiveType.Cube, "Wall_South", walls, new Vector3(0f, y, -half), new Vector3(ArenaSize, WallHeight, WallThickness), mat, true);
        CreatePrimitive(PrimitiveType.Cube, "Wall_East", walls, new Vector3(half, y, 0f), new Vector3(WallThickness, WallHeight, ArenaSize), mat, true);
        CreatePrimitive(PrimitiveType.Cube, "Wall_West", walls, new Vector3(-half, y, 0f), new Vector3(WallThickness, WallHeight, ArenaSize), mat, true);
    }

    private static void CreateBuildings(Transform parent, Material mat)
    {
        var buildings = CreateChild("Buildings", parent).transform;
        for (int i = 0; i < Buildings.Length; i++)
            CreatePrimitive(PrimitiveType.Cube, $"Building_{i + 1:00}", buildings, Buildings[i].Center, Buildings[i].Size, mat, true);
    }

    private static void CreateResources(Transform parent, Material mat)
    {
        var resources = CreateChild("Resources", parent).transform;
        for (int i = 0; i < ResourcePositions.Length; i++)
        {
            var res = CreatePrimitive(PrimitiveType.Cylinder, $"EnergyCore_{i + 1:00}", resources,
                ResourcePositions[i] + new Vector3(0f, 0.5f, 0f), new Vector3(0.8f, 0.5f, 0.8f), mat, false);
            res.tag = AliceNpcBrain.ResourceTag;
            res.GetComponent<Collider>().isTrigger = true;
            res.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    private static Transform[] CreatePatrolPoints(Transform parent)
    {
        var group = CreateChild("PatrolPoints", parent).transform;
        var points = new Transform[PatrolPositions.Length];
        for (int i = 0; i < PatrolPositions.Length; i++)
        {
            var p = CreateChild($"PatrolPoint_{i + 1:00}", group);
            p.transform.localPosition = PatrolPositions[i];
            points[i] = p.transform;
        }
        return points;
    }

    // ------------------------------------------------------------- NavMesh

    private static NavMeshData BakeNavMesh(Transform environment)
    {
        var sources = new List<NavMeshBuildSource>();
        Physics.SyncTransforms();
        UnityEngine.AI.NavMeshBuilder.CollectSources(environment, ~0, NavMeshCollectGeometry.PhysicsColliders, 0,
            new List<NavMeshBuildMarkup>(), sources);

        NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
        var bounds = new Bounds(new Vector3(0f, 2f, 0f), new Vector3(ArenaSize + 4f, 12f, ArenaSize + 4f));
        NavMeshData data = UnityEngine.AI.NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        if (data == null)
        {
            Debug.LogError("[ALICE] NavMesh bake failed.");
            return null;
        }

        // One asset per scene so regenerating one scene never breaks another scene's NPCs.
        string sceneName = SceneManager.GetActiveScene().name;
        if (string.IsNullOrEmpty(sceneName))
            sceneName = "Untitled";
        string assetPath = $"{GeneratedFolder}/AliceArenaNavMesh_{sceneName}.asset";

        data.name = $"AliceArenaNavMesh_{sceneName}";
        if (AssetDatabase.LoadAssetAtPath<NavMeshData>(assetPath) != null)
            AssetDatabase.DeleteAsset(assetPath);
        AssetDatabase.CreateAsset(data, assetPath);
        AssetDatabase.SaveAssets();
        return AssetDatabase.LoadAssetAtPath<NavMeshData>(assetPath);
    }

    // -------------------------------------------------- Lighting & Camera

    private static void SetupLighting(Transform root)
    {
        Light sun = null;
#pragma warning disable CS0618 // sort-mode overloads are obsolete in 6000.3+, but the only ones in 6000.0
        foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
#pragma warning restore CS0618
        {
            if (light.type == LightType.Directional)
            {
                sun = light;
                break;
            }
        }

        if (sun == null)
        {
            var go = CreateChild("Directional Light", root);
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
        }

        Undo.RecordObject(sun, "ALICE Lighting");
        Undo.RecordObject(sun.transform, "ALICE Lighting");
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        sun.intensity = 1.1f;
        sun.shadows = LightShadows.Hard;
        sun.shadowResolution = LightShadowResolution.Low;
        sun.shadowStrength = 0.7f;

        QualitySettings.shadows = ShadowQuality.HardOnly;
        QualitySettings.shadowResolution = ShadowResolution.Low;
        QualitySettings.shadowDistance = 50f;
        QualitySettings.shadowCascades = 1;

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.68f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.5f, 0.52f, 0.55f);
        RenderSettings.ambientGroundColor = new Color(0.3f, 0.3f, 0.3f);

        ConfigureUrpShadows();
    }

    // Reflection keeps this file compiling even if URP is not installed.
    private static void ConfigureUrpShadows()
    {
        RenderPipelineAsset rp = GraphicsSettings.currentRenderPipeline;
        if (rp == null || !rp.GetType().Name.Contains("Universal"))
            return;

        Undo.RecordObject(rp, "ALICE URP Shadows");
        TrySetProperty(rp, "supportsSoftShadows", false);
        TrySetProperty(rp, "mainLightShadowmapResolution", 1024);
        TrySetProperty(rp, "shadowDistance", 50f);
        TrySetProperty(rp, "shadowCascadeCount", 1);
        TrySetProperty(rp, "supportsAdditionalLightShadows", false);
        EditorUtility.SetDirty(rp);
    }

    private static void TrySetProperty(object target, string name, object value)
    {
        var prop = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var setter = prop?.GetSetMethod(true);
        if (setter == null || prop.PropertyType != value.GetType())
            return;
        try
        {
            setter.Invoke(target, new[] { value });
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[ALICE] Could not set URP '{name}': {e.Message}");
        }
    }

    private static void SetupCamera(Transform root)
    {
        Camera cam = Camera.main;
        if (cam == null)
        {
#pragma warning disable CS0618 // sort-mode overloads are obsolete in 6000.3+, but the only ones in 6000.0
            var cams = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#pragma warning restore CS0618
            cam = cams.Length > 0 ? cams[0] : null;
        }

        if (cam == null)
        {
            var go = CreateChild("Main Camera", root);
            go.tag = "MainCamera";
            cam = go.AddComponent<Camera>();
            go.AddComponent<AudioListener>();
        }

        Undo.RecordObject(cam, "ALICE Camera");
        Undo.RecordObject(cam.transform, "ALICE Camera");
        cam.transform.position = new Vector3(0f, 30f, -28f);
        cam.transform.LookAt(new Vector3(0f, 0f, 2f));
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 150f;
        cam.allowHDR = false;
        cam.allowMSAA = false;
    }

    // ---------------------------------------------------------------- NPCs

    private static void CreateNpcs(Transform root, Material eyeMat, NavMeshData navMesh, Transform[] patrolPoints)
    {
        var group = CreateChild("NPCs", root).transform;
        for (int i = 0; i < Npcs.Length; i++)
        {
            NpcSpec spec = Npcs[i];
            var bodyMat = GetOrCreateMaterial($"Alice_Npc_{spec.Role}", spec.Color);

            var npc = CreatePrimitive(PrimitiveType.Capsule, $"Alice_NPC_{i + 1:00}", group,
                spec.Position + new Vector3(0f, 1f, 0f), Vector3.one, bodyMat, false);
            npc.transform.LookAt(new Vector3(0f, 1f, 0f));

            var eye = CreatePrimitive(PrimitiveType.Cube, "Eye", npc.transform,
                new Vector3(0f, 0.5f, 0.45f), new Vector3(0.5f, 0.2f, 0.2f), eyeMat, false);
            Object.DestroyImmediate(eye.GetComponent<Collider>());
            eye.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            var agent = npc.AddComponent<NavMeshAgent>();
            agent.baseOffset = 1f;
            agent.radius = 0.45f;
            agent.height = 2f;
            agent.speed = 3.5f;
            agent.angularSpeed = 360f;
            agent.acceleration = 10f;
            agent.stoppingDistance = 0.3f;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;
            agent.enabled = false; // enabled by AliceNpcBrain after the NavMesh is registered

            var brain = npc.AddComponent<AliceNpcBrain>();
            brain.npcId = spec.Id;
            brain.personalityRole = spec.Role;
            brain.arenaNavMesh = navMesh;
            brain.patrolPoints = patrolPoints;
            brain.thoughtLabel = CreateThoughtLabel(npc.transform, spec);
        }
    }

    private static TextMesh CreateThoughtLabel(Transform npc, NpcSpec spec)
    {
        var go = CreateChild("ThoughtLabel", npc);
        go.transform.localPosition = new Vector3(0f, 1.6f, 0f);

        var text = go.AddComponent<TextMesh>();
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.font = font;
        text.text = $"{spec.Id} [{spec.Role}]";
        text.anchor = TextAnchor.LowerCenter;
        text.alignment = TextAlignment.Center;
        text.fontSize = 48;
        text.characterSize = 0.05f;
        text.color = Color.white;

        var renderer = go.GetComponent<MeshRenderer>();
        if (font != null)
            renderer.sharedMaterial = font.material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return text;
    }
}
