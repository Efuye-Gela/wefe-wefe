using System;
using FlyingSystem;
using UnityEngine;

public sealed class BirdMissionController : MonoBehaviour
{
    public enum ObjectiveStatus
    {
        Active,
        Boosting,
        Diving,
        AwaitingTakeoff,
        Recovering
    }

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
    public float resetHeightOffset = 3.0f;
    public float pickupHeightAboveFlightLimit = 6.0f;
    public float returnHeightAboveFlightLimit = 4.0f;

    [Header("Scene References")]
    public BirdMissionHUD missionHud;
    public ToothCollectible toothCollectible;
    public ReturnBaseCollectible returnCollectible;
    public bool createRuntimeFallbacks = true;

    [Header("Mission Flow")]
    public bool autoRestart = true;
    public float restartDelay = 2.0f;
    public string outboundObjective = "Collect the tooth";
    public string returnObjective = "Return the tooth to base";
    public string completedObjective = "Mission complete";
    public string failedObjective = "You crashed - resetting";

    [Header("Marker Visuals")]
    public float markerScale = 4.5f;
    public float markerBobAmplitude = 0.65f;
    public float markerBobFrequency = 1.6f;
    public float markerSpinSpeed = 45.0f;
    public float beaconHeight = 22.0f;
    public float beaconWidth = 1.6f;
    public float labelHeightOffset = 15.0f;
    public int labelFontSize = 48;
    public Color activeMarkerColor = new(1.0f, 0.82f, 0.15f, 1.0f);
    public Color inactiveMarkerColor = new(0.35f, 0.8f, 1.0f, 0.65f);
    public Color completedMarkerColor = new(0.35f, 1.0f, 0.5f, 1.0f);

    public MissionPhase Phase { get; private set; }
    public string ObjectiveText { get; private set; }
    public float DistanceToObjective { get; private set; }
    public ObjectiveStatus Status { get; private set; }
    public bool HasTooth { get; private set; }

    public event Action<MissionPhase> ObjectiveReached;
    public event Action<MissionPhase> PhaseChanged;

    private EagleController eagleController;
    private CreatureFlyingSystem creatureFlyingSystem;
    private Rigidbody birdRigidbody;
    private Transform birdTransform;
    private bool initialized;
    private bool flightActive = true;
    private bool boostActive;
    private bool divingActive;
    private bool recoveringFromCollision;
    private bool resetScheduled;
    private float restartTimer;
    private MarkerRuntime startMarker;
    private MarkerRuntime goalMarker;
    private Vector3 initialBirdOffsetFromStart;
    private Transform startObjectivePoint;
    private Transform goalObjectivePoint;

    public void Initialize(EagleController controller)
    {
        if (initialized || controller == null)
            return;

        eagleController = controller;
        creatureFlyingSystem = controller.GetComponent<CreatureFlyingSystem>();
        birdRigidbody = controller.GetComponent<Rigidbody>();
        birdTransform = controller.transform;

        eagleController.FlightActivated += HandleFlightActivated;
        eagleController.FlightDeactivated += HandleFlightDeactivated;
        eagleController.BoostStateChanged += HandleBoostStateChanged;
        eagleController.DiveStateChanged += HandleDiveStateChanged;
        eagleController.FlightCollision += HandleFlightCollision;

        UpgradeLegacyObjectiveStrings();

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

        EnsureObjectiveAnchors();

        Transform startObjective = GetStartObjective();
        if (startObjective != null)
            initialBirdOffsetFromStart = birdTransform.position - startObjective.position;

        EnsureToothCollectible();
        EnsureReturnCollectible();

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

        ResetMissionRun(false);
        initialized = true;
    }

    void Update()
    {
        if (!initialized || birdTransform == null)
            return;

        UpdateMarkerVisuals();
        UpdateObjectiveAnchorTransforms();
        UpdateMissionState();
    }

    public void HandleToothCollected(ToothCollectible collectible)
    {
        if (!initialized || collectible == null || collectible != toothCollectible)
            return;

        if (Phase != MissionPhase.FlyToGoal || HasTooth)
            return;

        HasTooth = true;
        collectible.Collect();
        ObjectiveReached?.Invoke(Phase);
        BeginReturnPhase();
    }

