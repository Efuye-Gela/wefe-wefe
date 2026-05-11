using System;
using UnityEngine;

namespace FlyingSystem
{
    public class CreatureFlyingSystem : MonoBehaviour
    {
        [Header("Object References")]
        public Rigidbody creatureRigidbody;
        public Transform rootTransform;
        public Transform meshRootTransform;
        public Transform cameraTransform;

        [Header("Camera Attributes")]
        public float cameraLookAtMeshOffsetY = 0.5f;

        [Header("Creature Attributes")]
        [Range(0.0f, 90.0f)]
        public float takeOffAngle = 18.0f;
        public float normalFlyingSpeed = 24.0f;
        public float maximumFlyingSpeed = 36.0f;
        public float boostAcceleration = 28.0f;
        public float slowDownAcceleration = 24.0f;
        [Range(0.0f, 10.0f)]
        public float airDrag = 2.4f;
        public float meshHorizontalTurningSpeed = 15.0f;
        public float meshVerticalTurningSpeed = 13.0f;
        public float meshMaximumTurningRotationZ = 42.0f;
        [Range(0.0f, 1.0f)]
        public float meshRotationZSmoothingFactor = 0.28f;
        public bool resetMeshRotationAfterLanding = true;

        [Header("Arcade Control")]
        [Range(0.0f, 89.0f)]
        public float maximumPitchAngle = 32.0f;
        public float headingTurnSpeed = 155.0f;
        public float pitchResponse = 135.0f;
        public float cruiseAcceleration = 18.0f;
        public float minimumFlightAltitude = 18.0f;
        public float floorRecoveryLift = 4.5f;
        [Range(0.0f, 1.0f)]
        public float brakingSpeedRatio = 0.68f;
        public float diveSpeedBonus = 12.0f;
        public float climbSpeedPenalty = 4.0f;
        public float diveRecoveryAcceleration = 22.0f;

        [Header("Diving Attributes")]
        public bool canDive = true;
        public float maximumDivingSpeed = 46.0f;
        [Range(0.0f, 90.0f)]
        public float divingStartAngle = 12.0f;
        public float decelerationAfterDiving = 14.0f;

        [Header("Custom Attributes")]
        public float g = 9.8f;
        public bool calculateStaminaConsumption = true;
        public float currentStamina = 200.0f;
        public float maximumStamina = 200.0f;
        public float staminaDecreaseSpeed = 0.1f;
        public float staminaDecreaseSpeedWhenBoosting = 0.25f;
        public float staminaRecoverySpeed = 4.0f;
        public AnimationCurve speedTirednessRatioAnimationCurve;

        public bool calculateCarryingWeight = true;
        public float currentCarryingWeight = 10.0f;
        public float maximumCarryingWeight = 10.0f;
        public AnimationCurve speedCarryingWeightRatioAnimationCurve;

        [HideInInspector]
        public bool enabledFlyingLogic = true;

        [HideInInspector]
        public bool inAir;

        [HideInInspector]
        public bool inAirflow;

        [HideInInspector]
        public bool stopFlying;

        [HideInInspector]
        public Vector3 flyingDirection = Vector3.forward;

        [HideInInspector]
        public float flyingSpeed;

        [HideInInspector]
        public Vector3 flyingVelocity;

        [HideInInspector]
        public bool flyingAtNormalSpeed = true;

        [HideInInspector]
        public bool boosting;

        [HideInInspector]
        public bool slowingDown;

        [HideInInspector]
        public bool diving;

        [HideInInspector]
        public float staminaPercentage = 1.0f;

        [HideInInspector]
        public float weightPercentage;

        public event Action<bool> FlightActivationChanged;
        public event Action<bool> BoostStateChanged;
        public event Action<bool> DiveStateChanged;
        public event Action<Collision> CollisionEntered;

        public float CurrentSpeed => currentFlyingSpeed;
        public float NormalizedSpeed => maximumFlyingSpeed <= 0.001f ? 0.0f : Mathf.Clamp01(currentFlyingSpeed / maximumFlyingSpeed);
        public bool IsDiving => diving;
        public bool IsBoosting => boosting;
        public bool IsFlightActive => inAir && !stopFlying;
        public Vector3 MovementDirection => flyingDirection;
        public float CurrentPitchDegrees => currentPitchDegrees;
        public float CurrentAltitude => rootTransform != null ? rootTransform.position.y : transform.position.y;

        private float airflowSpeed;
        private float airflowIntensity;
        private float airflowAcceleration;
        private float airflowFadeOutAcceleration;
        private float currentFlyingSpeed;
        private float currentPitchDegrees;
        private float targetPitchDegrees;
        private float steeringInput;
        private float pitchInput;
        private float currentHeadingDegrees;
        private float staminaFactor = 1.0f;
        private float weightFactor = 1.0f;
        private bool cruiseIntent = true;
        private bool lastDiveState;
        private bool lastBoostState;

