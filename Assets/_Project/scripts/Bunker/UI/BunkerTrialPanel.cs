using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class BunkerTrialPanel : MonoBehaviour
{
    [SerializeField] private TMP_Text title, body;
    [SerializeField] private Button startButton, leaveButton;
    [SerializeField] private BunkerRunStarter starter;
    public bool IsOpen => gameObject.activeInHierarchy;
    private void Awake()
    {
        startButton.onClick.AddListener(Confirm);
        leaveButton.onClick.AddListener(Hide);
    }
    public void Show() { gameObject.SetActive(true); }
    public void Hide() { gameObject.SetActive(false); }
    private void OnEnable() { LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage; Refresh(); }
    private void OnDisable() { if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage; }
    private void RefreshLanguage(GameLanguage _) => Refresh();
    private static string L(string key) => LocalizationService.EnsureExists().Get(key);
    private void Refresh()
    {
        title.text = L("trial.title");
        body.text = L("trial.brief") + "\n\n" + string.Format(L("trial.best"), TrialProgression.BestSeconds);
        startButton.GetComponentInChildren<TMP_Text>().text = L("trial.start");
        leaveButton.GetComponentInChildren<TMP_Text>().text = L("mission.ui.leave");
    }
    private void Confirm() { if (starter != null && starter.StartTrial()) Hide(); }
}
