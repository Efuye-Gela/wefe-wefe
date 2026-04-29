using UnityEngine;

public sealed class BirdMissionController : MonoBehaviour
{
    public enum MissionPhase
    {
        FlyToGoal,
        ReturnToBase,
        Completed
    }

    [Header("Mission Layout")]
    public Transform startPoint;
    public Transform goalPoint;
    public float goalForwardDistance = 85.0f;
    public float goalHeightOffset = 6.0f;
    public float objectiveReachRadius = 7.5f;

    [Header("Scene References")]
    public BirdMissionHUD missionHud;
    public bool createRuntimeFallbacks = true;

    [Header("Mission Flow")]
    public bool autoRestart = true;
    public float restartDelay = 2.0f;
    public string outboundObjective = "Fly to the goal";
    public string returnObjective = "Return to the start point";
    public string completedObjective = "Mission complete";

    [Header("Marker Visuals")]
    public float markerScale = 4.5f;
    public float markerBobAmplitude = 0.65f;
    public float markerBobFrequency = 1.6f;
    public float markerSpinSpeed = 45.0f;
    public Color activeMarkerColor = new Color(1.0f, 0.82f, 0.15f, 1.0f);
    public Color inactiveMarkerColor = new Color(0.35f, 0.8f, 1.0f, 0.65f);
    public Color completedMarkerColor = new Color(0.35f, 1.0f, 0.5f, 1.0f);

    public MissionPhase Phase { get; private set; }
    public string ObjectiveText { get; private set; }
    public float DistanceToObjective { get; private set; }

    private EagleController eagleController;
    private Transform birdTransform;
    private bool initialized;
    private float restartTimer;
    private MarkerRuntime startMarker;
    private MarkerRuntime goalMarker;
    public void Initialize(EagleController controller)
    {
        if (initialized || controller == null)
            return;

        eagleController = controller;
        birdTransform = controller.transform;

        Vector3 initialPosition = birdTransform.position;
        Vector3 initialForward = birdTransform.forward.sqrMagnitude > 0.001f ? birdTransform.forward.normalized : Vector3.forward;

        if (startPoint == null && createRuntimeFallbacks)
            startPoint = CreateMarkerTransform("MissionStartPoint", initialPosition, inactiveMarkerColor, out startMarker);
        else if (startPoint != null)
            startMarker = BindExistingMarker(startPoint, inactiveMarkerColor);

        if (goalPoint == null && createRuntimeFallbacks)
        {
            Vector3 goalPosition = initialPosition + initialForward * goalForwardDistance + Vector3.up * goalHeightOffset;
            goalPoint = CreateMarkerTransform("MissionGoalPoint", goalPosition, activeMarkerColor, out goalMarker);
        }
        else if (goalPoint != null)
        {
            goalMarker = BindExistingMarker(goalPoint, activeMarkerColor);
        }

        if (missionHud == null)
            missionHud = GetComponent<BirdMissionHUD>();

        if (missionHud == null && createRuntimeFallbacks)
            missionHud = gameObject.AddComponent<BirdMissionHUD>();

        if (missionHud != null)
            missionHud.Initialize(this);

        if (startPoint == null)
            Debug.LogWarning("BirdMissionController could not find a Start Point in the scene, and runtime fallback is disabled.", this);

        if (goalPoint == null)
            Debug.LogWarning("BirdMissionController could not find a Goal Point in the scene, and runtime fallback is disabled.", this);

        BeginOutboundPhase();

        initialized = true;
    }

    void Update()
    {
        if (!initialized || birdTransform == null)
            return;

        UpdateMarkerVisuals();
        UpdateMissionState();
    }

    private void UpdateMissionState()
    {
        Transform currentObjective = GetCurrentObjective();
        if (currentObjective == null)
            return;

        DistanceToObjective = Vector3.Distance(birdTransform.position, currentObjective.position);

        if (Phase == MissionPhase.Completed)
        {
            if (!autoRestart)
                return;

            restartTimer -= Time.deltaTime;
            if (restartTimer <= 0.0f)
                BeginOutboundPhase();

            return;
        }

        if (DistanceToObjective > objectiveReachRadius)
            return;

        if (Phase == MissionPhase.FlyToGoal)
            BeginReturnPhase();
        else if (Phase == MissionPhase.ReturnToBase)
            CompleteMission();
    }