    public void HandleReturnCollected(ReturnBaseCollectible collectible)
    {
        if (!initialized || collectible == null || collectible != returnCollectible)
            return;

        if (Phase != MissionPhase.ReturnToBase || !HasTooth)
            return;

        collectible.Collect();
        ObjectiveReached?.Invoke(Phase);
        CompleteMission();
    }

    private void UpdateMissionState()
    {
        Transform currentObjective = GetCurrentObjectiveAnchor();
        if (currentObjective == null)
            return;

        DistanceToObjective = Vector3.Distance(birdTransform.position, currentObjective.position);

        if (resetScheduled)
        {
            restartTimer -= Time.deltaTime;
            if (restartTimer <= 0.0f)
                ResetMissionRun(true);

            return;
        }

        if (Phase == MissionPhase.Completed)
        {
            if (!autoRestart)
                return;

            restartTimer -= Time.deltaTime;
            if (restartTimer <= 0.0f)
                ResetMissionRun(true);

            return;
        }

        if (Phase != MissionPhase.ReturnToBase)
            return;
    }

    private void ResetMissionRun(bool snapBirdToStart)
    {
        resetScheduled = false;
        recoveringFromCollision = false;
        HasTooth = false;

        if (toothCollectible != null)
            toothCollectible.ResetCollectible();

        if (returnCollectible != null)
            returnCollectible.ResetCollectible();

        if (snapBirdToStart)
            SnapBirdToStart();

        BeginOutboundPhase();
    }

    private void BeginOutboundPhase()
    {
        Phase = MissionPhase.FlyToGoal;
        Transform goalObjective = GetGoalObjective();
        DistanceToObjective = goalObjective != null && birdTransform != null ? Vector3.Distance(birdTransform.position, goalObjective.position) : 0.0f;
        UpdateObjectiveText(outboundObjective);
        PhaseChanged?.Invoke(Phase);

        ApplyMarkerColor(startMarker, inactiveMarkerColor);
        ApplyMarkerColor(goalMarker, activeMarkerColor);

        if (returnCollectible != null)
            returnCollectible.SetCollectibleActive(false);
    }

    private void BeginReturnPhase()
    {
        Phase = MissionPhase.ReturnToBase;
        Transform startObjective = GetStartObjective();
        DistanceToObjective = startObjective != null && birdTransform != null ? Vector3.Distance(birdTransform.position, startObjective.position) : 0.0f;
        UpdateObjectiveText(returnObjective);
        PhaseChanged?.Invoke(Phase);

        ApplyMarkerColor(startMarker, activeMarkerColor);
        ApplyMarkerColor(goalMarker, inactiveMarkerColor);

        if (returnCollectible != null)
            returnCollectible.SetCollectibleActive(true);
    }

    private void CompleteMission()
    {
        Phase = MissionPhase.Completed;
        DistanceToObjective = 0.0f;
        restartTimer = restartDelay;
        UpdateObjectiveText(completedObjective);
        PhaseChanged?.Invoke(Phase);

        ApplyMarkerColor(startMarker, completedMarkerColor);
        ApplyMarkerColor(goalMarker, completedMarkerColor);

        if (returnCollectible != null)
            returnCollectible.SetCollectibleActive(false);
    }

    private void FailMission()
    {
        if (resetScheduled || Phase == MissionPhase.Completed)
            return;

        recoveringFromCollision = true;
        resetScheduled = true;
        restartTimer = Mathf.Max(0.8f, restartDelay * 0.6f);
        UpdateObjectiveText(failedObjective);
    }

    private Transform GetCurrentObjectiveAnchor()
    {
        if (Phase == MissionPhase.FlyToGoal)
            return GetGoalObjective();

        if (Phase == MissionPhase.ReturnToBase)
            return GetStartObjective();

        return GetStartObjective();
    }

    private Transform GetCurrentObjectiveMarker()
    {
        if (Phase == MissionPhase.FlyToGoal)
            return goalPoint;

        return startPoint;
    }

    private Transform GetGoalObjective()
    {
        return goalObjectivePoint != null ? goalObjectivePoint : goalPoint;
    }

