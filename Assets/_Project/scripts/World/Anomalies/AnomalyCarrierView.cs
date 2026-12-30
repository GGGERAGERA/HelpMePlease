using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

// One filled, world-space aura. Only its opacity changes, never the gameplay radius.
internal sealed class AnomalyCarrierView
{
    private const int Side = 217, Center = Side / 2;
    private const float Edge = Center - 2.5f; // Radius ends between texels, even on the axes.
    private readonly SpriteRenderer aura, badge;
    private readonly Texture2D texture;
    private readonly Color tint;
    private readonly Transform root;
    private readonly Material material;
    private readonly Sprite recipient;
    private readonly List<SpriteRenderer> markers = new();

    internal AnomalyCarrierView(AnomalyCarrier.Field kind, Vector2 position)
    {
        tint = kind == AnomalyCarrier.Field.Haste
            ? new Color32(255, 154, 52, 255) : new Color32(65, 225, 238, 255);
        material = AnomalyPowerVisuals.CreateMaterial("Carrier signal");
        root = new GameObject("Mobile field " + kind).transform;
        texture = Paint(kind);
        aura = Add("Aura", new Rect(0, 0, Side, Side), Edge / AnomalyCarrier.Radius, "Midground", 12);
        badge = Add("Emitter", new Rect(0, Side, 15, 15), 26, "Foreground", 25);
        badge.transform.localPosition = Vector3.up * 1.3f;
        recipient = Sprite.Create(texture, new Rect(16, Side, 11, 11), Vector2.one * .5f,
            42f, 0, SpriteMeshType.FullRect);
        Draw(position, 0);
    }

    private SpriteRenderer Add(string name, Rect rect, float pixelsPerUnit, string layer, int order)
    {
        var renderer = new GameObject(name).AddComponent<SpriteRenderer>();
        renderer.transform.SetParent(root, false);
        renderer.sprite = Sprite.Create(texture, rect, Vector2.one * .5f, pixelsPerUnit, 0, SpriteMeshType.FullRect);
        if (material != null) renderer.sharedMaterial = material;
        renderer.sortingLayerName = layer;
        renderer.sortingOrder = order;
        return renderer;
    }

    private Texture2D Paint(AnomalyCarrier.Field kind)
    {
        const int height = Side + 15;
        var pixels = new Color32[Side * height];
        Color32 ink = new(7, 16, 25, 235);
        // A single radial gradient, increasingly saturated near the gameplay boundary.
        // Generate once in the badge atlas so the emblems keep their pixel sampling.
        for (int y = -Center; y <= Center; y++)
        for (int x = -Center; x <= Center; x++)
        {
            float r2 = (x * x + y * y) / (Edge * Edge);
            if (r2 > 1f) continue;
            float r4 = r2 * r2;
            float r8 = r4 * r4;
            float opacity = .075f + .12f * r2 + .21f * r8 + .34f * r8 * r8;
            pixels[(Center + y) * Side + Center + x] = new Color32(255, 255, 255,
                (byte)Mathf.RoundToInt(opacity * 255f));
        }

        // A framed emblem for the source, a smaller unframed copy for each affected ally.
        bool Glyph(int x, int y)
        {
            int a = Mathf.Abs(x);
            return kind == AnomalyCarrier.Field.Haste
                ? a <= 3 && (y + a == 3 || y + a == 2 || y + a == 0 || y + a == -1)
                : y >= -3 && y <= 3 && a <= Mathf.Min(3, y + 3) &&
                  (a == 3 || y == 3 || y == -3 + a || y == -2 + a);
        }
        for (int x = -7; x <= 7; x++)
        for (int y = -7; y <= 7; y++)
        {
            int a = Mathf.Abs(x), b = Mathf.Abs(y);
            if (a + b > 10) continue;
            bool outline = a == 6 || b == 6 || a + b == 9;
            pixels[(Side + 7 + y) * Side + 7 + x] = Glyph(x,y) ? Color.white :
                outline && a <= 6 && b <= 6 ? tint : (Color)ink;
            if (a > 4 || b > 4) continue;
            if (Glyph(x,y))
                pixels[(Side + 5 + y) * Side + 21 + x] = tint;
            else if (Glyph(x+1,y) || Glyph(x-1,y) || Glyph(x,y+1) || Glyph(x,y-1))
                pixels[(Side + 5 + y) * Side + 21 + x] = ink;
        }

        var atlas = new Texture2D(Side, height, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        atlas.SetPixels32(pixels);
        atlas.Apply(false, true);
        return atlas;
    }

    internal void Draw(Vector2 position, float warmup)
    {
        root.position = position;
        var color = tint;
        float pulse = .87f + .08f * Mathf.Sin(Time.time * Mathf.PI);
        color.a = Mathf.Lerp(.25f, pulse, warmup);
        aura.color = color;
    }

    internal void ShowRecipients(AnomalyCarrier field)
    {
        int count = 0;
        if (field.Active)
        {
            var enemies = EnemyHealth.GetActiveEnumerator();
            while (enemies.MoveNext())
            {
                var enemy = enemies.Current;
                if (!field.Affects(enemy)) continue;
                if (count == markers.Count)
                {
                    var mark = new GameObject("Aura bonus").AddComponent<SpriteRenderer>();
                    mark.transform.SetParent(root, false);
                    mark.sprite = recipient;
                    if (material != null) mark.sharedMaterial = material;
                    mark.sortingLayerName = "Foreground";
                    mark.sortingOrder = 24;
                    markers.Add(mark);
                }
                var marker = markers[count++];
                marker.transform.position = enemy.transform.position + Vector3.up * 1.19f;
                marker.enabled = true;
            }
        }
        for (int i = count; i < markers.Count; i++) markers[i].enabled = false;
    }

    internal void Dispose()
    {
        if (root != null) root.gameObject.SetActive(false);
        if (aura != null) Object.Destroy(aura.sprite);
        if (badge != null) Object.Destroy(badge.sprite);
        if (recipient != null) Object.Destroy(recipient);
        if (material != null) Object.Destroy(material);
        if (texture != null) Object.Destroy(texture);
        if (root != null) Object.Destroy(root.gameObject);
    }
}
