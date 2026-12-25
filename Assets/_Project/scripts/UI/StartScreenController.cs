using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Navigation for the authored StartScreen scene. Gameplay owns its own return flow.</summary>
public sealed class StartScreenController : MonoBehaviour
{
    [SerializeField] private CanvasGroup menu;
    [SerializeField] private Button beginButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private Button exitButton;
    [SerializeField] private AudioSettingsPanel settings;
    [SerializeField] private StartScreenAtmosphere atmosphere;
    [SerializeField] private TMP_Text loreText;
    [SerializeField] private Sprite storySignalArtwork;
    private bool beginning;
    private GameObject storyRoot;
    public int StoryPage { get; private set; } = -1;
    private bool advanceStory;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public void DebugAdvanceStory() => advanceStory = true;
#endif

    private void Start()
    {
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
        beginButton.Select();
    }

    private void OnEnable()
    {
        beginButton.onClick.AddListener(Begin);
        settingsButton.onClick.AddListener(OpenSettings);
        exitButton.onClick.AddListener(Exit);
    }

    private void OnDisable()
    {
        beginButton.onClick.RemoveListener(Begin);
        settingsButton.onClick.RemoveListener(OpenSettings);
        exitButton.onClick.RemoveListener(Exit);
        StopAllCoroutines();
        if (storyRoot != null) Destroy(storyRoot);
        beginning = false;
        menu.alpha = 1f;
        menu.interactable = menu.blocksRaycasts = true;
        atmosphere.ResetAwakening();
    }

    private void Update()
    {
        if (!beginning && settings.IsOpen && Input.GetKeyDown(KeyCode.Escape))
            settings.Close();
    }

    public void Begin()
    {
        if (beginning || settings.IsOpen) return;
        if (!SceneTransitionOverlay.CanLoad(RunEndService.BunkerSceneName)) return;
        beginning = true;
        menu.interactable = false;
        menu.blocksRaycasts = false;
        menu.alpha = 0f;
        AudioSettingsService.Instance?.Save();
        EventSystem.current?.SetSelectedGameObject(null);
        StartCoroutine(BeginSequence());
    }

    private IEnumerator BeginSequence()
    {
        bool firstBriefing = loreText != null && PlayerPrefs.GetInt(BunkerIntroController.ViewedPreferenceKey, 0) == 0;
        if (firstBriefing)
        {
            yield return PresentStory();
        }
        else yield return new WaitForSecondsRealtime(2f);
        yield return atmosphere.PlayAwakening();
        // Loading, readiness, fade and recovery remain owned by the shared transition.
        if (SceneTransitionOverlay.Load(RunEndService.BunkerSceneName,
            closing: atmosphere.FadeMenuMusic, closingDuration: atmosphere.FadeDuration,
            afterBlack: atmosphere.PlayGlassBreak, fadeMaster: false))
        {
            if (firstBriefing)
            {
                PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
                PlayerPrefs.Save();
            }
            yield break;
        }
        beginning = false;
        menu.alpha = 1f;
        menu.interactable = menu.blocksRaycasts = true;
        atmosphere.ResetAwakening();
        beginButton.Select();
    }

    private static RectTransform StoryRect(GameObject go, Transform parent, Vector2 min, Vector2 max)
    {
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = min;
        rect.anchorMax = max;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static Image StoryImage(string name, Transform parent, Vector2 min, Vector2 max, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        StoryRect(go, parent, min, max);
        var image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = sprite != null;
        image.raycastTarget = false;
        return image;
    }

    private IEnumerator PresentStory()
    {
        var canvas = loreText.GetComponentInParent<Canvas>(true);
        storyRoot = new GameObject("OpeningStory", typeof(RectTransform), typeof(Image));
        StoryRect(storyRoot, canvas.transform, Vector2.zero, Vector2.one);
        storyRoot.transform.SetAsLastSibling();
        storyRoot.GetComponent<Image>().color = Color.black;
        var artwork = StoryImage("StoryArtwork", storyRoot.transform, new Vector2(.16f, .31f), new Vector2(.84f, .95f), atmosphere.StoryArtwork);
        var hand = StoryImage("Awakening", storyRoot.transform, new Vector2(.33f, .30f), new Vector2(.61f, .86f), atmosphere.StoryHand);
        var body = Instantiate(loreText, storyRoot.transform);
        StoryRect(body.gameObject, storyRoot.transform, new Vector2(.12f, .10f), new Vector2(.88f, .30f));
        body.gameObject.SetActive(true);
        body.color = Color.white;
        foreach (var group in body.GetComponents<CanvasGroup>()) { group.alpha = 1f; group.blocksRaycasts = false; }
        body.alignment = TextAlignmentOptions.Center;
        body.enableAutoSizing = true;
        body.fontSizeMin = 22;
        body.fontSizeMax = 31;
        body.raycastTarget = false;
        var hint = Instantiate(body, storyRoot.transform);
        StoryRect(hint.gameObject, storyRoot.transform, new Vector2(.12f, .025f), new Vector2(.88f, .085f));
        hint.fontSizeMin = 14;
        hint.fontSizeMax = 22;
        hint.color = new Color(.45f, .85f, .86f);
        hint.text = LocalizationService.Instance.Get("intro.opening.next") + "    |    " + LocalizationService.Instance.Get("intro.opening.skip");
        string[] pages = { "intro.opening.bunker", "intro.opening.objective" };
        for (StoryPage = 0; StoryPage < pages.Length; StoryPage++)
        {
            artwork.sprite = StoryPage == 1 && storySignalArtwork != null ? storySignalArtwork : atmosphere.StoryArtwork;
            hand.gameObject.SetActive(StoryPage == 0 || storySignalArtwork == null);
            body.text = LocalizationService.Instance.Get(pages[StoryPage]);
            advanceStory = false;
            yield return null;
            while (!advanceStory && !Input.GetKeyDown(KeyCode.Escape) && !Input.GetKeyDown(KeyCode.Space) &&
                   !Input.GetMouseButtonDown(0)) yield return null;
            if (Input.GetKeyDown(KeyCode.Escape)) break;
        }
        StoryPage = -1;
        Destroy(storyRoot);
        storyRoot = null;
    }
    public void OpenSettings()
    {
        if (beginning || settings.IsOpen) return;
        menu.interactable = false;
        settings.Open(() =>
        {
            menu.interactable = true;
            settingsButton.Select();
        });
        settings.GetComponentInChildren<Selectable>()?.Select();
    }

    public void Exit()
    {
        if (beginning) return;
        AudioSettingsService.Instance?.Save();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
