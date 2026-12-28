#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Subject42.Combat.OrbitalStation;
using Subject42.Combat.Telekinetic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

public sealed class TelekineticWeaponTooltipTests
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
    private LocalizationService previousLocalization, localization;

    [SetUp]
    public void SetUpLocalization()
    {
        previousLocalization = LocalizationService.Instance;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/prefabs/Bootstrap/LocalizationService.prefab");
        localization = Object.Instantiate(prefab).GetComponent<LocalizationService>();
        // Use the authored table in Edit Mode without persisting a language preference.
        typeof(LocalizationService).GetProperty("CurrentLanguage").SetValue(localization, GameLanguage.Russian);
        typeof(LocalizationService).GetProperty("Instance").SetValue(null, localization);
    }

    [TearDown]
    public void TearDownLocalization()
    {
        typeof(LocalizationService).GetProperty("Instance").SetValue(null, previousLocalization);
        Object.DestroyImmediate(localization.gameObject);
    }

    private static TelekineticRig CreateRig(GameObject owner)
    {
        var station = owner.AddComponent<OrbitalStationRuntime>();
        var state = OrbitalRunState.CreateDefault(42);
        state.Telekinetic = new TelekineticBuild();
        typeof(OrbitalStationRuntime).GetProperty("State").SetValue(station, state);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TelekineticProductionAuthoring.PrefabPath);
        var rig = Object.Instantiate(prefab, owner.transform).GetComponent<TelekineticRig>();
        typeof(TelekineticRig).GetField("station", InstanceFields).SetValue(rig, station);
        return rig;
    }

    [TestCase(TelekineticPart.FR)]
    [TestCase(TelekineticPart.DMG)]
    [TestCase(TelekineticPart.RIC)]
    [TestCase(TelekineticPart.Pierce)]
    [TestCase(TelekineticPart.Chain)]
    [TestCase(TelekineticPart.Knock)]
    [TestCase(TelekineticPart.Slow)]
    [TestCase(TelekineticPart.Splash)]
    [TestCase(TelekineticPart.Echo)]
    [TestCase(TelekineticPart.Link)]
    public void DirectedModuleQuality(TelekineticPart kind)
    {
        var owner = new GameObject("Module quality");
        try
        {
            var rig = CreateRig(owner);
            var build = rig.Build;
            Assert.That(build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var value = typeof(TelekineticRig).GetMethod("ModuleUpgradeValue", InstanceFields);
            var parts = Enumerable.Range(0, 8).Select(_ => build.Grant(kind)).ToArray();
            string Preview() => (string)value.Invoke(rig, new object[] { parts[0] });
            string initial = Preview();
            for (int i = 0; i < 8; i += 2)
                Assert.That(build.Merge(parts[i], parts[i + 1]), Is.True);
            string middle = Preview();
            Assert.That(middle, Is.Not.EqualTo(initial));
            Assert.That(build.Merge(parts[0], parts[2]), Is.True);
            Assert.That(build.Merge(parts[0], parts[4]), Is.False);
            Assert.That(build.Merge(parts[4], parts[6]), Is.True);
            Assert.That(build.Merge(parts[0], parts[4]), Is.False);
            Assert.That(parts[0].Level, Is.EqualTo(3));
            Assert.That(Preview(), Is.Not.EqualTo(middle));
            Assert.That(build.Reserve.Count, Is.EqualTo(2));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(2, 1.8f, 1.15f)]
    [TestCase(3, 3.24f, 1.32f)]
    public void DirectedWeaponQualityChangesDamageAndRangeOnce(int level, float damage, float range)
    {
        var owner = new GameObject("Directed quality fixture");
        try
        {
            var rig = CreateRig(owner);
            Assert.That(rig.Build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var gun = rig.Build.Grant(TelekineticPart.Pistol);
            Assert.That(rig.Build.Install(gun, Vector2Int.right), Is.True);
            var capture = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields);
            var before = capture.Invoke(rig, new object[] { gun });
            var profileField = before.GetType().GetField("Profile", InstanceFields);
            var damageField = before.GetType().GetField("Damage", InstanceFields);
            var original = (OrbitalWeaponSettings)profileField.GetValue(before);
            float originalDamage = (float)damageField.GetValue(before);
            gun.Level = level;
            var after = capture.Invoke(rig, new object[] { gun });
            var upgraded = (OrbitalWeaponSettings)profileField.GetValue(after);
            Assert.That((float)damageField.GetValue(after), Is.EqualTo(originalDamage * damage).Within(.001f));
            Assert.That(upgraded.Range, Is.EqualTo(original.Range * range).Within(.001f));
            Assert.That(upgraded.Pellets, Is.EqualTo(original.Pellets));
            Assert.That(upgraded.FireInterval, Is.EqualTo(original.FireInterval));
            Assert.That(upgraded.ProjectileRadius, Is.EqualTo(original.ProjectileRadius));
            Assert.That(upgraded.SweptBodySizeOverride, Is.EqualTo(original.SweptBodySizeOverride));
            Assert.That(rig.Settings(gun).Range, Is.EqualTo(original.Range), "Authored settings are not mutated");
            Assert.That((float)damageField.GetValue(before), Is.EqualTo(originalDamage), "Previously captured shot remains unchanged");
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DirectedDragMergeOffersConfirmationWithoutChangingInventory(bool permanent)
    {
        var owner = new GameObject("Directed drag merge fixture");
        try
        {
            var rig = CreateRig(owner);
            if (permanent) Assert.That(rig.Build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var keep = rig.Build.Grant(TelekineticPart.Pistol);
            Assert.That(rig.Build.Install(keep, Vector2Int.right), Is.True);
            var consume = rig.Build.Grant(TelekineticPart.Pistol);
            Assert.That(rig.Build.CanMergeWeapons(keep, consume), Is.True, "Development runs must also support weapon quality");
            var begin = typeof(TelekineticRig).GetMethod("BeginHold", InstanceFields);
            var finish = typeof(TelekineticRig).GetMethod("FinishHold", InstanceFields);
            string before = JsonUtility.ToJson(rig.Build);
            begin.Invoke(rig, new object[] { consume, consume.Position, true, Vector2.zero });
            finish.Invoke(rig, new object[] { new Vector2(100, 100), keep.Position, true });
            Assert.That(JsonUtility.ToJson(rig.Build), Is.EqualTo(before), "Drop must not consume or swap before confirmation");
            var pending = typeof(TelekineticRig).GetField("mergeKeep", InstanceFields);
            Assert.That(pending.GetValue(rig), Is.SameAs(keep));
            Assert.That(rig.CancelSelection(), Is.True);
            Assert.That(pending.GetValue(rig), Is.Null);
            Assert.That(JsonUtility.ToJson(rig.Build), Is.EqualTo(before));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(TelekineticPart.Pistol)]
    [TestCase(TelekineticPart.Shotgun)]
    [TestCase(TelekineticPart.Sniper)]
    public void WeaponQualityUsesDistinctPixelArtWithSameBounds(TelekineticPart kind)
    {
        var owner = new GameObject("Weapon quality art fixture");
        try
        {
            var rig = CreateRig(owner);
            Assert.That(rig.Build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var weapon = rig.Build.Grant(kind);
            var icon = typeof(TelekineticRig).GetMethod("GetItemIcon", InstanceFields, null, new[] { typeof(TelekineticItem) }, null);
            Sprite gray = ((OrbitalRewardIconResolver.Icon)icon.Invoke(rig, new object[] { weapon })).Sprite;
            weapon.Level = 2;
            Sprite blue = ((OrbitalRewardIconResolver.Icon)icon.Invoke(rig, new object[] { weapon })).Sprite;
            weapon.Level = 3;
            Sprite purple = ((OrbitalRewardIconResolver.Icon)icon.Invoke(rig, new object[] { weapon })).Sprite;
            Assert.That(blue, Is.Not.SameAs(gray), "The icon must differ in its pixels, not just its frame or renderer tint");
            Assert.That(purple, Is.Not.SameAs(blue));
            Assert.That(blue.bounds.size, Is.EqualTo(gray.bounds.size));
            Assert.That(purple.bounds.size, Is.EqualTo(gray.bounds.size));
            Assert.That(((OrbitalRewardIconResolver.Icon)icon.Invoke(rig, new object[] { weapon })).Sprite, Is.SameAs(purple), "Visual variants must be cached");
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [Test]
    public void DirectedProjectileQualityEnhancesTrailWithoutMutatingSharedStyle()
    {
        var owner = new GameObject("Directed projectile quality fixture");
        try
        {
            var rig = CreateRig(owner);
            Assert.That(rig.Build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var gun = rig.Build.Grant(TelekineticPart.Pistol);
            Assert.That(rig.Build.Install(gun, Vector2Int.right), Is.True);
            var style = new OrbitalWeaponSettings.ProjectileStyle { TrailSeconds = .08f, TrailWidth = .05f, UseAuthoredTrailColors = true };
            rig.Pistol.Presentation = style;
            var capture = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields);
            var gray = capture.Invoke(rig, new object[] { gun });
            var profileField = gray.GetType().GetField("Profile", InstanceFields);
            var grayProfile = (OrbitalWeaponSettings)profileField.GetValue(gray);
            gun.Level = 2;
            var blue = capture.Invoke(rig, new object[] { gun });
            var blueProfile = (OrbitalWeaponSettings)profileField.GetValue(blue);
            Assert.That(blueProfile.Presentation, Is.Not.SameAs(style));
            Assert.That(blueProfile.Presentation.TrailSeconds, Is.GreaterThan(grayProfile.Presentation.TrailSeconds));
            Assert.That(blueProfile.Presentation.TrailWidth, Is.GreaterThan(grayProfile.Presentation.TrailWidth));
            Assert.That(blueProfile.Presentation.Color, Is.Not.EqualTo(grayProfile.Presentation.Color));
            Assert.That(blueProfile.Presentation.UseAuthoredTrailColors, Is.False);
            Assert.That(style.UseAuthoredTrailColors, Is.True);
            Assert.That(style.TrailSeconds, Is.EqualTo(.08f));
            Assert.That(style.TrailWidth, Is.EqualTo(.05f));
            Assert.That(blueProfile.Presentation.BodySize, Is.EqualTo(grayProfile.Presentation.BodySize));
            Assert.That(blueProfile.Presentation.VisualBodySize.magnitude, Is.GreaterThan(grayProfile.Presentation.BodySize.magnitude), "Quality changes the visible projectile without expanding its sweep");
            Assert.That(blueProfile.ProjectileVisualScale, Is.EqualTo(grayProfile.ProjectileVisualScale));

            OrbitalWeaponSettings.ProjectileStyle CurrentStyle() =>
                ((OrbitalWeaponSettings)profileField.GetValue(capture.Invoke(rig, new object[] { gun }))).Presentation;
            Assert.That(CurrentStyle(), Is.SameAs(blueProfile.Presentation));
            float oldSeconds = blueProfile.Presentation.TrailSeconds;
            style.TrailSeconds *= .5f;
            Assert.That(CurrentStyle().TrailSeconds, Is.EqualTo(oldSeconds * .5f).Within(.00001f));
            Assert.That(blueProfile.Presentation.TrailSeconds, Is.EqualTo(oldSeconds));
            gun.Level = 3;
            var final = CurrentStyle();
            Assert.That(final, Is.SameAs(CurrentStyle()));
            Assert.That(final.TrailSeconds, Is.InRange(style.TrailSeconds * 1.15f, style.TrailSeconds * 1.3f));
            Assert.That(final.TrailWidth, Is.InRange(style.TrailWidth * 1.25f, style.TrailWidth * 1.45f));
            Assert.That(final.VisualBodySize.magnitude, Is.GreaterThan(blueProfile.Presentation.VisualBodySize.magnitude));
            Assert.That(final.BodySize, Is.EqualTo(style.BodySize));
            var echo = blue.GetType().GetMethod("Repeat", InstanceFields).Invoke(blue, new object[] { .5f });
            Assert.That(echo.GetType().GetField("Quality", InstanceFields).GetValue(echo), Is.EqualTo(2),
                "Merging during an echo delay must not change the pitch of the original shot.");
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [Test]
    public void DirectedPistolQualityChangesActualParticlesAndRestoresReusedShot()
    {
        var owner = new GameObject("Pooled pistol art fixture");
        try
        {
            var rig = CreateRig(owner);
            Assert.That(rig.Build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
            var gun = rig.Build.Grant(TelekineticPart.Pistol);
            Assert.That(rig.Build.Install(gun, Vector2Int.right), Is.True);
            rig.Pistol = OrbitalPresentationConfig.Active.GetWeaponSettings(OrbitalModuleKind.Pistol);
            var capture = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields);
            var adapter = new ProductionOrbitalCombatAdapter(owner.transform, null);
            var pool = (IEnumerable)typeof(ProductionOrbitalCombatAdapter).GetField("projectiles", InstanceFields).GetValue(adapter);
            object Fire(int grade)
            {
                gun.Level = grade;
                var attack = capture.Invoke(rig, new object[] { gun });
                var profile = (OrbitalWeaponSettings)attack.GetType().GetField("Profile", InstanceFields).GetValue(attack);
                adapter.SpawnRigDirectionalProjectile(Vector2.zero, Vector2.right, profile, null, 0f, gun.Id, 0);
                return pool.Cast<object>().Single(shot => (bool)shot.GetType().GetField("Active").GetValue(shot));
            }
            var gray = Fire(1);
            var particles = (ParticleSystem[])gray.GetType().GetField("Particles").GetValue(gray);
            Assert.That(particles.Length, Is.GreaterThan(0), "The original pistol really uses particles");
            var originalColor = particles[0].main.startColor.Evaluate(.5f,.5f);
            float originalSize = particles[0].main.startSizeXMultiplier;
            var hitSize = (Vector2)gray.GetType().GetField("BodySize").GetValue(gray);
            adapter.DebugClearProjectiles();
            var purple = Fire(3);
            Assert.That(purple, Is.SameAs(gray));
            var changedColor = particles[0].main.startColor.Evaluate(.5f,.5f);
            Assert.That(changedColor.b, Is.GreaterThan(changedColor.g));
            Assert.That(changedColor.r, Is.GreaterThan(changedColor.g));
            Assert.That(particles[0].main.startSizeXMultiplier, Is.GreaterThan(originalSize));
            Assert.That((Vector2)purple.GetType().GetField("BodySize").GetValue(purple), Is.EqualTo(hitSize));
            adapter.DebugClearProjectiles();
            Assert.That(Fire(1), Is.SameAs(gray));
            Assert.That(particles[0].main.startColor.Evaluate(.5f,.5f), Is.EqualTo(originalColor));
            Assert.That(particles[0].main.startSizeXMultiplier, Is.EqualTo(originalSize));
            adapter.DebugClearProjectiles();
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(GameLanguage.Russian, "Дробовик", " за дробину", "В упор", "Отталкивание")]
    [TestCase(GameLanguage.English, "Shotgun", " per pellet", "Point blank", "Knockback")]
    public void FirstShotgunUsesSelectedLanguage(GameLanguage language, string name, string unit, string burst, string knockback)
    {
        typeof(LocalizationService).GetProperty("CurrentLanguage").SetValue(localization, language);
        var rig = CreateRig(localization.gameObject);
        var shotgun = rig.Build.Grant(TelekineticPart.Shotgun);
        var label = typeof(TelekineticRig).GetMethod("ItemName", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(label.Invoke(null, new object[] { shotgun, false }), Is.EqualTo(name));
        Assert.That(rig.Build.Install(shotgun, Vector2Int.right, 1), Is.True);
        var tooltip = (string)typeof(TelekineticRig).GetMethod("CompactEffect", InstanceFields).Invoke(rig, new object[] { shotgun });
        Assert.That(tooltip, Does.Contain(unit).And.Contain(burst).And.Contain(knockback));
    }

    [TestCase(TelekineticPart.Pistol)]
    [TestCase(TelekineticPart.Shotgun)]
    [TestCase(TelekineticPart.Sniper)]
    [TestCase(TelekineticPart.Saw)]
    public void LinkCountsDistinctWeaponsAndScalesAfterMerging(TelekineticPart kind)
    {
        var owner = new GameObject("LINK levels");
        try
        {
            var rig = CreateRig(owner);
            var build = rig.Build;
            var link = build.Grant(TelekineticPart.Link);
            var weapon = build.Grant(kind);
            var second = build.Grant(TelekineticPart.Pistol);
            Assert.That(build.Install(link, Vector2Int.right, 1), Is.True);
            Assert.That(build.Install(weapon, new Vector2Int(1, 1), kind == TelekineticPart.Saw ? 0 : 1), Is.True);
            string Tooltip(TelekineticItem item) => (string)typeof(TelekineticRig).GetMethod("CompactEffect", InstanceFields)
                .Invoke(rig, new object[] { item });
            Assert.That(rig.LinkedWeapons(link), Is.EqualTo(1));
            Assert.That(Tooltip(link), Does.Contain("1/2"));
            Assert.That(Tooltip(weapon), Does.Not.Contain("LINK"));
            Assert.That(build.Install(second, new Vector2Int(1, -1)), Is.True);
            for (int level = 1; level <= 3; level++)
            {
                if (level > 1)
                {
                    var duplicate = build.Grant(TelekineticPart.Link);
                    duplicate.Level = level - 1;
                    Assert.That(build.Merge(link, duplicate), Is.True);
                }
                Assert.That(rig.LinkedWeapons(link), Is.EqualTo(2));
                float expected = rig.BaseDamage(weapon) * (level + 1) / 4;
                Assert.That(Tooltip(weapon), Does.Contain($"LINK: до +{expected:0.##},"));
            }
            Assert.That(build.Stow(second), Is.True);
            Assert.That(Tooltip(weapon), Does.Not.Contain("LINK"));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [Test]
    public void MultipleSlowsAndImpulsesRespectCaps()
    {
        var owner = new GameObject("Effect caps");
        try
        {
            var rig = CreateRig(owner);
            var gun = rig.Build.Grant(TelekineticPart.Shotgun);
            Assert.That(rig.Build.Install(gun, Vector2Int.right, 1), Is.True);
            foreach (int side in new[] { -1, 1 })
            {
                var slow = rig.Build.Grant(TelekineticPart.Slow);
                var knock = rig.Build.Grant(TelekineticPart.Knock);
                slow.Level = knock.Level = 3;
                Assert.That(rig.Build.Install(slow, new Vector2Int(1, side)), Is.True);
                Assert.That(rig.Build.Install(knock, new Vector2Int(2, side)), Is.True);
            }
            var attack = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields).Invoke(rig, new object[] { gun });
            var impact = attack.GetType().GetField("Impact", InstanceFields).GetValue(attack);
            var profile = (OrbitalWeaponSettings)attack.GetType().GetField("Profile", InstanceFields).GetValue(attack);
            Assert.That(profile.Knockback, Is.EqualTo(5));
            Assert.That(impact.GetType().GetField("Slow", InstanceFields).GetValue(impact), Is.EqualTo(.1f));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [Test]
    public void DamageModulesStackOnlyOnDirectWeaponNeighbours()
    {
        var owner = new GameObject("Two DMG modules");
        try
        {
            var rig = CreateRig(owner);
            var pistol = rig.Build.Grant(TelekineticPart.Pistol);
            var side = rig.Build.Grant(TelekineticPart.DMG);
            var above = rig.Build.Grant(TelekineticPart.DMG);
            Assert.That(rig.Build.Install(pistol, Vector2Int.down), Is.True);
            Assert.That(rig.Build.Install(side, new Vector2Int(1, -1)), Is.True);
            Assert.That(rig.Build.Install(above, Vector2Int.up, 1), Is.True);
            Assert.That(TelekineticBuild.Adjacent(above, side), Is.True);
            Assert.That(TelekineticBuild.Adjacent(above, pistol), Is.False);

            void AssertDamage(float multiplier, int connectedModules)
            {
                float expected = rig.BaseDamage(pistol) * multiplier;
                var attack = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields).Invoke(rig, new object[] { pistol });
                float actual = (float)attack.GetType().GetField("Damage", InstanceFields).GetValue(attack);
                Assert.That(actual, Is.EqualTo(expected).Within(.001f));
                var tooltip = (string)typeof(TelekineticRig).GetMethod("CompactEffect", InstanceFields).Invoke(rig, new object[] { pistol });
                Assert.That(tooltip.Split('\n'), Does.Contain($"Урон: {expected:0.##}"));
                Assert.That(tooltip.Split('\n').Count(line => line == TelekineticBuild.LocalizedLabel(TelekineticPart.DMG) + " I"), Is.EqualTo(connectedModules));
            }

            AssertDamage(1.5f, 1);
            Assert.That(rig.Build.Move(above, new Vector2Int(-1, -1), 0), Is.True);
            AssertDamage(2f, 2);
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(TelekineticPart.Pistol)]
    [TestCase(TelekineticPart.Shotgun)]
    [TestCase(TelekineticPart.Sniper)]
    [TestCase(TelekineticPart.Saw)]
    public void NineModulesScaleAcrossThreeLevels(TelekineticPart kind)
    {
        var owner = new GameObject("Attack profile matrix");
        try
        {
            var rig = CreateRig(owner);
            var weapon = rig.Build.Grant(kind);
            Assert.That(rig.Build.Install(weapon, Vector2Int.right), Is.True);
            var settings = rig.Settings(weapon);
            var capture = typeof(TelekineticRig).GetMethod("CaptureAttack", InstanceFields);
            T Read<T>(object source, string name) => (T)source.GetType().GetField(name, InstanceFields).GetValue(source);
            float damage = rig.BaseDamage(weapon);
            float interval = kind == TelekineticPart.Saw ? settings.ContactHitInterval : settings.FireInterval;
            Vector2Int anchor = new(1, kind == TelekineticPart.Pistol ? 1 : 2);
            foreach (var part in new[] { TelekineticPart.DMG, TelekineticPart.FR, TelekineticPart.Pierce,
                         TelekineticPart.RIC, TelekineticPart.Splash, TelekineticPart.Chain, TelekineticPart.Slow,
                         TelekineticPart.Knock, TelekineticPart.Echo })
            {
                var module = rig.Build.Grant(part);
                Assert.That(rig.Build.Install(module, anchor), Is.True, rig.Build.Message);
                bool compatible = kind != TelekineticPart.Saw || part is not (TelekineticPart.Pierce or TelekineticPart.RIC);
                Assert.That(rig.LinkedWeapons(module), Is.EqualTo(compatible ? 1 : 0), part.ToString());
                for (int level = 1; level <= 3; level++)
                {
                    module.Level = level;
                    string context = $"{kind}, {part} {level}";
                    float strength = 1f + .5f * (level - 1);
                    float damageOrRate = level switch { 1 => 1.5f, 2 => 1.9f, _ => 2.6f };
                    var attack = capture.Invoke(rig, new object[] { weapon });
                    var profile = Read<OrbitalWeaponSettings>(attack, "Profile");
                    var impact = Read<object>(attack, "Impact");
                    void Check(float actual, float expected) =>
                        Assert.That(actual, Is.EqualTo(expected).Within(.001f), context);
                    switch (part)
                    {
                        case TelekineticPart.DMG:
                            Check(Read<float>(attack, "Damage"), damage * damageOrRate);
                            break;
                        case TelekineticPart.FR:
                            Check(Read<float>(attack, "AttacksPerSecond"), damageOrRate / interval);
                            break;
                        case TelekineticPart.Pierce:
                            Check(profile.BodyPierces, settings.BodyPierces + (compatible ? 2 * strength : 0));
                            break;
                        case TelekineticPart.RIC:
                            Check(Read<int>(attack, "Ricochets"), compatible ? 1 << (level - 1) : 0);
                            break;
                        case TelekineticPart.Splash:
                            Check(Read<float>(impact, "SplashDamage"), damage * .3f * strength);
                            break;
                        case TelekineticPart.Chain:
                            Check(Read<float>(impact, "ChainDamage"), damage * .65f * strength);
                            break;
                        case TelekineticPart.Slow:
                            Check(Read<float>(impact, "Slow"), 1f - .35f * strength);
                            Check(Read<float>(impact, "SlowSeconds"), 2f);
                            break;
                        case TelekineticPart.Knock:
                            Check(profile.Knockback, Mathf.Lerp(settings.Knockback, 5f, .5f * strength));
                            break;
                        case TelekineticPart.Echo:
                            Check(Read<List<float>>(attack, "EchoFractions").Single(), .5f * strength);
                            Check(rig.Modules.EchoDelay, 2f);
                            break;
                    }
                }
                Assert.That(rig.Build.Stow(module), Is.True);
            }
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(TelekineticPart.DMG)]
    [TestCase(TelekineticPart.FR)]
    [TestCase(TelekineticPart.Double)]
    [TestCase(TelekineticPart.RIC)]
    [TestCase(TelekineticPart.Pierce)]
    [TestCase(TelekineticPart.Splash)]
    [TestCase(TelekineticPart.Chain)]
    [TestCase(TelekineticPart.Crit)]
    [TestCase(TelekineticPart.Slow)]
    [TestCase(TelekineticPart.Shred)]
    [TestCase(TelekineticPart.Knock)]
    [TestCase(TelekineticPart.Echo)]
    public void InstalledModuleImmediatelyAffectsTooltipAndAttack(TelekineticPart kind)
    {
        var owner = new GameObject("Weapon tooltip fixture");
        try
        {
            const BindingFlags instance = InstanceFields;
            var rig = CreateRig(owner);
            var weapon = rig.Build.Grant(TelekineticPart.Pistol);
            var module = rig.Build.Grant(kind);
            module.Level = 3;
            Assert.That(rig.Build.Install(weapon, Vector2Int.right), Is.True);
            string Tooltip() => (string)typeof(TelekineticRig).GetMethod("CompactEffect", instance).Invoke(rig, new object[] { weapon });
            string baseline = Tooltip();
            Assert.That(rig.Build.Install(module, new Vector2Int(1, 1)), Is.True);
            string linked = Tooltip();
            Assert.That(linked, Is.Not.EqualTo(baseline));
            if (kind == TelekineticPart.DMG)
            {
                Assert.That(rig.DamageFactor(weapon), Is.EqualTo(2.6f).Within(.001f), "DMG III applies as soon as the module is connected");
                Assert.That(linked, Does.Contain($"Урон: {rig.BaseDamage(weapon) * 2.6f:0.##}"));
                var energy = rig.Build.Grant(TelekineticPart.Energy);
                Assert.That(rig.Build.Install(energy, new Vector2Int(2, 1)), Is.True);
                Assert.That(rig.DamageFactor(weapon), Is.EqualTo(4.2f).Within(.001f), "ENERGY I doubles the adjacent DMG bonus");
                Assert.That(Tooltip(), Does.Contain($"Урон: {rig.BaseDamage(weapon) * 4.2f:0.##}"));
                Assert.That(rig.Build.Stow(energy), Is.True);
            }

            var attack = typeof(TelekineticRig).GetMethod("CaptureAttack", instance).Invoke(rig, new object[] { weapon });
            T Read<T>(object value, string field) => (T)value.GetType().GetField(field, instance).GetValue(value);
            var profile = Read<OrbitalWeaponSettings>(attack, "Profile");
            var impact = Read<object>(attack, "Impact");
            string effect = kind switch
            {
                TelekineticPart.DMG or TelekineticPart.Crit => $"Урон: {Read<float>(attack, "Damage"):0.##}",
                TelekineticPart.FR => $"Скорость атаки: {Read<float>(attack, "AttacksPerSecond"):0.##}/с",
                TelekineticPart.Double => $"Залпов за атаку: {Read<int>(attack, "Volleys")}",
                TelekineticPart.RIC => $"Рикошеты: +{Read<int>(attack, "Ricochets")}",
                TelekineticPart.Pierce => $"Пробитие целей: {profile.BodyPierces}",
                TelekineticPart.Splash => $"Урон по области: {Read<float>(impact, "SplashDamage"):0.##}",
                TelekineticPart.Chain => $"Урон по цепи: {Read<float>(impact, "ChainDamage"):0.##}",
                TelekineticPart.Slow => $"Замедление: {1 - Read<float>(impact, "Slow"):P0}",
                TelekineticPart.Shred when profile.BypassShields => "Обход щитов",
                TelekineticPart.Knock => $"Отталкивание: {profile.Knockback:0.##}",
                TelekineticPart.Echo => $"Повторов: {Read<List<float>>(attack, "EchoFractions").Count}",
                _ => throw new InvalidOperationException($"Missing effect for {kind}")
            };
            Assert.That(linked, Does.Contain(effect), "Tooltip must describe the current attack");
            Assert.That(baseline, Does.Not.Contain(effect), "A module must change its own stat or add its effect");
            Assert.That(linked, Does.Not.Contain("КД").And.Not.Contain("заряд"));

            Assert.That(rig.Build.Move(module, Vector2Int.left, 2), Is.True);
            Assert.That((string)typeof(TelekineticRig).GetMethod("CompactEffect", instance)
                .Invoke(rig, new object[] { module }), Does.Contain("Неактивен"));
            Assert.That(Tooltip(), Is.EqualTo(baseline), "A module across the core no longer buffs this weapon");
            Assert.That(rig.DamageFactor(weapon), Is.EqualTo(1));
            Assert.That(rig.RateFactor(weapon), Is.EqualTo(1));
        }
        finally { Object.DestroyImmediate(owner); }
    }
}

public sealed class DirectedWeaponMergeTests
{
    private static TelekineticBuild Fresh()
    {
        var build = new TelekineticBuild();
        Assert.That(build.TrySetPermanentField(PermanentGridProgression.DefaultMask), Is.True);
        return build;
    }

    [Test]
    public void MergeIdenticalPistolsFromStockIntoFullBoard()
    {
        var build = Fresh();
        var keep = build.Grant(TelekineticPart.Pistol);
        Assert.That(build.Install(keep, Vector2Int.right), Is.True);
        var cells = new[] { Vector2Int.up, Vector2Int.left, Vector2Int.down,
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(-1, -1), new Vector2Int(1, -1) };
        foreach (var p in cells)
            Assert.That(build.Install(build.Grant(TelekineticPart.Pistol), p), Is.True);
        var spare = build.Grant(TelekineticPart.Pistol);
        int id = keep.Id;
        keep.ShotRemaining = .41f;
        Assert.That(build.Merge(keep, spare), Is.True);
        Assert.That(keep.Id, Is.EqualTo(id));
        Assert.That(keep.Level, Is.EqualTo(2));
        Assert.That(keep.Position, Is.EqualTo(Vector2Int.right));
        Assert.That(keep.ShotRemaining, Is.EqualTo(.41f));
        Assert.That(keep.CellCount, Is.EqualTo(1));
        Assert.That(build.Items.Count, Is.EqualTo(8));
        Assert.That(build.Reserve, Is.Empty);
        Assert.That(build.ValidateInventory(), Is.True);
    }

    [Test]
    public void MergeReservePairAndPreserveQualityWhenRestored()
    {
        var build = Fresh();
        var first = build.Grant(TelekineticPart.Shotgun);
        var second = build.Grant(TelekineticPart.Shotgun);
        Assert.That(build.Merge(first, second), Is.True);
        Assert.That(first.Level, Is.EqualTo(2));
        Assert.That(first.CellCount, Is.EqualTo(2));
        var third = build.Grant(TelekineticPart.Shotgun);
        var fourth = build.Grant(TelekineticPart.Shotgun);
        Assert.That(build.Merge(third, fourth), Is.True);
        Assert.That(build.Merge(first, third), Is.True);
        Assert.That(first.Level, Is.EqualTo(3));
        Assert.That(build.Reserve.Single(), Is.SameAs(first));
        var restored = JsonUtility.FromJson<TelekineticBuild>(JsonUtility.ToJson(build));
        Assert.That(restored.Reserve.Single().Id, Is.EqualTo(first.Id));
        Assert.That(restored.Reserve.Single().Level, Is.EqualTo(3));
        Assert.That(restored.ValidateInventory(), Is.True);
    }

    [Test]
    public void MergeCannotConsumeTheOnlyBridgeOrMismatchedItems()
    {
        var build = Fresh();
        var keep = build.Grant(TelekineticPart.Pistol);
        var bridge = build.Grant(TelekineticPart.Pistol);
        var branch = build.Grant(TelekineticPart.FR);
        Assert.That(build.Install(keep, Vector2Int.down), Is.True);
        Assert.That(build.Install(bridge, Vector2Int.right), Is.True);
        Assert.That(build.Install(branch, new Vector2Int(1, 1)), Is.True);
        var shotgun = build.Grant(TelekineticPart.Shotgun);
        string before = JsonUtility.ToJson(build);
        Assert.That(build.Merge(keep, bridge), Is.False);
        Assert.That(build.Merge(keep, shotgun), Is.False);
        Assert.That(build.Merge(keep, keep), Is.False);
        Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before));
        var spare = build.Grant(TelekineticPart.Pistol);
        Assert.That(build.Merge(keep, spare), Is.True);
        before = JsonUtility.ToJson(build);
        Assert.That(build.Merge(keep, bridge), Is.False);
        Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before));
        Assert.That(build.ValidateInventory(), Is.True);
    }
}

public sealed class TelekineticProductionTests
{
    [Test]
    public void WholeItemDropsAndMergesPreserveBranchesAndIdentity()
    {
        var build = new TelekineticBuild { AvailableRadius = 2 };
        var support = build.Grant(TelekineticPart.FR);
        var gun = build.Grant(TelekineticPart.Pistol);
        var spare = build.Grant(TelekineticPart.FR);
        var peer = build.Grant(TelekineticPart.FR);
        var bar = build.Grant(TelekineticPart.DMG);
        gun.ShotRemaining = .41f;
        gun.AimSteps = 3;
        Assert.That(build.Install(support, Vector2Int.right), Is.True);
        Assert.That(build.Install(gun, Vector2Int.right * 2), Is.True);
        Assert.That(build.Install(peer, Vector2Int.up), Is.True);
        var before = JsonUtility.ToJson(build);
        Assert.That(build.Stow(support), Is.False);
        Assert.That(build.Merge(peer, support), Is.False);
        Assert.That(build.Drop(bar, Vector2Int.right, 1, 0), Is.False, "Cannot displace two items");
        Assert.That(build.Drop(gun, Vector2Int.left * 2, 1, 5), Is.False);
        Assert.That(build.Drop(support, Vector2Int.left, 1, 0), Is.False);
        Assert.That(build.Disconnected, Does.Contain(gun.Position));
        Assert.That(build.CanMove(gun, Vector2Int.up, 0), Is.True);
        Assert.That(JsonUtility.ToJson(build), Is.EqualTo(before));
        Assert.That(build.Drop(spare, Vector2Int.right, 0, 0), Is.True);
        Assert.That(build.At(Vector2Int.right), Is.SameAs(spare));
        Assert.That(build.Reserve, Does.Contain(support));
        Assert.That(build.Move(gun, Vector2Int.up), Is.True);
        Assert.That(build.At(Vector2Int.right * 2), Is.SameAs(peer));
        Assert.That(build.Merge(spare, support), Is.True);
        Assert.That(spare.Level, Is.EqualTo(2));
        Assert.That(build.Merge(spare, peer), Is.False);
        Assert.That(build.Merge(peer, build.Grant(TelekineticPart.FR)), Is.True);
        Assert.That(build.Merge(spare, peer), Is.True);
        Assert.That(spare.Level, Is.EqualTo(3));
        Assert.That(build.At(Vector2Int.right), Is.SameAs(spare));
        Assert.That(gun.ShotRemaining, Is.EqualTo(.41f));
        Assert.That(gun.AimSteps, Is.EqualTo(3));
        Assert.That(build.ValidateInventory(), Is.True);
        Assert.That(build.Reserve.Single(), Is.SameAs(bar));
        Assert.Throws<ArgumentOutOfRangeException>(() => build.Grant((TelekineticPart)99));
        Assert.That(build.Place((TelekineticPart)99, Vector2Int.down), Is.False);
        build.AvailableRadius = 1;
        Assert.That(build.ValidateInventory(), Is.False);
    }

    [Test] public void WholeItemSwapPreservesValidLayoutAndRejectsInvalidPairs()
    {
        var build=new TelekineticBuild { AvailableRadius=2 };
        Assert.That(build.Place(TelekineticPart.Shotgun,new Vector2Int(0,1)),Is.True);
        Assert.That(build.Place(TelekineticPart.Pistol,new Vector2Int(1,0)),Is.True);
        Assert.That(build.Place(TelekineticPart.Frame,new Vector2Int(1,1)),Is.True);
        var shotgun=build.Items[0]; var pistol=build.Items[1];
        shotgun.Remaining=.37f; string before=JsonUtility.ToJson(build);
        Assert.That(build.TrySwap(shotgun,pistol),Is.False,"Whole bar collides with frame");
        Assert.That(JsonUtility.ToJson(build),Is.EqualTo(before),"Rejected swap is atomic");
        Assert.That(build.Place(TelekineticPart.Sniper,new Vector2Int(-1,0),2),Is.True);
        int count=build.Items.Count; var ids=build.Items.Select(i=>i.Id).ToArray();
        Assert.That(build.TrySwap(pistol,build.Items.Last()),Is.True);
        for (int i=0;i<20;i++)
        {
            var a=build.Items[i%count];
            var b=build.Items[(i+1)%count];
            bool valid=build.CanSwap(a,b);
            Assert.That(build.TrySwap(a,b),Is.EqualTo(valid));
            Assert.That(build.Validate(),Is.True);
        }
        Assert.That(build.Items.Select(i=>i.Id),Is.EqualTo(ids)); Assert.That(build.Items.Count,Is.EqualTo(count));
        Assert.That(shotgun.Remaining,Is.EqualTo(.37f));
        var noPair=new TelekineticBuild(); noPair.Place(TelekineticPart.Pistol,Vector2Int.right);
        before=JsonUtility.ToJson(noPair); Assert.That(noPair.TrySwap(noPair.Items[0],noPair.Items[0]),Is.False);
        Assert.That(JsonUtility.ToJson(noPair),Is.EqualTo(before));
    }
    [Test] public void ReserveIdentityFootprintsMergeAndSerializationSurviveRestore()
    {
        var build=new TelekineticBuild { AvailableRadius=2 };
        var first=build.Grant(TelekineticPart.FR); var second=build.Grant(TelekineticPart.FR);
        Assert.That(build.Install(first,Vector2Int.right),Is.True);
        Assert.That(build.Install(second,Vector2Int.up),Is.True);
        Assert.That(build.Merge(first,second),Is.True); Assert.That(first.Level,Is.EqualTo(2));
        Assert.That(build.Stow(first),Is.True);
        var clone=JsonUtility.FromJson<TelekineticBuild>(JsonUtility.ToJson(build));
        Assert.That(clone.Reserve.Single().Kind,Is.EqualTo(TelekineticPart.FR));
        Assert.That(clone.Reserve.Single().Id,Is.EqualTo(first.Id)); Assert.That(clone.Reserve.Single().Level,Is.EqualTo(2));
        Assert.That(clone.Expand(),Is.True); Assert.That(clone.AvailableRadius,Is.EqualTo(3));
        Assert.That(clone.Install(clone.Reserve.Single(),Vector2Int.right),Is.True);
        Assert.That(clone.Grant(TelekineticPart.Energy).Id,Is.GreaterThan(first.Id));
        var bar=clone.Grant(TelekineticPart.DMG);
        Assert.That(clone.Install(bar,new Vector2Int(3,3)),Is.False,"Entire footprint must fit");
        Assert.That(clone.Reserve.Contains(bar),Is.True); Assert.That(clone.Validate(),Is.True);
        var state=OrbitalRunState.CreateDefault(42);
        state.EnableSegmentedOrbit(); state.UnlockedSegmentedLevels=3;
        state.Modules[0].DamageLevel=2;
        state.EnableTelekineticRig();
        Assert.That(state.Telekinetic.AvailableRadius,Is.EqualTo(4),"Previously opened space must survive migration");
        Assert.That(state.Telekinetic.Items.Single(c=>c.IsWeapon).Level,Is.EqualTo(3));
        Assert.That(state.Modules[0].DamageLevel,Is.EqualTo(2),"Keep original run data as a rollback source");
        Assert.That(AssetDatabase.GetDependencies(TelekineticProductionAuthoring.PrefabPath,true).Any(path=>path.StartsWith("Assets/_Project/Dev/",StringComparison.Ordinal)),Is.False,"Rig prefab must carry only production dependencies");
    }
    [Test] public void RetiredFrameReturnsDetachedPartsToReserve()
    {
        var state = OrbitalRunState.CreateDefault(42);
        state.EnableTelekineticRig();
        var build = state.Telekinetic;
        Assert.That(build.Reserve.Any(item => item.Kind == TelekineticPart.Frame), Is.False);
        Assert.That(OrbitalRewardProvider.GetRigPart((OrbitalRewardKind)28), Is.Null);

        build.Grant(TelekineticPart.Frame);
        Assert.That(build.Place(TelekineticPart.Frame, Vector2Int.right), Is.True);
        var module = build.Grant(TelekineticPart.FR);
        module.Level = 2;
        Assert.That(build.Install(module, new Vector2Int(2, 0)), Is.True);
        var gun = build.Items.Single(item => item.IsWeapon);

        state.EnableTelekineticRig();
        Assert.That(build.Items, Is.EquivalentTo(new[] { gun }));
        Assert.That(build.Reserve, Is.EquivalentTo(new[] { module }));
        Assert.That(module.Level, Is.EqualTo(2));
        Assert.That(build.ValidateInventory(), Is.True);
        int revision = state.Revision;
        state.EnableTelekineticRig();
        Assert.That(state.Revision, Is.EqualTo(revision));
    }

    [Test] public void OldSniperFootprintsKeepValidPlacementsAndStowConflicts()
    {
        var state = OrbitalRunState.CreateDefault(42);
        state.EnableTelekineticRig();
        var build = state.Telekinetic;
        var blocked = build.Grant(TelekineticPart.Sniper);
        var branch = build.Grant(TelekineticPart.FR);
        var stays = build.Grant(TelekineticPart.Sniper);
        Assert.That(build.Install(blocked, Vector2Int.left), Is.True);
        Assert.That(build.Install(branch, new Vector2Int(-2, 0)), Is.True);
        Assert.That(build.Install(stays, Vector2Int.right), Is.True);

        // With the old one-cell shape this facing didn't overlap the core.
        blocked.QuarterTurns = 1;
        blocked.Level = 2;
        state.Version = 5;
        state.MigrateRetiredModules();

        Assert.That(build.ValidateInventory(), Is.True);
        Assert.That(build.Reserve, Is.EquivalentTo(new[] { blocked, branch }));
        Assert.That(blocked.Level, Is.EqualTo(2));
        Assert.That(build.At(new Vector2Int(1, 1)), Is.SameAs(stays));
    }

    [UnityTearDown] public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        PlayerPrefs.EndSandbox();
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/MainMenu.unity");
    }
    [UnityTest, Timeout(90000)] public IEnumerator BunkerRewardControlsAnomaliesAndReturn()
    {
        PlayerPrefs.BeginSandbox(false);
        PlayerPrefs.SetInt(BunkerIntroController.ViewedPreferenceKey,1);
        PlayerPrefs.SetInt(TutorialController.CompletionKey,1);
        BunkerDebugTools.SetGameView1600();
        EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainBuild/StartScreen.unity");
        yield return new EnterPlayMode();
        // Captured closures must be created after the domain reload, as in Phase7SmokeTests.
        yield return ExerciseProductionRig();
    }
    private static IEnumerator ExerciseProductionRig()
    {
        Object.FindFirstObjectByType<StartScreenController>().Begin();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName &&
            Object.FindFirstObjectByType<BunkerRunStarter>()!=null && !SceneTransitionOverlay.IsTransitioning);
        RunSelectionManager.Instance.SelectCharacter(AssetDatabase.LoadAssetAtPath<CharacterData>("Assets/_Project/Data/Characters/01_Gera.asset"));
        var starter=Object.FindFirstObjectByType<BunkerRunStarter>(); starter.StartRun(starter.transform);
        float loadDeadline=Time.realtimeSinceStartup+30;
        while (!(SceneManager.GetActiveScene().name=="MVP" &&
            Object.FindFirstObjectByType<CharacterSpawner>() is { SpawnedPlayer:not null, Station:{IsInitialized:true} } &&
            ProductionSceneComposition.Active is { IsReady:true } && !SceneTransitionOverlay.IsTransitioning) && Time.realtimeSinceStartup<loadDeadline) yield return null;
        var spawner=Object.FindFirstObjectByType<CharacterSpawner>();
        Assert.That(spawner,Is.Not.Null,$"Player spawner after transition: scene={SceneManager.GetActiveScene().name}, transition={SceneTransitionOverlay.IsTransitioning}");
        var station=spawner.Station;
        Assert.That(station,Is.Not.Null,"Spawner must finish station binding");
        yield return CoreTestSupport.SelectInitialRouteNode();
        Debug.Log($"[RigSmoke] scene={SceneManager.GetActiveScene().name}; spawner={spawner}; station={station}; rig={station?.Rig}; initialized={station?.IsInitialized}");
        var rig=station.Rig;
        Assert.That(rig,Is.Not.Null); Assert.That(station.Rings,Is.Empty); Assert.That(station.Modules,Is.Empty,"Legacy combat has no live modules");
        var startingWeapon=rig.Build.Items.First(c=>c.IsWeapon);
        Debug.Log($"[RigSmoke] model ready; starting weapon={startingWeapon.Kind}");
        var metaKey=(string)typeof(MetaProgressionManager).GetMethod("GetOrbitalModuleLevelKey",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{OrbitalModuleKind.Pistol});
        PlayerPrefs.SetInt(metaKey,3);
        var captured=typeof(TelekineticRig).GetMethod("CaptureAttack",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(rig,new object[]{startingWeapon});
        float capturedDamage=(float)captured.GetType().GetField("Damage",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(captured);
        Assert.That(capturedDamage,Is.EqualTo(rig.Pistol.Damage*station.GetModuleMetaDamageMultiplier(OrbitalModuleKind.Pistol)).Within(.001f),"Purchased weapon progression must survive rig transfer");
        Assert.That(station.PresentationExtents.x,Is.GreaterThan(1));
        Assert.That(station.SlowFieldRadius,Is.GreaterThan(1));
        spawner.SpawnedPlayer.GetComponent<PlayerHealth>().DebugInvulnerable=true;
        Object.FindFirstObjectByType<EnemySpawner>().StopSpawning();
        Assert.That(rig.Place(TelekineticPart.Pistol,Vector2Int.left),Is.False,"No editing during live combat");
        foreach (var kind in new[]{OrbitalRewardKind.DamageLink,OrbitalRewardKind.FireRateLink})
        {
            int total=rig.Build.Items.Count+rig.Build.Reserve.Count;
            Assert.That(UpgradeManager.Instance.DebugForceOrbitalReward(kind),Is.True);
            Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0),Is.True);
            yield return CoreTestSupport.Await(()=>rig.Editing);
            Assert.That(Time.timeScale,Is.Zero); Assert.That(rig.Build.Items.Count+rig.Build.Reserve.Count,Is.EqualTo(total+1));
            var part=OrbitalRewardProvider.GetRigPart(kind).Value;
            bool placed=false;
            for (int y=-2;y<=2 && !placed;y++) for(int x=-2;x<=2 && !placed;x++)
            {
                if (part==TelekineticPart.FR && !TelekineticBuild.Adjacent(new Vector2Int(x,y),startingWeapon.Cell(0))) continue;
                placed=rig.Place(part,new Vector2Int(x,y));
            }
            Assert.That(placed,Is.True); station.Interaction.CloseConstructor();
            yield return CoreTestSupport.Await(()=>!UpgradeManager.Instance.IsChoosingUpgrade && Time.timeScale>0);
        }
        station.enabled=false; MoveNeutral(station);
        rig.ResetAnomaly(); rig.AutoRotate=false;
        float angle=rig.Angle; rig.AdvanceRotation(.2f,true,false);
        Assert.That(Mathf.DeltaAngle(angle,rig.Angle),Is.EqualTo(18).Within(.01));
        angle=rig.Angle; rig.AdvanceRotation(.2f,false,true);
        Assert.That(Mathf.DeltaAngle(angle,rig.Angle),Is.EqualTo(-18).Within(.01));
        rig.AutoRotate=true; angle=rig.Angle; rig.AdvanceRotation(.5f,false,false);
        Assert.That(Mathf.DeltaAngle(angle,rig.Angle),Is.EqualTo(6).Within(.01));
        station.State.RotationEnergy=0; angle=rig.Angle; rig.AdvanceRotation(.2f,true,false);
        Assert.That(rig.Angle,Is.EqualTo(angle));
        var weapon=rig.Build.Items.First(c=>c.IsWeapon); var dmg=rig.Build.Items.First(c=>c.Kind==TelekineticPart.DMG);
        Assert.That(TelekineticBuild.Adjacent(dmg,weapon),Is.True);
        Assert.That(rig.DamageFactor(weapon),Is.GreaterThan(1),"Adjacent DMG applies without a timer");
        var shift=station.GetComponent<OrbitalCenterShift>();
        if (Application.isFocused)
            typeof(OrbitalCenterShift).GetMethod("AdvancePointer",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(shift,
                new object[]{true,true,false,(Vector2)station.Owner.Transform.position+Vector2.right*2,.2f});
        else
        {
            Assert.That(shift.CanControl,Is.False,"Unfocused application must reject live pointer input");
            typeof(OrbitalCenterShift).GetMethod("Advance",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(shift,
                new object[]{Vector2.right,true,.2f});
            Debug.Log("[RigSmoke] Editor lacks OS input focus: centre transform checked through its existing runtime driver; physical pointer input is unconfirmed.");
        }
        Assert.That(shift.Offset.x,Is.GreaterThan(0)); shift.ResetOffset();
        station.BulletTime.Tick(true,.1f);
        station.InputOwner.TickBulletTime(true,station.BulletTime,.1f);
        Assert.That(Time.timeScale,Is.LessThan(1),"Existing production time owner must apply Bullet Time");
        Assert.That(station.BulletTime.IsActive,Is.True); station.DebugBulletTimeHeld=false; station.BulletTime.Release(); station.InputOwner.ReleaseBulletTime(); station.enabled=false;
        var zones=Object.FindObjectsByType<LocalAnomalyZone>(FindObjectsSortMode.None);
        foreach (var type in new[]{LocalAnomalyType.Stasis,LocalAnomalyType.Berserk,LocalAnomalyType.Glitch,LocalAnomalyType.Gravity,LocalAnomalyType.ExplosiveZone})
        {
            var controller=LevelAnomalyController.Instance;
            var zone=zones.FirstOrDefault(z=>z.AnomalyType==type && z.FocusArea!=null &&
                ReferenceEquals(controller.FindOrbitZone(z.FocusArea.bounds.center),z));
            if (zone==null)
            {
                // Exploration may provide only a special Gravity event. Keep it untouched and
                // admit an ordinary authored zone through the existing production registry.
                MoveNeutral(station);
                var data=AssetDatabase.LoadAssetAtPath<LocalAnomalyData>($"Assets/_Project/Data/Anomalies/LocalAnomaly_{type}.asset");
                zone=controller.SpawnSiteZone(data,station.Owner.Transform.position,Vector2.one*(type==LocalAnomalyType.Glitch?6:2));
                Assert.That(zone,Is.Not.Null);
            }
            MovePlayer(station,zone.FocusArea.bounds.center);
            rig.Tick(0,false,false,true); Assert.That(rig.ActiveAnomaly,Is.EqualTo(type));
            if(type==LocalAnomalyType.Stasis || type==LocalAnomalyType.Berserk)
            {
                station.State.RotationEnergy=100;
                angle=rig.Angle; rig.AdvanceRotation(.2f,true,false);
                Assert.That(Mathf.DeltaAngle(angle,rig.Angle),Is.EqualTo(type==LocalAnomalyType.Stasis?9:18).Within(.01f));
                Assert.That(rig.RotationEnergy,Is.EqualTo(type==LocalAnomalyType.Berserk?91.25f:95).Within(.01f));
            }
            if(type==LocalAnomalyType.Gravity)
            {
                rig.Tick(.7f,false,false,true);
                Assert.That(Vector2.Distance(rig.DistortCenter(Vector2.right),Vector2.right),Is.GreaterThan(.1f));
            }
            if(type==LocalAnomalyType.Glitch)
            {
                rig.AutoRotate=false;
                var cells=rig.Build.Items.Select(item=>item.Position).ToArray();
                rig.Tick(7.1f,false,false,true); Assert.That(rig.GlitchWarning,Is.True);
                Assert.That(station.Interaction.OpenConstructor(), Is.True);
                rig.Tick(1, false, false, false);
                station.Interaction.CloseConstructor();
                Assert.That(rig.GlitchWarning, Is.True, "Tab must not restart the countdown");
                rig.Tick(1,false,false,true); Assert.That(rig.Build.Validate(),Is.True);
                Assert.That(rig.GlitchWarning, Is.False);
                Assert.That(rig.Build.Items.Select(item=>item.Position),Is.EqualTo(cells));
                string duringPulse = JsonUtility.ToJson(rig.Build);
                Assert.That(station.Interaction.OpenConstructor(), Is.True);
                station.Interaction.CloseConstructor();
                Assert.That(JsonUtility.ToJson(rig.Build), Is.EqualTo(duringPulse));
            }
            if(type==LocalAnomalyType.ExplosiveZone)
            {
                Assert.That(rig.Suppressed,Is.True); Assert.That(rig.DamageFactor(weapon),Is.EqualTo(1));
                Assert.That(station.Interaction.OpenConstructor(), Is.True);
                var effect = typeof(TelekineticRig).GetMethod("CompactEffect", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That((string)effect.Invoke(rig, new object[] { dmg }), Does.Contain("Отключён"));
                Assert.That((string)effect.Invoke(rig, new object[] { weapon }), Does.Contain("подавлены"));
                station.Interaction.CloseConstructor();
                int shots=rig.ShotsFired; weapon.ShotRemaining=0; rig.Tick(.02f,false,false,true);
                Assert.That(rig.ShotsFired,Is.GreaterThan(shots),"Suppression preserves base shooting");
                for(int frame=0;frame<8;frame++) yield return null;
                ScreenCapture.CaptureScreenshot(TelekineticProductionAuthoring.Output+"/suppression.png"); yield return null;
            }
            rig.ResetAnomaly(); Assert.That(rig.ActiveAnomaly,Is.Null); Assert.That(rig.Build.Validate(),Is.True);
        }
        MoveNeutral(station); station.enabled=true;
        Assert.That(UpgradeManager.Instance.DebugForceOrbitalReward(OrbitalRewardKind.RigExpansion),Is.True);
        Assert.That(UpgradeManager.Instance.DebugSelectCurrentChoice(0),Is.True);
        yield return CoreTestSupport.Await(()=>rig.Editing);
        Assert.That(rig.Build.AvailableRadius,Is.EqualTo(3));
        station.Interaction.CloseConstructor();
        yield return CoreTestSupport.Await(()=>!UpgradeManager.Instance.IsChoosingUpgrade && Time.timeScale>0);
        station.enabled=false; rig.ResetAnomaly();
        float rateBeforeRestore = rig.RateFactor(weapon);
        Assert.That(rateBeforeRestore,Is.GreaterThan(1));
        var savedBuild=rig.Build;
        Assert.That(station.SimulateSectorRestore(),Is.True);
        rig=station.Rig;
        Assert.That(rig.Build,Is.SameAs(savedBuild));
        Assert.That(rig.RateFactor(weapon),Is.EqualTo(rateBeforeRestore).Within(.001f),"FR follows the restored layout immediately");
        Assert.That(station.Rings,Is.Empty); Assert.That(station.Modules,Is.Empty);
        Assert.That(station.Interaction.OpenConstructor(),Is.True);
        ScreenCapture.CaptureScreenshot(TelekineticProductionAuthoring.Output+"/constructor.png"); yield return null;
        station.Interaction.CloseConstructor();
        yield return null;
        ScreenCapture.CaptureScreenshot(TelekineticProductionAuthoring.Output+"/combat.png"); yield return null;
        RunEndService.Instance.ReturnToBunker();
        yield return CoreTestSupport.Await(()=>SceneManager.GetActiveScene().name==RunEndService.BunkerSceneName && !SceneTransitionOverlay.IsTransitioning);
        Assert.That(Object.FindObjectsByType<TelekineticRig>(FindObjectsSortMode.None),Is.Empty);
    }
    private static void MovePlayer(OrbitalStationRuntime station,Vector2 point)
    {
        var player=station.Owner.Transform; player.position=point;
        if(player.TryGetComponent<Rigidbody2D>(out var body)){body.position=point;body.linearVelocity=Vector2.zero;}
        Physics2D.SyncTransforms();
    }
    private static void MoveNeutral(OrbitalStationRuntime station)
    {
        var bounds=GameplayAreaService.Instance.PlayableArea.bounds;
        for(int y=1;y<20;y++)for(int x=1;x<20;x++)
        {
            var point=new Vector2(Mathf.Lerp(bounds.min.x,bounds.max.x,x/20f),Mathf.Lerp(bounds.min.y,bounds.max.y,y/20f));
            if(LevelAnomalyController.Instance.FindOrbitZone(point)==null){MovePlayer(station,point);return;}
        }
        Assert.Fail("Fixture requires a neutral point");
    }
}
#endif
