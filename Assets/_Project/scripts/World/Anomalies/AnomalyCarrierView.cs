using UnityEngine;
using Object = UnityEngine.Object;

// World-space pixel boundary and a single identifying rune. No canvas or physics footprint.
internal sealed class AnomalyCarrierView
{
    private const int RingSide = 161, Center = RingSide / 2, Edge = Center - 3;
    private readonly SpriteRenderer ring, badge;
    private readonly Texture2D texture;
    private readonly Color tint;
    private readonly Transform root;

    internal AnomalyCarrierView(AnomalyCarrier.Field kind, Vector2 position)
    {
        tint = kind switch
        {
            AnomalyCarrier.Field.Stasis => new Color32(95, 205, 255, 255),
            AnomalyCarrier.Field.Berserk => new Color32(255, 101, 57, 255),
            _ => new Color32(223, 134, 255, 255)
        };
        root = new GameObject("Mobile field " + kind).transform;
        texture = Paint(kind);
        ring = Add("Boundary", new Rect(0, 0, RingSide, RingSide), Edge / AnomalyCarrier.Radius, "Midground", 12);
        badge = Add("Emitter", new Rect(0, RingSide, 15, 15), 26, "Foreground", 25);
        badge.transform.localPosition = Vector3.up * 1.14f;
        Draw(position, 0);
    }

    private SpriteRenderer Add(string name, Rect rect, float pixelsPerUnit, string layer, int order)
    {
        var renderer = new GameObject(name).AddComponent<SpriteRenderer>();
        renderer.transform.SetParent(root, false);
        renderer.sprite = Sprite.Create(texture, rect, Vector2.one * .5f, pixelsPerUnit, 0, SpriteMeshType.FullRect);
        renderer.sortingLayerName = layer;
        renderer.sortingOrder = order;
        return renderer;
    }

    private Texture2D Paint(AnomalyCarrier.Field kind)
    {
        const int height = RingSide + 15;
        var pixels = new Color32[RingSide * height];
        Color32 ink = new(7, 16, 25, 235);
        // Pixel-snapped dashes with a dark rim, leaving the entire centre transparent.
        for (int pass = 0; pass <= 1; pass++)
        for (int dash = 0; dash < 32; dash++)
        for (int step = 0; step <= 16; step++)
        {
            float angle = (dash + (step - 8) * .035f) * (Mathf.PI * 2f / 32);
            int x = Center + Mathf.RoundToInt(Mathf.Cos(angle) * Edge);
            int y = Center + Mathf.RoundToInt(Mathf.Sin(angle) * Edge);
            for (int i = -1 + pass; i <= 2 - pass; i++)
            for (int j = -1 + pass; j <= 2 - pass; j++)
                pixels[(y + j) * RingSide + x + i] = pass == 0 ? ink : Color.white;
        }

        // Pause bars / rising chevrons / crossed barrel, readable without colour.
        for (int x = -7; x <= 7; x++)
        for (int y = -7; y <= 7; y++)
        {
            int a = Mathf.Abs(x), b = Mathf.Abs(y);
            if (a + b > 10) continue;
            bool glyph = kind switch
            {
                AnomalyCarrier.Field.Stasis => (a == 1 || a == 2) && b <= 3,
                AnomalyCarrier.Field.Berserk => a <= 3 && (y + a == 3 || y + a == 2 || y + a == 0 || y + a == -1),
                _ => a <= 3 && b <= 3 && Mathf.Abs(a - b) <= 1
            };
            bool outline = a == 6 || b == 6 || a + b == 9;
            pixels[(RingSide + 7 + y) * RingSide + 7 + x] = glyph ? Color.white :
                outline && a <= 6 && b <= 6 ? tint : (Color)ink;
        }

        var atlas = new Texture2D(RingSide, height, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        atlas.SetPixels32(pixels);
        atlas.Apply(false, true);
        return atlas;
    }

    internal void Draw(Vector2 position, float warmup)
    {
        root.position = position;
        var color = tint;
        color.a = Mathf.Lerp(.25f, .84f, warmup);
        ring.color = color;
    }

    internal void Dispose()
    {
        if (root != null) root.gameObject.SetActive(false);
        if (ring != null) Object.Destroy(ring.sprite);
        if (badge != null) Object.Destroy(badge.sprite);
        if (texture != null) Object.Destroy(texture);
        if (root != null) Object.Destroy(root.gameObject);
    }
}
