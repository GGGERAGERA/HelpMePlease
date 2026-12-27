using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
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
            if (!UsesWeaponQuality(item)) return icon;
            var graded = WeaponQualityArt.Get(icon.Sprite, item.Level);
            return new OrbitalRewardIconResolver.Icon(graded,
                graded == icon.Sprite ? QualityColor(item.Level) : Color.white, graded != icon.Sprite);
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

    // Pixel palette variants are runtime presentation assets, not replacements of the artist's
    // source files. Cache one sprite per source and quality; preserve its original pixel footprint.
    internal static class WeaponQualityArt
    {
        private static readonly Dictionary<(Sprite source, int level), Sprite> variants = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            foreach (var sprite in variants.Values)
                if (sprite != null)
                {
                    if (Application.isPlaying) { Object.Destroy(sprite.texture); Object.Destroy(sprite); }
                    else { Object.DestroyImmediate(sprite.texture); Object.DestroyImmediate(sprite); }
                }
            variants.Clear();
        }

        internal static Color Energy(int level) => level switch
        {
            2 => new Color(.22f, .60f, 1f),
            >= 3 => new Color(.91f, .28f, 1f),
            _ => new Color(.72f, .84f, .89f)
        };

        // Preserve transparency and contrast. Re-map colored power cells and barrel accents,
        // then anodize neutral metal midtones at higher tiers without painting black outlines.
        internal static Color32 Recolor(Color32 pixel, int level)
        {
            if (pixel.a == 0) return pixel;
            Color color = pixel;
            Color.RGBToHSV(color, out _, out float saturation, out float value);
            if (value < .09f) return pixel;
            float hue = level >= 3 ? .82f : .59f;
            float targetSaturation = level >= 3 ? .78f : level == 2 ? .72f : .10f;
            Color graded = Color.HSVToRGB(hue, targetSaturation * Mathf.Lerp(1f, .48f, Mathf.InverseLerp(.75f,1f,value)),
                Mathf.Clamp01(value * (level >= 3 ? 1.12f : level == 2 ? 1.06f : .93f)));
            float mix = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.19f,.42f,saturation));
            if (level > 1 && value > .26f && value < .86f)
                mix = Mathf.Max(mix, level >= 3 ? .24f : .12f);
            Color32 result = Color.Lerp(color, graded, mix);
            result.a = pixel.a;
            return result;
        }

        internal static Sprite Get(Sprite source, int level)
        {
            if (source == null) return source;
            level = Mathf.Clamp(level, 1, 3);
            var key = (source, level);
            if (variants.TryGetValue(key, out var cached) && cached != null) return cached;
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null && !source.texture.isReadable) return source;

            Rect rect = source.textureRect;
            int width = Mathf.RoundToInt(source.rect.width), height = Mathf.RoundToInt(source.rect.height);
            int cropWidth = Mathf.RoundToInt(rect.width), cropHeight = Mathf.RoundToInt(rect.height);
            if (width <= 0 || height <= 0 || cropWidth <= 0 || cropHeight <= 0) return source;
            var pixels = new Color32[width * height];
            var crop = new Texture2D(cropWidth, cropHeight, TextureFormat.RGBA32, false);
            var active = RenderTexture.active;
            RenderTexture rt = null;
            try
            {
                if (source.texture.isReadable)
                    crop.SetPixels(source.texture.GetPixels(Mathf.RoundToInt(rect.x), Mathf.RoundToInt(rect.y), cropWidth, cropHeight));
                else
                {
                    rt = RenderTexture.GetTemporary(cropWidth, cropHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(source.texture, rt, rect.size / new Vector2(source.texture.width, source.texture.height),
                        rect.position / new Vector2(source.texture.width, source.texture.height));
                    RenderTexture.active = rt;
                    crop.ReadPixels(new Rect(0,0,cropWidth,cropHeight),0,0,false);
                }
                var sourcePixels = crop.GetPixels32();
                int ox = Mathf.RoundToInt(source.textureRectOffset.x), oy = Mathf.RoundToInt(source.textureRectOffset.y);
                for (int y = 0; y < cropHeight; y++)
                for (int x = 0; x < cropWidth; x++)
                    if (x + ox >= 0 && x + ox < width && y + oy >= 0 && y + oy < height)
                        pixels[(y + oy) * width + x + ox] = Recolor(sourcePixels[y * cropWidth + x], level);
            }
            finally
            {
                RenderTexture.active = active;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
                if (Application.isPlaying) Object.Destroy(crop); else Object.DestroyImmediate(crop);
            }
            var texture = new Texture2D(width,height,TextureFormat.RGBA32,false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                name = source.name + " quality " + level };
            texture.SetPixels32(pixels);
            texture.Apply(false,false);
            var variant = Sprite.Create(texture, new Rect(0,0,width,height), source.pivot / source.rect.size,
                source.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            variant.name = texture.name;
            variants[key] = variant;
            return variant;
        }
    }
}
