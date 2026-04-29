using UnityEngine;
using UnityEngine.UI;

public sealed class BirdMissionHUD : MonoBehaviour
{
    [Header("Scene References")]
    public Text objectiveText;
    public Text distanceText;
    public bool buildRuntimeFallback = true;

    private BirdMissionController missionController;
    private bool initialized;

    public void Initialize(BirdMissionController controller)
    {
        if (initialized || controller == null)
            return;

        missionController = controller;

        if (objectiveText == null || distanceText == null)
        {
            if (buildRuntimeFallback)
            {
                BuildHud();
            }
            else
            {
                Debug.LogWarning("BirdMissionHUD is missing scene Text references and runtime fallback is disabled.", this);
            }
        }

        initialized = true;
    }

    void Update()
    {
        if (!initialized || missionController == null)
            return;

        if (objectiveText != null)
            objectiveText.text = missionController.ObjectiveText;

        if (distanceText != null)
        {
            if (missionController.Phase == BirdMissionController.MissionPhase.Completed)
                distanceText.text = "Loop restarting...";
            else
                distanceText.text = $"Distance: {missionController.DistanceToObjective:0}m";
        }
    }

    private void BuildHud()
    {
        Font hudFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        GameObject canvasObject = new GameObject("BirdMissionHUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920.0f, 1080.0f);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        canvasRect.anchorMin = Vector2.zero;
        canvasRect.anchorMax = Vector2.one;
        canvasRect.offsetMin = Vector2.zero;
        canvasRect.offsetMax = Vector2.zero;

        GameObject panelObject = new GameObject("MissionPanel", typeof(Image));
        panelObject.transform.SetParent(canvasObject.transform, false);

        RectTransform panelRect = panelObject.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 1.0f);
        panelRect.anchorMax = new Vector2(0.5f, 1.0f);
        panelRect.pivot = new Vector2(0.5f, 1.0f);
        panelRect.sizeDelta = new Vector2(520.0f, 110.0f);
        panelRect.anchoredPosition = new Vector2(0.0f, -30.0f);

        Image panelImage = panelObject.GetComponent<Image>();
        panelImage.color = new Color(0.05f, 0.09f, 0.12f, 0.78f);

        objectiveText = CreateText("ObjectiveText", panelObject.transform, hudFont, 30, TextAnchor.UpperCenter, new Vector2(0.0f, -16.0f));
        distanceText = CreateText("DistanceText", panelObject.transform, hudFont, 22, TextAnchor.LowerCenter, new Vector2(0.0f, -18.0f));

        objectiveText.color = Color.white;
        distanceText.color = new Color(0.85f, 0.93f, 1.0f, 1.0f);
    }

    private Text CreateText(string objectName, Transform parent, Font font, int fontSize, TextAnchor alignment, Vector2 anchoredPosition)
    {
        GameObject textObject = new GameObject(objectName, typeof(Text));
        textObject.transform.SetParent(parent, false);

        RectTransform rectTransform = textObject.GetComponent<RectTransform>();
        rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        rectTransform.pivot = new Vector2(0.5f, 0.5f);
        rectTransform.sizeDelta = new Vector2(480.0f, 42.0f);
        rectTransform.anchoredPosition = anchoredPosition;

        Text text = textObject.GetComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;

        return text;
    }
}
