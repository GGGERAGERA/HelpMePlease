using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class ExpeditionTaskPicker : MonoBehaviour
{
    [SerializeField] private TMP_Text title;
    [SerializeField] private TMP_Text rewards;
    [SerializeField] private TMP_Text hint;
    [SerializeField] private RectTransform list;
    [SerializeField] private ExpeditionTaskChoice template;
    [SerializeField] private Button launchButton;
    [SerializeField] private Button backButton;
    private readonly List<(ExpeditionTaskDefinition task, ExpeditionTaskChoice view)> rows = new();
    private SurfaceMapService map;
    private Action launch;
    private string routeTitle;
    private LocalizationService localization;
    public void Show(SurfaceMapService service, Action start, string nodeTitle = null)
    {
        map = service; launch = start; routeTitle = nodeTitle;
        map.BeginTaskSelection();
        foreach (var row in rows) Destroy(row.view.gameObject);
        rows.Clear();
        var sector = map.Definition.Find(map.SelectedSectorId);
        foreach (var task in sector.ExpeditionTasks)
        {
            if (task == null || !task.IsAvailable(sector.BuildRunConfig(map.Definition.Id))) continue;
            var row = Instantiate(template, list);
            row.gameObject.SetActive(true);
            row.Button.onClick.AddListener(() => { map.TrySelectTask(task.Id); Refresh(); });
            rows.Add((task, row));
        }
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        backButton.onClick.RemoveAllListeners(); backButton.onClick.AddListener(() => gameObject.SetActive(false));
        launchButton.onClick.RemoveAllListeners(); launchButton.onClick.AddListener(Launch);
        Refresh();
    }
    private void OnEnable()
    {
        localization = LocalizationService.Instance;
        if (localization != null) localization.LanguageChanged += LanguageChanged;
    }
    private void OnDisable()
    {
        if (localization != null) localization.LanguageChanged -= LanguageChanged;
    }
    private void LanguageChanged(GameLanguage language) => Refresh();
    private void Launch()
    {
        if (SceneTransitionOverlay.IsTransitioning || !launchButton.interactable || !map.TryBuildContractRunConfig(out _)) return;
        launch?.Invoke();
        gameObject.SetActive(false);
    }
    private void Refresh()
    {
        if (map == null) return;
        var sector = map.Definition.Find(map.SelectedSectorId);
        title.text = routeTitle ?? SurfaceMapBriefing.Text(sector.DisplayName);
        rewards.text = SurfaceMapBriefing.Format("expedition.rewards", sector.VictoryCores,
            map.GetStatus(sector.Id) == SurfaceSectorStatus.Completed ? 0 : sector.FirstClearCores);
        hint.text = SurfaceMapBriefing.Text(rows.Count == 0 ? "expedition.unavailable" : "expedition.choose_one");
        bool chosen = false;
        foreach (var row in rows)
        {
            bool selected = map.SelectedTask == row.task;
            chosen |= selected;
            row.view.Present(row.task, selected);
        }
        launchButton.interactable = chosen;
        launchButton.GetComponentInChildren<TMP_Text>().text =
            SurfaceMapBriefing.Text(chosen ? "expedition.launch" : "expedition.choose_required");
        backButton.GetComponentInChildren<TMP_Text>().text = SurfaceMapBriefing.Text("expedition.back");
    }
}