    private Transform GetStartObjective()
    {
        return startObjectivePoint != null ? startObjectivePoint : startPoint;
    }

    private void UpdateMarkerVisuals()
    {
        AnimateMarker(startMarker, startPoint, Phase == MissionPhase.ReturnToBase || Phase == MissionPhase.Completed);
        AnimateMarker(goalMarker, goalPoint, Phase == MissionPhase.FlyToGoal && !HasTooth);
    }

    private void AnimateMarker(MarkerRuntime marker, Transform markerTransform, bool emphasize)
    {
        if (marker == null || markerTransform == null)
            return;

        float bobOffset = Mathf.Sin(Time.time * markerBobFrequency) * markerBobAmplitude;
        markerTransform.position = marker.anchorPosition + Vector3.up * bobOffset;
        markerTransform.Rotate(Vector3.up, markerSpinSpeed * Time.deltaTime, Space.World);

        Vector3 targetScale = marker.baseScale * (emphasize ? 1.15f : 1.0f);
        markerTransform.localScale = Vector3.Lerp(markerTransform.localScale, targetScale, 1.0f - Mathf.Exp(-8.0f * Time.deltaTime));

        if (marker.beaconTransform != null)
        {
            float heightScale = emphasize ? 1.0f : 0.72f;
            Vector3 beaconScale = new(beaconWidth, beaconHeight * heightScale, beaconWidth);
            marker.beaconTransform.localScale = Vector3.Lerp(marker.beaconTransform.localScale, beaconScale, 1.0f - Mathf.Exp(-8.0f * Time.deltaTime));
            marker.beaconTransform.localPosition = new Vector3(0.0f, beaconHeight * 0.5f * heightScale, 0.0f);
        }

        if (marker.labelTransform != null)
        {
            marker.labelTransform.position = marker.anchorPosition + Vector3.up * (labelHeightOffset + bobOffset);
            Camera targetCamera = eagleController != null && eagleController.characterCamera != null ? eagleController.characterCamera : Camera.main;
            if (targetCamera != null)
            {
                Vector3 lookDirection = marker.labelTransform.position - targetCamera.transform.position;
                if (lookDirection.sqrMagnitude > 0.001f)
                    marker.labelTransform.rotation = Quaternion.LookRotation(lookDirection.normalized, Vector3.up);
            }

            if (marker.labelText != null)
                marker.labelText.text = GetMarkerLabel(marker.transform);
        }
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
        EnsureMarkerVisualChildren(marker);
        ApplyMarkerColor(marker, color);

        return markerObject.transform;
    }

    private MarkerRuntime BindExistingMarker(Transform markerTransform, Color color)
    {
        Renderer renderer = markerTransform.GetComponentInChildren<Renderer>();
        MarkerRuntime marker = new(markerTransform, renderer, markerTransform.localScale, markerTransform.position);
        EnsureMarkerVisualChildren(marker);
        ApplyMarkerColor(marker, color);
        return marker;
    }

    private void ApplyMarkerColor(MarkerRuntime marker, Color color)
    {
        bool shouldShowMarker = !HasTooth || marker.transform != goalPoint || Phase == MissionPhase.Completed;

        if (marker.renderer != null)
        {
            marker.propertyBlock ??= new MaterialPropertyBlock();
            marker.renderer.GetPropertyBlock(marker.propertyBlock);
            marker.propertyBlock.SetColor("_BaseColor", color);
            marker.propertyBlock.SetColor("_Color", color);
            marker.renderer.SetPropertyBlock(marker.propertyBlock);
            marker.renderer.enabled = shouldShowMarker;
        }

        if (marker.beaconRenderer != null)
        {
            marker.beaconPropertyBlock ??= new MaterialPropertyBlock();
            marker.beaconRenderer.GetPropertyBlock(marker.beaconPropertyBlock);
            Color beaconColor = color;
            beaconColor.a = marker.transform == GetCurrentObjectiveMarker() ? 0.9f : 0.32f;
            marker.beaconPropertyBlock.SetColor("_BaseColor", beaconColor);
            marker.beaconPropertyBlock.SetColor("_Color", beaconColor);
            marker.beaconRenderer.SetPropertyBlock(marker.beaconPropertyBlock);
            marker.beaconRenderer.enabled = shouldShowMarker;
        }

        if (marker.labelText != null)
        {
            marker.labelText.color = color;
            bool shouldShowLabel = shouldShowMarker && (marker.transform == GetCurrentObjectiveMarker() || Phase == MissionPhase.Completed);
            marker.labelText.gameObject.SetActive(shouldShowLabel);
        }
    }

