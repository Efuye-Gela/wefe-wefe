using System;
using FlyingSystem;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(CreatureFlyingSystem))]
public class EagleController : MonoBehaviour
{
    private const string IdleToFlyParameter = "IdleToFly";
    private const string FlyToIdleParameter = "FlyToIdle";
    private const string GlideToIdleParameter = "GlideToIdle";
    private const string GlideToFlyParameter = "GlideToFly";
    private const string FlyToGlideParameter = "FlyToGlide";

    [Header("Object References")]
    public Transform meshRootTransform;
    public Transform springArmTransform;
    public Camera characterCamera;
    public Animator animator;
    public TrailRenderer leftWingTrailRenderer;
    public TrailRenderer rightWingTrailRenderer;
    public Renderer speedLineParticleRenderer;
    public Joystick mobileJoystick;
    public BirdVirtualJoystick virtualJoystick;
    public LegacyFlyingJoystick legacyJoystick;

    [Header("Activation")]
    public bool activated;
    public bool activateOnStart = true;
    public bool mobileInputControl;

    [Header("Runtime Systems")]
    public BirdMissionController missionController;
    public BirdMobileControlsUI mobileControlsUI;
    public bool autoInstallMissionSystem = true;
    public bool autoInstallMobileControls = true;

    [Header("Flight")]
    [Min(0.0f)]
    public float inputSmoothing = 0.07f;

    [Header("Visuals")]
    [Range(-25.0f, 25.0f)]
    public float springArmPitch = -10.0f;
    [Min(0.0f)]
    public float springArmRotationSmoothing = 9.5f;
    [Min(0.0f)]
    public float springArmBoostOffset = 1.5f;
    [Min(0.0f)]
    public float springArmDivePitchScale = 0.18f;
    [Min(0.0f)]
    public float cameraFovBoost = 16.0f;
    [Min(0.0f)]
    public float cameraFovBoostExtra = 8.0f;
    [Min(0.0f)]
    public float springArmSpeedPullback = 1.3f;
    [Min(0.0f)]
    public float springArmDiveDrop = 0.45f;
    [Min(0.0f)]
    public float cameraBankAngle = 6.0f;
    [Min(0.0f)]
    public float cruiseTrailTime = 0.22f;
    [Min(0.0f)]
    public float boostTrailTime = 0.48f;
    [Range(0.0f, 1.0f)]
    public float trailActivationSpeed = 0.62f;
    [Range(0.5f, 2.0f)]
    public float maxAnimationSpeedMultiplier = 1.22f;

    [Header("Animation")]
    public string customFlyingBoolParameter = "IsFlying";

    [Header("State")]
    public bool takeOff;
    public bool boosting;

    public event Action FlightActivated;
    public event Action FlightDeactivated;
    public event Action<bool> BoostStateChanged;
    public event Action<bool> DiveStateChanged;
    public event Action<Collision> FlightCollision;

    private readonly int idleToFlyHash = Animator.StringToHash(IdleToFlyParameter);
    private readonly int flyToIdleHash = Animator.StringToHash(FlyToIdleParameter);
    private readonly int glideToIdleHash = Animator.StringToHash(GlideToIdleParameter);
    private readonly int glideToFlyHash = Animator.StringToHash(GlideToFlyParameter);
    private readonly int flyToGlideHash = Animator.StringToHash(FlyToGlideParameter);

    private CreatureFlyingSystem creatureFlyingSystem;
    private Rigidbody creatureRigidbody;
    private InputAction moveAction;
    private Vector2 rawMoveInput;
    private Vector2 moveInput;
    private Vector2 moveInputVelocity;
    private int customFlyingBoolHash;
    private bool hasCustomFlyingBool;
    private float defaultCameraFieldOfView;
    private Vector3 defaultSpringArmLocalPosition;
    private Quaternion defaultSpringArmLocalRotation;
    private float defaultLeftTrailTime;
    private float defaultRightTrailTime;
    private Vector3 defaultSpeedLineLocalScale;
    private MaterialPropertyBlock speedLinePropertyBlock;

