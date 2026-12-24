using UnityEngine;
using UnityEngine.UI;

// Preserve the authored Animator (including its exact scale curves), while tinting
// the new frame through the same Button state. Selection and click handling are inherited.
public sealed class RewardCardButton : Button
{
    [Header("Reward presentation")]
    [SerializeField] private RewardCardVisualPreset[] visualPresets;
    [SerializeField] private RewardCardVisualPreset fallbackPreset;
    [SerializeField] private RewardCardVisualPreset compactPreset;
    [SerializeField] private Image headerAccent;

    public void SetReward(UpgradeData reward)
    {
        var orbital = reward as Subject42.Combat.OrbitalStation.OrbitalRewardData;
        bool compact = orbital != null && orbital.CardType != Subject42.Combat.OrbitalStation.RigRewardCardType.None;
        var preset = compact ? compactPreset : fallbackPreset;
        if (!compact && orbital != null && visualPresets != null)
            foreach (var candidate in visualPresets)
                if (candidate != null && candidate.Matches(orbital.RewardKind))
                {
                    preset = candidate;
                    break;
                }
        if (preset != null) colors = preset.states;
        DoStateTransition(currentSelectionState, true);
    }

    protected override void DoStateTransition(SelectionState state, bool instant)
    {
        base.DoStateTransition(state, instant);
        if (targetGraphic == null || !gameObject.activeInHierarchy) return;
        Color tint = state switch
        {
            SelectionState.Highlighted => colors.highlightedColor,
            SelectionState.Pressed => colors.pressedColor,
            SelectionState.Selected => colors.selectedColor,
            SelectionState.Disabled => colors.disabledColor,
            _ => colors.normalColor
        };
        targetGraphic.CrossFadeColor(tint * colors.colorMultiplier,
            instant ? 0f : colors.fadeDuration, true, true);
        if (headerAccent != null)
        {
            // Dark glass remains low-contrast; the shared rim carries interaction feedback.
            Color panelTint = state switch
            {
                SelectionState.Highlighted or SelectionState.Selected or SelectionState.Pressed => Color.Lerp(Color.white, tint, .12f),
                SelectionState.Disabled => Color.Lerp(Color.white, tint, .18f),
                _ => Color.white
            };
            headerAccent.CrossFadeColor(panelTint, instant ? 0f : colors.fadeDuration, true, true);
        }
    }
}