        void Awake()
        {
            if (creatureRigidbody == null)
                creatureRigidbody = GetComponent<Rigidbody>();

            if (rootTransform == null)
                rootTransform = transform;

            if (meshRootTransform == null)
                meshRootTransform = transform;

            if (cameraTransform == null && Camera.main != null)
                cameraTransform = Camera.main.transform;

            EnsureAnimationCurves();
        }

        void Start()
        {
            currentStamina = Mathf.Clamp(currentStamina, 0.0f, maximumStamina);
            currentCarryingWeight = Mathf.Clamp(currentCarryingWeight, 0.0f, maximumCarryingWeight);
            weightPercentage = maximumCarryingWeight <= 0.001f ? 0.0f : currentCarryingWeight / maximumCarryingWeight;
            staminaPercentage = maximumStamina <= 0.001f ? 1.0f : currentStamina / maximumStamina;

            if (rootTransform != null)
                currentHeadingDegrees = rootTransform.eulerAngles.y;

            currentFlyingSpeed = Mathf.Max(normalFlyingSpeed * 0.82f, 0.0f);
            UpdateDerivedState();
        }

        void Update()
        {
            if (!enabledFlyingLogic)
                return;

            UpdatePresentation(Time.deltaTime);
        }

        void FixedUpdate()
        {
            if (!enabledFlyingLogic)
                return;

            SimulateFlight(Time.fixedDeltaTime);
        }

        public void ActivateFlight()
        {
            bool wasActive = IsFlightActive;

            stopFlying = false;
            inAir = true;
            cruiseIntent = true;

            if (rootTransform != null)
                currentHeadingDegrees = rootTransform.eulerAngles.y;

            currentPitchDegrees = Mathf.Max(currentPitchDegrees, takeOffAngle * 0.4f);
            targetPitchDegrees = currentPitchDegrees;
            currentFlyingSpeed = Mathf.Max(currentFlyingSpeed, normalFlyingSpeed * 0.9f);

            if (creatureRigidbody != null)
            {
                creatureRigidbody.isKinematic = false;
                creatureRigidbody.useGravity = false;
                creatureRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            }

            if (!wasActive)
                FlightActivationChanged?.Invoke(true);
        }

        public void DeactivateFlight()
        {
            bool wasActive = IsFlightActive;

            inAir = false;
            stopFlying = true;
            cruiseIntent = false;
            steeringInput = 0.0f;
            pitchInput = 0.0f;
            slowingDown = false;
            boosting = false;
            diving = false;
            airflowSpeed = 0.0f;

            if (creatureRigidbody != null)
                creatureRigidbody.linearVelocity = Vector3.zero;

            if (resetMeshRotationAfterLanding && meshRootTransform != null)
                meshRootTransform.localRotation = Quaternion.Euler(0.0f, meshRootTransform.localRotation.eulerAngles.y, 0.0f);

            currentFlyingSpeed = 0.0f;
            flyingSpeed = 0.0f;
            flyingVelocity = Vector3.zero;

            if (wasActive)
                FlightActivationChanged?.Invoke(false);

            if (lastBoostState)
            {
                lastBoostState = false;
                BoostStateChanged?.Invoke(false);
            }

            if (lastDiveState)
            {
                lastDiveState = false;
                DiveStateChanged?.Invoke(false);
            }
        }

        public void SetSteeringInput(float yaw)
        {
            steeringInput = Mathf.Clamp(yaw, -1.0f, 1.0f);
        }

        public void SetPitchInput(float pitch)
        {
            pitchInput = Mathf.Clamp(pitch, -1.0f, 1.0f);
        }

        public void SetBoosting(bool shouldBoost)
        {
            boosting = shouldBoost;
        }

        public void SetBraking(bool brakingEnabled)
        {
            slowingDown = brakingEnabled;
        }

        public void SetCruising(bool cruisingEnabled)
        {
            cruiseIntent = cruisingEnabled;
            flyingAtNormalSpeed = cruisingEnabled;
        }

        public void NotifyCollision(Collision collision)
        {
            CollisionEntered?.Invoke(collision);
        }

        public void TakeOff()
        {
            ActivateFlight();
        }

        public void Land()
        {
            DeactivateFlight();
        }

        public void FlyForward()
        {
            SetCruising(true);
            SetBraking(false);
        }

        public void SlowDown()
        {
            SetBoosting(false);
            SetBraking(true);
        }

        public void StopSlowingDown()
        {
            SetBraking(false);
        }

