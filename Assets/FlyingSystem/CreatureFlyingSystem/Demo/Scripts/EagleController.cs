using FlyingSystem;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
public class EagleController : MonoBehaviour
{
    private const string IdleToFlyParameter = "IdleToFly";
    private const string FlyToIdleParameter = "FlyToIdle";
    private const string GlideToIdleParameter = "GlideToIdle";
    private const string GlideToFlyParameter = "GlideToFly";
    private const string FlyToGlideParameter = "FlyToGlide";

    private readonly int idleToFlyHash = Animator.StringToHash(IdleToFlyParameter);
    private readonly int flyToIdleHash = Animator.StringToHash(FlyToIdleParameter);
    private readonly int glideToIdleHash = Animator.StringToHash(GlideToIdleParameter);
    private readonly int glideToFlyHash = Animator.StringToHash(GlideToFlyParameter);
    private readonly int flyToGlideHash = Animator.StringToHash(FlyToGlideParameter);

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
    public float forwardSpeed = 16.0f;
    [Min(0.0f)]
    public float horizontalSpeed = 9.0f;
    [Min(0.0f)]
    public float verticalSpeed = 8.0f;
    [Min(0.0f)]
    public float acceleration = 28.0f;
    [Min(0.0f)]
    public float turnSpeed = 90.0f;
    [Min(0.0f)]
    public float horizontalInputSmoothTime = 0.12f;
    [Min(0.0f)]
    public float verticalInputSmoothTime = 0.18f;

    [Header("Visuals")]
    [Range(0.0f, 60.0f)]
    public float maxBankAngle = 30.0f;
    [Range(0.0f, 35.0f)]
    public float maxPitchAngle = 14.0f;
    [Min(0.0f)]
    public float visualSmoothing = 8.0f;
    [Range(-25.0f, 25.0f)]
    public float springArmPitch = -8.0f;
    [Min(0.0f)]
    public float springArmRotationSmoothing = 10.0f;

    [Header("Animation")]
    public string customFlyingBoolParameter = "IsFlying";

    [Header("State")]
    public bool takeOff;
    public bool boosting;

    private CreatureFlyingSystem creatureFlyingSystem;
    private Rigidbody creatureRigidbody;
    private InputAction moveAction;
    private Vector2 rawMoveInput;
    private Vector2 moveInput;
    private Vector2 moveInputVelocity;
    private Vector3 currentLocalVelocity;
    private int customFlyingBoolHash;
    private bool hasCustomFlyingBool;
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
        {
            missionController = gameObject.AddComponent<BirdMissionController>();
        }

        if (mobileControlsUI == null)
            mobileControlsUI = GetComponent<BirdMobileControlsUI>();

