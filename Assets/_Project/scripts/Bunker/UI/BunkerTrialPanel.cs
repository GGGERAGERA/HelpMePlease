using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class BunkerTrialPanel : MonoBehaviour
{
    [SerializeField] private TMP_Text title, body;
    [SerializeField] private Button startButton, leaveButton;
    [SerializeField] private BunkerRunStarter starter;
    private System.Func<bool> startTutorial;
    private System.Action skipTutorial;
    public bool IsOpen => gameObject.activeInHierarchy;
    private void Awake()
    {
        startButton.onClick.AddListener(Confirm);
        leaveButton.onClick.AddListener(Leave);
    }
    public void Show() { startTutorial = null; skipTutorial = null; gameObject.SetActive(true); Refresh(); }
    public void ShowTutorialOffer(System.Func<bool> start, System.Action skip)
    {
        startTutorial = start;
        skipTutorial = skip;
        gameObject.SetActive(true);
        Refresh();
    }
    private void Leave()
    {
        var skip = skipTutorial;
        Hide();
        skip?.Invoke();
    }
    public void Hide() { gameObject.SetActive(false); startTutorial = null; skipTutorial = null; }
    private void OnEnable() { LocalizationService.EnsureExists().LanguageChanged += RefreshLanguage; Refresh(); }
    private void OnDisable() { if (LocalizationService.Instance != null) LocalizationService.Instance.LanguageChanged -= RefreshLanguage; }
    private void RefreshLanguage(GameLanguage _) => Refresh();
    private static string L(string key) => LocalizationService.EnsureExists().Get(key);
    private void Refresh()
    {
        if (startTutorial != null)
        {
            title.text = L("tutorial.offer.title");
            body.text = L("tutorial.offer.body");
            startButton.GetComponentInChildren<TMP_Text>().text = L("tutorial.offer.learn");
            leaveButton.GetComponentInChildren<TMP_Text>().text = L("tutorial.offer.skip");
            return;
        }
        title.text = L("trial.title");
        body.text = L("trial.brief") + "\n\n" + string.Format(L("trial.best"), TrialProgression.BestSeconds);
        startButton.GetComponentInChildren<TMP_Text>().text = L("trial.start");
        leaveButton.GetComponentInChildren<TMP_Text>().text = L("mission.ui.leave");
    }
    private void Confirm() { if (startTutorial != null ? startTutorial() : starter != null && starter.StartTrial()) Hide(); }
}
