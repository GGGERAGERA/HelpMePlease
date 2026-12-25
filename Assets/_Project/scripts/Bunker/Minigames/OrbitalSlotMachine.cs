using Subject42.Combat.Telekinetic;
using Subject42.Combat.OrbitalStation;
using UnityEngine;

// Persisted IDs 4, 5 and 6 also redeem existing ARC, LinkNode pair and ring wins.
public enum OrbitalSlotSymbol
{
    None = 0, Gun = 1, Ricochet = 4, FireRatePair = 5, Expansion = 6,
    Gold = 7, Skull = 8, Saw = 9, Shotgun = 10, Sniper = 11
}

public static class OrbitalSlotMachine
{
    public const int Stake = 50;
    public const int LegacyExpansionGold = 50;
    private const string PendingKey = "ORBITAL_SLOT_PENDING";
    private static bool resolving;

    public static OrbitalSlotSymbol Pending
    {
        get
        {
            int id = PlayerPrefs.GetInt(PendingKey, 0);
            if (id == 2 || id == 3 || !System.Enum.IsDefined(typeof(OrbitalSlotSymbol), id)) { ClearPending(); return OrbitalSlotSymbol.None; }
            return (OrbitalSlotSymbol)id;
        }
    }
    public static bool CanSpin(CurrencyManager currency) => !resolving &&
        Pending == OrbitalSlotSymbol.None && currency != null && currency.TotalGold >= Stake;

    // The old ring receipt and compensation share one wallet save, never two writes.
    public static bool TryRedeemLegacyExpansion(CurrencyManager currency)
    {
        if (resolving || currency == null || Pending != OrbitalSlotSymbol.Expansion) return false;
        resolving = true;
        try
        {
            return currency.TryChangeGoldExact(LegacyExpansionGold, () => PlayerPrefs.DeleteKey(PendingKey));
        }
        finally { resolving = false; }
    }

    public static bool TrySpin(CurrencyManager currency, out OrbitalSlotSymbol[] reels) =>
        Spin(currency, null, out reels);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    public static bool DebugSpin(CurrencyManager currency, OrbitalSlotSymbol a,
        OrbitalSlotSymbol b, OrbitalSlotSymbol c, out OrbitalSlotSymbol[] reels) =>
        Spin(currency, new[] { a, b, c }, out reels);
#endif

    private static bool Spin(CurrencyManager currency, OrbitalSlotSymbol[] forced,
        out OrbitalSlotSymbol[] reels)
    {
        reels = null;
        if (!CanSpin(currency) || forced != null && System.Array.Exists(forced, IsWaitingForWeaponUnlock)) return false;
        resolving = true;
        try
        {
            var result = forced ?? new[] { Roll(), Roll(), Roll() };
            var a = result[0]; var b = result[1]; var c = result[2];
            OrbitalSlotSymbol pending = OrbitalSlotSymbol.None;
            int credit = 0;
            if (a == b && b == c)
            {
                if (Part(a).HasValue || a == OrbitalSlotSymbol.Expansion) pending = a;
                else if (a == OrbitalSlotSymbol.Gold) credit = 250;
            }
            else if (a == b || a == c || b == c) credit = Stake;

            // Preserve the existing saturated payout without an intermediate debit save.
            int delta = (int)(System.Math.Min(int.MaxValue,
                (long)currency.TotalGold - Stake + credit) - currency.TotalGold);
            if (!currency.TryChangeGoldExact(delta, () =>
            {
                if (pending != OrbitalSlotSymbol.None)
                    PlayerPrefs.SetInt(PendingKey, (int)pending);
            })) return false;
            reels = result;
            return true;
        }
        finally { resolving = false; }
    }

    private static readonly OrbitalSlotSymbol[] symbols =
    {
        OrbitalSlotSymbol.Gun, OrbitalSlotSymbol.Ricochet, OrbitalSlotSymbol.FireRatePair,
        OrbitalSlotSymbol.Gold, OrbitalSlotSymbol.Skull,
        OrbitalSlotSymbol.Shotgun, OrbitalSlotSymbol.Sniper
    };
    public static bool IsWaitingForWeaponUnlock(OrbitalSlotSymbol symbol) => symbol switch
    {
        OrbitalSlotSymbol.Gun => OrbitalRewardProvider.IsLockedRangedWeapon(OrbitalModuleKind.Pistol),
        OrbitalSlotSymbol.Shotgun => OrbitalRewardProvider.IsLockedRangedWeapon(OrbitalModuleKind.Shotgun),
        OrbitalSlotSymbol.Sniper => OrbitalRewardProvider.IsLockedRangedWeapon(OrbitalModuleKind.Sniper),
        _ => false
    };

