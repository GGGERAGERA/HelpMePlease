using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Shared renderer for station and selected-item meta progression.</summary>
public class BunkerProgressionView : MonoBehaviour
{
    private const float InvestmentRate = 180f;
    private const double InvestmentInterval = 0.1;

    [SerializeField] private TextMeshProUGUI titleText;
    [SerializeField] private TextMeshProUGUI levelText;
    [SerializeField] private Image[] progressSegments;
    [SerializeField] private Image[] progressFills;
    [SerializeField] private TextMeshProUGUI progressText;
    [SerializeField] private TextMeshProUGUI currencyText;
    [SerializeField] private TextMeshProUGUI bonusText;
    [SerializeField] private TextMeshProUGUI contextText;
    [SerializeField] private TextMeshProUGUI stateText;
    [SerializeField] private Button upgradeButton;
    [SerializeField] private TextMeshProUGUI upgradeButtonText;
    [SerializeField] private bool colorStateFeedback;

    private BunkerProgressionModel model;
    private HoldInvestmentInput holdInput;
    private bool investing;
    private bool investedDuringPress;
    private double accumulator;
    private double investmentElapsed;

    protected virtual void Awake()
    {
        if (upgradeButton != null)
        {
            upgradeButton.onClick.AddListener(Upgrade);
            holdInput = upgradeButton.GetComponent<HoldInvestmentInput>();
        }
        if (holdInput != null)
        {
            holdInput.PointerDown = BeginInvestment;
            holdInput.PointerUp = EndInvestment;
        }
    }

    protected virtual void OnDisable() => StopInvestment();

    protected virtual void OnDestroy()
    {
        upgradeButton?.onClick.RemoveListener(Upgrade);
        if (holdInput != null)
        {
            holdInput.PointerDown = null;
            holdInput.PointerUp = null;
        }
    }

    protected virtual void Update()
    {
        if (!investing || model == null)
            return;
        if (Time.timeScale <= 0f)
        {
            StopInvestment();
            return;
        }
        if (!CanInvestInCurrentModel())
        {
            StopInvestment();
            return;
        }

        accumulator += Time.deltaTime * InvestmentRate;
        investmentElapsed += Time.deltaTime;
        if (investmentElapsed < InvestmentInterval)
            return;
        investmentElapsed %= InvestmentInterval;
        CommitInvestment();
    }

    public void Bind(BunkerProgressionModel value)
    {
        bool keepInvesting = investing && value != null && model != null &&
            !string.IsNullOrWhiteSpace(value.TargetId) &&
            value.TargetId == model.TargetId;
        if (!keepInvesting)
            StopInvestment();
        model = value;
        gameObject.SetActive(value != null);
        if (value == null)
            return;

        bool maxed = value.Level >= value.MaxLevel;
        bool locked = value.Locked;
        bool canUpgrade = !maxed && !locked && value.CanUpgrade != null && value.CanUpgrade();

        SetText(titleText, value.Title);
        SetText(levelText, $"{value.LevelPrefix} {value.Level} / {value.MaxLevel}");
        SetText(currencyText, value.CompactDisplay ? null : string.Format(LocalizationService.Instance.Get("bunker.wallet"), value.AvailableCurrency));
        SetText(bonusText, value.BonusText);
        SetText(contextText, value.ContextText);
        SetText(stateText, maxed ? LocalizationService.Instance.Get("bunker.max_level") : locked
            ? value.LockReason : !canUpgrade && !value.CompactDisplay ? LocalizationService.Instance.Get("bunker.insufficient_gold") : null);
        if (colorStateFeedback && stateText != null)
            stateText.color = maxed ? StationPixelVisuals.Cyan : new Color(0.85f, 0.31f, 0.25f, 1f);

        int required = Mathf.Max(0, value.RequiredProgress);
        int progress = Mathf.Clamp(value.Progress, 0, required);
        float fill = required > 0
            ? Mathf.Clamp01((float)progress / required)
            : Mathf.Clamp01((float)value.Level / Mathf.Max(1, value.MaxLevel));
        if (maxed)
            fill = 1f;
        SetText(progressText, required > 0 && !maxed && (!value.CompactDisplay || progress > 0) ? $"{progress} / {required}" : null);
        RenderSegments(fill);

        if (upgradeButton != null)
        {
            upgradeButton.gameObject.SetActive(!maxed);
            upgradeButton.interactable = canUpgrade;
        }
        string price = value.SupportsPartialInvestment
            ? Mathf.Max(0, value.RequiredProgress - value.Progress).ToString()
            : Mathf.Max(0, value.Cost).ToString();
        SetText(upgradeButtonText, $"{value.ButtonText} — {price}");
    }

    private void Upgrade()
    {
        if (model == null || model.SupportsPartialInvestment || model.Locked ||
            model.Level >= model.MaxLevel || model.CanUpgrade == null || !model.CanUpgrade())
            return;
        model.Upgrade?.Invoke();
    }

    private void BeginInvestment()
    {
        if (model == null || !model.SupportsPartialInvestment || !CanInvestInCurrentModel())
            return;
        investing = true;
        investedDuringPress = false;
        accumulator = 0f;
        investmentElapsed = 0f;
    }

    private void EndInvestment()
    {
        if (investing && !investedDuringPress && accumulator < 1)
            accumulator = 1;
        StopInvestment();
    }

    private void StopInvestment()
    {
        if (!investing) return;
        // Notifications can synchronously rebind/disable this view while flushing.
        investing = false;
        CommitInvestment();
        accumulator = 0f;
        investmentElapsed = 0f;
    }

    private void CommitInvestment()
    {
        string targetId = model?.TargetId;
        while (accumulator >= 1 && model != null && model.TargetId == targetId &&
            model.Invest != null && CanInvestInCurrentModel())
        {
            var current = model;
            int amount = Mathf.Min((int)accumulator,
                current.RequiredProgress - current.Progress, current.AvailableCurrency);
            if (amount <= 0) break;
            accumulator -= amount;
            investedDuringPress = true;
            current.Invest(amount);
            // A level boundary may leave gold to invest in the refreshed model.
            // Without a refresh, its displayed cost/balance cannot be reused.
            if (ReferenceEquals(current, model)) break;
        }
    }

    public void CancelInvestment() => StopInvestment();

    private bool CanInvestInCurrentModel() => model != null && !model.Locked &&
        model.Level < model.MaxLevel && model.CanUpgrade != null && model.CanUpgrade();

    private void RenderSegments(float fill)
    {
        int count = Mathf.Min(progressSegments?.Length ?? 0, progressFills?.Length ?? 0);
        for (int i = 0; i < count; i++)
        {
            if (progressSegments[i] != null)
                progressSegments[i].color = StationPixelVisuals.Window;
            Image segmentFill = progressFills[i];
            if (segmentFill == null)
                continue;
            float amount = Mathf.Clamp01(fill * count - i);
            segmentFill.gameObject.SetActive(amount > 0f);
            segmentFill.rectTransform.anchorMax = new Vector2(amount, 1f);
        }
    }

    private static void SetText(TextMeshProUGUI target, string value)
    {
        if (target == null)
            return;
        target.text = value ?? string.Empty;
        target.gameObject.SetActive(!string.IsNullOrWhiteSpace(value));
    }
}
