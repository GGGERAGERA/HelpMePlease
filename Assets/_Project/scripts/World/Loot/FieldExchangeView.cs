using Subject42.Combat.Telekinetic;
using UnityEngine;

internal sealed class FieldExchangeView
{
    internal enum Action { None, Previous, Next, Accept, Back }
    private static readonly Color Ink = new Color32(12, 21, 33, 255);
    private static readonly Color Slate = new Color32(34, 52, 69, 255);
    private static readonly Color Muted = new Color32(180, 203, 222, 255);
    private static readonly Color Mint = FieldExchange.Accent;
    private readonly PixelEffectMesh sign;
    private GUIStyle label;
    private float unavailableUntil;
    private static string Text(string key) => LocalizationService.Instance.Get("exchange." + key);

    internal FieldExchangeView(Transform owner)
    {
        // Use the combat pixel grid for the two-way arrows. No texture, font or shader asset.
        var order = owner.gameObject.AddComponent<SpriteRenderer>();
        order.sortingLayerName = "Midground";
        order.sortingOrder = 8;
        sign = new PixelEffectMesh(owner);
        sign.Begin(order);
        int x = Mathf.RoundToInt(owner.position.x * PixelEffectMesh.Ppu);
        int y = Mathf.RoundToInt(owner.position.y * PixelEffectMesh.Ppu);
        for (int i = -10; i <= 10; i++)
        for (int j = -8; j <= 8; j++)
        {
            int u = j > 0 ? i : -i;
            int v = Mathf.Abs(j);
            bool arrow = (v == 3 && u >= -6 && u <= 6) ||
                (u >= 4 && u <= 6 && Mathf.Abs(v - 3) == 6 - u);
            bool border = Mathf.Abs(i) == 10 || v == 8;
            sign.Cell(x + i, y + j, 0, arrow ? Color.white : border ? Mint : Ink);
        }
        sign.End();
    }

    internal void Dispose() => sign.Dispose();
    internal void ShowUnavailable() => unavailableUntil = Time.unscaledTime + 3f;

    internal void DrawPrompt()
    {
        bool empty = Time.unscaledTime < unavailableUntil;
        float width = Mathf.Min(Screen.width - 16, empty ? 630 : 284);
        var rect = new Rect((Screen.width - width) / 2f, Screen.height * .73f, width, 42);
        Fill(rect, Ink);
        Label(rect, Text(empty ? "missing" : "prompt"), 19, Mint);
    }

    internal Action Draw(TelekineticRig rig, TelekineticBuild.ExchangeOffer offer, int index)
    {
        Matrix4x4 old = GUI.matrix;
        int depth = GUI.depth;
        try
        {
            GUI.depth = -100;
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, .025f, .06f, .64f));
            float scale = Mathf.Min(1.25f, Screen.width / 790f, Screen.height / 500f);
            var origin = new Vector3(Screen.width * .5f - 365 * scale, Screen.height * .5f - 207 * scale, 0);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, new Vector3(scale, scale, 1));
            Fill(new Rect(-1, -1, 732, 416), Slate);
            Fill(new Rect(0, 0, 730, 414), Ink);
            Fill(new Rect(0, 0, 730, 4), Mint);
            Label(new Rect(0, 15, 730, 40), Text("title"), 26, Color.white);
            Label(new Rect(0, 56, 730, 25), Text("hint"), 17, Muted);
            Card(rig, 34, Text("give"), offer.Choices[index].Kind, Muted);
            Card(rig, 416, Text("take"), offer.Receive, Mint);
            Fill(new Rect(344, 186, 36, 5), Mint);
            for (int i = 0; i < 4; i++) Fill(new Rect(376-i*4, 185-i*4, 5, 7+i*8), Mint);
            Action result = Action.None;
            if (offer.Choices.Count > 1)
            {
                if (Button(new Rect(44, 153, 44, 52), "<", false)) result = Action.Previous;
                if (Button(new Rect(260, 153, 44, 52), ">", false)) result = Action.Next;
                Label(new Rect(34, 255, 280, 24), $"{index+1} / {offer.Choices.Count}", 15, Muted);
            }
            Label(new Rect(0, 290, 730, 30), Text("merge"), 17, Muted);
            if (Button(new Rect(34, 333, 280, 55), Text("cancel"), false)) result = Action.Back;
            if (Button(new Rect(416, 333, 280, 55), Text("accept"), true)) result = Action.Accept;
            return result;
        }
        finally { GUI.matrix = old; GUI.depth = depth; }
    }

    private void Card(TelekineticRig rig, float x, string caption, TelekineticPart item, Color color)
    {
        Fill(new Rect(x, 100, 280, 180), Slate);
        Label(new Rect(x, 110, 280, 24), caption, 16, color);
        rig.DrawIcon(new Rect(x+92, 146, 96, 66), item);
        Label(new Rect(x+6, 220, 268, 35), TelekineticBuild.LocalizedLabel(item).ToUpperInvariant() + " I", 20, Color.white);
    }

    private bool Button(Rect rect, string title, bool primary)
    {
        bool hover = rect.Contains(Event.current.mousePosition);
        Fill(rect, primary ? (hover ? Color.white : Mint) : hover ? new Color32(61, 88, 106, 255) : Slate);
        Label(rect, title, 19, primary ? Ink : Color.white);
        return GUI.Button(rect, GUIContent.none, GUIStyle.none);
    }

    private void Label(Rect rect, string text, int size, Color color)
    {
        label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset() };
        label.fontSize = size;
        label.normal.textColor = color;
        label.clipping = TextClipping.Clip;
        label.fontSize = Mathf.Min(size, Mathf.FloorToInt(size * rect.width / Mathf.Max(1f, label.CalcSize(new GUIContent(text)).x)));
        GUI.Label(rect, text, label);
    }

    private static void Fill(Rect rect, Color color)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = old;
    }
}