    void Awake()
    {
        creatureFlyingSystem = GetComponent<CreatureFlyingSystem>();
        creatureRigidbody = GetComponent<Rigidbody>();

        hasCustomFlyingBool = !string.IsNullOrWhiteSpace(customFlyingBoolParameter);
        if (hasCustomFlyingBool)
            customFlyingBoolHash = Animator.StringToHash(customFlyingBoolParameter);

        moveAction = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");

        var wasd = moveAction.AddCompositeBinding("2DVector");
        wasd.With("Up", "<Keyboard>/w");
        wasd.With("Down", "<Keyboard>/s");
        wasd.With("Left", "<Keyboard>/a");
        wasd.With("Right", "<Keyboard>/d");

        var arrows = moveAction.AddCompositeBinding("2DVector");
        arrows.With("Up", "<Keyboard>/upArrow");
        arrows.With("Down", "<Keyboard>/downArrow");
        arrows.With("Left", "<Keyboard>/leftArrow");
        arrows.With("Right", "<Keyboard>/rightArrow");

        moveAction.AddBinding("<Gamepad>/leftStick");

        if (missionController == null)
            missionController = GetComponent<BirdMissionController>();

        if (missionController == null && autoInstallMissionSystem)
            missionController = gameObject.AddComponent<BirdMissionController>();

        if (mobileControlsUI == null)
            mobileControlsUI = GetComponent<BirdMobileControlsUI>();

        if (mobileControlsUI == null && autoInstallMobileControls)
            mobileControlsUI = gameObject.AddComponent<BirdMobileControlsUI>();
    }

    void OnEnable()
    {
        moveAction.Enable();

        if (creatureFlyingSystem != null)
        {
            creatureFlyingSystem.FlightActivationChanged += HandleFlightActivationChanged;
            creatureFlyingSystem.BoostStateChanged += HandleBoostStateChanged;
            creatureFlyingSystem.DiveStateChanged += HandleDiveStateChanged;
            creatureFlyingSystem.CollisionEntered += HandleFlightCollision;
        }
    }

    void OnDisable()
    {
        moveAction.Disable();

        if (creatureFlyingSystem != null)
        {
            creatureFlyingSystem.FlightActivationChanged -= HandleFlightActivationChanged;
            creatureFlyingSystem.BoostStateChanged -= HandleBoostStateChanged;
            creatureFlyingSystem.DiveStateChanged -= HandleDiveStateChanged;
            creatureFlyingSystem.CollisionEntered -= HandleFlightCollision;
        }
    }

    void Start()
    {
        if (creatureRigidbody != null)
        {
            creatureRigidbody.useGravity = false;
            creatureRigidbody.isKinematic = false;
            creatureRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        }

        if (characterCamera != null)
            defaultCameraFieldOfView = characterCamera.fieldOfView;

        if (springArmTransform != null)
        {
            defaultSpringArmLocalPosition = springArmTransform.localPosition;
            defaultSpringArmLocalRotation = springArmTransform.localRotation;
        }

        if (leftWingTrailRenderer != null)
            defaultLeftTrailTime = leftWingTrailRenderer.time;

        if (rightWingTrailRenderer != null)
            defaultRightTrailTime = rightWingTrailRenderer.time;

        if (speedLineParticleRenderer != null)
        {
            defaultSpeedLineLocalScale = speedLineParticleRenderer.transform.localScale;
            speedLinePropertyBlock = new MaterialPropertyBlock();
        }

        SetBoostVisuals(false, false);

        if (missionController != null)
            missionController.Initialize(this);

        if (mobileControlsUI != null)
            mobileControlsUI.Initialize(this);

        if (activateOnStart)
            Activate();
        else
            SetControlledCameraState(false);
    }

    void Update()
    {
        if (!activated)
            return;

        rawMoveInput = ReadMoveInput();
        moveInput = Vector2.SmoothDamp(moveInput, rawMoveInput, ref moveInputVelocity, inputSmoothing);

        bool boostHeld = IsBoostPressed();
        bool brakeHeld = IsBrakePressed();

        creatureFlyingSystem.SetCruising(true);
        creatureFlyingSystem.SetSteeringInput(moveInput.x);
        creatureFlyingSystem.SetPitchInput(moveInput.y);
        creatureFlyingSystem.SetBoosting(boostHeld);
        creatureFlyingSystem.SetBraking(brakeHeld);

        UpdateAnimationState();
        UpdateCameraRig();
        UpdateFeedbackState();
    }

    public void Activate()
    {
        activated = true;
        takeOff = true;
        moveInput = Vector2.zero;
        moveInputVelocity = Vector2.zero;

        creatureFlyingSystem.ActivateFlight();
        SetControlledCameraState(true);
        UpdateAnimationState();
    }

    public void Deactivate()
    {
        activated = false;
        takeOff = false;
        rawMoveInput = Vector2.zero;
        moveInput = Vector2.zero;
        moveInputVelocity = Vector2.zero;

        if (creatureFlyingSystem != null)
            creatureFlyingSystem.DeactivateFlight();

        SetControlledCameraState(false);
        SetBoostVisuals(false, false);
        UpdateAnimationState();
    }

