using System;
using Subject42.Combat.OrbitalStation;
using UnityEngine;

public enum MetaUpgradeType
{
    Hp,
    Damage,
    MoveSpeed,
    XpGain,
    GoldGain,
    PickupRadius
}

public sealed partial class MetaProgressionManager : MonoBehaviour
{
    public static MetaProgressionManager Instance { get; private set; }
    public const string TutorialCompletionKeyPrefix = "META_TUTORIAL_";
    public event Action<string> TutorialCompleted;
    public bool IsTutorialCompleted(string id) => PlayerPrefs.GetInt(TutorialCompletionKeyPrefix + id, 0) != 0;
    public bool CompleteTutorial(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Tutorial ID is required.", nameof(id));
        if (IsTutorialCompleted(id)) return false;
        PlayerPrefs.SetInt(TutorialCompletionKeyPrefix + id, 1);
        PlayerPrefs.Save();
        TutorialCompleted?.Invoke(id);
        return true;
    }
    public const string FirstSurfaceReturnKey = "META_FIRST_SURFACE_RETURN";
    public bool HasExploredSurface => PlayerPrefs.GetInt(FirstSurfaceReturnKey, 0) != 0 || SurfaceMap?.HasCompletedSector == true;
    public SurfaceMapService SurfaceMap { get; private set; }
    public MissionService Missions { get; private set; }
    public void ConfigureMissions(MissionCatalog catalog)
    {
        if(catalog==null)return;
        if(SurfaceMap==null)throw new InvalidOperationException("Configure Surface Map before missions.");
        if(Missions!=null&&Missions.Catalog==catalog)return;
        if(Missions!=null)SurfaceMap.Content.UnregisterSource(Missions);
        Missions=new MissionService(catalog,SurfaceMap.Definition,new PlayerPrefsMissionStorage(SurfaceMap.Definition.Id));
        SurfaceMap.Content.RegisterSource(Missions);
    }
    private void HandleSceneLoaded(UnityEngine.SceneManagement.Scene scene,UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (scene.name == RunEndService.BunkerSceneName &&
            (RunStateManager.Instance == null || RunStateManager.Instance.IsRunEnded))
            Missions?.ArriveAtBunker();
    }
    public void ConfigureSurfaceMap(SurfaceMapDefinition definition)
    {
        if (SurfaceMap == null || SurfaceMap.Definition != definition)
        {
            if(Missions!=null)SurfaceMap?.Content.UnregisterSource(Missions);
            Missions=null; SurfaceMap=new SurfaceMapService(definition, null, () => EscapeProtocolFunded);
        }
    }
    private void HandleRunFinished(RunConfig config, RunEndReason reason, bool productionVictory)
    {
        // The first real return reveals optional hub rooms; trial, tutorial and debug do not.
        if (RunStateManager.Instance is { IsDevelopmentRun: false } && config != null &&
            SurfaceMap != null && config.MapId == SurfaceMap.Definition.Id &&
            SurfaceMap.Definition.Find(config.SectorId) != null && !HasExploredSurface)
        {
            PlayerPrefs.SetInt(FirstSurfaceReturnKey, 1);
            PlayerPrefs.Save();
        }
        Missions?.FinishRun(config, RunStateManager.Instance.RunId, reason, productionVictory);
        SurfaceMap?.Content.FinishRun(config, RunStateManager.Instance.RunId, reason, productionVictory);
        if (SurfaceMap != null && SurfaceMap.CompleteVictory(config, reason, productionVictory, out var opened) && opened.Length > 0)
        {
            var summary = RunStateManager.Instance.GetRunSummarySnapshot(reason);
            if (summary != null) summary.OpenedSurfaceSectors = opened;
        }
    }
    private void HandleContentEvent(RunConfig config, int runId, WorldEvent source, string tag)
    {
        SurfaceMap?.Content.ObserveEvent(config,runId,source,tag);
        Missions?.Observe(new MissionObjectiveSignal(config,runId,"CompleteEvent",source,tag));
    }
    private void OnDestroy()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HandleSceneLoaded;
        RunStateManager.RunFinished -= HandleRunFinished;
        RunStateManager.ContentEventCompleted -= HandleContentEvent;
        if (Instance == this) Instance = null;
    }

    private const int MaxUpgradeLevel = 10;
    public const float GlobalDamagePercentPerLevel = .05f;

    public static float GetStoredGlobalDamageMultiplier() =>
        1f + Mathf.Clamp(PlayerPrefs.GetInt(DamageLevelKey, 0), 0, MaxUpgradeLevel) * GlobalDamagePercentPerLevel;

    private const string HpLevelKey = "META_HP_LEVEL";
    private const string DamageLevelKey = "META_DAMAGE_LEVEL";
    private const string MoveSpeedLevelKey = "META_MOVE_SPEED_LEVEL";
    private const string XpGainLevelKey = "META_XP_GAIN_LEVEL";
    private const string GoldGainLevelKey = "META_GOLD_GAIN_LEVEL";
    private const string PickupRadiusLevelKey = "META_PICKUP_RADIUS_LEVEL";
    private const string InvestmentKeyPrefix = "META_UPGRADE_INVESTED_";
    private const string OrbitalModuleLevelKeyPrefix =
        "META_ORBITAL_MODULE_LEVEL_";
    private const string OrbitalModuleInvestmentKeyPrefix =
        "META_ORBITAL_MODULE_INVESTED_";
    private const int DefaultOrbitalModuleLevel = 1;

    public event Action ProgressChanged;

    public int HpLevel { get; private set; }
    public int DamageLevel { get; private set; }
    public int MoveSpeedLevel { get; private set; }
    public int XpGainLevel { get; private set; }
    public int GoldGainLevel { get; private set; }
    public int PickupRadiusLevel { get; private set; }

    public int MaxLevel => MaxUpgradeLevel;

    public const int EscapeAccessRequired = 5;
    public const string EscapeAccessKey = "META_ESCAPE_ACCESS";
    public const string EscapeAnnouncedAccessKey = "META_ESCAPE_ANNOUNCED_ACCESS";
    public int EscapeAccess => PlayerPrefs.GetInt(EscapeAccessKey, 0);
    public bool HasEscapeUpdate => EscapeAccess > PlayerPrefs.GetInt(EscapeAnnouncedAccessKey, 0);

    // The slice awards only the first stage, regardless of repeat victories.
    public bool AcquireGuardianAccess()
    {
        if (EscapeAccess >= 1) return false;
        PlayerPrefs.SetInt(EscapeAccessKey, 1);
        PlayerPrefs.Save();
        ProgressChanged?.Invoke();
        return true;
    }

    public void AcknowledgeEscapeUpdate()
    {
        PlayerPrefs.SetInt(EscapeAnnouncedAccessKey, EscapeAccess);
        PlayerPrefs.Save();
    }

    public int GetCurrentLevelCap()
    {
        return BunkerItemProgressionRules.GetLevelCap(
            BunkerStationId.Upgrades,
            MaxUpgradeLevel);
    }

    public int GetCurrentOrbitalModuleLevelCap()
    {
        return BunkerItemProgressionRules.GetLevelCap(
            BunkerStationId.Weapon,
            MaxUpgradeLevel);
    }

    private void Awake() => InitializeAuthored();

    public void InitializeAuthored()
    {
        if (Instance == this) return;
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += HandleSceneLoaded;
        RunStateManager.RunFinished += HandleRunFinished;
        RunStateManager.ContentEventCompleted += HandleContentEvent;

        // Менеджер обязан быть корневым объектом.
        if (transform.parent != null)
            transform.SetParent(null);

        DontDestroyOnLoad(gameObject);
        ReloadFromStorage();
    }

    public static MetaProgressionManager EnsureExists()
    {
        if (Instance != null)
            return Instance;

        MetaProgressionManager existing =
            FindFirstObjectByType<MetaProgressionManager>();

        if (existing != null)
        {
            Instance = existing;
            existing.ReloadFromStorage();
            return existing;
        }

        GameObject root = new("MetaProgressionManager");
        return root.AddComponent<MetaProgressionManager>();
    }

    public void ReloadFromStorage()
    {
        HpLevel = PlayerPrefs.GetInt(HpLevelKey, 0);
        DamageLevel = PlayerPrefs.GetInt(DamageLevelKey, 0);
        MoveSpeedLevel = PlayerPrefs.GetInt(MoveSpeedLevelKey, 0);
        XpGainLevel = PlayerPrefs.GetInt(XpGainLevelKey, 0);
        GoldGainLevel = PlayerPrefs.GetInt(GoldGainLevelKey, 0);
        PickupRadiusLevel = PlayerPrefs.GetInt(PickupRadiusLevelKey, 0);
        SanitizeStoredInvestments();
        LoadEscapeProtocol();
    }

    public int GetLevel(MetaUpgradeType type)
    {
        return type switch
        {
            MetaUpgradeType.Hp => HpLevel,
            MetaUpgradeType.Damage => DamageLevel,
            MetaUpgradeType.MoveSpeed => MoveSpeedLevel,
            MetaUpgradeType.XpGain => XpGainLevel,
            MetaUpgradeType.GoldGain => GoldGainLevel,
            MetaUpgradeType.PickupRadius => PickupRadiusLevel,
            _ => 0
        };
    }

    public int GetUpgradeCost(MetaUpgradeType type)
    {
        return GetUpgradeCostByLevel(GetLevel(type));
    }

    public int GetOrbitalModuleLevel(OrbitalModuleKind kind)
    {
        if (!IsMetaOrbitalModule(kind))
            return DefaultOrbitalModuleLevel;
        string key = GetOrbitalModuleLevelKey(kind);
        int stored = PlayerPrefs.GetInt(key, DefaultOrbitalModuleLevel);
        int safe = Mathf.Clamp(stored, DefaultOrbitalModuleLevel,
            MaxUpgradeLevel);
        if (stored != safe)
        {
            PlayerPrefs.SetInt(key, safe);
            PlayerPrefs.Save();
        }
        return safe;
    }

    public int GetOrbitalModuleUpgradeCost(OrbitalModuleKind kind)
    {
        int level = GetOrbitalModuleLevel(kind);
        return level >= MaxUpgradeLevel
            ? 0
            : GetUpgradeCostByLevel(level - DefaultOrbitalModuleLevel);
    }

    public int GetOrbitalModuleInvestedGold(OrbitalModuleKind kind)
    {
        if (!IsMetaOrbitalModule(kind))
            return 0;
        int level = GetOrbitalModuleLevel(kind);
        if (level >= MaxUpgradeLevel)
            return 0;
        int cost = GetOrbitalModuleUpgradeCost(kind);
        return cost > 0
            ? Mathf.Clamp(PlayerPrefs.GetInt(
                GetOrbitalModuleInvestmentKey(kind), 0), 0, cost - 1)
            : 0;
    }

    public bool CanInvestOrbitalModule(OrbitalModuleKind kind)
    {
        // Retired SAW progress remains readable, but new investments cannot be made.
        if (kind == OrbitalModuleKind.Saw || !IsMetaOrbitalModule(kind) ||
            !OrbitalRewardProvider.IsModuleUnlocked(kind))
            return false;
        int level = GetOrbitalModuleLevel(kind);
        return level < MaxUpgradeLevel &&
            level < GetCurrentOrbitalModuleLevelCap() &&
            GetOrbitalModuleUpgradeCost(kind) >
                GetOrbitalModuleInvestedGold(kind) &&
            CurrencyManager.Instance != null &&
            CurrencyManager.Instance.TotalGold > 0;
    }

    public bool TryInvestGoldOrbitalModule(
        OrbitalModuleKind kind,
        int requestedAmount,
        out int actuallyInvested)
    {
        actuallyInvested = 0;
        if (requestedAmount <= 0 || !CanInvestOrbitalModule(kind))
            return false;
        int level = GetOrbitalModuleLevel(kind);
        int cost = GetOrbitalModuleUpgradeCost(kind);
        int invested = GetOrbitalModuleInvestedGold(kind);
        int amount = Mathf.Min(requestedAmount, cost - invested,
            CurrencyManager.Instance.TotalGold);
        if (amount <= 0 || !CurrencyManager.Instance.TryChangeGoldExact(-amount, () =>
        {
            int progress = invested + amount;
            if (progress < cost)
            {
                PlayerPrefs.SetInt(GetOrbitalModuleInvestmentKey(kind), progress);
            }
            else
            {
                PlayerPrefs.SetInt(GetOrbitalModuleLevelKey(kind), level + 1);
                PlayerPrefs.SetInt(GetOrbitalModuleInvestmentKey(kind), 0);
            }
        }, () => ProgressChanged?.Invoke()))
            return false;
        actuallyInvested = amount;
        return true;
    }

    public static float GetOrbitalModuleDamageMultiplier(int level)
    {
        return 1f + Mathf.Max(0, level - DefaultOrbitalModuleLevel) * 0.10f;
    }

    public static float GetStoredOrbitalModuleDamageMultiplier(
        OrbitalModuleKind kind)
    {
        if (!IsMetaOrbitalModule(kind))
            return 1f;
        int level = Mathf.Clamp(PlayerPrefs.GetInt(
            GetOrbitalModuleLevelKey(kind), DefaultOrbitalModuleLevel),
            DefaultOrbitalModuleLevel,
            MaxUpgradeLevel);
        return GetOrbitalModuleDamageMultiplier(level);
    }

    public int GetInvestedGold(MetaUpgradeType type)
    {
        int level = GetLevel(type);
        if (level >= MaxUpgradeLevel)
            return 0;
        int cost = GetUpgradeCostByLevel(level);
        return cost > 0
            ? Mathf.Clamp(PlayerPrefs.GetInt(GetInvestmentKey(type), 0), 0, cost - 1)
            : 0;
    }

    public bool CanInvest(MetaUpgradeType type)
    {
        int level = GetLevel(type);
        return level < MaxUpgradeLevel && level < GetCurrentLevelCap() &&
            GetUpgradeCostByLevel(level) > GetInvestedGold(type) &&
            CurrencyManager.Instance != null && CurrencyManager.Instance.TotalGold > 0;
    }

    public bool TryInvestGold(
        MetaUpgradeType type,
        int requestedAmount,
        out int actuallyInvested)
    {
        actuallyInvested = 0;
        if (requestedAmount <= 0 || !CanInvest(type))
            return false;

        int level = GetLevel(type);
        int cost = GetUpgradeCostByLevel(level);
        int invested = GetInvestedGold(type);
        int amount = Mathf.Min(
            requestedAmount,
            cost - invested,
            CurrencyManager.Instance.TotalGold);
        if (amount <= 0 || !CurrencyManager.Instance.TryChangeGoldExact(-amount, () =>
        {
            int progress = invested + amount;
            if (progress < cost)
            {
                PlayerPrefs.SetInt(GetInvestmentKey(type), progress);
            }
            else
            {
                SetLevel(type, level + 1);
                PlayerPrefs.SetInt(GetInvestmentKey(type), 0);
            }
        }, () => ProgressChanged?.Invoke()))
            return false;
        actuallyInvested = amount;
        return true;
    }

    public int GetUpgradeCostByLevel(int currentLevel)
    {
        if (currentLevel >= MaxUpgradeLevel)
            return 0;

        int[] costs =
        {
            100, 200, 300, 400, 500,
            700, 900, 1200, 1500, 2000
        };

        return costs[Mathf.Clamp(currentLevel, 0, costs.Length - 1)];
    }

    public bool BuyUpgrade(MetaUpgradeType type)
    {
        int currentLevel = GetLevel(type);

        if (currentLevel >= MaxUpgradeLevel)
            return false;

        if (currentLevel >= GetCurrentLevelCap())
            return false;

        int remaining = GetUpgradeCostByLevel(currentLevel) - GetInvestedGold(type);
        if (CurrencyManager.Instance == null || CurrencyManager.Instance.TotalGold < remaining ||
            !TryInvestGold(type, remaining, out _))
            return false;
        Debug.Log(
    $"[MetaProgressionManager] Saved: " +
    $"HP={PlayerPrefs.GetInt("META_HP_LEVEL")}, " +
    $"DMG={PlayerPrefs.GetInt("META_DAMAGE_LEVEL")}, " +
    $"SPD={PlayerPrefs.GetInt("META_MOVE_SPEED_LEVEL")}"
);

        Debug.Log(
            $"[MetaProgressionManager] Purchased {type}: " +
            $"{currentLevel} -> {currentLevel + 1}"
        );

        return true;
    }

    private void SetLevel(MetaUpgradeType type, int level)
    {
        level = Mathf.Clamp(level, 0, MaxUpgradeLevel);

        switch (type)
        {
            case MetaUpgradeType.Hp:
                HpLevel = level;
                PlayerPrefs.SetInt(HpLevelKey, level);
                break;

            case MetaUpgradeType.Damage:
                DamageLevel = level;
                PlayerPrefs.SetInt(DamageLevelKey, level);
                break;

            case MetaUpgradeType.MoveSpeed:
                MoveSpeedLevel = level;
                PlayerPrefs.SetInt(MoveSpeedLevelKey, level);
                break;

            case MetaUpgradeType.XpGain:
                XpGainLevel = level;
                PlayerPrefs.SetInt(XpGainLevelKey, level);
                break;

            case MetaUpgradeType.GoldGain:
                GoldGainLevel = level;
                PlayerPrefs.SetInt(GoldGainLevelKey, level);
                break;

            case MetaUpgradeType.PickupRadius:
                PickupRadiusLevel = level;
                PlayerPrefs.SetInt(PickupRadiusLevelKey, level);
                break;
        }
    }

    private void SanitizeStoredInvestments()
    {
        bool changed = false;
        foreach (MetaUpgradeType type in Enum.GetValues(typeof(MetaUpgradeType)))
        {
            string key = GetInvestmentKey(type);
            int stored = PlayerPrefs.GetInt(key, 0);
            int level = GetLevel(type);
            int cost = GetUpgradeCostByLevel(level);
            int safe = level >= MaxUpgradeLevel || cost <= 0
                ? 0 : Mathf.Clamp(stored, 0, cost - 1);
            if (stored == safe)
                continue;
            PlayerPrefs.SetInt(key, safe);
            changed = true;
        }
        OrbitalModuleKind[] moduleKinds =
        {
            OrbitalModuleKind.Pistol,
            OrbitalModuleKind.Saw,
            OrbitalModuleKind.Shotgun,
            OrbitalModuleKind.Sniper
        };
        for (int i = 0; i < moduleKinds.Length; i++)
        {
            OrbitalModuleKind kind = moduleKinds[i];
            int level = GetOrbitalModuleLevel(kind);
            string investmentKey = GetOrbitalModuleInvestmentKey(kind);
            int stored = PlayerPrefs.GetInt(investmentKey, 0);
            int cost = GetOrbitalModuleUpgradeCost(kind);
            int safe = level >= MaxUpgradeLevel || cost <= 0
                ? 0 : Mathf.Clamp(stored, 0, cost - 1);
            if (stored == safe)
                continue;
            PlayerPrefs.SetInt(investmentKey, safe);
            changed = true;
        }
        if (changed)
            PlayerPrefs.Save();
    }

    private static string GetInvestmentKey(MetaUpgradeType type)
    {
        return InvestmentKeyPrefix + type;
    }

    private static bool IsMetaOrbitalModule(OrbitalModuleKind kind) =>
        kind == OrbitalModuleKind.Pistol ||
        kind == OrbitalModuleKind.Saw ||
        kind == OrbitalModuleKind.Shotgun || kind == OrbitalModuleKind.Sniper;

    private static string GetOrbitalModuleLevelKey(
        OrbitalModuleKind kind) => OrbitalModuleLevelKeyPrefix + kind;

    private static string GetOrbitalModuleInvestmentKey(
        OrbitalModuleKind kind) => OrbitalModuleInvestmentKeyPrefix + kind;
}