    private static int cachedStationLevel = -1;
    private static OrbitalSlotSymbol[] unlockedSymbols;
    private static OrbitalSlotSymbol[] AvailableSymbols()
    {
        int level = BunkerStationProgressionService.GetStoredLevel(BunkerStationId.Weapon);
        if (unlockedSymbols == null || cachedStationLevel != level)
        {
            unlockedSymbols = System.Array.FindAll(symbols, symbol => !IsWaitingForWeaponUnlock(symbol));
            cachedStationLevel = level;
        }
        return unlockedSymbols;
    }

    public static OrbitalSlotSymbol Roll()
    {
        var available = AvailableSymbols();
        return available[Random.Range(0, available.Length)];
    }
    public static System.Collections.Generic.IReadOnlyList<OrbitalSlotSymbol> Symbols => AvailableSymbols();
    public static OrbitalSlotSymbol Neighbour(OrbitalSlotSymbol symbol, int offset)
    {
        var available = AvailableSymbols();
        int index = System.Array.IndexOf(available, symbol);
        return available[(Mathf.Max(0, index) + offset % available.Length + available.Length) % available.Length];
    }

    public static void ClearPending()
    {
        PlayerPrefs.DeleteKey(PendingKey);
        PlayerPrefs.Save();
    }


    internal static TelekineticPart? Part(OrbitalSlotSymbol symbol) => symbol switch
    {
        OrbitalSlotSymbol.Gun => TelekineticPart.Pistol,
        OrbitalSlotSymbol.Saw => TelekineticPart.Saw,
        OrbitalSlotSymbol.Shotgun => TelekineticPart.Shotgun,
        OrbitalSlotSymbol.Sniper => TelekineticPart.Sniper,
        OrbitalSlotSymbol.Ricochet => TelekineticPart.RIC,
        OrbitalSlotSymbol.FireRatePair => TelekineticPart.FR,
        _ => null
    };

    public static string Label(OrbitalSlotSymbol symbol) => symbol switch
    {
        OrbitalSlotSymbol.Saw => LocalizationService.Instance.Get("bunker.module_name.saw"),
        OrbitalSlotSymbol.FireRatePair => LocalizationService.Instance.Get("bunker.slot_symbol.FireRatePair"),
        OrbitalSlotSymbol.Ricochet => TelekineticBuild.LocalizedLabel(TelekineticPart.RIC),
        OrbitalSlotSymbol.Expansion => LocalizationService.Instance.Get("bunker.slot_expansion"),
        OrbitalSlotSymbol.None => LocalizationService.Instance.Get("bunker.slot_symbol.None"),
        OrbitalSlotSymbol.Gun => LocalizationService.Instance.Get("bunker.slot_symbol.Gun"),
        OrbitalSlotSymbol.Shotgun => LocalizationService.Instance.Get("bunker.module_name.shotgun"),
        OrbitalSlotSymbol.Sniper => LocalizationService.Instance.Get("bunker.module_name.sniper"),
        OrbitalSlotSymbol.Gold => LocalizationService.Instance.Get("bunker.slot_symbol.Gold"),
        OrbitalSlotSymbol.Skull => LocalizationService.Instance.Get("bunker.slot_symbol.Skull"),
        _ => symbol.ToString().ToUpperInvariant()
    };

    public static string ResultText(OrbitalSlotSymbol[] reels)
    {
        var a = reels[0]; var b = reels[1]; var c = reels[2];
        if (a == b && b == c)
            return a == OrbitalSlotSymbol.Gold ? LocalizationService.Instance.Get("bunker.slot_250") :
                a == OrbitalSlotSymbol.Skull ? LocalizationService.Instance.Get("bunker.slot_skull_none") :
                string.Format(LocalizationService.Instance.Get("bunker.slot_bonus"), Label(a));
        return a == b || a == c || b == c ? LocalizationService.Instance.Get("bunker.slot_stake_returned") : LocalizationService.Instance.Get("bunker.slot_no_reward");
    }
}
