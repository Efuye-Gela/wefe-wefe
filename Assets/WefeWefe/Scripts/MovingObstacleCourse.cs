using System.Collections.Generic;
using FlyingSystem;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed class MovingObstacleCourse : MonoBehaviour
{
    private const string BootstrapSceneName = "MainDemo";
    private const string BootstrapObjectName = "MovingObstacleCourseRuntime";
    private const string CubePrefabAssetPath = "Assets/Cube.prefab";

    [Header("Scene References")]
    public EagleController eagleController;
    public BirdMissionController missionController;
    public GameObject obstaclePrefab;

    [Header("Course Layout")]
    public int obstacleCount = 6;
    public float pathStartInset = 18.0f;
    public float pathEndInset = 20.0f;
    public float obstacleAltitudeAboveFlightLimit = 7.5f;
    public float alternatingAltitudeStep = 2.5f;
    public float sideMotionAmplitude = 10.0f;
    public float verticalMotionAmplitude = 6.0f;
    public float obstacleSpacingJitter = 0.08f;

    [Header("Obstacle Size")]
    public Vector3 lateralObstacleScale = new(3.8f, 8.5f, 3.8f);
    public Vector3 verticalObstacleScale = new(10.0f, 2.8f, 3.2f);

    [Header("Motion")]
    public float lateralMotionSpeedMin = 1.0f;
    public float lateralMotionSpeedMax = 1.6f;
    public float verticalMotionSpeedMin = 0.9f;
    public float verticalMotionSpeedMax = 1.35f;

    [Header("Rendering")]
    public Color lateralObstacleColor = new(0.95f, 0.44f, 0.24f, 1.0f);
    public Color verticalObstacleColor = new(0.96f, 0.82f, 0.22f, 1.0f);
    public ShadowCastingMode shadowCastingMode = ShadowCastingMode.On;

    private readonly List<ObstacleRuntime> obstacles = new();
    private Transform obstacleRoot;
    private bool builtCourse;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        if (activeScene.name != BootstrapSceneName)
            return;

        if (FindAnyObjectByType<MovingObstacleCourse>() != null)
            return;

        GameObject bootstrapObject = new(BootstrapObjectName);
        bootstrapObject.AddComponent<MovingObstacleCourse>();
    }

    void Awake()
    {
        ResolveObstaclePrefab();
        EnsureRoot();
    }

    void OnValidate()
    {
        ResolveObstaclePrefab();
    }

    void Update()
    {
        if (!ResolveSceneReferences())
            return;

        if (!builtCourse)
        {
            BuildCourse();
            builtCourse = obstacles.Count > 0;
        }

        AnimateObstacles();
    }

    private bool ResolveSceneReferences()
    {
        if (eagleController == null)
            eagleController = FindAnyObjectByType<EagleController>();

        if (eagleController == null)
            return false;

        if (missionController == null)
            missionController = eagleController.missionController != null
                ? eagleController.missionController
                : eagleController.GetComponent<BirdMissionController>();

        return missionController != null && missionController.startPoint != null && missionController.goalPoint != null;
    }

    private void BuildCourse()
    {
        ClearExistingObstacles();
        EnsureRoot();

        CreatureFlyingSystem flight = eagleController != null ? eagleController.GetComponent<CreatureFlyingSystem>() : null;
        float minimumAltitude = flight != null ? flight.minimumFlightAltitude : 18.0f;

        Vector3 startPosition = missionController.startPoint.position;
        Vector3 goalPosition = missionController.goalPoint.position;
        Vector3 courseVector = goalPosition - startPosition;
        Vector3 pathDirection = Vector3.ProjectOnPlane(courseVector, Vector3.up).normalized;
        if (pathDirection.sqrMagnitude < 0.001f)
            pathDirection = Vector3.ProjectOnPlane(eagleController.transform.forward, Vector3.up).normalized;

        if (pathDirection.sqrMagnitude < 0.001f)
            pathDirection = Vector3.forward;

        Vector3 pathRight = Vector3.Cross(Vector3.up, pathDirection).normalized;
        float totalDistance = Vector3.Distance(startPosition, goalPosition);
        float usableDistance = Mathf.Max(20.0f, totalDistance - pathStartInset - pathEndInset);
        Vector3 routeStart = startPosition + pathDirection * pathStartInset;

        for (int i = 0; i < obstacleCount; i++)
        {
            float t = (i + 1.0f) / (obstacleCount + 1.0f);
            float jitter = ((i * 0.37f) % 1.0f - 0.5f) * obstacleSpacingJitter;
            float distanceAlongPath = Mathf.Clamp01(t + jitter) * usableDistance;

            Vector3 basePosition = routeStart + pathDirection * distanceAlongPath;
            basePosition.y = minimumAltitude + obstacleAltitudeAboveFlightLimit + ((i % 2 == 0) ? 0.0f : alternatingAltitudeStep);

            bool movesLaterally = i % 2 == 0;
            Vector3 scale = movesLaterally ? lateralObstacleScale : verticalObstacleScale;
            Color color = movesLaterally ? lateralObstacleColor : verticalObstacleColor;
            float speed = movesLaterally
                ? Mathf.Lerp(lateralMotionSpeedMin, lateralMotionSpeedMax, (i + 1.0f) / obstacleCount)
                : Mathf.Lerp(verticalMotionSpeedMin, verticalMotionSpeedMax, (i + 1.0f) / obstacleCount);

            ObstacleRuntime runtime = CreateObstacleRuntime(i, basePosition, scale, color);
            runtime.motionType = movesLaterally ? MotionType.LeftRight : MotionType.UpDown;
            runtime.motionAxis = movesLaterally ? pathRight : Vector3.up;
            runtime.amplitude = movesLaterally ? sideMotionAmplitude : verticalMotionAmplitude;
            runtime.frequency = speed;
            runtime.phaseOffset = i * 0.7f;

            obstacles.Add(runtime);
        }
    }

    private void AnimateObstacles()
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            ObstacleRuntime obstacle = obstacles[i];
            if (obstacle.transform == null)
                continue;

            float offset = Mathf.Sin(Time.time * obstacle.frequency + obstacle.phaseOffset) * obstacle.amplitude;
            obstacle.transform.position = obstacle.basePosition + obstacle.motionAxis * offset;
        }
    }

    private ObstacleRuntime CreateObstacleRuntime(int index, Vector3 position, Vector3 scale, Color color)
    {
        GameObject obstacleObject = InstantiateObstacleObject();
        obstacleObject.name = $"MovingObstacle_{index + 1}";
        obstacleObject.transform.SetParent(obstacleRoot, true);
        obstacleObject.transform.position = position;
        obstacleObject.transform.rotation = Quaternion.identity;
        obstacleObject.transform.localScale = scale;

        Renderer renderer = obstacleObject.GetComponentInChildren<Renderer>();
        if (renderer != null)
        {
            MaterialPropertyBlock propertyBlock = new();
            renderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor("_BaseColor", color);
            propertyBlock.SetColor("_Color", color);
            renderer.SetPropertyBlock(propertyBlock);
            renderer.shadowCastingMode = shadowCastingMode;
        }

        Collider[] colliders = obstacleObject.GetComponentsInChildren<Collider>();
        for (int i = 0; i < colliders.Length; i++)
            colliders[i].isTrigger = false;

        return new ObstacleRuntime
        {
            transform = obstacleObject.transform,
            basePosition = position,
        };
    }

    private GameObject InstantiateObstacleObject()
    {
        if (obstaclePrefab != null)
            return Instantiate(obstaclePrefab);

        GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
        primitive.name = "ObstacleCube";
        return primitive;
    }

    private void ClearExistingObstacles()
    {
        obstacles.Clear();

        if (obstacleRoot == null)
            return;

        for (int i = obstacleRoot.childCount - 1; i >= 0; i--)
        {
            Transform child = obstacleRoot.GetChild(i);
            if (Application.isPlaying)
                Destroy(child.gameObject);
            else
                DestroyImmediate(child.gameObject);
        }
    }

    private void EnsureRoot()
    {
        if (obstacleRoot != null)
            return;

        Transform existingRoot = transform.Find("ObstacleCourseRoot");
        if (existingRoot != null)
        {
            obstacleRoot = existingRoot;
            return;
        }

        GameObject rootObject = new("ObstacleCourseRoot");
        rootObject.transform.SetParent(transform, false);
        obstacleRoot = rootObject.transform;
    }

    private void ResolveObstaclePrefab()
    {
        if (obstaclePrefab != null)
            return;

#if UNITY_EDITOR
        obstaclePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CubePrefabAssetPath);
#endif
    }

    private enum MotionType
    {
        LeftRight,
        UpDown
    }

    private sealed class ObstacleRuntime
    {
        public Transform transform;
        public Vector3 basePosition;
        public Vector3 motionAxis;
        public float amplitude;
        public float frequency;
        public float phaseOffset;
        public MotionType motionType;
    }
}