        if (mobileControlsUI == null && autoInstallMobileControls)
        {
            mobileControlsUI = gameObject.AddComponent<BirdMobileControlsUI>();
        }
    }

    void OnEnable()
    {
        moveAction.Enable();
    }

    void OnDisable()
    {
        moveAction.Disable();
    }

    void Start()
    {
        if (creatureFlyingSystem != null)
            creatureFlyingSystem.enabled = false;

        if (creatureRigidbody != null)
        {
            creatureRigidbody.useGravity = false;
            creatureRigidbody.isKinematic = true;
            creatureRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        }

        SetBoostVisuals(false);

        if (missionController != null)
            missionController.Initialize(this);

        if (mobileControlsUI != null)
            mobileControlsUI.Initialize(this);

        if (activateOnStart)
            Activate();
    }

    void Update()
    {
        if (!activated)
            return;

        rawMoveInput = ReadMoveInput();
        moveInput.x = Mathf.SmoothDamp(moveInput.x, rawMoveInput.x, ref moveInputVelocity.x, horizontalInputSmoothTime);
        moveInput.y = Mathf.SmoothDamp(moveInput.y, rawMoveInput.y, ref moveInputVelocity.y, verticalInputSmoothTime);

        UpdateVisuals();
        UpdateCameraRig();
    }

    void FixedUpdate()
    {
        if (!activated || creatureRigidbody == null)
            return;

        float deltaTime = Time.fixedDeltaTime;

        Quaternion yawRotation = Quaternion.Euler(0.0f, moveInput.x * turnSpeed * deltaTime, 0.0f);
        creatureRigidbody.MoveRotation(creatureRigidbody.rotation * yawRotation);

        Vector3 targetLocalVelocity = new Vector3(
            moveInput.x * horizontalSpeed,
            moveInput.y * verticalSpeed,
            forwardSpeed);

        currentLocalVelocity = Vector3.MoveTowards(currentLocalVelocity, targetLocalVelocity, acceleration * deltaTime);

        Vector3 worldVelocity = transform.TransformDirection(currentLocalVelocity);
        creatureRigidbody.MovePosition(creatureRigidbody.position + worldVelocity * deltaTime);
    }

    public void Activate()
    {
        activated = true;
        takeOff = true;
        currentLocalVelocity = new Vector3(0.0f, 0.0f, forwardSpeed);

        SetAnimationState(true);
        SetControlledCameraState(true);
    }

    public void Deactivate()
    {
        activated = false;
        takeOff = false;
        rawMoveInput = Vector2.zero;
        moveInput = Vector2.zero;
        moveInputVelocity = Vector2.zero;
        currentLocalVelocity = Vector3.zero;

        SetControlledCameraState(false);
    }

    public void TakeOff()
    {
        if (!activated)
            Activate();
    }

    public void Boost()
    {
        // Reserved for later when the prototype expands beyond core flight.
        boosting = false;
    }

    public void Drop()
    {
        // Intentionally empty for the flight-only prototype slice.
    }

    public float GetFlyingSpeed()
    {
        return currentLocalVelocity.magnitude;
    }

    public float GetStaminaPercentage()
    {
        return 1.0f;
    }

    public float GetWeightPercentage()
    {
        return 0.0f;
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

    private void UpdateVisuals()
    {
        if (meshRootTransform != null)
        {
            Quaternion targetLocalRotation = Quaternion.Euler(
                -moveInput.y * maxPitchAngle,
                0.0f,
                -moveInput.x * maxBankAngle);

            meshRootTransform.localRotation = Quaternion.Slerp(
                meshRootTransform.localRotation,
                targetLocalRotation,
                visualSmoothing * Time.deltaTime);
        }

        SetAnimationState(true);
    }

    private void UpdateCameraRig()
    {
        if (springArmTransform == null)
            return;

        Quaternion targetRotation = Quaternion.Euler(springArmPitch, 0.0f, 0.0f);
        springArmTransform.localRotation = Quaternion.Slerp(
            springArmTransform.localRotation,
            targetRotation,
            springArmRotationSmoothing * Time.deltaTime);
    }

    private void SetControlledCameraState(bool enabled)
    {
        if (characterCamera == null)
            return;

        Camera[] cameras = FindObjectsOfType<Camera>(true);
        foreach (Camera cameraInstance in cameras)
        {
            cameraInstance.enabled = cameraInstance == characterCamera ? enabled : false;
        }

        AudioListener[] audioListeners = FindObjectsOfType<AudioListener>(true);
        foreach (AudioListener listener in audioListeners)
        {
            listener.enabled = enabled && characterCamera != null && listener.gameObject == characterCamera.gameObject;
        }
    }

    private void SetAnimationState(bool flying)
    {
        if (animator == null)
            return;

        animator.SetBool(idleToFlyHash, flying);
        animator.SetBool(flyToIdleHash, !flying);
        animator.SetBool(glideToIdleHash, false);
        animator.SetBool(glideToFlyHash, flying);
        animator.SetBool(flyToGlideHash, false);

        if (hasCustomFlyingBool)
            animator.SetBool(customFlyingBoolHash, flying);
    }

    private void SetBoostVisuals(bool enabled)
    {
        if (leftWingTrailRenderer != null)
            leftWingTrailRenderer.enabled = enabled;

        if (rightWingTrailRenderer != null)
            rightWingTrailRenderer.enabled = enabled;

        if (speedLineParticleRenderer != null)
            speedLineParticleRenderer.enabled = enabled;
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
}
