using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public enum TelekineticPart { Frame, Pistol, Shotgun, Saw, DMG, FR, Double, RIC, Energy, Pierce, Splash, Chain, Crit, Slow, Shred, Knock, Echo, Sniper, Link }

    public readonly struct TelekineticCharge
    {
        public readonly TelekineticPart Kind;
        public readonly float Strength;
        public TelekineticCharge(TelekineticPart kind,float strength) { Kind=kind; Strength=strength; }
    }

    [Serializable]
    public sealed class TelekineticItem
    {
        public int Id;
        public TelekineticPart Kind;
        public Vector2Int Position;
        public int QuarterTurns;
        public int AimSteps;
        public float Heading
        {
            get
            {
                Vector2 center = Center;
                return Mathf.Atan2(center.y, center.x) * Mathf.Rad2Deg + AimSteps * 45f;
            }
        }
        public int Level = 1;
        public float Remaining, ShotRemaining;
        [SerializeField] internal float LastCooldown;
        public int Activations, Shots;
        // One pending charge per source: repeated pulses refresh rather than bank infinite shots.
        internal readonly Dictionary<int, float> Damage = new(), Rapid = new();
        internal readonly Dictionary<int, int> Extra = new(), Ricochet = new();
        internal readonly Dictionary<int, float> RapidUntil = new();
        internal readonly Dictionary<int,TelekineticCharge> Effects=new();
        // Layout projections only change placement and aim, never the combat dictionaries.
        internal TelekineticItem CopyForPlacement() => (TelekineticItem)MemberwiseClone();
        public bool IsWeapon => Kind >= TelekineticPart.Pistol && Kind <= TelekineticPart.Saw || Kind==TelekineticPart.Sniper;
        public bool IsModule => Kind is >= TelekineticPart.DMG and <= TelekineticPart.RIC
            or >= TelekineticPart.Pierce and <= TelekineticPart.Echo or TelekineticPart.Link;
        public bool SupportsQuality => Kind is TelekineticPart.Pistol or TelekineticPart.Shotgun or TelekineticPart.Sniper
            or TelekineticPart.DMG or TelekineticPart.FR or TelekineticPart.Pierce or TelekineticPart.RIC
            or TelekineticPart.Splash or TelekineticPart.Chain or TelekineticPart.Slow or TelekineticPart.Knock
            or TelekineticPart.Echo or TelekineticPart.Link;
        public bool CanMerge => IsModule || Kind == TelekineticPart.Energy;
        private static readonly Vector2Int[] Single={new(0,0)}, Bar={new(0,0),new(0,1)},
            Square={new(0,0),new(1,0),new(0,1),new(1,1)}, Elbow={new(0,0),new(0,1),new(1,0)};
        public IReadOnlyList<Vector2Int> Footprint => Shape(Kind);
        public static IReadOnlyList<Vector2Int> Shape(TelekineticPart kind) => kind switch
        {
            TelekineticPart.Shotgun or TelekineticPart.Sniper or TelekineticPart.DMG or TelekineticPart.Energy or
                TelekineticPart.Pierce or TelekineticPart.Splash or TelekineticPart.Shred or TelekineticPart.Link => Bar,
            TelekineticPart.Saw or TelekineticPart.Double or TelekineticPart.Chain or TelekineticPart.Echo => Square,
            TelekineticPart.RIC => Elbow, _ => Single
        };
        public int CellCount => Footprint.Count;
        public static Vector2Int RotateOffset(Vector2Int p,int turns)
        {
            for (int i=0;i<((turns%4+4)%4);i++) p=new Vector2Int(p.y,-p.x);
            return p;
        }
        public Vector2Int Cell(int index) => Position+RotateOffset(Footprint[index],QuarterTurns);
        public bool Contains(Vector2Int p)
        { for (int i=0;i<CellCount;i++) if (Cell(i)==p) return true; return false; }
        public Vector2 Center
        {
            get { Vector2 sum=Vector2.zero; for (int i=0;i<CellCount;i++) sum+=Cell(i); return sum/CellCount; }
        }
        internal TelekineticItem(int id,TelekineticPart kind,Vector2Int position,int turns=0)
        { Id=id; Kind=kind; Position=position; QuarterTurns=(turns%4+4)%4; }
    }

    // The only source of placement truth. Failed transactions leave positions, levels and timers intact.
    [Serializable]
    public sealed partial class TelekineticBuild
    {
        public const int Radius = 4;
        internal const string OutsideField = "Часть детали выходит за границу открытого поля.";
        public static readonly Vector2Int[] Sides = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
        [SerializeField] private List<TelekineticItem> items = new();
        public IReadOnlyList<TelekineticItem> Items => items;
        internal bool IsInstalled(TelekineticItem item) => items.Contains(item);
        [SerializeField] private int nextId;
        public int AvailableRadius = Radius;
        [SerializeField] private string permanentField;
        public bool HasPermanentField => !string.IsNullOrEmpty(permanentField);
        public string PermanentField => permanentField;
        public bool IsUnlockedCell(Vector2Int p) => InBounds(p) && (HasPermanentField
            ? PermanentGridProgression.IsUnlocked(permanentField, p)
            : Mathf.Abs(p.x) <= AvailableRadius && Mathf.Abs(p.y) <= AvailableRadius);

        // Only set once, before a run. Keep the 9x9 radius as the visual envelope.
        public bool TrySetPermanentField(string mask)
        {
            if (HasPermanentField) return permanentField == mask;
            if (!PermanentGridProgression.IsValid(mask)) return false;
            foreach (var item in items)
                for (int i = 0; i < item.CellCount; i++)
                    if (!PermanentGridProgression.IsUnlocked(mask, item.Cell(i))) return false;
            permanentField = mask;
            AvailableRadius = Radius;
            return true;
        }
        public readonly HashSet<Vector2Int> Disconnected = new();
        public string Message { get; private set; } = "Выберите деталь, затем зелёную клетку.";
        public TelekineticItem At(Vector2Int p)
        { foreach (var item in items) if (item.Contains(p)) return item; return null; }
        // Iterate logical items once. Multiple common sides never duplicate an effect source/recipient.
        public IEnumerable<TelekineticItem> Neighbours(TelekineticItem item) => items.Where(n=>n!=item && Adjacent(item,n));
        public static bool Adjacent(TelekineticItem a,TelekineticItem b)
        {
            if (a==null || b==null || a==b) return false;
            for (int i=0;i<a.CellCount;i++) for (int j=0;j<b.CellCount;j++) if (Adjacent(a.Cell(i),b.Cell(j))) return true;
            return false;
        }
        public static bool Adjacent(Vector2Int a, Vector2Int b) => Math.Abs(a.x-b.x)+Math.Abs(a.y-b.y)==1;
        public static bool InBounds(Vector2Int p) => Math.Abs(p.x)<=Radius && Math.Abs(p.y)<=Radius && p!=Vector2Int.zero;
        // Is there any legal footprint on the permanent mask, ignoring the rearrangeable loadout?
        public bool CanFitFootprint(TelekineticPart kind)
        {
            var shape = TelekineticItem.Shape(kind);
            for (int y = -Radius; y <= Radius; y++)
                for (int x = -Radius; x <= Radius; x++)
                    for (int turns = 0; turns < 4; turns++)
                    {
                        bool fits = true;
                        foreach (var offset in shape)
                            if (!IsUnlockedCell(new Vector2Int(x, y) + TelekineticItem.RotateOffset(offset, turns)))
                            { fits = false; break; }
                        if (fits) return true;
                    }
            return false;
        }
        public bool CanPlace(TelekineticPart kind,Vector2Int p,int turns=0) => CanPlace(kind,p,turns,out _);
        private bool CanPlace(TelekineticPart kind,Vector2Int anchor,int turns,out string reason)
        {
            if (!Enum.IsDefined(typeof(TelekineticPart), kind)) { reason="Неизвестная деталь."; return false; }
            bool connected=false; var shape=TelekineticItem.Shape(kind);
            for (int i=0;i<shape.Count;i++)
            {
                var p=anchor+TelekineticItem.RotateOffset(shape[i],turns);
                if (!IsUnlockedCell(p)) { reason="Вся форма должна быть внутри сетки и не занимать ядро."; return false; }
                if (At(p)!=null) { reason="Для целого предмета недостаточно свободного места."; return false; }
                foreach (var side in Sides) if (p+side==Vector2Int.zero || At(p+side)!=null) connected=true;
            }
            reason=connected ? "" : "Предмет должен касаться ядра или конструкции общей стороной."; return connected;
        }
        public bool Place(TelekineticPart kind,Vector2Int p,int turns=0)
        {
            Disconnected.Clear();
            if (!CanPlace(kind,p,turns,out string reason)) return Reject(reason);
            var item=new TelekineticItem(++nextId,kind,p,turns);
            items.Add(item); Message="Установлено: "+Label(kind)+$" ({item.CellCount} кл.)"; return true;
        }
        public bool Move(TelekineticItem item, Vector2Int p, int? turns = null) =>
            item != null && items.Contains(item) && Drop(item, p, turns ?? item.QuarterTurns, item.AimSteps);
        public bool Rotate(TelekineticItem item) => item != null && Move(item, item.Position, item.QuarterTurns + 1);
        public bool CanMove(TelekineticItem item, Vector2Int p, int turns) =>
            item != null && items.Contains(item) && PreviewDrop(item, p, turns, item.AimSteps, out _);

        // Only copy the board and the held item. A preview never modifies the live collection,
        // consumes a new ID, or moves an attack timer.
        internal bool PreviewDrop(TelekineticItem item, Vector2Int p, int turns, int aim, out TelekineticBuild layout)
        {
            layout = new TelekineticBuild { AvailableRadius = AvailableRadius, permanentField = permanentField, nextId = nextId };
            var copy = item.CopyForPlacement();
            foreach (var current in items)
                layout.items.Add(current == item ? copy : current.CopyForPlacement());
            if (reserve.Contains(item)) layout.reserve.Add(copy);
            return layout.Drop(copy, p, turns, aim);
        }

        // A drag may displace exactly one item. Automatic placement (Install) only uses free cells.
        public bool Drop(TelekineticItem item, Vector2Int p, int turns, int aim)
        {
            Disconnected.Clear();
            bool stock = reserve.Contains(item);
            if (item == null || !stock && !items.Contains(item)) return Reject("Деталь недоступна.");
            TelekineticItem other = null;
            foreach (var offset in item.Footprint)
            {
                var target = At(p + TelekineticItem.RotateOffset(offset, turns));
                if (target == null || target == item) continue;
                if (!stock && p == item.Position) return Reject("Для поворота нужно свободное место.");
                if (other != null && other != target) return Reject("Можно обменять только одну деталь.");
                other = target;
            }

            var before = item.Position;
            int rotation = item.QuarterTurns;
            var otherBefore = other?.Position ?? default;
            int index = stock && other != null ? items.IndexOf(other) : -1;
            item.Position = p;
            item.QuarterTurns = (turns % 4 + 4) % 4;
            if (index >= 0) items[index] = item;
            else if (stock) items.Add(item);
            else if (other != null) other.Position = before;

            if (!ValidateLayout(out string reason, out var problem))
            {
                item.Position = before;
                item.QuarterTurns = rotation;
                if (index >= 0) items[index] = other;
                else if (stock) items.RemoveAt(items.Count - 1);
                else if (other != null) other.Position = otherBefore;
                Disconnected.UnionWith(problem);
                return Reject(reason);
            }

            if (stock)
            {
                if (other != null) reserve[reserve.IndexOf(item)] = other;
                else reserve.Remove(item);
            }
            if (item.IsWeapon) item.AimSteps = (aim % 8 + 8) % 8;
            Message = other != null ? "Предметы обменены целиком." : "Положение и форма обновлены.";
            return true;
        }
        public bool CanRemove(TelekineticItem item) => item != null && items.Contains(item) &&
            ValidateLayout(out _, out _, item);

        public bool Remove(TelekineticItem item)
        {
            if (item == null || !items.Contains(item)) return false;
            bool valid = ValidateLayout(out string reason, out var problem, item);
            Disconnected.Clear();
            Disconnected.UnionWith(problem);
            if (!valid) return Reject(reason + " Удаление отменено.");
            items.Remove(item);
            Message = $"Предмет удалён: освобождено {item.CellCount} кл.";
            return true;
        }
        internal static bool IsMergePair(TelekineticItem keep, TelekineticItem consume) =>
            keep != null && consume != null && keep != consume && keep.CanMerge &&
            keep.Level is 1 or 2 && keep.Level == consume.Level && keep.Kind == consume.Kind;

        public bool CanMergeWeapons(TelekineticItem keep, TelekineticItem consume) =>
            keep?.IsWeapon == true && CanMergeQuality(keep, consume);

        internal bool CanMergeQuality(TelekineticItem keep, TelekineticItem consume) =>
            keep?.SupportsQuality == true && consume != null && keep != consume &&
            keep.Kind == consume.Kind && keep.Level is 1 or 2 && keep.Level == consume.Level &&
            (items.Contains(keep) || reserve.Contains(keep)) &&
            (reserve.Contains(consume) || CanRemove(consume));

        internal bool PreviewQualityMerge(TelekineticItem keep, TelekineticItem consume, out TelekineticBuild layout)
        {
            layout = null;
            if (!CanMergeQuality(keep, consume)) return false;
            layout = new TelekineticBuild { AvailableRadius = AvailableRadius, permanentField = permanentField, nextId = nextId };
            layout.items.AddRange(items.Select(item => item.CopyForPlacement()));
            layout.reserve.AddRange(reserve.Select(item => item.CopyForPlacement()));
            var kept = layout.Items.Concat(layout.Reserve).First(item => item.Id == keep.Id);
            var donor = layout.Items.Concat(layout.Reserve).First(item => item.Id == consume.Id);
            return layout.Merge(kept, donor);
        }

        public bool Merge(TelekineticItem keep, TelekineticItem consume)
        {
            if (HasPermanentField || keep?.IsWeapon == true || keep?.SupportsQuality == true)
            {
                if (!CanMergeQuality(keep, consume))
                    return Reject("Нужны две одинаковые детали одного качества и связная конструкция.");
                if (!reserve.Remove(consume) && !items.Remove(consume)) return false;
                keep.Level++;
                Disconnected.Clear();
                Message = Label(keep.Kind) + " → " + Roman(keep.Level);
                return true;
            }
            Disconnected.Clear();
            if (!IsMergePair(keep, consume) || !items.Contains(keep) || !items.Contains(consume) && !reserve.Contains(consume))
                return Reject("Выберите второй модуль того же типа и уровня I или II.");
            if (!reserve.Remove(consume) && !Remove(consume)) return false;
            keep.Level++;
            Message = Label(keep.Kind) + " → " + Roman(keep.Level);
            return true;
        }
        public void Clear() { items.Clear(); Disconnected.Clear(); Message="Конструкция сброшена; ядро закреплено."; }
        private bool Reject(string message) { Message=message; return false; }
        public bool Validate()
        {
            bool valid=ValidateLayout(out _,out var problem); Disconnected.Clear(); Disconnected.UnionWith(problem); return valid;
        }
        private bool ValidateLayout(out string reason, out HashSet<Vector2Int> problem, TelekineticItem excluded = null)
        {
            problem=new HashSet<Vector2Int>(); var occupied=new HashSet<Vector2Int>();
            reason = null;
            foreach (var item in items)
            {
                if (item == excluded) continue;
                for (int i = 0; i < item.CellCount; i++)
                {
                    var p = item.Cell(i);
                    if (p == Vector2Int.zero)
                        reason ??= "Центр занят ядром.";
                    else if (!IsUnlockedCell(p))
                        reason ??= OutsideField;
                    else if (!occupied.Add(p))
                        reason ??= "После обмена детали перекрывают друг друга.";
                    else continue;
                    problem.Add(p);
                }
            }
            if (problem.Count > 0) return false;
            var visited=new HashSet<Vector2Int> { Vector2Int.zero }; var queue=new Queue<Vector2Int>();
            queue.Enqueue(Vector2Int.zero);
            while (queue.Count>0)
            {
                var p=queue.Dequeue();
                foreach (var side in Sides) { var n=p+side; if (occupied.Contains(n) && visited.Add(n)) queue.Enqueue(n); }
            }
            foreach (var p in occupied) if (!visited.Contains(p)) problem.Add(p);
            reason=problem.Count>0 ? "Выделенная ветвь теряет связь с ядром." : ""; return problem.Count==0;
        }
        // Presentation keys are distinct from stable internal/debug abbreviations.
        public static string DisplayNameKey(TelekineticPart kind) => kind switch
        {
            TelekineticPart.Pistol => "bunker.module_name.pistol",
            TelekineticPart.Shotgun => "bunker.module_name.shotgun",
            TelekineticPart.Sniper => "bunker.module_name.sniper",
            TelekineticPart.Saw => "bunker.module_name.saw",
            _ => "bunker.module_name." + kind.ToString().ToLowerInvariant()
        };
        public static string LocalizedLabel(TelekineticPart kind)
        {
            string key = DisplayNameKey(kind);
            return key.StartsWith("bunker.module_name.", StringComparison.Ordinal)
                ? LocalizationService.EnsureExists().Get(key) : key;
        }
        public static string Label(TelekineticPart kind) => kind switch
        {
            TelekineticPart.Frame => "FRAME", TelekineticPart.Pistol => "GUN", TelekineticPart.Shotgun => "SHOTGUN",
            TelekineticPart.Saw => "SAW", TelekineticPart.Double => "2X", TelekineticPart.Energy => "ENERGY", _ => kind.ToString().ToUpperInvariant()
        };
        public static string Roman(int level) => level==1 ? "I" : level==2 ? "II" : "III";
    }

    [Serializable]
    public sealed class TelekineticModuleTuning
    {
        [Min(.1f)] public float DamageCooldown=4, RapidCooldown=5, DoubleCooldown=6, RicochetCooldown=5;
        [Min(0)] public float EnergyBonus=1f;
        [Min(0)] public float LevelCooldownBonus=.2f;
        [Min(1)] public float DamageMultiplier=1.5f, RapidMultiplier=1.5f;
        [Min(.1f)] public float RapidDuration=2;
        [Min(0)] public float LevelEffectBonus=.5f;
        [Header("Extended modules / experimental values")]
        [Min(.1f)] public float PierceCooldown=5,SplashCooldown=6,ChainCooldown=6,CritCooldown=5,SlowCooldown=4,ShredCooldown=6,KnockCooldown=4,EchoCooldown=6;
        [Min(1)] public int PierceBodies=2;
        [Min(.1f)] public float SplashRadius=1.5f,ChainRadius=3.5f;
        [Min(0)] public float SplashDamageFraction=.3f,ChainDamageFraction=.65f;
        [Min(1)] public float CritMultiplier=2;
        [Range(.1f,1)] public float SlowMultiplier=.65f;
        [Min(.1f)] public float SlowSeconds=2;
        [Min(0)] public float KnockBonus=2.5f;
        [Min(.05f)] public float EchoDelay=2f;
        public const float LinkSeconds = 2f;
        public static float LinkFraction(int level) => .5f + .25f * (level - 1);
        public static float EchoFraction(int level) => .5f + .25f * (level - 1);
        public float Strength(TelekineticItem c) => 1+(c.Level-1)*LevelEffectBonus;
        public float Cooldown(TelekineticItem c,TelekineticBuild build)
        {
            float baseCd=c.Kind switch { TelekineticPart.DMG=>DamageCooldown, TelekineticPart.FR=>RapidCooldown,
                TelekineticPart.Double=>DoubleCooldown, TelekineticPart.RIC=>RicochetCooldown,
                TelekineticPart.Pierce=>PierceCooldown,TelekineticPart.Splash=>SplashCooldown,TelekineticPart.Chain=>ChainCooldown,
                TelekineticPart.Crit=>CritCooldown,TelekineticPart.Slow=>SlowCooldown,TelekineticPart.Shred=>ShredCooldown,
                TelekineticPart.Knock=>KnockCooldown,TelekineticPart.Echo=>EchoCooldown,_=>0 };
            float energy=build.Neighbours(c).Where(n=>n.Kind==TelekineticPart.Energy).Sum(n=>EnergyBonus*n.Level);
            return Mathf.Max(.1f,baseCd/(1+(c.Level-1)*LevelCooldownBonus)/(1+energy));
        }
    }
}