    private void EnsureObjectiveAnchors()
    {
        if (goalPoint != null)
            goalObjectivePoint = GetOrCreateObjectiveAnchor("MissionPickupAnchor");

        if (startPoint != null)
            startObjectivePoint = GetOrCreateObjectiveAnchor("MissionReturnAnchor");

        UpdateObjectiveAnchorTransforms();
    }

    private Transform GetOrCreateObjectiveAnchor(string objectName)
    {
        Transform existingTransform = transform.Find(objectName);
        if (existingTransform != null)
            return existingTransform;

        GameObject objectiveObject = new(objectName);
        objectiveObject.transform.SetParent(transform, false);
        return objectiveObject.transform;
    }

    private void UpdateObjectiveAnchorTransforms()
    {
        float flightFloor = creatureFlyingSystem != null ? creatureFlyingSystem.minimumFlightAltitude : 18.0f;

        if (goalObjectivePoint != null && goalPoint != null)
        {
            Vector3 pickupPosition = GetMarkerAnchorPosition(goalPoint, goalMarker);
            pickupPosition.y = Mathf.Max(pickupPosition.y + goalHeightOffset, flightFloor + pickupHeightAboveFlightLimit);
            goalObjectivePoint.position = pickupPosition;
            goalObjectivePoint.rotation = Quaternion.identity;
        }

        if (startObjectivePoint != null && startPoint != null)
        {
            Vector3 returnPosition = GetMarkerAnchorPosition(startPoint, startMarker);
            returnPosition.y = Mathf.Max(returnPosition.y + resetHeightOffset, flightFloor + returnHeightAboveFlightLimit);
            startObjectivePoint.position = returnPosition;
            startObjectivePoint.rotation = Quaternion.identity;
        }
    }

    private static Vector3 GetMarkerAnchorPosition(Transform markerTransform, MarkerRuntime marker)
    {
        if (marker != null && marker.transform == markerTransform)
            return marker.anchorPosition;

        return markerTransform.position;
    }