    public void TakeOff()
    {
        if (!activated || !creatureFlyingSystem.IsFlightActive)
            Activate();
    }

    public void Boost()
    {
        if (creatureFlyingSystem == null)
            return;

        creatureFlyingSystem.SetBoosting(!creatureFlyingSystem.IsBoosting);
    }

    public void Drop()
    {
        if (creatureFlyingSystem == null)
            return;

        creatureFlyingSystem.SetBraking(true);
    }

    public float GetFlyingSpeed()
    {
        return creatureFlyingSystem != null ? creatureFlyingSystem.CurrentSpeed : 0.0f;
    }

    public float GetStaminaPercentage()
    {
        return creatureFlyingSystem != null ? creatureFlyingSystem.staminaPercentage : 1.0f;
    }

    public float GetWeightPercentage()
    {
        return creatureFlyingSystem != null ? creatureFlyingSystem.weightPercentage : 0.0f;
    }

    public void SetMobileInputControl(bool enabled)
    {
        mobileInputControl = enabled;
    }

    public void SetVirtualJoystick(BirdVirtualJoystick joystick)
    {
        virtualJoystick = joystick;
    }

    public void SetMobileJoystick(Joystick joystick)
    {
        mobileJoystick = joystick;
    }

    private Vector2 ReadMoveInput()
    {
        if (mobileJoystick != null)
        {
            Vector2 joystickInput = mobileJoystick.Direction;
            if (joystickInput.sqrMagnitude > 0.0001f)
                return joystickInput;
        }

        if (mobileInputControl)
        {
            if (virtualJoystick != null)
                return virtualJoystick.Value;

            if (legacyJoystick != null)
                return new Vector2(legacyJoystick.inputAxisX, legacyJoystick.inputAxisY);
        }

        return moveAction.ReadValue<Vector2>();
    }

