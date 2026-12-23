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
    private float lastPercentage = -1;
    public float Value { get; private set; }

    public void SetValue(float value)
    {
        Value = Mathf.Clamp(value, 0f, 100f);
        fill.anchorMax = new Vector2(Value / 100f, 1f);
        // Truncate instead of rounding: 24.99 must never claim the 25% stage.
        float displayed = Mathf.Floor(Value * 10f) / 10f;
        if (displayed == lastPercentage) return;
        lastPercentage = displayed;
        fillImage.color = StageColor(ThreatTierPresentation.FromPressure(Value));
        percentage.color = fillImage.color;
        percentage.text = displayed.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }

    public static Color StageColor(ThreatTier tier) => tier switch
    {
        ThreatTier.Tier2 => Subject42UITheme.Amber,
        ThreatTier.Tier3 => Subject42UITheme.Coral,
        ThreatTier.Tier4 => new Color32(0xEF, 0x4B, 0x5E, 255),
        _ => Subject42UITheme.Cyan
    };
}