    private void EnsureMarkerVisualChildren(MarkerRuntime marker)
    {
        if (marker.beaconTransform == null)
        {
            Transform existingBeacon = marker.transform.Find("Beacon");
            if (existingBeacon != null)
            {
                marker.beaconTransform = existingBeacon;
                marker.beaconRenderer = existingBeacon.GetComponent<Renderer>();
            }
            else
            {
                GameObject beaconObject = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                beaconObject.name = "Beacon";
                beaconObject.transform.SetParent(marker.transform, false);
                beaconObject.transform.localPosition = new Vector3(0.0f, beaconHeight * 0.5f, 0.0f);
                beaconObject.transform.localScale = new Vector3(beaconWidth, beaconHeight, beaconWidth);

                Collider beaconCollider = beaconObject.GetComponent<Collider>();
                if (beaconCollider != null)
                    Destroy(beaconCollider);

                marker.beaconTransform = beaconObject.transform;
                marker.beaconRenderer = beaconObject.GetComponent<Renderer>();
                if (marker.beaconRenderer != null)
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader == null)
                        shader = Shader.Find("Standard");

                    if (shader != null)
                        marker.beaconRenderer.material = new Material(shader);

                    marker.beaconRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        if (marker.labelTransform == null)
        {
            Transform existingLabel = marker.transform.Find("MarkerLabel");
            if (existingLabel != null)
            {
                marker.labelTransform = existingLabel;
                marker.labelText = existingLabel.GetComponent<TextMesh>();
            }
            else
            {
                GameObject labelObject = new("MarkerLabel");
                labelObject.transform.SetParent(marker.transform, false);
                labelObject.transform.localPosition = new Vector3(0.0f, labelHeightOffset, 0.0f);

                TextMesh textMesh = labelObject.AddComponent<TextMesh>();
                textMesh.fontSize = labelFontSize;
                textMesh.characterSize = 0.15f;
                textMesh.anchor = TextAnchor.MiddleCenter;
                textMesh.alignment = TextAlignment.Center;
                textMesh.text = GetMarkerLabel(marker.transform);

                MeshRenderer textRenderer = labelObject.GetComponent<MeshRenderer>();
                if (textRenderer != null)
                    textRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                marker.labelTransform = labelObject.transform;
                marker.labelText = textMesh;
            }
        }
    }

    private string GetMarkerLabel(Transform markerTransform)
    {
        if (Phase == MissionPhase.Completed)
            return "DONE";

        if (markerTransform == goalPoint)
            return HasTooth ? string.Empty : "TOOTH";

        if (markerTransform == startPoint)
            return HasTooth ? "BASE" : "START";

        return "TARGET";
    }

    private void UpdateObjectiveText(string baseObjective)
    {
        Status = ResolveStatus();

        if (Phase == MissionPhase.Completed)
        {
            ObjectiveText = completedObjective;
            return;
        }

        if (resetScheduled)
        {
            ObjectiveText = failedObjective;
            return;
        }

        if (Status == ObjectiveStatus.AwaitingTakeoff)
        {
            ObjectiveText = $"{baseObjective} (take off)";
            return;
        }

        if (Status == ObjectiveStatus.Recovering)
        {
            ObjectiveText = $"{baseObjective} (recover)";
            return;
        }

        if (Status == ObjectiveStatus.Boosting)
        {
            ObjectiveText = $"{baseObjective} (boosting)";
            return;
        }

        if (Status == ObjectiveStatus.Diving)
        {
            ObjectiveText = $"{baseObjective} (diving)";
            return;
        }

        ObjectiveText = baseObjective;
    }

    private ObjectiveStatus ResolveStatus()
    {
        if (!flightActive)
            return ObjectiveStatus.AwaitingTakeoff;

        if (recoveringFromCollision)
            return ObjectiveStatus.Recovering;

        if (boostActive)
            return ObjectiveStatus.Boosting;

        if (divingActive)
            return ObjectiveStatus.Diving;

        return ObjectiveStatus.Active;
    }

    private void RefreshCurrentObjective()
    {
        if (resetScheduled)
        {
            UpdateObjectiveText(failedObjective);
            return;
        }

        if (Phase == MissionPhase.FlyToGoal)
            UpdateObjectiveText(outboundObjective);
        else if (Phase == MissionPhase.ReturnToBase)
            UpdateObjectiveText(returnObjective);
        else
            UpdateObjectiveText(completedObjective);
    }

    private void EnsureToothCollectible()
    {
        if (goalPoint == null)
            return;

        if (toothCollectible == null)
            toothCollectible = goalPoint.GetComponent<ToothCollectible>();

        if (toothCollectible == null)
        {
            Transform toothTransform = goalPoint.Find("ToothCollectible");
            GameObject toothObject;

            if (toothTransform != null)
            {
                toothObject = toothTransform.gameObject;
            }
            else
            {
                toothObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                toothObject.name = "ToothCollectible";
                toothObject.transform.SetParent(goalPoint, false);
                toothObject.transform.localPosition = Vector3.zero;
                toothObject.transform.localRotation = Quaternion.identity;
                toothObject.transform.localScale = Vector3.one * Mathf.Max(markerScale * 0.42f, 1.5f);

                Renderer toothRenderer = toothObject.GetComponent<Renderer>();
                if (toothRenderer != null)
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader == null)
                        shader = Shader.Find("Standard");

                    if (shader != null)
                        toothRenderer.material = new Material(shader);

                    toothRenderer.material.color = new Color(1.0f, 0.97f, 0.85f, 1.0f);
                }
            }

            toothCollectible = toothObject.GetComponent<ToothCollectible>();
            if (toothCollectible == null)
                toothCollectible = toothObject.AddComponent<ToothCollectible>();
        }

        if (toothCollectible == null)
        {
            Debug.LogError("BirdMissionController could not create or locate a ToothCollectible.", this);
            return;
        }