        public void AddYawInput(float value)
        {
            SetSteeringInput(value);
        }

        public void AddAirflowForce(float intensity, float acceleration, float fadeOutAcceleration)
        {
            airflowIntensity = Mathf.Max(0.0f, intensity);
            airflowAcceleration = Mathf.Max(0.0f, acceleration);
            airflowFadeOutAcceleration = Mathf.Max(0.0f, fadeOutAcceleration);
            inAirflow = true;
        }

        public void EndAirflowForce()
        {
            inAirflow = false;
        }

        public void AddWeight(float increaseValue)
        {
            currentCarryingWeight = Mathf.Clamp(currentCarryingWeight + increaseValue, 0.0f, maximumCarryingWeight);
            weightPercentage = maximumCarryingWeight <= 0.001f ? 0.0f : currentCarryingWeight / maximumCarryingWeight;
        }

        void OnCollisionEnter(Collision collision)
        {
            NotifyCollision(collision);
        }

        private void SimulateFlight(float deltaTime)
        {
            if (!inAir)
            {
                RecoverStamina(deltaTime);
                flyingSpeed = 0.0f;
                flyingVelocity = Vector3.zero;

                if (creatureRigidbody != null)
                    creatureRigidbody.linearVelocity = Vector3.zero;

                return;
            }

            UpdateDerivedState();

            float speedTurnRatio = Mathf.Lerp(0.92f, 1.18f, Mathf.Clamp01(currentFlyingSpeed / Mathf.Max(maximumFlyingSpeed, 0.001f)));
            float headingDelta = steeringInput * headingTurnSpeed * speedTurnRatio * deltaTime;
            currentHeadingDegrees = Mathf.Repeat(currentHeadingDegrees + headingDelta, 360.0f);

            if (rootTransform != null)
                rootTransform.rotation = Quaternion.Euler(0.0f, currentHeadingDegrees, 0.0f);

            targetPitchDegrees = cruiseIntent ? pitchInput * maximumPitchAngle : 0.0f;
            currentPitchDegrees = Mathf.MoveTowards(currentPitchDegrees, targetPitchDegrees, pitchResponse * deltaTime);

            float diveRatio = canDive && currentPitchDegrees < -divingStartAngle
                ? Mathf.InverseLerp(divingStartAngle, maximumPitchAngle, -currentPitchDegrees)
                : 0.0f;

            diving = diveRatio > 0.001f;

            float desiredSpeed = normalFlyingSpeed;
            if (boosting)
                desiredSpeed = maximumFlyingSpeed;
            else if (slowingDown)
                desiredSpeed = Mathf.Max(normalFlyingSpeed * brakingSpeedRatio, 10.0f);

            if (diving)
                desiredSpeed += diveRatio * diveSpeedBonus;
            else if (currentPitchDegrees > 0.0f)
                desiredSpeed -= Mathf.InverseLerp(0.0f, maximumPitchAngle, currentPitchDegrees) * climbSpeedPenalty;

            desiredSpeed = Mathf.Clamp(desiredSpeed, 3.0f, maximumDivingSpeed);
            desiredSpeed *= staminaFactor * weightFactor;

            float acceleration = cruiseAcceleration;
            if (boosting)
                acceleration = boostAcceleration;
            else if (slowingDown)
                acceleration = slowDownAcceleration;
            else if (!diving && currentFlyingSpeed > desiredSpeed)
                acceleration = decelerationAfterDiving;
            else if (diving)
                acceleration = diveRecoveryAcceleration;

            currentFlyingSpeed = Mathf.MoveTowards(currentFlyingSpeed, desiredSpeed, acceleration * deltaTime);
            currentFlyingSpeed = Mathf.Clamp(currentFlyingSpeed, 0.0f, maximumDivingSpeed);

            float pitchRadians = currentPitchDegrees * Mathf.Deg2Rad;
            Vector3 horizontalForward = rootTransform != null ? rootTransform.forward : transform.forward;
            flyingDirection = (horizontalForward * Mathf.Cos(pitchRadians) + Vector3.up * Mathf.Sin(pitchRadians)).normalized;

            UpdateAirflow(deltaTime);

            flyingSpeed = currentFlyingSpeed;
            flyingVelocity = flyingDirection * flyingSpeed + Vector3.up * airflowSpeed;

            if (creatureRigidbody != null)
            {
                ApplyMinimumAltitude(ref flyingVelocity, deltaTime);
                creatureRigidbody.linearVelocity = flyingVelocity;
            }

            ApplyStaminaDrain(deltaTime);
            EmitStateEvents();
        }

