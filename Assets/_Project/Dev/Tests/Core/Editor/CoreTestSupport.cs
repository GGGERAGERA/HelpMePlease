#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Subject42.Combat.OrbitalStation;
using Object = UnityEngine.Object;

// Only shared production-scene startup, bounded waits and preference restoration.
public static class CoreTestSupport
{
    [Serializable] private sealed class Preference { public string key; public bool exists; public int value; public bool isText; public string text; }
    [Serializable] private sealed class Preferences { public List<Preference> values = new(); }
    private const string BackupKey = "Subject42.Core.Preferences";

    public static void ChooseContract(ExpeditionTaskPicker picker)
    {
        Assert.That(picker, Is.Not.Null);
        var choice = picker.GetComponentsInChildren<ExpeditionTaskChoice>()
            .FirstOrDefault(row => row.Button.interactable);
        Assert.That(choice, Is.Not.Null, "The production expedition must offer an available contract.");
        choice.Button.onClick.Invoke();
    }

    public static void PreservePreferences()
    {
        if (!string.IsNullOrEmpty(SessionState.GetString(BackupKey, ""))) return;
        var keys = new List<string> { "TOTAL_GOLD", CurrencyManager.CoresKey, "ORBITAL_SLOT_PENDING", TutorialController.CompletionKey,
            LocalizationService.LanguagePreferenceKey, BunkerIntroController.ViewedPreferenceKey,
            MetaProgressionManager.EscapeAccessKey, MetaProgressionManager.EscapeAnnouncedAccessKey, MetaProgressionManager.FirstSurfaceReturnKey };
        foreach (string guid in AssetDatabase.FindAssets("t:OnboardingStepDefinition"))
        {
            var step = AssetDatabase.LoadAssetAtPath<OnboardingStepDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            keys.Add(MetaProgressionManager.TutorialCompletionKeyPrefix + step.Id);
        }
        foreach (string guid in AssetDatabase.FindAssets("t:UnlockableContentData"))
        {
            var content = AssetDatabase.LoadAssetAtPath<UnlockableContentData>(AssetDatabase.GUIDToAssetPath(guid));
            keys.Add("Unlock_" + content.id);
            keys.Add("UnlockProgress_" + content.id);
        }
        foreach (string guid in AssetDatabase.FindAssets("t:SurfaceMapDefinition"))
        {
            var map = AssetDatabase.LoadAssetAtPath<SurfaceMapDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            foreach (var sector in map.Sectors)
                keys.Add(CurrencyManager.CoreRewardReceiptPrefix + "first/" + map.Id + "/" + sector.Id);
        }
        var saved = new Preferences();
        foreach (string key in keys.Distinct()) saved.values.Add(new Preference
            { key = key, exists = PlayerPrefs.HasKey(key), value = PlayerPrefs.GetInt(key) });
        saved.values.Add(new Preference { key = ExpeditionTaskRun.LastRewardsKey, exists = PlayerPrefs.HasKey(ExpeditionTaskRun.LastRewardsKey),
            isText = true, text = PlayerPrefs.GetString(ExpeditionTaskRun.LastRewardsKey) });
        saved.values.Add(new Preference { key = MetaProgressionManager.EscapeProtocolKey, exists = PlayerPrefs.HasKey(MetaProgressionManager.EscapeProtocolKey),
            isText = true, text = PlayerPrefs.GetString(MetaProgressionManager.EscapeProtocolKey) });
        SessionState.SetString(BackupKey, JsonUtility.ToJson(saved));
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
        PlayerPrefs.SetInt(MetaProgressionManager.FirstSurfaceReturnKey, 1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
        PlayerPrefs.DeleteKey("ORBITAL_SLOT_PENDING");
    }

    public static IEnumerator BeginRun()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        yield return LoadBunker();
        var character = AssetDatabase.LoadAssetAtPath<CharacterData>(
            "Assets/_Project/Data/Characters/01_Gera.asset");
        RunSelectionManager.Instance.SelectCharacter(character);
        var starter = Object.FindFirstObjectByType<BunkerRunStarter>();
        starter.StartRun(starter.transform);
        yield return Await(() => SceneManager.GetActiveScene().name == "MVP" &&
            Object.FindFirstObjectByType<OrbitalStationRuntime>() is { IsInitialized: true } &&
            !SceneTransitionOverlay.IsTransitioning);
        yield return SelectInitialRouteNode();
        Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer.GetComponent<PlayerHealth>().AddMaxHealth(1000000f);
    }

    public static IEnumerator SelectInitialRouteNode()
    {
        var choice = Object.FindFirstObjectByType<LevelChoiceManager>();
        yield return Await(() => choice != null && choice.IsChoosing);
        Assert.That(choice.DebugSelectFirstRule(), Is.True);
    }

    public static IEnumerator LeaveSectorViaExit(bool selectReward = true)
    {
        var run = RunStateManager.Instance;
        var flow = RunFlowController.Instance;
        typeof(RunFlowController).GetProperty(nameof(RunFlowController.SectorElapsedTime))
            .SetValue(flow, run.CurrentSector.Duration);
        yield return Await(() => flow.IsExitUnlocked);
        var exit = ProductionSectorExit.ActiveExits.Single();
        var player = Object.FindFirstObjectByType<CharacterSpawner>().SpawnedPlayer;
        player.transform.position = exit.transform.position;
        Physics2D.SyncTransforms();
        yield return Await(() => flow.IsLevelCompleted);
        if (run.CurrentSector.RouteNode != null && run.OrbitalStationState.UsesTelekineticRig)
        {
            yield return Await(() => UpgradeManager.Instance.IsChoosingUpgrade);
            if (selectReward) Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0), Is.True);
        }
    }

    public static IEnumerator LoadBunker()
    {
        yield return SceneManager.LoadSceneAsync(RunEndService.BunkerSceneName);
        yield return Await(() => Object.FindFirstObjectByType<BunkerRunStarter>() != null &&
            !SceneTransitionOverlay.IsTransitioning);
    }

    public static IEnumerator Await(Func<bool> condition)
    {
        float deadline = Time.realtimeSinceStartup + 30f;
        while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(condition(), Is.True, "Production flow did not finish within 30 seconds.");
    }

    public static IEnumerator CleanupPlayMode()
    {
        if (BotRunSession.Current != null)
        {
            var batch = BotRunSession.Current.GetComponent<BotBatchRunner>();
            if (batch != null && batch.IsActive) batch.StopBatch();
        }
        if (Application.isPlaying)
        {
            Time.timeScale = 1f;
            var scene = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(SceneManager.CreateScene("CoreCleanup"));
            yield return SceneManager.UnloadSceneAsync(scene);
            yield return new ExitPlayMode();
        }
        BotRunSeed.End();
        string json = SessionState.GetString(BackupKey, "");
        if (!string.IsNullOrEmpty(json))
            foreach (var value in JsonUtility.FromJson<Preferences>(json).values)
                if (value.exists && value.isText) PlayerPrefs.SetString(value.key, value.text);
                else if (value.exists) PlayerPrefs.SetInt(value.key, value.value);
                else PlayerPrefs.DeleteKey(value.key);
        PlayerPrefs.Save();
        SessionState.EraseString(BackupKey);
    }
}
#endif