        toothCollectible.missionController = this;

        if (toothCollectible.targetRenderer == null)
            toothCollectible.targetRenderer = toothCollectible.GetComponentInChildren<Renderer>();

        Transform pickupObjective = GetGoalObjective();
        if (pickupObjective != null)
        {
            toothCollectible.transform.SetParent(pickupObjective, false);
            toothCollectible.transform.localPosition = Vector3.zero;
            toothCollectible.transform.localRotation = Quaternion.identity;
        }
    }

    private void EnsureReturnCollectible()
    {
        Transform returnObjective = GetStartObjective();
        if (returnObjective == null)
            return;

        if (returnCollectible == null)
            returnCollectible = returnObjective.GetComponent<ReturnBaseCollectible>();

        if (returnCollectible == null)
        {
            Transform returnTransform = returnObjective.Find("ReturnCollectible");
            GameObject returnObject;

            if (returnTransform != null)
            {
                returnObject = returnTransform.gameObject;
            }
            else
            {
                returnObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                returnObject.name = "ReturnCollectible";
                returnObject.transform.SetParent(returnObjective, false);
                returnObject.transform.localPosition = Vector3.zero;
                returnObject.transform.localRotation = Quaternion.identity;
                returnObject.transform.localScale = Vector3.one * Mathf.Max(markerScale * 0.55f, 2.2f);

                Renderer returnRenderer = returnObject.GetComponent<Renderer>();
                if (returnRenderer != null)
                {
                    Shader shader = Shader.Find("Universal Render Pipeline/Lit");
                    if (shader == null)
                        shader = Shader.Find("Standard");

                    if (shader != null)
                        returnRenderer.material = new Material(shader);

                    returnRenderer.material.color = new Color(0.35f, 1.0f, 0.5f, 0.95f);
                }
            }

            returnCollectible = returnObject.GetComponent<ReturnBaseCollectible>();
            if (returnCollectible == null)
                returnCollectible = returnObject.AddComponent<ReturnBaseCollectible>();
        }

        if (returnCollectible == null)
        {
            Debug.LogError("BirdMissionController could not create or locate a ReturnBaseCollectible.", this);
            return;
        }

        returnCollectible.missionController = this;

        if (returnCollectible.targetRenderer == null)
            returnCollectible.targetRenderer = returnCollectible.GetComponentInChildren<Renderer>();

        returnCollectible.transform.SetParent(returnObjective, false);
        returnCollectible.transform.localPosition = Vector3.zero;
        returnCollectible.transform.localRotation = Quaternion.identity;
        returnCollectible.SetCollectibleActive(false);
    }

    private void SnapBirdToStart()
    {
        if (birdTransform == null)
            return;

        Vector3 targetPosition = birdTransform.position;
        Transform startObjective = GetStartObjective();
        if (startObjective != null)
            targetPosition = startObjective.position + initialBirdOffsetFromStart + Vector3.up * resetHeightOffset;

        birdTransform.position = targetPosition;

        Transform goalObjective = GetGoalObjective();
        Vector3 lookTarget = goalObjective != null ? goalObjective.position - targetPosition : birdTransform.forward;
        Vector3 flatLook = Vector3.ProjectOnPlane(lookTarget, Vector3.up);
        if (flatLook.sqrMagnitude > 0.001f)
            birdTransform.rotation = Quaternion.LookRotation(flatLook.normalized, Vector3.up);

        if (birdRigidbody != null)
        {
            birdRigidbody.position = targetPosition;
            birdRigidbody.linearVelocity = Vector3.zero;
            birdRigidbody.angularVelocity = Vector3.zero;
        }

        if (eagleController != null && !eagleController.activated)
            eagleController.Activate();
        else if (creatureFlyingSystem != null)
            creatureFlyingSystem.ActivateFlight();
    }

    private void UpgradeLegacyObjectiveStrings()
    {
        if (string.Equals(outboundObjective, "Fly to the goal", StringComparison.Ordinal))
            outboundObjective = "Collect the tooth";

        if (string.Equals(returnObjective, "Return to the start point", StringComparison.Ordinal))
            returnObjective = "Return the tooth to base";

        if (string.Equals(completedObjective, "Tooth delivered", StringComparison.Ordinal))
            completedObjective = "Mission complete";
    }

    private void HandleFlightActivated()
    {
        flightActive = true;
        recoveringFromCollision = false;
        RefreshCurrentObjective();
    }

    private void HandleFlightDeactivated()
    {
        flightActive = false;
        RefreshCurrentObjective();
    }

    private void HandleBoostStateChanged(bool isBoosting)
    {
        boostActive = isBoosting;
        RefreshCurrentObjective();
    }

    private void HandleDiveStateChanged(bool isDiving)
    {
        divingActive = isDiving;
        RefreshCurrentObjective();
    }

    private void HandleFlightCollision(Collision collision)
    {
        if (collision == null || Phase == MissionPhase.Completed)
            return;

        FailMission();
    }

    void OnDestroy()
    {
        if (eagleController == null)
            return;

        eagleController.FlightActivated -= HandleFlightActivated;
        eagleController.FlightDeactivated -= HandleFlightDeactivated;
        eagleController.BoostStateChanged -= HandleBoostStateChanged;
        eagleController.DiveStateChanged -= HandleDiveStateChanged;
        eagleController.FlightCollision -= HandleFlightCollision;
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
        public Transform beaconTransform;
        public Renderer beaconRenderer;
        public MaterialPropertyBlock beaconPropertyBlock;
        public Transform labelTransform;
        public TextMesh labelText;
    }
}

