using System.Collections.Generic;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    // GDD Directed Station, 23.12.2026: 3x3 start, 9x9 envelope.
    // The string is a row-major 81-cell snapshot; center is reserved, not purchasable.
    public static class PermanentGridProgression
    {
        public const int StartRadius = 1;
        public const int MaxRadius = 4;
        public const int Side = MaxRadius * 2 + 1;
        public const string SaveKey = "META_DIRECTED_GRID_V1";
        public static string DefaultMask { get; } = MakeDefault();
        private static bool InEnvelope(Vector2Int p) =>
            Mathf.Abs(p.x) <= MaxRadius && Mathf.Abs(p.y) <= MaxRadius;
        private static int Index(Vector2Int p) => (p.y + MaxRadius) * Side + p.x + MaxRadius;
        private static string MakeDefault()
        {
            var cells = new char[Side * Side];
            for (int i = 0; i < cells.Length; i++) cells[i] = '0';
            for (int y = -StartRadius; y <= StartRadius; y++)
                for (int x = -StartRadius; x <= StartRadius; x++)
                    cells[Index(new Vector2Int(x, y))] = '1';
            return new string(cells);
        }
        private static bool HasCell(string mask, Vector2Int p) =>
            mask != null && mask.Length == Side * Side && InEnvelope(p) && mask[Index(p)] == '1';
        public static bool IsUnlocked(string mask, Vector2Int p) => p != Vector2Int.zero && HasCell(mask, p);

        public static bool IsValid(string mask)
        {
            if (mask == null || mask.Length != Side * Side) return false;
            for (int i = 0; i < mask.Length; i++)
                if ((mask[i] != '0' && mask[i] != '1') || (DefaultMask[i] == '1' && mask[i] != '1')) return false;
            var visited = new HashSet<Vector2Int> { Vector2Int.zero };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(Vector2Int.zero);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var side in TelekineticBuild.Sides)
                {
                    var next = cell + side;
                    if (HasCell(mask, next) && visited.Add(next)) queue.Enqueue(next);
                }
            }
            int owned = 0;
            foreach (char bit in mask) if (bit == '1') owned++;
            return visited.Count == owned;
        }
        public static int UnlockedCount(string mask)
        {
            if (!IsValid(mask)) return 0;
            int count = -1; // Exclude the reserved hero.
            foreach (char cell in mask) if (cell == '1') count++;
            return count;
        }
        public static string ReadMask()
        {
            string saved = PlayerPrefs.GetString(SaveKey, DefaultMask);
            return IsValid(saved) ? saved : DefaultMask;
        }
        public static bool CanUnlock(string mask, Vector2Int cell) =>
            IsValid(mask) && CanUnlockValidatedMask(mask, cell);

        // Call only with a snapshot already checked by ReadMask/IsValid.
        internal static bool CanUnlockValidatedMask(string mask, Vector2Int cell)
        {
            if (!InEnvelope(cell) || HasCell(mask, cell)) return false;
            foreach (var side in TelekineticBuild.Sides)
                if (HasCell(mask, cell + side)) return true;
            return false;
        }
        public static bool TryUnlock(string mask, Vector2Int cell, out string next)
        {
            next = mask;
            if (!CanUnlock(mask, cell)) return false;
            var cells = mask.ToCharArray();
            cells[Index(cell)] = '1';
            next = new string(cells);
            return true;
        }

        // Price supplied by the bunker balance configuration, not by player input.
        // Gold and the new mask are persisted in the existing wallet transaction.
        public static bool TryPurchase(CurrencyManager wallet, Vector2Int cell, int cost)
        {
            if (wallet == null || cost <= 0 ||
                !TryUnlock(ReadMask(), cell, out string next)) return false;
            return wallet.TryChangeGoldExact(-cost, () => PlayerPrefs.SetString(SaveKey, next));
        }
    }
}
