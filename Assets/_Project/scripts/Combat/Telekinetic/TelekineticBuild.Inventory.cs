using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticBuild
    {
        [SerializeField] private List<TelekineticItem> reserve = new();
        public IReadOnlyList<TelekineticItem> Reserve => reserve;
        [SerializeField] private int lastReviewedPartId;
        public bool HasUnreviewedReservePart
        {
            get
            {
                foreach (var item in reserve)
                    if (item.Id > lastReviewedPartId && item.Kind != TelekineticPart.Frame) return true;
                return false;
            }
        }
        internal void ClearRangeInventory()
        {
            Clear();
            reserve.Clear();
        }
        public void AcknowledgeReserve() => lastReviewedPartId = nextId;
        public bool ValidateInventory()
        {
            if (AvailableRadius < 2 || AvailableRadius > Radius ||
                (HasPermanentField && (AvailableRadius != Radius || !PermanentGridProgression.IsValid(permanentField)))) return false;
            var ids = new HashSet<int>();
            // Old earned parts are still readable. New rewards are filtered at their source.
            foreach (var item in items.Concat(reserve))
                if (item == null || item.Id <= 0 || item.Id > nextId || !ids.Add(item.Id) ||
                    !Enum.IsDefined(typeof(TelekineticPart), item.Kind) || item.Level < 1) return false;
            return Validate();
        }
        public TelekineticItem Grant(TelekineticPart kind)
        {
            if (!Enum.IsDefined(typeof(TelekineticPart), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            var item = new TelekineticItem(++nextId, kind, Vector2Int.zero);
            reserve.Add(item);
            return item;
        }
        internal IEnumerable<TelekineticItem> RouteRewardTargets(bool weapon) =>
            items.Concat(reserve)
                .Where(item => (weapon ? item.IsWeapon : item.CanMerge) && item.Level < 3)
                .OrderBy(item => item.Level);

        internal void AwardRouteLevel(bool weapon, TelekineticItem selected)
        {
            if (HasPermanentField) return;
            var eligible = RouteRewardTargets(weapon);
            var target = selected != null && eligible.Contains(selected) ? selected : eligible.FirstOrDefault();
            target ??= Grant(weapon ? TelekineticPart.Pistol : TelekineticPart.DMG);
            target.Level++;
        }

        public bool Install(TelekineticItem item, Vector2Int anchor, int turns = 0)
        {
            if (item == null || !reserve.Contains(item)) return false;
            if (!CanPlace(item.Kind, anchor, turns, out string reason)) return Reject(reason);
            return Drop(item, anchor, turns, item.AimSteps);
        }
        public bool Stow(TelekineticItem item)
        {
            if (!Remove(item)) return false;
            reserve.Add(item);
            Message = "Предмет возвращён в запас.";
            return true;
        }
        internal bool RemoveLegacyFrames()
        {
            bool removedFromReserve = reserve.RemoveAll(item => item.Kind == TelekineticPart.Frame) > 0;
            if (items.RemoveAll(item => item.Kind == TelekineticPart.Frame) == 0) return removedFromReserve;

            StowDisconnectedItems();
            return true;
        }

        internal bool UpgradeSniperFootprints()
        {
            if (!items.Exists(item => item.Kind == TelekineticPart.Sniper)) return false;

            // Reserve every old cell before trying to add any sniper's new second cell.
            var occupied = new HashSet<Vector2Int>();
            foreach (var item in items)
            {
                int oldCellCount = item.Kind == TelekineticPart.Sniper ? 1 : item.CellCount;
                for (int i = 0; i < oldCellCount; i++) occupied.Add(item.Cell(i));
            }

            items.RemoveAll(item =>
            {
                if (item.Kind != TelekineticPart.Sniper) return false;
                var extra = item.Cell(1);
                if (IsUnlockedCell(extra) && occupied.Add(extra)) return false;
                reserve.Add(item);
                return true;
            });

            StowDisconnectedItems();
            return true;
        }

        private void StowDisconnectedItems()
        {
            // Whole footprints are internally connected, so the anchor represents the entire item.
            if (!ValidateLayout(out _, out var disconnected))
                items.RemoveAll(item =>
                {
                    if (!disconnected.Contains(item.Position)) return false;
                    reserve.Add(item);
                    return true;
                });
            Disconnected.Clear();
        }

        public bool Expand()
        {
            if (HasPermanentField || AvailableRadius >= Radius) return false;
            AvailableRadius++; return true;
        }
        public bool CanSwap(TelekineticItem a, TelekineticItem b) => Swap(a, b, false);
        public bool TrySwap(TelekineticItem a, TelekineticItem b) => Swap(a, b, true);
        private bool Swap(TelekineticItem a, TelekineticItem b, bool commit)
        {
            if (a == null || b == null || a == b || !items.Contains(a) || !items.Contains(b) ||
                a.IsWeapon != b.IsWeapon || a.IsModule != b.IsModule ||
                (!a.IsWeapon && !a.IsModule && a.Kind != b.Kind) ||
                a.Kind == b.Kind && a.Level == b.Level && a.QuarterTurns == b.QuarterTurns) return false;
            var first = a.Position; var second = b.Position;
            a.Position = second; b.Position = first;
            bool valid = ValidateLayout(out _, out _);
            if (!valid || !commit) { a.Position = first; b.Position = second; }
            return valid;
        }
    }
    public interface ITelekineticStructureOwner
    {
        TelekineticBuild Build { get; }
        Material SpriteMaterial { get; }
        float CellSpacing { get; }
        bool Editing { get; }
    }
}
