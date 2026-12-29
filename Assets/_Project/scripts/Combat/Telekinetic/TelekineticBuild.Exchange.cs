using System.Collections.Generic;
using UnityEngine;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticBuild
    {
        // A quote holds the actual parts, never a slot number that can change after a drag.
        public sealed class ExchangeOffer
        {
            private readonly TelekineticBuild owner;
            private readonly TelekineticItem pair;
            public readonly TelekineticPart Receive;
            private readonly List<TelekineticItem> choices = new();
            public IReadOnlyList<TelekineticItem> Choices => choices;
            internal bool Spent { get; private set; }

            internal ExchangeOffer(TelekineticBuild build, TelekineticItem target)
            {
                owner = build;
                pair = target;
                Receive = target.Kind;
                foreach (var item in build.reserve)
                    if (Accepts(item)) choices.Add(item);
            }

            private bool Accepts(TelekineticItem item) =>
                item is { Level: 1, SupportsQuality: true } && item.Kind != Receive;

            public bool TryAccept(TelekineticBuild build, TelekineticItem payment)
            {
                if (Spent || build != owner || !choices.Contains(payment) || !Accepts(payment) ||
                    pair.Level != 1 || pair.Kind != Receive ||
                    !(owner.IsInstalled(pair) || owner.reserve.Contains(pair))) return false;
                int index = owner.reserve.IndexOf(payment);
                if (index < 0 || owner.IsInstalled(payment)) return false;

                // Replace in place, mint a new id for the reserve badge, never copy combat state.
                owner.reserve[index] = new TelekineticItem(++owner.nextId, Receive, Vector2Int.zero);
                Spent = true;
                return true;
            }
        }

        public ExchangeOffer QuoteExchange()
        {
            // Prefer a missing partner on the field. Reopening does not reroll the offer.
            var counts = new Dictionary<TelekineticPart, int>();
            void Count(List<TelekineticItem> list)
            {
                foreach (var item in list)
                    if (item is { Level: 1, SupportsQuality: true })
                        counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
            }
            Count(items);
            Count(reserve);
            ExchangeOffer Find(List<TelekineticItem> list)
            {
                foreach (var item in list)
                {
                    if (item is not { Level: 1, SupportsQuality: true } || counts[item.Kind] != 1) continue;
                    var offer = new ExchangeOffer(this, item);
                    if (offer.Choices.Count > 0) return offer;
                }
                return null;
            }
            return Find(items) ?? Find(reserve);
        }
    }
}
