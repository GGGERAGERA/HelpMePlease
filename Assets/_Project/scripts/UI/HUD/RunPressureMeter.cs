using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>The same continuous pressure display in combat and on the route map.</summary>
public sealed class RunPressureMeter : MonoBehaviour
{
    [SerializeField] private RectTransform fill;
    [SerializeField] private Image fillImage;
    [SerializeField] private TMP_Text percentage;
    private int lastPercentage = -1;
    private static readonly float[] Thresholds =
    {
        ThreatTierPresentation.Tier2Minimum, ThreatTierPresentation.Tier3Minimum, ThreatTierPresentation.Tier4Minimum
    };
    private Image[] markers;

    private void EnsureTierMarkers()
    {
        if (markers != null) return;
        markers = new Image[Thresholds.Length];
        for (int i = 0; i < markers.Length; i++)
        {
            var marker = new GameObject("Threat tier threshold " + (i + 2), typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var rect = (RectTransform)marker.transform;
            rect.SetParent(fill.parent, false);
            float position = Thresholds[i] / 100f;
            rect.anchorMin = new Vector2(position, 0f);
            rect.anchorMax = new Vector2(position, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(2f, 2f);
            markers[i] = marker.GetComponent<Image>();
            markers[i].raycastTarget = false;
        }
    }
    public float Value { get; private set; }

    public void SetValue(float value)
    {
        Value = Mathf.Clamp(value, 0f, 100f);
        fill.anchorMax = new Vector2(Value / 100f, 1f);
        // Truncate instead of rounding: 24.99 must never claim the 25% stage.
        int displayed = Mathf.FloorToInt(Value);
        EnsureTierMarkers();
        if (displayed == lastPercentage) return;
        for (int i = 0; i < markers.Length; i++)
            markers[i].color = Value >= Thresholds[i] ? new Color32(15, 29, 37, 255) : new Color32(150, 178, 184, 255);
        lastPercentage = displayed;
        fillImage.color = StageColor(ThreatTierPresentation.FromPressure(Value));
        percentage.color = fillImage.color;
        percentage.text = displayed.ToString(CultureInfo.InvariantCulture) + "%";
    }

    public static Color StageColor(ThreatTier tier) => tier switch
    {
        ThreatTier.Tier2 => Subject42UITheme.Amber,
        ThreatTier.Tier3 => Subject42UITheme.Coral,
        ThreatTier.Tier4 => new Color32(0xEF, 0x4B, 0x5E, 255),
        _ => Subject42UITheme.Cyan
    };
}