    private void BeginOutboundPhase()
    {
        Phase = MissionPhase.FlyToGoal;
        ObjectiveText = outboundObjective;
        DistanceToObjective = goalPoint != null && birdTransform != null ? Vector3.Distance(birdTransform.position, goalPoint.position) : 0.0f;

        ApplyMarkerColor(startMarker, inactiveMarkerColor);
        ApplyMarkerColor(goalMarker, activeMarkerColor);
    }

    private void BeginReturnPhase()
    {
        Phase = MissionPhase.ReturnToBase;
        ObjectiveText = returnObjective;
        DistanceToObjective = startPoint != null && birdTransform != null ? Vector3.Distance(birdTransform.position, startPoint.position) : 0.0f;

        ApplyMarkerColor(startMarker, activeMarkerColor);
        ApplyMarkerColor(goalMarker, inactiveMarkerColor);
    }

    private void CompleteMission()
    {
        Phase = MissionPhase.Completed;
        ObjectiveText = completedObjective;
        DistanceToObjective = 0.0f;
        restartTimer = restartDelay;

        ApplyMarkerColor(startMarker, completedMarkerColor);
        ApplyMarkerColor(goalMarker, completedMarkerColor);
    }

    private Transform GetCurrentObjective()
    {
        if (Phase == MissionPhase.FlyToGoal)
            return goalPoint;

        if (Phase == MissionPhase.ReturnToBase)
            return startPoint;

        return startPoint;
    }

    private void UpdateMarkerVisuals()
    {
        AnimateMarker(startMarker, startPoint, Phase == MissionPhase.ReturnToBase || Phase == MissionPhase.Completed);
        AnimateMarker(goalMarker, goalPoint, Phase == MissionPhase.FlyToGoal || Phase == MissionPhase.Completed);
    }

    private void AnimateMarker(MarkerRuntime marker, Transform markerTransform, bool emphasize)
    {
        if (markerTransform == null)
            return;

        float bobOffset = Mathf.Sin(Time.time * markerBobFrequency) * markerBobAmplitude;
        markerTransform.position = marker.anchorPosition + Vector3.up * bobOffset;
        markerTransform.Rotate(Vector3.up, markerSpinSpeed * Time.deltaTime, Space.World);

        Vector3 targetScale = marker.baseScale * (emphasize ? 1.15f : 1.0f);
        markerTransform.localScale = Vector3.Lerp(markerTransform.localScale, targetScale, 1.0f - Mathf.Exp(-8.0f * Time.deltaTime));
    }

    private Transform CreateMarkerTransform(string objectName, Vector3 position, Color color, out MarkerRuntime marker)
    {
        GameObject markerObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        markerObject.name = objectName;
        markerObject.transform.position = position;
        markerObject.transform.localScale = Vector3.one * markerScale;
        markerObject.transform.SetParent(transform, true);

        Collider markerCollider = markerObject.GetComponent<Collider>();
        if (markerCollider != null)
            Destroy(markerCollider);

        Renderer renderer = markerObject.GetComponent<Renderer>();
        if (renderer != null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");

            if (shader != null)
                renderer.material = new Material(shader);
        }

        marker = new MarkerRuntime(markerObject.transform, renderer, markerObject.transform.localScale, position);
        ApplyMarkerColor(marker, color);

        return markerObject.transform;
    }

    private MarkerRuntime BindExistingMarker(Transform markerTransform, Color color)
    {
        Renderer renderer = markerTransform.GetComponentInChildren<Renderer>();
        MarkerRuntime marker = new MarkerRuntime(markerTransform, renderer, markerTransform.localScale, markerTransform.position);
        ApplyMarkerColor(marker, color);
        return marker;
    }

    private void ApplyMarkerColor(MarkerRuntime marker, Color color)
    {
        if (marker.renderer == null)
            return;

        marker.propertyBlock ??= new MaterialPropertyBlock();
        marker.renderer.GetPropertyBlock(marker.propertyBlock);
        marker.propertyBlock.SetColor("_BaseColor", color);
        marker.propertyBlock.SetColor("_Color", color);
        marker.renderer.SetPropertyBlock(marker.propertyBlock);
    }

    private sealed class MarkerRuntime
    {
        public MarkerRuntime(Transform transform, Renderer renderer, Vector3 baseScale, Vector3 anchorPosition)
        {
            this.transform = transform;
            this.renderer = renderer;
            this.baseScale = baseScale;
            this.anchorPosition = anchorPosition;
        }

        public Transform transform;
        public Renderer renderer;
        public Vector3 baseScale;
        public Vector3 anchorPosition;
        public MaterialPropertyBlock propertyBlock;
    }
}