[RequireComponent(typeof(Collider))]
public sealed class ToothCollectible : MonoBehaviour
{
    public BirdMissionController missionController;
    public Renderer targetRenderer;
    public float triggerRadius = 7.0f;
    public float playerCollectionPadding = 1.5f;

    private Collider triggerCollider;
    private EagleController cachedEagleController;
    private Collider[] cachedPlayerColliders = Array.Empty<Collider>();

    public bool IsCollected { get; private set; }

    void Awake()
    {
        EnsureSetup();
    }

    void OnValidate()
    {
        EnsureSetup();
    }

    public void ResetCollectible()
    {
        IsCollected = false;

        if (targetRenderer != null)
            targetRenderer.enabled = true;

        if (triggerCollider != null)
            triggerCollider.enabled = true;
    }

    public void Collect()
    {
        if (IsCollected)
            return;

        IsCollected = true;

        if (targetRenderer != null)
            targetRenderer.enabled = false;

        if (triggerCollider != null)
            triggerCollider.enabled = false;
    }

    void OnTriggerEnter(Collider other)
    {
        TryCollectFromCollider(other);
    }

    void OnTriggerStay(Collider other)
    {
        TryCollectFromCollider(other);
    }

    void Update()
    {
        if (IsCollected || missionController == null || triggerCollider == null)
            return;

        CachePlayerColliders();

        if (cachedPlayerColliders == null || cachedPlayerColliders.Length == 0)
            return;

        Vector3 triggerCenter = triggerCollider.bounds.center;
        float effectiveRadius = triggerRadius + Mathf.Max(0.0f, playerCollectionPadding);
        float effectiveRadiusSquared = effectiveRadius * effectiveRadius;

        for (int i = 0; i < cachedPlayerColliders.Length; i++)
        {
            Collider playerCollider = cachedPlayerColliders[i];
            if (playerCollider == null || !playerCollider.enabled || playerCollider.isTrigger)
                continue;

            Vector3 closestPoint = playerCollider.ClosestPoint(triggerCenter);
            if ((closestPoint - triggerCenter).sqrMagnitude > effectiveRadiusSquared)
                continue;

            missionController.HandleToothCollected(this);
            return;
        }
    }

    private void EnsureSetup()
    {
        triggerCollider = GetComponent<Collider>();
        if (triggerCollider == null)
            triggerCollider = gameObject.AddComponent<SphereCollider>();

        triggerCollider.isTrigger = true;

        if (triggerCollider is SphereCollider sphereCollider)
            sphereCollider.radius = triggerRadius;

        if (targetRenderer == null)
            targetRenderer = GetComponentInChildren<Renderer>();
    }

