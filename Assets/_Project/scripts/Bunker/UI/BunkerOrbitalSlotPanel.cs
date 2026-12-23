using System.Collections;
using Subject42.Combat.OrbitalStation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class BunkerOrbitalSlotPanel : MonoBehaviour
{
    [SerializeField] private Image[] reels;
    [SerializeField] private TMP_Text[] reelLabels;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_Text walletText;
    [SerializeField] private Button spinButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private Sprite goldIcon;
    [SerializeField] private Sprite skullIcon;

    [Header("Presentation")]
    [SerializeField] private RectTransform panelBody;
    [SerializeField] private Image[] upperSymbols;
    [SerializeField] private Image[] lowerSymbols;
    [SerializeField] private Image[] reelBorders;
    [SerializeField] private Image flash;
    [SerializeField] private TMP_Text rewardText;
    [SerializeField] private TMP_Text hintText;
    [SerializeField] private GameObject pendingBanner;
    [SerializeField] private Image pendingIcon;
    [SerializeField] private TMP_Text pendingText;

    private static readonly Color Cyan = new Color(.12f, .88f, .94f);
    private static readonly Color Violet = new Color(.72f, .38f, 1f);
    private static readonly Color IdleBorder = new Color(.12f, .36f, .42f);
    private readonly OrbitalRewardIconResolver.Icon[] icons = new OrbitalRewardIconResolver.Icon[12];
    private OrbitalSlotSymbol[] result = { OrbitalSlotSymbol.Gun, OrbitalSlotSymbol.Ricochet, OrbitalSlotSymbol.Gold };
    private readonly float[] nextChange = new float[3];
    private readonly bool[] stopped = new bool[3];
    private Vector2 bodyPosition;
    private bool spinning;
    private bool hasSpun;
    private bool legacyRedeemed;
    private CurrencyManager currency;
    public bool IsOpen => gameObject.activeInHierarchy;

    private void Awake()
    {
        // Include previously earned SAW even while it is absent from the reels.
        foreach (OrbitalSlotSymbol symbol in System.Enum.GetValues(typeof(OrbitalSlotSymbol)))
            if (OrbitalSlotMachine.Part(symbol) is { } part)
                icons[(int)symbol] = OrbitalRewardIconResolver.Resolve(part);
        icons[(int)OrbitalSlotSymbol.Expansion] = OrbitalRewardIconResolver.Resolve(OrbitalRewardKind.RigExpansion);
        icons[(int)OrbitalSlotSymbol.Gold] = new OrbitalRewardIconResolver.Icon(goldIcon, Color.white);
        icons[(int)OrbitalSlotSymbol.Skull] = new OrbitalRewardIconResolver.Icon(skullIcon, Color.white);
        bodyPosition = panelBody.anchoredPosition;
        spinButton.onClick.AddListener(Spin);
        closeButton.onClick.AddListener(Hide);
    }

    private void OnEnable()
    {
        LocalizationService.Instance.LanguageChanged += HandleLanguageChanged;
        currency = CurrencyManager.Instance;
        legacyRedeemed = OrbitalSlotMachine.TryRedeemLegacyExpansion(currency);
        if (currency != null) currency.OnGoldUpdated += Refresh;
        ResetEffects();
        ShowReels(result);
        if (hasSpun) ShowResult();
        else ShowRules();
        ShowLegacyRedemption();
        Refresh(0);
    }

    private void ShowRules()
    {
        statusText.text = LocalizationService.Instance.Get("bunker.slot_ready");
        string rules = LocalizationService.Instance.Get("bunker.slot_rules");
        // The tall readout can show one payout per line. Keep the two-line copy on the short panel.
        rewardText.text = rewardText.rectTransform.rect.height >= 3 * rewardText.fontSizeMax
            ? rules.Replace(" · ", "\n") : rules;
    }

    private void OnDisable()
    {
        if (LocalizationService.Instance != null)
            LocalizationService.Instance.LanguageChanged -= HandleLanguageChanged;
        if (currency != null) currency.OnGoldUpdated -= Refresh;
        StopAllCoroutines();
        spinning = false;
        ResetEffects();
        // The outcome was committed before animation; closing never cancels a paid spin.
    }

    private void HandleLanguageChanged(GameLanguage language)
    {
        if (spinning)
            statusText.text = LocalizationService.Instance.Get("bunker.slot_spinning");
        else if (hasSpun)
            ShowResult();
        else ShowRules();
        if (!spinning) { ShowReels(result); ShowLegacyRedemption(); }
        Refresh(0);
    }

    private void ShowLegacyRedemption()
    {
        if (legacyRedeemed)
            statusText.text = string.Format(LocalizationService.Instance.Get("bunker.slot_legacy_paid"),
                OrbitalSlotMachine.LegacyExpansionGold);
    }

    public void Show() => gameObject.SetActive(true);
    public void Hide() => gameObject.SetActive(false);

    public void Spin()
    {
        if (spinning || SceneTransitionOverlay.IsTransitioning) return;
        spinning = true;
        if (!OrbitalSlotMachine.TrySpin(currency, out var rolled))
        {
            spinning = false;
            Refresh(0);
            return;
        }
        result = rolled;
        legacyRedeemed = false;
        hasSpun = true;
        ResetEffects();
        statusText.text = LocalizationService.Instance.Get("bunker.slot_spinning");
        rewardText.text = "";
        Refresh(0);
        StartCoroutine(Animate());
    }

    private IEnumerator Animate()
    {
        for (int i = 0; i < 3; i++)
        {
            nextChange[i] = i * .015f;
            stopped[i] = false;
        }
        float elapsed = 0f;
        int cycle = 0;
        var available = OrbitalSlotMachine.Symbols;
        while (elapsed < 1.2f)
        {
            bool tick = false;
            for (int i = 0; i < 3; i++)
            {
                float stopAt = .8f + i * .2f;
                if (elapsed >= stopAt)
                {
                    if (!stopped[i]) StopReel(i);
                    continue;
                }
                if (elapsed >= nextChange[i])
                {
                    // Cosmetic cycling must not consume the gameplay random stream.
                    SetReel(i, available[(cycle++ + i * 3) % available.Count]);
                    float progress = elapsed / stopAt;
                    nextChange[i] = elapsed + Mathf.Lerp(.035f, .14f, progress * progress);
                    tick = true;
                }
                float travel = Mathf.Clamp01((nextChange[i] - elapsed) / .14f);
                reels[i].rectTransform.anchoredPosition = new Vector2(0, travel * 16f);
            }
            if (tick) PlayCue(AudioCueId.UIHover);
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        for (int i = 0; i < 3; i++)
            if (!stopped[i]) StopReel(i);

        ShowResult();
        yield return Feedback();
        spinning = false;
        Refresh(0);
    }

    private void StopReel(int index)
    {
        stopped[index] = true;
        SetReel(index, result[index]);
        reelBorders[index].color = Cyan;
        PlayCue(AudioCueId.UIConfirm);
    }

    private bool Triple => result[0] == result[1] && result[1] == result[2];
    private bool Pair => result[0] == result[1] || result[0] == result[2] || result[1] == result[2];

    private static string RewardLabel(OrbitalSlotSymbol symbol) =>
        symbol == OrbitalSlotSymbol.Gold ? LocalizationService.Instance.Get("bunker.slot_250") :
        OrbitalSlotMachine.Label(symbol);

    private void ShowResult()
    {
        bool jackpot = Triple && result[0] != OrbitalSlotSymbol.Skull;
        statusText.text = jackpot ? LocalizationService.Instance.Get("bunker.slot_reward") : Triple ? LocalizationService.Instance.Get("bunker.slot_failure") :
            Pair ? LocalizationService.Instance.Get("bunker.slot_refund") : LocalizationService.Instance.Get("bunker.slot_no_reward");
        statusText.color = jackpot ? Cyan : Triple ? Violet : Pair ? Cyan : new Color(.55f, .64f, .68f);
        rewardText.text = jackpot ? RewardLabel(result[0]) :
            Triple ? LocalizationService.Instance.Get("bunker.slot_skulls") : Pair ? LocalizationService.Instance.Get("bunker.slot_50") : LocalizationService.Instance.Get("bunker.slot_retry");
        for (int i = 0; i < 3; i++)
            reelBorders[i].color = jackpot ? Cyan : Triple ? Violet : IdleBorder;
    }

    private IEnumerator Feedback()
    {
        bool jackpot = Triple && result[0] != OrbitalSlotSymbol.Skull;
        bool skull = Triple && !jackpot;
        Color color = jackpot ? Cyan : skull ? Violet : Pair ? Cyan : Color.black;
        if (jackpot) PlayCue(AudioCueId.RewardSelect);
        for (float t = 0; t < .28f; t += Time.unscaledDeltaTime)
        {
            float fade = 1f - t / .28f;
            flash.color = new Color(color.r, color.g, color.b, fade * (jackpot ? .45f : .18f));
            if (jackpot || skull)
            {
                panelBody.anchoredPosition = bodyPosition + new Vector2(
                    Mathf.Sin(t * 155f), Mathf.Cos(t * 117f)) * fade * (skull ? 5f : 3f);
                statusText.rectTransform.localScale = Vector3.one * (1f + fade * .12f);
            }
            if (skull)
                flash.color = Color.Lerp(new Color(1f,.1f,.2f,.22f*fade),
                    new Color(Violet.r,Violet.g,Violet.b,.25f*fade), Mathf.PingPong(t * 30f, 1f));
            for (int i = 0; i < 3; i++)
                reelBorders[i].color = Color.Lerp(jackpot ? Cyan : skull ? Violet : IdleBorder,
                    color, fade);
            yield return null;
        }
        flash.color = Color.clear;
        panelBody.anchoredPosition = bodyPosition;
        statusText.rectTransform.localScale = Vector3.one;
    }

    private void Refresh(int unused)
    {
        walletText.text = string.Format(LocalizationService.Instance.Get("bunker.slot_wallet"), (currency != null ? currency.TotalGold : 0));
        spinButton.interactable = !spinning && OrbitalSlotMachine.CanSpin(currency);
        OrbitalSlotSymbol pending = OrbitalSlotMachine.Pending;
        bool showPending = !spinning && pending != OrbitalSlotSymbol.None;
        pendingBanner.SetActive(showPending);
        if (showPending)
        {
            SetIcon(pendingIcon, pending, 1f);
            pendingText.text = LocalizationService.Instance.Get("bunker.slot_pending") + RewardLabel(pending);
        }
        hintText.text = spinning ? string.Empty :
            showPending ? LocalizationService.Instance.Get(pending == OrbitalSlotSymbol.Expansion ? "bunker.slot_legacy_grid" :
                OrbitalSlotMachine.IsWaitingForWeaponUnlock(pending) ? "bunker.slot_wait_unlock" : "bunker.slot_begin_run") :
            currency == null || currency.TotalGold < OrbitalSlotMachine.Stake ?
                LocalizationService.Instance.Get("bunker.slot_need_gold") : LocalizationService.Instance.Get("bunker.slot_next_run");
    }

    private void ResetEffects()
    {
        panelBody.anchoredPosition = bodyPosition;
        flash.color = Color.clear;
        statusText.color = Cyan;
        statusText.rectTransform.localScale = Vector3.one;
        for (int i = 0; i < 3; i++) reelBorders[i].color = IdleBorder;
    }

    private void ShowReels(OrbitalSlotSymbol[] symbols)
    {
        for (int i = 0; i < 3; i++) SetReel(i, symbols[i]);
    }

    private void SetReel(int index, OrbitalSlotSymbol symbol)
    {
        SetIcon(reels[index], symbol, 1f);
        reels[index].rectTransform.anchoredPosition = Vector2.zero;
        SetIcon(upperSymbols[index], OrbitalSlotMachine.Neighbour(symbol, -1), .22f);
        SetIcon(lowerSymbols[index], OrbitalSlotMachine.Neighbour(symbol, 1), .22f);
        reelLabels[index].text = OrbitalSlotMachine.Label(symbol);
    }

    private void SetIcon(Image image, OrbitalSlotSymbol symbol, float alpha)
    {
        OrbitalRewardIconView.Set(image, icons[(int)symbol], alpha);
    }

    private static void PlayCue(AudioCueId cue)
    {
        // Audio is optional in the existing Bunker service lifecycle.
        if (AudioService.Instance != null) AudioService.Instance.Play(cue);
    }
}

