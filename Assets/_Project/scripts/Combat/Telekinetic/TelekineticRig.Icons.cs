using UnityEngine;
using Subject42.Combat.OrbitalStation;

namespace Subject42.Combat.Telekinetic
{
    public sealed partial class TelekineticRig
    {
        public static bool WeaponKind(TelekineticPart kind) => kind>=TelekineticPart.Pistol && kind<=TelekineticPart.Saw || kind==TelekineticPart.Sniper;
        public static Color FrameTint(TelekineticPart kind) => WeaponKind(kind)?new Color(.28f,.92f,1,1):new Color(.4f,.43f,.48f,.62f);
        internal static Color ItemFrameTint(TelekineticBuild build, TelekineticItem item) =>
            (build.HasPermanentField || item.Level > 1) && item.Kind is TelekineticPart.Pistol or TelekineticPart.Shotgun or TelekineticPart.Sniper
                ? QualityColor(item.Level) : FrameTint(item.Kind);
        public static Color PlateTint(TelekineticPart kind) => WeaponKind(kind)?new Color(.045f,.19f,.25f,.96f):new Color(.12f,.13f,.16f,.32f);
        private Sprite PartSprite(TelekineticPart kind) => kind switch
        {
            TelekineticPart.DMG=>SegmentedModulePresentation.Icon(SegmentedLinkKind.Damage),
            TelekineticPart.FR=>OrbitalPresentationConfig.Active.ShootingRateRewardIcon,
            TelekineticPart.Double=>SegmentedModulePresentation.Icon(SegmentedLinkKind.ExtraShot),
            TelekineticPart.RIC=>SegmentedModulePresentation.Icon(SegmentedLinkKind.Ricochet), _=>ItemIcons[(int)kind]
        };
        private void ApplyIcon(SpriteRenderer renderer,TelekineticPart kind)
        {
            var icon = GetItemIcon(kind);
            renderer.sprite=icon.Sprite; renderer.sharedMaterial=SpriteMaterial; renderer.color=icon.ImageTint;
            var texture=new MaterialPropertyBlock(); texture.SetTexture("_MainTex",renderer.sprite.texture);
            renderer.SetPropertyBlock(texture);
        }
        internal OrbitalRewardIconResolver.Icon GetItemIcon(TelekineticPart kind) =>
            new(PartSprite(kind), kind == TelekineticPart.FR ? Color.white : PartColor(kind), WeaponKind(kind));

        internal static Color QualityColor(int level) => level switch
        {
            2 => new Color32(94, 177, 255, 255),
            >= 3 => new Color32(197, 137, 255, 255),
            _ => new Color32(179, 190, 196, 255)
        };

        internal OrbitalRewardIconResolver.Icon GetItemIcon(TelekineticItem item)
        {
            var icon = GetItemIcon(item.Kind);
            if (!UsesWeaponQuality(item) || item.Level < 2) return icon;
            return new OrbitalRewardIconResolver.Icon(icon.Sprite,
                Color.Lerp(icon.ImageTint, QualityColor(item.Level), item.Level >= 3 ? .30f : .18f));
        }

        private void DrawIcon(Rect rect, TelekineticPart kind) => DrawIcon(rect, GetItemIcon(kind));
        private void DrawIcon(Rect rect, TelekineticItem item) => DrawIcon(rect, GetItemIcon(item));
        private static void DrawIcon(Rect rect, OrbitalRewardIconResolver.Icon icon)
        {
            Vector2 size = icon.Sprite.textureRect.size;
            size *= Mathf.Min(rect.width / size.x, rect.height / size.y);
            DrawSprite(new Rect(rect.center - size * .5f, size), icon.Sprite, icon.ImageTint);
        }

        private static void DrawSprite(Rect rect, Sprite sprite, Color tint)
        {
            var texture = sprite.texture;
            Rect uv = sprite.textureRect;
            var old = GUI.color;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(rect, texture, new Rect(uv.x / texture.width, uv.y / texture.height,
                uv.width / texture.width, uv.height / texture.height));
            GUI.color = old;
        }
    }
}
