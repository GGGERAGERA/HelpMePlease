using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class WorldEventMarker : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RectTransform markerRoot;
    [SerializeField] private RectTransform arrowTransform;
    [SerializeField] private TextMeshProUGUI labelText;

    [Header("Settings")]
    [SerializeField] private Camera targetCamera;
    [SerializeField] private float screenPadding = 80f;

    private void OnEnable() => LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage;
    private void OnDisable()
    {
        if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage;
    }
    private void RefreshLanguage(GameLanguage language)
    {
        if (labelText != null) labelText.text = LocalizationService.EnsureExists().Get(targetLabel ?? string.Empty);
    }
    private Transform target;
    private string targetLabel;
    private bool showOnlyOffscreen;
    private bool bossIndicator;
    private CanvasGroup priorityVisibility;
    private bool suppressed;
    private bool pulseArrow;
    private float arrowPulseTime;
    private Vector3 arrowBaseScale = Vector3.one;

    private void Awake()
    {
        if (targetCamera == null)
            targetCamera = Camera.main;


        Hide();
    }

    private void Update()
    {
        if (target == null || targetCamera == null)
        {
            Hide();
            return;
        }

        UpdateMarker();
    }

    public void Show(Transform newTarget, string label)
    {
        if (!gameObject.activeSelf)
            gameObject.SetActive(true);

        target = newTarget;
        targetLabel = label;

        if (labelText != null)
            labelText.text = LocalizationService.EnsureExists().Get(targetLabel ?? string.Empty);

        SetMarkerVisible(!suppressed);
    }

    public void SetShowOnlyOffscreen(bool value)
    {
        showOnlyOffscreen = value;

        if (target != null && targetCamera != null)
            UpdateMarker();
    }

    public void ConfigureAsCarrierIndicator()
    {
        showOnlyOffscreen = true;
        pulseArrow = true;
        arrowPulseTime = 0f;

        if (labelText != null)
        {
            labelText.raycastTarget = false;
            labelText.gameObject.SetActive(false);
        }

        if (arrowTransform != null)
        {
            arrowBaseScale = arrowTransform.localScale * 0.9f;
            Image arrowImage = arrowTransform.GetComponent<Image>();

            if (arrowImage != null)
            {
                arrowImage.color = new Color(0.1f, 1f, 1f, 0.92f);
                arrowImage.raycastTarget = false;
                Outline glow = arrowTransform.GetComponent<Outline>();

                if (glow != null) glow.enabled = false;
            }
        }

        if (target != null && targetCamera != null)
            UpdateMarker();
    }

    public void ConfigureAsBossIndicator()
    {
        bossIndicator = true;
        // Unlike the carrier indicator, the Guardian keeps its localized name and HUD avoidance.
        if (arrowTransform != null && arrowTransform.TryGetComponent<Image>(out var arrowImage))
        {
            arrowImage.color = new Color(1f, .43f, .35f, .95f);
            arrowImage.raycastTarget = false;
        }
        if (labelText != null) labelText.raycastTarget = false;
        if (target != null && targetCamera != null) UpdateMarker();
    }

    public void SetSuppressed(bool value)
    {
        suppressed = value;

        if (value)
            SetMarkerVisible(false);
        else if (target != null && targetCamera != null)
            UpdateMarker();
    }

    public void Hide()
    {
        target = null;

        SetMarkerVisible(false);
    }

    private void UpdateMarker()
    {
        var hud = HUDManager.Instance;
        // The authored marker root is also the component's GameObject. During boss priority,
        // hide only graphics so ordinary indicators still update and can return afterwards.
        if (!bossIndicator && hud != null && hud.IsBossForegroundVisible)
        {
            SetPriorityVisible(false);
            return;
        }
        if (!bossIndicator && priorityVisibility != null) SetPriorityVisible(true);
        if (suppressed)
        {
            SetMarkerVisible(false);
            return;
        }

        if (bossIndicator)
        {
            Vector3 viewport = targetCamera.WorldToViewportPoint(target.position);
            bool inside = viewport.z >= 0f && viewport.x >= 0f && viewport.x <= 1f &&
                viewport.y >= 0f && viewport.y <= 1f;
            if (inside || hud == null || !hud.IsInformationVisible || !hud.IsBossForegroundVisible)
            {
                SetMarkerVisible(false);
                return;
            }
            UpdateDefaultMarker();
            return;
        }

        if (!showOnlyOffscreen)
        {
            UpdateDefaultMarker();
            return;
        }

        if (Time.timeScale == 0f)
        {
            SetMarkerVisible(false);
            return;
        }

        Vector3 viewportPos =
            targetCamera.WorldToViewportPoint(target.position);
        bool isBehindCamera = viewportPos.z < 0f;
        bool isInsideViewport = !isBehindCamera &&
            viewportPos.x >= 0f && viewportPos.x <= 1f &&
            viewportPos.y >= 0f && viewportPos.y <= 1f;

        if (showOnlyOffscreen && isInsideViewport)
        {
            SetMarkerVisible(false);
            return;
        }

        SetMarkerVisible(true);
        Vector2 screenCenter = new(
            Screen.width * 0.5f,
            Screen.height * 0.5f
        );
        Vector2 screenPos = new(
            viewportPos.x * Screen.width,
            viewportPos.y * Screen.height
        );
        Vector2 direction = screenPos - screenCenter;

        if (isBehindCamera)
            direction = -direction;

        if (direction.sqrMagnitude < 0.0001f)
            direction = Vector2.up;

        Vector2 safeHalfSize = new(
            Mathf.Max(1f, screenCenter.x - screenPadding),
            Mathf.Max(1f, screenCenter.y - screenPadding)
        );
        float xIntersection = Mathf.Abs(direction.x) > 0.0001f
            ? safeHalfSize.x / Mathf.Abs(direction.x)
            : float.PositiveInfinity;
        float yIntersection = Mathf.Abs(direction.y) > 0.0001f
            ? safeHalfSize.y / Mathf.Abs(direction.y)
            : float.PositiveInfinity;
        Vector2 markerPosition = screenCenter + direction * Mathf.Min(
            xIntersection,
            yIntersection
        );

        markerRoot.position = new Vector3(
            Mathf.Round(markerPosition.x),
            Mathf.Round(markerPosition.y),
            0f
        );

        float angle = Mathf.Atan2(direction.y, direction.x) *
            Mathf.Rad2Deg;

        if (arrowTransform != null)
        {
            arrowTransform.rotation = Quaternion.Euler(0f, 0f, Mathf.Round((angle - 90f) / 45f) * 45f);

            if (pulseArrow)
            {
                arrowPulseTime += Time.unscaledDeltaTime;
                float pulse = Mathf.Floor((0.5f + Mathf.Sin(arrowPulseTime * 4.5f) * 0.5f) * 3f) / 3f;
                if (arrowTransform.TryGetComponent<Image>(out var arrowImage))
                {
                    Color tint = arrowImage.color;
                    tint.a = Mathf.Lerp(0.75f, 0.95f, pulse);
                    arrowImage.color = tint;
                }
                arrowTransform.localScale = arrowBaseScale;
            }
        }
    }

    private void UpdateDefaultMarker()
    {
        SetMarkerVisible(true);
        Vector3 screenPos = targetCamera.WorldToScreenPoint(target.position);

        if (screenPos.z < 0f)
            screenPos *= -1f;

        float side = screenPadding;
        float labelDepth = 0f;
        if (labelText != null)
        {
            RectTransform label = labelText.rectTransform;
            side = Mathf.Max(side, (label.rect.width * .5f + Mathf.Abs(label.anchoredPosition.x)) * label.lossyScale.x);
            labelDepth = -(label.anchoredPosition.y + label.rect.yMin) * label.lossyScale.y;
        }
        float clampedX = Mathf.Clamp(screenPos.x, side, Screen.width - side);
        float clampedY = Mathf.Clamp(
            screenPos.y,
            screenPadding,
            Screen.height - screenPadding
        );
        if (HUDManager.Instance != null && arrowTransform != null)
            clampedY = HUDManager.Instance.LimitEventMarkerY(clampedX, clampedY, side,
                arrowTransform.rect.height * arrowTransform.lossyScale.y, labelDepth);
        markerRoot.position = new Vector3(Mathf.Round(clampedX), Mathf.Round(clampedY), 0f);

        Vector2 screenCenter = new(
            Screen.width * 0.5f,
            Screen.height * 0.5f
        );
        Vector2 direction = ((Vector2)screenPos - screenCenter).normalized;
        float angle = Mathf.Atan2(direction.y, direction.x) *
            Mathf.Rad2Deg;

        if (arrowTransform != null)
            arrowTransform.rotation = Quaternion.Euler(0f, 0f, Mathf.Round((angle - 90f) / 45f) * 45f);
    }

    private void SetPriorityVisible(bool visible)
    {
        if (markerRoot == null) return;
        if (priorityVisibility == null)
        {
            priorityVisibility = markerRoot.GetComponent<CanvasGroup>();
            if (priorityVisibility == null) priorityVisibility = markerRoot.gameObject.AddComponent<CanvasGroup>();
            priorityVisibility.blocksRaycasts = false;
            priorityVisibility.interactable = false;
        }
        float alpha = visible ? 1f : 0f;
        if (priorityVisibility.alpha != alpha) priorityVisibility.alpha = alpha;
    }

    private void SetMarkerVisible(bool visible)
    {
        if (bossIndicator)
        {
            SetPriorityVisible(visible);
            return;
        }
        if (markerRoot != null && markerRoot.gameObject.activeSelf != visible)
            markerRoot.gameObject.SetActive(visible);
    }
}
