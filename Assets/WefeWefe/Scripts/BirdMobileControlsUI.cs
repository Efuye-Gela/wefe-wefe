using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

public sealed class BirdMobileControlsUI : MonoBehaviour
{
    [Header("Scene References")]
    public Joystick mobileJoystick;
    public BirdVirtualJoystick virtualJoystick;
    public GameObject touchControlsRoot;
    public Button touchToggleButton;
    public Text toggleLabel;
    public bool buildRuntimeFallback = true;

    public bool enableTouchControlsOnMobile = true;
    public bool showTouchToggleOnDesktop = true;
    public float joystickSize = 190.0f;
    public Vector2 joystickMargin = new Vector2(110.0f, 110.0f);

    private EagleController eagleController;
    private GameObject joystickRoot;
    private bool initialized;

    public void Initialize(EagleController controller)
    {
        if (initialized || controller == null)
            return;

        eagleController = controller;

        EnsureEventSystem();

        if (mobileJoystick == null && virtualJoystick == null)
        {
            if (buildRuntimeFallback)
            {
                BuildControlsUi();
            }
            else
            {
                Debug.LogWarning("BirdMobileControlsUI is missing a scene joystick reference and runtime fallback is disabled.", this);
            }
        }

        if (mobileJoystick != null)
        {
            if (touchControlsRoot == null)
            {
                if (mobileJoystick.transform.parent != null)
                    touchControlsRoot = mobileJoystick.transform.parent.gameObject;
                else
                    touchControlsRoot = mobileJoystick.gameObject;
            }

            eagleController.SetMobileJoystick(mobileJoystick);
        }
        else if (virtualJoystick != null)
        {
            if (touchControlsRoot == null)
            {
                if (joystickRoot != null)
                    touchControlsRoot = joystickRoot;
                else if (virtualJoystick.transform.parent != null)
                    touchControlsRoot = virtualJoystick.transform.parent.gameObject;
                else
                    touchControlsRoot = virtualJoystick.gameObject;
            }

            eagleController.SetVirtualJoystick(virtualJoystick);
        }

        if (touchToggleButton != null)
        {
            touchToggleButton.onClick.RemoveListener(ToggleTouchControls);
            touchToggleButton.onClick.AddListener(ToggleTouchControls);
        }

        bool hasSceneJoystick = mobileJoystick != null || virtualJoystick != null;
        bool startInMobileMode = (enableTouchControlsOnMobile && Application.isMobilePlatform) || hasSceneJoystick;
        SetTouchControlsEnabled(startInMobileMode);

        initialized = true;
    }