    private void TryCollectFromCollider(Collider other)
    {
        if (IsCollected || missionController == null || other == null)
            return;

        EagleController eagleController = other.attachedRigidbody != null
            ? other.attachedRigidbody.GetComponent<EagleController>()
            : other.GetComponentInParent<EagleController>();

        if (eagleController == null)
            return;

        missionController.HandleToothCollected(this);
    }

    private void CachePlayerColliders()
    {
        if (cachedEagleController == null && missionController != null)
            cachedEagleController = missionController.GetComponent<EagleController>();

        if (cachedEagleController == null)
            return;

        if (cachedPlayerColliders.Length == 0)
            cachedPlayerColliders = cachedEagleController.GetComponentsInChildren<Collider>();
    }
}

[RequireComponent(typeof(Collider))]
public sealed class ReturnBaseCollectible : MonoBehaviour
{
    public BirdMissionController missionController;
    public Renderer targetRenderer;
    public float triggerRadius = 8.0f;
    public float playerCollectionPadding = 2.0f;

    private Collider triggerCollider;
    private EagleController cachedEagleController;
    private Collider[] cachedPlayerColliders = Array.Empty<Collider>();

    public bool IsCollected { get; private set; }

    void Awake()
    {
        EnsureSetup();
    }

    void OnValidate()
    {
        EnsureSetup();
    }

    public void ResetCollectible()
    {
        IsCollected = false;
        SetCollectibleActive(false);
    }

    public void SetCollectibleActive(bool isActive)
    {
        if (targetRenderer != null)
            targetRenderer.enabled = isActive && !IsCollected;

        if (triggerCollider != null)
            triggerCollider.enabled = isActive && !IsCollected;
    }

    public void Collect()
    {
        if (IsCollected)
            return;

        IsCollected = true;
        SetCollectibleActive(false);
    }

    void OnTriggerEnter(Collider other)
    {
        TryCollectFromCollider(other);
    }

    void OnTriggerStay(Collider other)
    {
        TryCollectFromCollider(other);
    }

    void Update()
    {
        if (IsCollected || missionController == null || triggerCollider == null || !triggerCollider.enabled)
            return;

        CachePlayerColliders();

        if (cachedPlayerColliders == null || cachedPlayerColliders.Length == 0)
            return;

        Vector3 triggerCenter = triggerCollider.bounds.center;
        float effectiveRadius = triggerRadius + Mathf.Max(0.0f, playerCollectionPadding);
        float effectiveRadiusSquared = effectiveRadius * effectiveRadius;

        for (int i = 0; i < cachedPlayerColliders.Length; i++)
        {
            Collider playerCollider = cachedPlayerColliders[i];
            if (playerCollider == null || !playerCollider.enabled || playerCollider.isTrigger)
                continue;

            Vector3 closestPoint = playerCollider.ClosestPoint(triggerCenter);
            if ((closestPoint - triggerCenter).sqrMagnitude > effectiveRadiusSquared)
                continue;

            missionController.HandleReturnCollected(this);
            return;
        }
    }

    private void EnsureSetup()
    {
        triggerCollider = GetComponent<Collider>();
        if (triggerCollider == null)
            triggerCollider = gameObject.AddComponent<SphereCollider>();

        triggerCollider.isTrigger = true;

        if (triggerCollider is SphereCollider sphereCollider)
            sphereCollider.radius = triggerRadius;

        if (targetRenderer == null)
            targetRenderer = GetComponentInChildren<Renderer>();
    }

    private void TryCollectFromCollider(Collider other)
    {
        if (IsCollected || missionController == null || other == null)
            return;

        EagleController eagleController = other.attachedRigidbody != null
            ? other.attachedRigidbody.GetComponent<EagleController>()
            : other.GetComponentInParent<EagleController>();

        if (eagleController == null)
            return;

        missionController.HandleReturnCollected(this);
    }

    private void CachePlayerColliders()
    {
        if (cachedEagleController == null && missionController != null)
            cachedEagleController = missionController.GetComponent<EagleController>();

        if (cachedEagleController == null)
            return;

        if (cachedPlayerColliders.Length == 0)
            cachedPlayerColliders = cachedEagleController.GetComponentsInChildren<Collider>();
    }
}
