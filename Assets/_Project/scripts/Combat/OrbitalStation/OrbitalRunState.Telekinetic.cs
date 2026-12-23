using System.Linq;
using Subject42.Combat.Telekinetic;
using UnityEngine;

namespace Subject42.Combat.OrbitalStation
{
    public sealed partial class OrbitalRunState
    {
        public TelekineticBuild Telekinetic;
        public bool UsesTelekineticRig => Telekinetic != null;
        public float TelekineticAngle;
        public bool TelekineticAutoRotate = true;

        internal void AwardRouteLevel(bool weapon, TelekineticItem selected)
        {
            if (Telekinetic == null) return;
            Telekinetic.AwardRouteLevel(weapon, selected);
            Revision++;
        }

        public void EnableTelekineticRig()
        {
            if (Telekinetic != null)
            {
                if (Telekinetic.RemoveLegacyFrames()) Revision++;
                return;
            }
            EnableSegmentedOrbit();
            Telekinetic = new TelekineticBuild { AvailableRadius = Mathf.Clamp(UnlockedSegmentedLevels+1,2,TelekineticBuild.Radius) };
            TelekineticAngle = Rings.Count > 0 ? Rings[0].CurrentPhase : 0;
            // Import a previous in-memory run once. Preserve the old data as a rollback source.
            foreach (var gun in Modules.Concat(SegmentedWeapons))
            {
                // Old support nodes remain in the source data. They are not weapons.
                if (OrbitalRewardProvider.GetRigPart(gun.ModuleType) is not TelekineticPart part) continue;
                var item = Telekinetic.Grant(part);
                item.Level = 1 + gun.DamageLevel;
                // Keep initial / already installed weapons usable; surplus stays in reserve.
                if (Modules.Contains(gun))
                {
                    // Directed Station GDD 4.2: local +X is the cursor-facing front.
                    // Prefer the front cell; fallback preserves imported extra weapons.
                    if (Telekinetic.Install(item, Vector2Int.right)) continue;
                    for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++)
                        if (Telekinetic.Reserve.Contains(item)) Telekinetic.Install(item, new Vector2Int(x,y));
                }
            }
            foreach (var link in SegmentedLinks.Select(l => l.Kind).Concat(SegmentedLinkStock))
                Telekinetic.Grant(link switch {
                    SegmentedLinkKind.Damage => TelekineticPart.DMG,
                    SegmentedLinkKind.FireRate => TelekineticPart.FR,
                    SegmentedLinkKind.ExtraShot => TelekineticPart.Double,
                    _ => TelekineticPart.RIC });
            Revision++;
        }
    }
}