    void Update()
    {
        if (!initialized || eagleController == null)
            return;

        if (showTouchToggleOnDesktop && !Application.isMobilePlatform && Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
            SetTouchControlsEnabled(!eagleController.mobileInputControl);

        if (toggleLabel != null)
            toggleLabel.text = eagleController.mobileInputControl ? "Touch: On" : "Touch: Off";
    }

    private void BuildControlsUi()
    {
        Font uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        GameObject canvasObject = new GameObject("BirdMobileControlsCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920.0f, 1080.0f);
        scaler.matchWidthOrHeight = 0.5f;

        joystickRoot = new GameObject("TouchJoystickRoot", typeof(RectTransform));
        joystickRoot.transform.SetParent(canvasObject.transform, false);
        touchControlsRoot = joystickRoot;

        RectTransform joystickRootRect = joystickRoot.GetComponent<RectTransform>();
        joystickRootRect.anchorMin = new Vector2(0.0f, 0.0f);
        joystickRootRect.anchorMax = new Vector2(0.0f, 0.0f);
        joystickRootRect.pivot = new Vector2(0.5f, 0.5f);
        joystickRootRect.sizeDelta = new Vector2(joystickSize, joystickSize);
        joystickRootRect.anchoredPosition = joystickMargin;

        GameObject backgroundObject = new GameObject("TouchJoystickBackground", typeof(Image), typeof(BirdVirtualJoystick));
        backgroundObject.transform.SetParent(joystickRoot.transform, false);

        RectTransform backgroundRect = backgroundObject.GetComponent<RectTransform>();
        backgroundRect.anchorMin = new Vector2(0.5f, 0.5f);
        backgroundRect.anchorMax = new Vector2(0.5f, 0.5f);
        backgroundRect.pivot = new Vector2(0.5f, 0.5f);
        backgroundRect.sizeDelta = new Vector2(joystickSize, joystickSize);

        Image backgroundImage = backgroundObject.GetComponent<Image>();
        backgroundImage.color = new Color(0.06f, 0.1f, 0.14f, 0.35f);

        GameObject handleObject = new GameObject("TouchJoystickHandle", typeof(Image));
        handleObject.transform.SetParent(backgroundObject.transform, false);

        RectTransform handleRect = handleObject.GetComponent<RectTransform>();
        handleRect.anchorMin = new Vector2(0.5f, 0.5f);
        handleRect.anchorMax = new Vector2(0.5f, 0.5f);
        handleRect.pivot = new Vector2(0.5f, 0.5f);
        handleRect.sizeDelta = new Vector2(joystickSize * 0.42f, joystickSize * 0.42f);

        Image handleImage = handleObject.GetComponent<Image>();
        handleImage.color = new Color(1.0f, 1.0f, 1.0f, 0.72f);

        virtualJoystick = backgroundObject.GetComponent<BirdVirtualJoystick>();
        virtualJoystick.backgroundRect = backgroundRect;
        virtualJoystick.handleRect = handleRect;
        virtualJoystick.maxRadius = joystickSize * 0.34f;

        eagleController.SetVirtualJoystick(virtualJoystick);

        if (Application.isMobilePlatform || showTouchToggleOnDesktop)
            CreateToggleButton(canvasObject.transform, uiFont);
    }

    private void CreateToggleButton(Transform parent, Font font)
    {
        GameObject buttonObject = new GameObject("TouchToggleButton", typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(parent, false);

        RectTransform buttonRect = buttonObject.GetComponent<RectTransform>();
        buttonRect.anchorMin = new Vector2(1.0f, 1.0f);
        buttonRect.anchorMax = new Vector2(1.0f, 1.0f);
        buttonRect.pivot = new Vector2(1.0f, 1.0f);
        buttonRect.sizeDelta = new Vector2(190.0f, 60.0f);
        buttonRect.anchoredPosition = new Vector2(-24.0f, -24.0f);

        Image buttonImage = buttonObject.GetComponent<Image>();
        buttonImage.color = new Color(0.08f, 0.13f, 0.18f, 0.82f);

        Button button = buttonObject.GetComponent<Button>();
        touchToggleButton = button;
        button.onClick.AddListener(ToggleTouchControls);

        GameObject labelObject = new GameObject("Label", typeof(Text));
        labelObject.transform.SetParent(buttonObject.transform, false);

        RectTransform labelRect = labelObject.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        toggleLabel = labelObject.GetComponent<Text>();
        toggleLabel.font = font;
        toggleLabel.fontSize = 24;
        toggleLabel.alignment = TextAnchor.MiddleCenter;
        toggleLabel.color = Color.white;
    }

    public void ToggleTouchControls()
    {
        if (eagleController == null)
            return;

        SetTouchControlsEnabled(!eagleController.mobileInputControl);
    }

    private void SetTouchControlsEnabled(bool enabled)
    {
        if (eagleController == null)
            return;

        eagleController.SetMobileInputControl(enabled);

        if (touchControlsRoot != null)
            touchControlsRoot.SetActive(enabled);
    }

    private void EnsureEventSystem()
    {
        EventSystem eventSystem = Object.FindAnyObjectByType<EventSystem>();
        if (eventSystem == null)
        {
            GameObject eventSystemObject = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
        }

        BaseInputModule[] inputModules = eventSystem.GetComponents<BaseInputModule>();
        bool hasInputSystemModule = false;

        foreach (BaseInputModule module in inputModules)
        {
            if (module is InputSystemUIInputModule)
            {
                module.enabled = true;
                hasInputSystemModule = true;
            }
            else
            {
                module.enabled = false;
            }
        }

        if (!hasInputSystemModule)
            eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();
    }
}
