#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class RewardStylePresentationTests
{
    private const string Output = "Artifacts/GeneratedQA/RewardStyle";
    [SetUp] public void PreservePreferences() => CoreTestSupport.PreservePreferences();
    [UnitySetUp] public IEnumerator BeginRun() => CoreTestSupport.BeginRun();
    [UnityTearDown] public IEnumerator Cleanup() => CoreTestSupport.CleanupPlayMode();

    [UnityTest]
    public IEnumerator FourRewardTypesAndStates()
    {
        Application.runInBackground = true;
        // Physical mouse position must not alter the deterministic state gallery.
        foreach (var module in EventSystem.current.GetComponents<BaseInputModule>()) module.enabled = false;
        EventSystem.current.enabled = false;
        if (TutorialController.Active != null) TutorialController.Active.enabled = false;
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        Time.timeScale = 0;
        var panel = Object.FindFirstObjectByType<UpgradePanelView>(FindObjectsInactive.Include);
        using var provider = new OrbitalRewardProvider(UpgradeManager.Instance.AllUpgrades.ToArray());
        var kinds = new[] { OrbitalRewardKind.Pistol, OrbitalRewardKind.DamageLink,
            OrbitalRewardKind.MoveSpeed, OrbitalRewardKind.RigExpansion };
        var rewards = kinds.Select(kind => provider.GetDefinition(kind)).Cast<UpgradeData>().ToArray();
        panel.Show(2, rewards.Take(3).ToArray(), _ => { });
        var cards = panel.GetComponentsInChildren<UpgradeCardView>().ToList();
        // QA-only fourth instance: production choice count and layout remain untouched.
        var fourth = Object.Instantiate(cards[0], cards[0].transform.parent);
        cards.Add(fourth);
        var layout = cards[0].transform.parent.GetComponent<LayoutGroup>();
        if (layout != null) layout.enabled = false;
        for (int i = 0; i < cards.Count; i++)
        {
            var rect = (RectTransform)cards[i].transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
            rect.anchoredPosition = new Vector2((i - 1.5f) * 340f, 0);
            cards[i].Setup(rewards[i], _ => { });
            Assert.That(cards[i].GetComponentsInChildren<RewardPixelPanelImage>(true), Is.Empty);
        }
        Directory.CreateDirectory(Output);
        yield return new WaitForSecondsRealtime(.5f);
        yield return Capture(panel, "types-normal");
        var buttons = cards.Select(c => c.GetComponent<RewardCardButton>()).ToArray();
        var typeLabels = new[] { "ОРУЖИЕ", "МОДУЛЬ", "УСИЛЕНИЕ", "КОНСТРУКЦИЯ" };
        for (int i = 0; i < cards.Count; i++)
        {
            var labels = cards[i].GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text);
            Assert.That((Color32)buttons[i].colors.normalColor, Is.EqualTo(new Color32(0x2A, 0x84, 0x95, 255)));
            Assert.That(labels, Does.Contain(typeLabels[i]));
            Assert.That(labels, Does.Not.Contain("+1 в запас"));
            Assert.That(labels, Does.Not.Contain("До III уровня"));
        }
        var pointer = new PointerEventData(EventSystem.current);
        foreach (var b in buttons) ExecuteEvents.Execute(b.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
        yield return new WaitForSecondsRealtime(.3f);
        yield return Capture(panel, "types-hover");
        foreach (var b in buttons)
        {
            ExecuteEvents.Execute(b.gameObject, pointer, ExecuteEvents.pointerExitHandler);
            b.OnSelect(new BaseEventData(EventSystem.current));
        }
        yield return new WaitForSecondsRealtime(.3f);
        yield return Capture(panel, "types-selected");
        foreach (var b in buttons) b.interactable = false;
        yield return new WaitForSecondsRealtime(.3f);
        yield return Capture(panel, "types-unavailable");
        Object.Destroy(fourth.gameObject);
        if (layout != null) layout.enabled = true;
        panel.Hide();
    }

    [UnityTest]
    public IEnumerator AllProductionCardsAndButtonStatesAt1080p()
    {
        Application.runInBackground = true;
        // This fixture captures reward presentation only; exclude guidance from its screenshots.
        if (TutorialController.Active != null) TutorialController.Active.enabled = false;
        Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(new Vector2Int(1920, 1080)));
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        Time.timeScale = 0;
        var panel = Object.FindFirstObjectByType<UpgradePanelView>(FindObjectsInactive.Include);
        var cards = panel.GetComponentsInChildren<UpgradeCardView>(true);
        Assert.That(cards.Length, Is.EqualTo(3));
        using var provider = new OrbitalRewardProvider(UpgradeManager.Instance.AllUpgrades.ToArray());
        var rewards = provider.GetActiveCatalogue(RunStateManager.Instance.OrbitalStationState).ToList();
        Assert.That(rewards.Count, Is.EqualTo(23));
        Directory.CreateDirectory(Output);
        File.WriteAllLines(Output + "/reward-card-texts.ru.txt", rewards.Select(reward =>
            Plain(LocalizationService.Instance.Get(reward.upgradeName)) + " — " +
            Plain(ProductionUpgradePresentation.GetCardDescription(reward))));

        UpgradeData clicked = null;
        var samples = new[] { rewards.First(r => r.RewardKind == OrbitalRewardKind.Pistol),
            rewards.First(r => r.RewardKind == OrbitalRewardKind.RigExpansion),
            rewards.First(r => r.RewardKind == OrbitalRewardKind.MoveSpeed) };
        panel.Show(2, samples, reward => clicked = reward);
        yield return new WaitForSecondsRealtime(.4f);
        yield return Capture(panel, "01-normal");
        var button = cards[0].GetComponent<Button>();
        var eventData = new PointerEventData(EventSystem.current);
        ExecuteEvents.Execute(cards[0].gameObject, eventData, ExecuteEvents.pointerEnterHandler);
        yield return new WaitForSecondsRealtime(.25f);
        yield return Capture(panel, "02-hover");
        ExecuteEvents.Execute(cards[0].gameObject, eventData, ExecuteEvents.pointerExitHandler);
        EventSystem.current.SetSelectedGameObject(cards[0].gameObject);
        yield return new WaitForSecondsRealtime(.25f);
        yield return Capture(panel, "03-selected");
        button.interactable = false;
        yield return new WaitForSecondsRealtime(.25f);
        yield return Capture(panel, "04-unavailable");
        button.interactable = true;
        EventSystem.current.SetSelectedGameObject(null);
        button.onClick.Invoke();
        Assert.That(clicked, Is.SameAs(samples[0]), "Presentation must retain the selected card callback.");
        for (int offset = 0; offset < rewards.Count; offset += 3)
        {
            panel.Show(2, rewards.Skip(offset).Take(3).ToArray(), _ => { });
            yield return new WaitForSecondsRealtime(.3f);
            yield return Capture(panel, "catalog-" + (offset / 3 + 1));
        }
        panel.ShowWorldEventReward("reward.panel.title", "reward.panel.choose", samples, _ => { });
        yield return new WaitForSecondsRealtime(1f);
        yield return Capture(panel, "05-event-reward");
        panel.Hide();
    }

    [UnityTest]
    public IEnumerator DirectedCardsNeonAtRestAndOnHover()
    {
        Application.runInBackground = true;
        if (TutorialController.Active != null) TutorialController.Active.enabled = false;
        foreach (var module in EventSystem.current.GetComponents<BaseInputModule>()) module.enabled = false;
        LocalizationService.Instance.SetLanguage(GameLanguage.English);
        Time.timeScale = 0;
        var panel = Object.FindFirstObjectByType<UpgradePanelView>(FindObjectsInactive.Include);
        using var provider = new OrbitalRewardProvider(UpgradeManager.Instance.AllUpgrades.ToArray());
        var samples = new[] { OrbitalRewardKind.Sniper, OrbitalRewardKind.RigSlow, OrbitalRewardKind.MoveSpeed }
            .Select(kind => provider.GetDefinition(kind)).Cast<UpgradeData>().ToArray();
        UpgradeData clicked = null;
        panel.Show(2, samples, reward => clicked = reward);
        Directory.CreateDirectory(Output);
        yield return new WaitForSecondsRealtime(.45f);
        yield return Capture(panel, "directed-neon-normal");
        var cards = panel.GetComponentsInChildren<UpgradeCardView>();
        Assert.That(cards.Length, Is.EqualTo(3));
        var buttons = cards.Select(c => c.GetComponent<RewardCardButton>()).ToArray();
        Assert.That(buttons.Select(b => (Color32)b.colors.normalColor).Distinct().Count(), Is.EqualTo(1));
        foreach (var card in cards)
            Assert.That(card.GetComponentsInChildren<Transform>(true).Single(x => x.name == "OutlineMask").gameObject.activeSelf, Is.False);
        var pointer = new PointerEventData(EventSystem.current);
        ExecuteEvents.Execute(buttons[1].gameObject, pointer, ExecuteEvents.pointerEnterHandler);
        yield return new WaitForSecondsRealtime(.3f);
        yield return Capture(panel, "directed-neon-hover");
        Assert.That(buttons[1].targetGraphic.canvasRenderer.GetColor().grayscale,
            Is.GreaterThan(buttons[0].targetGraphic.canvasRenderer.GetColor().grayscale + .1f));
        ExecuteEvents.Execute(buttons[1].gameObject, pointer, ExecuteEvents.pointerExitHandler);
        yield return new WaitForSecondsRealtime(.25f);
        buttons[1].onClick.Invoke();
        Assert.That(clicked, Is.SameAs(samples[1]));
        panel.Show(2, samples, _ => { });
        LocalizationService.Instance.SetLanguage(GameLanguage.Russian);
        yield return new WaitForSecondsRealtime(.35f);
        yield return Capture(panel, "directed-neon-ru");
        panel.Hide();
    }

    private static string Plain(string text) => Regex.Replace(Regex.Replace(text, "<[^>]+>", ""), @"\s+", " ").Trim();

    private static IEnumerator Capture(UpgradePanelView panel, string name)
    {
        Canvas.ForceUpdateCanvases();
        foreach (var text in panel.GetComponentsInChildren<TextMeshProUGUI>())
        {
            text.ForceMeshUpdate();
            Assert.That(text.isTextOverflowing, Is.False, name + ": " + text.text);
            Assert.That(text.isTextTruncated, Is.False, name + ": truncated " + text.text);
        }
        yield return null;
        ScreenCapture.CaptureScreenshot(Output + "/" + name + ".png");
        yield return null;
    }
}
#endif
