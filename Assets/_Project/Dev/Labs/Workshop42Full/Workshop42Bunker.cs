#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Subject42.DebugLabs
{
    // All lab entry points start the same sandbox before ProductionSceneComposition
    // reads the profile. BunkerDebugLifecycle discards it only after Play Mode ends.
    [DefaultExecutionOrder(-32750)]
    public sealed class Workshop42Bunker : MonoBehaviour
    {
        private void Awake()
        {
            if (PlayerPrefs.IsSandboxActive) return;
            PlayerPrefs.BeginSandbox(false);
            PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey, 1);
            PlayerPrefs.SetInt(TutorialController.CompletionKey, 1);
            PlayerPrefs.SetInt("TOTAL_GOLD", Mathf.Max(PlayerPrefs.GetInt("TOTAL_GOLD"), 1500));
            PlayerPrefs.SetInt(CurrencyManager.CoresKey, Mathf.Max(PlayerPrefs.GetInt(CurrencyManager.CoresKey), 25));
        }
    }
}

#if UNITY_EDITOR
// Match full asset paths so neither the normal game nor another sandbox can
// enter this loop. No mutable route is retained between Play Mode sessions.
public sealed partial class SceneTransitionOverlay
{
    private const string WorkshopFolder = "Assets/_Project/Dev/Labs/Workshop42Full/";
    private const string WorkshopStart = WorkshopFolder + "Workshop42Start.unity";
    private const string WorkshopBunker = WorkshopFolder + "Workshop42Bunker.unity";
    private const string WorkshopSurface = WorkshopFolder + "Workshop42Surface.unity";

    static partial void ResolvePlayModeName(Scene scene, ref string name)
    {
        if (scene.path == WorkshopStart) name = "StartScreen";
        else if (scene.path == WorkshopBunker) name = RunEndService.BunkerSceneName;
        else if (scene.path == WorkshopSurface) name = "MVP";
    }

    static partial void ResolvePlayModePath(Scene source, string scene, ref string path)
    {
        if (source.path != WorkshopStart && source.path != WorkshopBunker && source.path != WorkshopSurface) return;
        if (scene == RunEndService.BunkerSceneName) path = WorkshopBunker;
        else if (scene == "MVP") path = WorkshopSurface;
    }
}
#endif
#endif
