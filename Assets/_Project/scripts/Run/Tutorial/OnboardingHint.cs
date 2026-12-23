using UnityEngine;
using TMPro;

public sealed class OnboardingHint : MonoBehaviour
{
    [SerializeField] private OnboardingStepDefinition definition;
    [SerializeField, Min(0f)] private float fadeSeconds = .45f;
    [SerializeField] private TMP_Text label;
    [SerializeField] private SpriteRenderer sprite;
    private float fullAlpha;
    private float alpha;
    private bool complete;
    public OnboardingStepDefinition Definition => definition;
    private void Awake()
    {
        fullAlpha = label != null ? label.alpha : sprite.color.a;
    }

    public void Present(bool completed)
    {
        complete = completed;
        alpha = completed ? 0f : fullAlpha;
    }
    public void Complete() => complete = true;
    public bool SetVisible(bool visible)
    {
        if (complete && alpha > 0f)
            alpha = fadeSeconds <= 0f ? 0f : Mathf.MoveTowards(alpha, 0f, fullAlpha * Time.unscaledDeltaTime / fadeSeconds);
        bool show = visible && alpha > 0f;
        if (label != null)
        {
            if (show) label.alpha = alpha;
            label.enabled = show;
        }
        else
        {
            if (show && sprite.color.a != alpha)
            {
                var color = sprite.color;
                color.a = alpha;
                sprite.color = color;
            }
            sprite.enabled = show;
        }
        return show;
    }
}