    private bool IsBoostPressed()
    {
        if (Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed))
            return true;

        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.rightTrigger.isPressed;
    }

    private bool IsBrakePressed()
    {
        if (Keyboard.current != null && (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed))
            return true;

        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.leftTrigger.isPressed;
    }

    private void UpdateAnimationState()
    {
        bool flying = activated && creatureFlyingSystem != null && creatureFlyingSystem.IsFlightActive;
        bool diving = flying && creatureFlyingSystem.IsDiving;

        if (animator == null)
            return;

        animator.SetBool(idleToFlyHash, flying);
        animator.SetBool(flyToIdleHash, !flying);
        animator.SetBool(glideToIdleHash, !flying);
        animator.SetBool(glideToFlyHash, flying && !diving);
        animator.SetBool(flyToGlideHash, diving);

        if (hasCustomFlyingBool)
            animator.SetBool(customFlyingBoolHash, flying);

        if (flying && creatureFlyingSystem != null)
            animator.speed = Mathf.Lerp(1.0f, maxAnimationSpeedMultiplier, creatureFlyingSystem.NormalizedSpeed);
        else
            animator.speed = 1.0f;
    }

    private void UpdateCameraRig()
    {
        if (springArmTransform != null)
        {
            float normalizedSpeed = creatureFlyingSystem != null ? creatureFlyingSystem.NormalizedSpeed : 0.0f;
            float diveRatio = creatureFlyingSystem != null ? Mathf.Clamp01(-creatureFlyingSystem.CurrentPitchDegrees / 32.0f) : 0.0f;
            float divePitchOffset = creatureFlyingSystem != null ? -creatureFlyingSystem.CurrentPitchDegrees * springArmDivePitchScale : 0.0f;
            float bankOffset = -moveInput.x * cameraBankAngle;
            Quaternion targetRotation = defaultSpringArmLocalRotation * Quaternion.Euler(divePitchOffset, 0.0f, bankOffset);

            float rotationBlend = 1.0f - Mathf.Exp(-springArmRotationSmoothing * Time.deltaTime);
            springArmTransform.localRotation = Quaternion.Slerp(springArmTransform.localRotation, targetRotation, rotationBlend);

            float speedPullback = normalizedSpeed * springArmSpeedPullback;
            float boostOffset = creatureFlyingSystem != null && creatureFlyingSystem.IsBoosting ? springArmBoostOffset : 0.0f;
            float diveDrop = diveRatio * springArmDiveDrop;
            Vector3 targetPosition = defaultSpringArmLocalPosition + new Vector3(0.0f, -diveDrop, -(speedPullback + boostOffset));
            springArmTransform.localPosition = Vector3.Lerp(springArmTransform.localPosition, targetPosition, rotationBlend);
        }

        if (characterCamera != null && creatureFlyingSystem != null)
        {
            float speedContribution = creatureFlyingSystem.NormalizedSpeed * cameraFovBoost;
            float boostContribution = creatureFlyingSystem.IsBoosting ? cameraFovBoostExtra : 0.0f;
            float targetFov = defaultCameraFieldOfView + speedContribution + boostContribution;
            characterCamera.fieldOfView = Mathf.Lerp(characterCamera.fieldOfView, targetFov, 1.0f - Mathf.Exp(-springArmRotationSmoothing * Time.deltaTime));
        }
    }

    private void UpdateFeedbackState()
    {
        if (creatureFlyingSystem == null)
            return;

        bool enableSpeedLines = creatureFlyingSystem.IsBoosting || creatureFlyingSystem.NormalizedSpeed >= trailActivationSpeed;
        bool enableWingTrails = creatureFlyingSystem.IsDiving;
        SetBoostVisuals(enableSpeedLines, enableWingTrails);

        float normalizedSpeed = creatureFlyingSystem.NormalizedSpeed;

        if (leftWingTrailRenderer != null)
            leftWingTrailRenderer.time = Mathf.Lerp(0.0f, boostTrailTime, normalizedSpeed);

        if (rightWingTrailRenderer != null)
            rightWingTrailRenderer.time = Mathf.Lerp(0.0f, boostTrailTime, normalizedSpeed);

        if (speedLineParticleRenderer != null)
        {
            float speedScale = Mathf.Lerp(0.55f, 1.35f, normalizedSpeed);
            speedLineParticleRenderer.transform.localScale = defaultSpeedLineLocalScale * speedScale;

            if (speedLinePropertyBlock != null)
            {
                speedLineParticleRenderer.GetPropertyBlock(speedLinePropertyBlock);
                Color speedColor = Color.white;
                speedColor.a = Mathf.Lerp(0.0f, creatureFlyingSystem.IsBoosting ? 0.95f : 0.65f, normalizedSpeed);
                speedLinePropertyBlock.SetColor("_BaseColor", speedColor);
                speedLinePropertyBlock.SetColor("_Color", speedColor);
                speedLineParticleRenderer.SetPropertyBlock(speedLinePropertyBlock);
            }
        }
    }

    private void SetControlledCameraState(bool enabled)
    {
        if (characterCamera == null)
            return;

        Camera[] cameras = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Camera cameraInstance in cameras)
            cameraInstance.enabled = cameraInstance == characterCamera ? enabled : false;

        AudioListener[] audioListeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (AudioListener listener in audioListeners)
            listener.enabled = enabled && listener.gameObject == characterCamera.gameObject;

        if (!enabled)
            characterCamera.fieldOfView = defaultCameraFieldOfView;

        if (springArmTransform != null && !enabled)
        {
            springArmTransform.localPosition = defaultSpringArmLocalPosition;
            springArmTransform.localRotation = defaultSpringArmLocalRotation;
        }
    }

    private void SetBoostVisuals(bool speedLinesEnabled, bool wingTrailsEnabled)
    {
        if (leftWingTrailRenderer != null)
        {
            leftWingTrailRenderer.enabled = true;
            leftWingTrailRenderer.emitting = wingTrailsEnabled;
            if (!wingTrailsEnabled)
                leftWingTrailRenderer.time = 0.0f;
        }

        if (rightWingTrailRenderer != null)
        {
            rightWingTrailRenderer.enabled = true;
            rightWingTrailRenderer.emitting = wingTrailsEnabled;
            if (!wingTrailsEnabled)
                rightWingTrailRenderer.time = 0.0f;
        }

        if (speedLineParticleRenderer != null)
            speedLineParticleRenderer.enabled = speedLinesEnabled;
    }

    private void HandleFlightActivationChanged(bool isActive)
    {
        takeOff = isActive;

        if (isActive)
            FlightActivated?.Invoke();
        else
            FlightDeactivated?.Invoke();
    }

    private void HandleBoostStateChanged(bool isBoosting)
    {
        boosting = isBoosting;
        BoostStateChanged?.Invoke(isBoosting);
    }

    private void HandleDiveStateChanged(bool isDiving)
    {
        DiveStateChanged?.Invoke(isDiving);
    }

    private void HandleFlightCollision(Collision collision)
    {
        FlightCollision?.Invoke(collision);
    }
}
