using System.Collections.Generic;
using FlyingSystem;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed class ProceduralCityStreamer : MonoBehaviour
{
    private const string BootstrapSceneName = "MainDemo";
    private const string BootstrapObjectName = "ProceduralCityStreamerRuntime";
    private const string BuildingPrefabAssetPath = "Assets/Cube.prefab";

    [Header("Scene References")]
    public EagleController eagleController;
    public Camera targetCamera;
    public GameObject buildingPrefab;

    [Header("Streaming")]
    public int chunkRadiusX = 3;
    public int chunkRadiusZ = 3;
    public float chunkSize = 72.0f;
    public float fixedCityHeight = -8.0f;
    public float forwardLookAhead = 52.0f;
    public float forwardLookAheadFromSpeed = 28.0f;
    public float chunkRefreshDistance = 24.0f;

    [Header("Layout")]
    public int blockCountPerChunk = 4;
    public float roadWidth = 7.5f;
    public float buildingInset = 2.5f;
    public float nearBandAltitude = 24.0f;
    public float midBandAltitude = 16.0f;
    public float farBandAltitude = 9.0f;
    public float nearBandHeight = 34.0f;
    public float midBandHeight = 20.0f;
    public float farBandHeight = 11.0f;

    [Header("Rendering")]
    public Color roadColor = new(0.08f, 0.09f, 0.11f, 1.0f);
    public Color laneStripeColor = new(0.95f, 0.77f, 0.23f, 1.0f);
    public Color nearBuildingColor = new(0.74f, 0.78f, 0.86f, 1.0f);
    public Color midBuildingColor = new(0.48f, 0.54f, 0.64f, 1.0f);
    public Color farBuildingColor = new(0.28f, 0.33f, 0.4f, 1.0f);
    public ShadowCastingMode shadowCastingMode = ShadowCastingMode.Off;

    private readonly Dictionary<Vector2Int, ChunkInstance> activeChunks = new();
    private readonly Queue<ChunkInstance> pooledChunks = new();
    private readonly List<Vector2Int> desiredCoords = new();
    private readonly List<Vector2Int> coordsToRelease = new();

    private Material roadMaterial;
    private Transform cityRoot;
    private Vector3 lastAnchorPosition = new(float.PositiveInfinity, 0.0f, 0.0f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (activeScene.name != BootstrapSceneName)
            return;

        if (FindAnyObjectByType<ProceduralCityStreamer>() != null)
            return;

        GameObject bootstrapObject = new(BootstrapObjectName);
        bootstrapObject.AddComponent<ProceduralCityStreamer>();
    }

    void Awake()
    {
        ResolveBuildingPrefab();
        EnsureMaterials();
        EnsureRoot();
    }

    void OnValidate()
    {
        ResolveBuildingPrefab();
    }

    void Update()
    {
        if (!ResolveSceneReferences())
            return;

        UpdateCityRootHeight();

        Vector3 anchorPosition = GetAnchorPosition();
        if ((anchorPosition - lastAnchorPosition).sqrMagnitude < chunkRefreshDistance * chunkRefreshDistance)
            return;

        lastAnchorPosition = anchorPosition;
        RefreshVisibleChunks(anchorPosition);
    }

    void OnDestroy()
    {
        if (Application.isPlaying)
        {
            Destroy(roadMaterial);
        }
        else
        {
            DestroyImmediate(roadMaterial);
        }
    }

    private bool ResolveSceneReferences()
    {
        if (eagleController == null)
            eagleController = FindAnyObjectByType<EagleController>();

        if (eagleController == null)
            return false;

        if (targetCamera == null)
            targetCamera = eagleController.characterCamera != null ? eagleController.characterCamera : Camera.main;

        return targetCamera != null;
    }

    private void UpdateCityRootHeight()
    {
        if (cityRoot == null)
            return;

        Vector3 rootPosition = cityRoot.position;
        rootPosition.y = fixedCityHeight;
        cityRoot.position = rootPosition;
    }

    private Vector3 GetAnchorPosition()
    {
        CreatureFlyingSystem flight = eagleController.GetComponent<CreatureFlyingSystem>();
        Vector3 movementDirection = flight != null ? flight.MovementDirection : eagleController.transform.forward;
        float speedOffset = flight != null ? flight.NormalizedSpeed * forwardLookAheadFromSpeed : 0.0f;
        Vector3 flatDirection = Vector3.ProjectOnPlane(movementDirection, Vector3.up).normalized;
        if (flatDirection.sqrMagnitude < 0.001f)
            flatDirection = eagleController.transform.forward;

        Vector3 anchor = eagleController.transform.position + flatDirection * (forwardLookAhead + speedOffset);
        anchor.y = 0.0f;
        return anchor;
    }

    private void RefreshVisibleChunks(Vector3 anchorPosition)
    {
        desiredCoords.Clear();
        coordsToRelease.Clear();

        int centerX = Mathf.RoundToInt(anchorPosition.x / chunkSize);
        int centerZ = Mathf.RoundToInt(anchorPosition.z / chunkSize);

        for (int z = -chunkRadiusZ; z <= chunkRadiusZ; z++)
        {
            for (int x = -chunkRadiusX; x <= chunkRadiusX; x++)
                desiredCoords.Add(new Vector2Int(centerX + x, centerZ + z));
        }

        foreach (KeyValuePair<Vector2Int, ChunkInstance> pair in activeChunks)
        {
            if (!desiredCoords.Contains(pair.Key))
                coordsToRelease.Add(pair.Key);
        }

        for (int i = 0; i < coordsToRelease.Count; i++)
            ReleaseChunk(coordsToRelease[i]);

        for (int i = 0; i < desiredCoords.Count; i++)
        {
            Vector2Int coord = desiredCoords[i];
            if (activeChunks.ContainsKey(coord))
                continue;

            ChunkInstance chunk = AcquireChunk();
            ConfigureChunk(chunk, coord, new Vector2Int(centerX, centerZ));
            activeChunks.Add(coord, chunk);
        }
    }

    private ChunkInstance AcquireChunk()
    {
        if (pooledChunks.Count > 0)
        {
            ChunkInstance pooled = pooledChunks.Dequeue();
            pooled.root.SetActive(true);
            return pooled;
        }

        GameObject chunkRoot = new("CityChunk");
        chunkRoot.transform.SetParent(cityRoot, false);

        GameObject roadsObject = new("Roads");
        roadsObject.transform.SetParent(chunkRoot.transform, false);
        MeshFilter roadFilter = roadsObject.AddComponent<MeshFilter>();
        MeshRenderer roadRenderer = roadsObject.AddComponent<MeshRenderer>();
        roadRenderer.sharedMaterial = roadMaterial;
        roadRenderer.shadowCastingMode = shadowCastingMode;
        roadRenderer.receiveShadows = false;

        GameObject buildingsObject = new("Buildings");
        buildingsObject.transform.SetParent(chunkRoot.transform, false);

        return new ChunkInstance
        {
            root = chunkRoot,
            roadFilter = roadFilter,
            buildingsRoot = buildingsObject.transform,
        };
    }

    private void ReleaseChunk(Vector2Int coord)
    {
        if (!activeChunks.TryGetValue(coord, out ChunkInstance chunk))
            return;

        activeChunks.Remove(coord);
        chunk.root.SetActive(false);
        pooledChunks.Enqueue(chunk);
    }

    private void ConfigureChunk(ChunkInstance chunk, Vector2Int coord, Vector2Int centerCoord)
    {
        chunk.root.name = $"CityChunk_{coord.x}_{coord.y}";
        chunk.root.transform.localPosition = new Vector3(coord.x * chunkSize, 0.0f, coord.y * chunkSize);
        chunk.coordinate = coord;

        BandSettings band = GetBandSettings(coord, centerCoord);
        BuildChunkRoadMesh(chunk, coord);
        BuildChunkBuildings(chunk, coord, band);
    }

    private BandSettings GetBandSettings(Vector2Int coord, Vector2Int centerCoord)
    {
        int ringDistance = Mathf.Max(Mathf.Abs(coord.x - centerCoord.x), Mathf.Abs(coord.y - centerCoord.y));

        if (ringDistance <= 1)
        {
            return new BandSettings
            {
                density = 0.92f,
                minHeight = nearBandAltitude,
                maxHeight = nearBandHeight,
                color = nearBuildingColor,
                roofVariance = 1.0f,
            };
        }

        if (ringDistance == 2)
        {
            return new BandSettings
            {
                density = 0.75f,
                minHeight = midBandAltitude,
                maxHeight = midBandHeight,
                color = midBuildingColor,
                roofVariance = 0.6f,
            };
        }

        return new BandSettings
        {
            density = 0.56f,
            minHeight = farBandAltitude,
            maxHeight = farBandHeight,
            color = farBuildingColor,
            roofVariance = 0.35f,
        };
    }

    private void BuildChunkRoadMesh(ChunkInstance chunk, Vector2Int coord)
    {
        MeshBuilder roadBuilder = new();

        BuildRoadGrid(roadBuilder, coord);
        chunk.roadFilter.sharedMesh = roadBuilder.ToMesh($"RoadChunk_{coord.x}_{coord.y}");
    }

    private void BuildRoadGrid(MeshBuilder builder, Vector2Int coord)
    {
        float halfSize = chunkSize * 0.5f;
        builder.AddQuad(
            new Vector3(-halfSize, 0.0f, -halfSize),
            new Vector3(halfSize, 0.0f, -halfSize),
            new Vector3(halfSize, 0.0f, halfSize),
            new Vector3(-halfSize, 0.0f, halfSize),
            roadColor);

        float blockSpan = chunkSize / blockCountPerChunk;
        float stripeWidth = 0.35f;
        float stripeLength = 6.0f;
        float stripeGap = 4.0f;

        for (int i = 1; i < blockCountPerChunk; i++)
        {
            float roadCenter = -halfSize + i * blockSpan;
            float stripeStart = -halfSize;
            while (stripeStart < halfSize)
            {
                float stripeEnd = Mathf.Min(stripeStart + stripeLength, halfSize);

                builder.AddQuad(
                    new Vector3(roadCenter - stripeWidth, 0.03f, stripeStart),
                    new Vector3(roadCenter + stripeWidth, 0.03f, stripeStart),
                    new Vector3(roadCenter + stripeWidth, 0.03f, stripeEnd),
                    new Vector3(roadCenter - stripeWidth, 0.03f, stripeEnd),
                    laneStripeColor);

                builder.AddQuad(
                    new Vector3(stripeStart, 0.03f, roadCenter - stripeWidth),
                    new Vector3(stripeEnd, 0.03f, roadCenter - stripeWidth),
                    new Vector3(stripeEnd, 0.03f, roadCenter + stripeWidth),
                    new Vector3(stripeStart, 0.03f, roadCenter + stripeWidth),
                    laneStripeColor);

                stripeStart += stripeLength + stripeGap;
            }
        }
    }

    private void BuildChunkBuildings(ChunkInstance chunk, Vector2Int coord, BandSettings band)
    {
        float blockSpan = chunkSize / blockCountPerChunk;
        float buildableSpan = blockSpan - roadWidth - buildingInset * 2.0f;
        HashRandom random = new(coord.x, coord.y);
        int buildingIndex = 0;

        for (int z = 0; z < blockCountPerChunk; z++)
        {
            for (int x = 0; x < blockCountPerChunk; x++)
            {
                if (random.NextFloat() > band.density)
                    continue;

                float blockOriginX = -chunkSize * 0.5f + x * blockSpan;
                float blockOriginZ = -chunkSize * 0.5f + z * blockSpan;
                float cellMinX = blockOriginX + roadWidth * 0.5f + buildingInset;
                float cellMaxX = blockOriginX + blockSpan - roadWidth * 0.5f - buildingInset;
                float cellMinZ = blockOriginZ + roadWidth * 0.5f + buildingInset;
                float cellMaxZ = blockOriginZ + blockSpan - roadWidth * 0.5f - buildingInset;

                int buildingCount = random.NextIntInclusive(1, band.roofVariance > 0.7f ? 3 : 2);
                for (int i = 0; i < buildingCount; i++)
                {
                    float width = random.NextFloat(buildableSpan * 0.28f, buildableSpan * 0.72f);
                    float depth = random.NextFloat(buildableSpan * 0.28f, buildableSpan * 0.72f);
                    float height = random.NextFloat(band.minHeight, band.maxHeight);

                    float centerX = random.NextFloat(cellMinX + width * 0.5f, cellMaxX - width * 0.5f);
                    float centerZ = random.NextFloat(cellMinZ + depth * 0.5f, cellMaxZ - depth * 0.5f);
                    float y = height * 0.5f;

                    Transform building = GetOrCreateBuildingInstance(chunk, buildingIndex++);
                    ConfigureBuildingInstance(building, new Vector3(centerX, y, centerZ), new Vector3(width, height, depth), band.color);

                    if (band.roofVariance > 0.4f && random.NextFloat() < 0.35f)
                    {
                        float roofHeight = Mathf.Max(1.0f, height * random.NextFloat(0.06f, 0.14f));
                        float roofWidth = width * random.NextFloat(0.3f, 0.6f);
                        float roofDepth = depth * random.NextFloat(0.3f, 0.6f);
                        Transform roof = GetOrCreateBuildingInstance(chunk, buildingIndex++);
                        ConfigureBuildingInstance(
                            roof,
                            new Vector3(centerX, height + roofHeight * 0.5f, centerZ),
                            new Vector3(roofWidth, roofHeight, roofDepth),
                            Color.Lerp(band.color, Color.white, 0.12f));
                    }
                }
            }
        }

        for (int i = buildingIndex; i < chunk.buildingInstances.Count; i++)
            chunk.buildingInstances[i].gameObject.SetActive(false);
    }

    private void EnsureMaterials()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");

        roadMaterial = new Material(shader) { name = "ProceduralCityRoadMaterial" };
        roadMaterial.color = Color.white;
        roadMaterial.enableInstancing = true;

    }

    private void EnsureRoot()
    {
        if (cityRoot != null)
            return;

        GameObject root = new("ProceduralCityRoot");
        root.transform.SetParent(transform, false);
        cityRoot = root.transform;
    }

    private struct BandSettings
    {
        public float density;
        public float minHeight;
        public float maxHeight;
        public Color color;
        public float roofVariance;
    }

    private struct HashRandom
    {
        private uint state;

        public HashRandom(int x, int y)
        {
            state = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ 0x9E3779B9u;
            if (state == 0)
                state = 1;
        }

        public float NextFloat()
        {
            state = state * 1664525u + 1013904223u;
            return (state & 0x00FFFFFFu) / 16777215.0f;
        }

        public float NextFloat(float min, float max)
        {
            return Mathf.Lerp(min, max, NextFloat());
        }

        public int NextIntInclusive(int min, int max)
        {
            if (max <= min)
                return min;

            return min + Mathf.FloorToInt(NextFloat() * (max - min + 1));
        }
    }

    private sealed class ChunkInstance
    {
        public GameObject root;
        public MeshFilter roadFilter;
        public Transform buildingsRoot;
        public readonly List<Transform> buildingInstances = new();
        public Vector2Int coordinate;
    }

    private Transform GetOrCreateBuildingInstance(ChunkInstance chunk, int index)
    {
        while (chunk.buildingInstances.Count <= index)
        {
            GameObject buildingObject;
            if (buildingPrefab != null)
            {
                buildingObject = Instantiate(buildingPrefab, chunk.buildingsRoot);
                buildingObject.name = $"Building_{chunk.buildingInstances.Count}";
            }
            else
            {
                buildingObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                buildingObject.name = $"Building_{chunk.buildingInstances.Count}";
                buildingObject.transform.SetParent(chunk.buildingsRoot, false);
            }

            DisableCollider(buildingObject);
            ApplyRendererDefaults(buildingObject);
            chunk.buildingInstances.Add(buildingObject.transform);
        }

        Transform building = chunk.buildingInstances[index];
        building.gameObject.SetActive(true);
        return building;
    }

    private void ConfigureBuildingInstance(Transform building, Vector3 localPosition, Vector3 localScale, Color color)
    {
        building.localPosition = localPosition;
        building.localRotation = Quaternion.identity;
        building.localScale = localScale;

        Renderer renderer = building.GetComponent<Renderer>();
        if (renderer != null)
        {
            MaterialPropertyBlock block = new();
            renderer.GetPropertyBlock(block);
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            renderer.SetPropertyBlock(block);
        }
    }

    private void DisableCollider(GameObject buildingObject)
    {
        Collider collider = buildingObject.GetComponent<Collider>();
        if (collider != null)
            collider.enabled = false;
    }

    private void ApplyRendererDefaults(GameObject buildingObject)
    {
        Renderer renderer = buildingObject.GetComponent<Renderer>();
        if (renderer == null)
            return;

        renderer.shadowCastingMode = shadowCastingMode;
        renderer.receiveShadows = false;

        if (renderer.sharedMaterial != null)
            renderer.sharedMaterial.enableInstancing = true;
    }

    private void ResolveBuildingPrefab()
    {
#if UNITY_EDITOR
        if (buildingPrefab == null)
            buildingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPrefabAssetPath);
#endif
    }

    private sealed class MeshBuilder
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<int> triangles = new();
        private readonly List<Color> colors = new();
        private readonly List<Vector3> normals = new();

        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
            int startIndex = vertices.Count;

            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
            vertices.Add(d);

            normals.Add(normal);
            normals.Add(normal);
            normals.Add(normal);
            normals.Add(normal);

            colors.Add(color);
            colors.Add(color);
            colors.Add(color);
            colors.Add(color);

            triangles.Add(startIndex);
            triangles.Add(startIndex + 1);
            triangles.Add(startIndex + 2);
            triangles.Add(startIndex);
            triangles.Add(startIndex + 2);
            triangles.Add(startIndex + 3);
        }
        public Mesh ToMesh(string meshName)
        {
            Mesh mesh = new() { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
