using UnityEngine;
using UnityEngine.EventSystems;

public sealed class BirdVirtualJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    public RectTransform backgroundRect;
    public RectTransform handleRect;
    public float maxRadius = 80.0f;
    public float releaseSharpness = 12.0f;

    public Vector2 Value { get; private set; }

    private bool isDragging;

    void Update()
    {
        if (isDragging || handleRect == null)
            return;

        float blend = 1.0f - Mathf.Exp(-releaseSharpness * Time.unscaledDeltaTime);
        handleRect.anchoredPosition = Vector2.Lerp(handleRect.anchoredPosition, Vector2.zero, blend);

        if (handleRect.anchoredPosition.sqrMagnitude < 0.01f)
            handleRect.anchoredPosition = Vector2.zero;

        Value = handleRect.anchoredPosition / Mathf.Max(maxRadius, 0.0001f);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        isDragging = true;
        UpdateFromPointer(eventData);
    }

    public void OnDrag(PointerEventData eventData)
    {
        UpdateFromPointer(eventData);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        isDragging = false;
    }

    private void UpdateFromPointer(PointerEventData eventData)
    {
        if (backgroundRect == null || handleRect == null)
            return;

        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            backgroundRect,
            eventData.position,
            eventData.pressEventCamera,
            out Vector2 localPoint);

        Vector2 clampedPoint = Vector2.ClampMagnitude(localPoint, maxRadius);
        handleRect.anchoredPosition = clampedPoint;
        Value = clampedPoint / Mathf.Max(maxRadius, 0.0001f);
    }
}