        private void UpdatePresentation(float deltaTime)
        {
            if (meshRootTransform == null)
                return;

            float targetBank = -steeringInput * meshMaximumTurningRotationZ;
            float targetVisualPitch = -currentPitchDegrees;
            Quaternion targetRotation = Quaternion.Euler(targetVisualPitch, 0.0f, targetBank);

            float rotationSharpness = Mathf.Max(meshVerticalTurningSpeed, meshHorizontalTurningSpeed) * deltaTime;
            float blend = 1.0f - Mathf.Exp(-rotationSharpness);
            meshRootTransform.localRotation = Quaternion.Slerp(meshRootTransform.localRotation, targetRotation, blend);
        }

        private void UpdateAirflow(float deltaTime)
        {
            if (inAirflow)
            {
                airflowSpeed = Mathf.MoveTowards(airflowSpeed, airflowIntensity, airflowAcceleration * deltaTime);
                return;
            }

            float dragAcceleration = Mathf.Max(airflowFadeOutAcceleration, airDrag);
            airflowSpeed = Mathf.MoveTowards(airflowSpeed, 0.0f, dragAcceleration * deltaTime);
        }

        private void ApplyMinimumAltitude(ref Vector3 velocity, float deltaTime)
        {
            if (rootTransform == null)
                return;

            float currentAltitude = rootTransform.position.y;
            float predictedAltitude = currentAltitude + velocity.y * deltaTime;
            if (predictedAltitude >= minimumFlightAltitude)
                return;

            float requiredVerticalVelocity = (minimumFlightAltitude - currentAltitude) / Mathf.Max(deltaTime, 0.0001f);
            velocity.y = Mathf.Max(requiredVerticalVelocity + floorRecoveryLift, 0.0f);

            if (predictedAltitude < minimumFlightAltitude - 0.1f)
            {
                Vector3 correctedPosition = rootTransform.position;
                correctedPosition.y = minimumFlightAltitude;
                creatureRigidbody.position = correctedPosition;
            }

            currentPitchDegrees = Mathf.Max(currentPitchDegrees, 4.0f);
            targetPitchDegrees = Mathf.Max(targetPitchDegrees, 4.0f);
            diving = false;
        }

        private void UpdateDerivedState()
        {
            if (calculateStaminaConsumption)
            {
                staminaPercentage = maximumStamina <= 0.001f ? 1.0f : currentStamina / maximumStamina;
                staminaFactor = speedTirednessRatioAnimationCurve.Evaluate(1.0f - staminaPercentage);
            }
            else
            {
                staminaFactor = 1.0f;
                staminaPercentage = 1.0f;
            }

            if (calculateCarryingWeight)
            {
                weightPercentage = maximumCarryingWeight <= 0.001f ? 0.0f : currentCarryingWeight / maximumCarryingWeight;
                weightFactor = speedCarryingWeightRatioAnimationCurve.Evaluate(weightPercentage);
            }
            else
            {
                weightPercentage = 0.0f;
                weightFactor = 1.0f;
            }
        }

        private void ApplyStaminaDrain(float deltaTime)
        {
            if (!calculateStaminaConsumption)
                return;

            float drainRate = boosting ? staminaDecreaseSpeedWhenBoosting : staminaDecreaseSpeed;
            currentStamina = Mathf.Clamp(currentStamina - drainRate * deltaTime, 0.0f, maximumStamina);
            staminaPercentage = maximumStamina <= 0.001f ? 1.0f : currentStamina / maximumStamina;
        }

        private void RecoverStamina(float deltaTime)
        {
            if (!calculateStaminaConsumption)
                return;

            currentStamina = Mathf.Clamp(currentStamina + staminaRecoverySpeed * deltaTime, 0.0f, maximumStamina);
            staminaPercentage = maximumStamina <= 0.001f ? 1.0f : currentStamina / maximumStamina;
        }

        private void EmitStateEvents()
        {
            if (boosting != lastBoostState)
            {
                lastBoostState = boosting;
                BoostStateChanged?.Invoke(boosting);
            }

            if (diving != lastDiveState)
            {
                lastDiveState = diving;
                DiveStateChanged?.Invoke(diving);
            }
        }

        private void EnsureAnimationCurves()
        {
            if (speedTirednessRatioAnimationCurve == null || speedTirednessRatioAnimationCurve.length == 0)
                speedTirednessRatioAnimationCurve = AnimationCurve.Linear(0.0f, 1.0f, 1.0f, 0.82f);

            if (speedCarryingWeightRatioAnimationCurve == null || speedCarryingWeightRatioAnimationCurve.length == 0)
                speedCarryingWeightRatioAnimationCurve = AnimationCurve.Linear(0.0f, 1.0f, 1.0f, 0.75f);
        }
    }
}
