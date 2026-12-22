using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using static Subject42UITheme;

/// <summary>Survey lines and tentative branches in the same coordinates as the fog.</summary>
[RequireComponent(typeof(CanvasRenderer))]
internal sealed class SurfaceRouteRoads : MaskableGraphic
{
    internal enum State { Open, Travelled, Missed, Ahead, Uncharted, Planned, Selected }

    private readonly List<(Vector2[] points, State state)> tracks = new();
    private readonly HashSet<int> plannedTracks = new();
    private int selectedTrack = -1;
    internal bool Metro { get; set; }

    internal void Clear()
    {
        tracks.Clear();
        plannedTracks.Clear();
        selectedTrack = -1;
    }

    internal int Add(Vector2 from, Vector2 to, State state, List<(Vector2 from, Vector2 to)> survey = null)
    {
        var points = new[]
        {
            from,
            from + Vector2.right * 83f,
            to - Vector2.right * 83f,
            to
        };
        tracks.Add((points, state));
        if (survey != null)
            for (int i = 1; i < points.Length; i++) survey.Add((points[i - 1], points[i]));
        return tracks.Count - 1;
    }

    internal void Select(int index, IReadOnlyList<int> branches)
    {
        selectedTrack = index;
        plannedTracks.Clear();
        if (branches != null)
            foreach (int branch in branches) plannedTracks.Add(branch);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        for (int i = 0; i < tracks.Count; i++)
        {
            if (i == selectedTrack) continue;
            var (points, state) = tracks[i];
            Paint(mesh, points, plannedTracks.Contains(i) ? State.Planned : state);
        }
        if (selectedTrack >= 0) Paint(mesh, tracks[selectedTrack].points, State.Selected);
    }

    private void Paint(VertexHelper mesh, Vector2[] points, State state)
    {
        if (Metro)
        {
            PaintMetro(mesh, points, state);
            return;
        }
        bool highlighted = state == State.Selected;
        Color soil = state switch
        {
            State.Selected => SurfaceRoutePresentation.Signal,
            State.Open => SecondaryText,
            State.Travelled => Color.Lerp(Border, Green, .55f),
            State.Ahead => Border,
            State.Uncharted => Color.Lerp(Surface, Border, .6f),
            State.Planned => Color.Lerp(Border, Amber, .5f),
            _ => Color.Lerp(Surface, Border, .35f)
        };
        bool dashed = state is State.Ahead or State.Missed or State.Planned or State.Uncharted;
        for (int i = 1; i < points.Length; i++) Segment(mesh, points[i - 1], points[i], highlighted ? 21f : 15f, Background);
        for (int i = 1; i < points.Length; i++)
        {
            var a = points[i - 1];
            var b = points[i];
            if (!dashed)
            {
                Segment(mesh, a, b, highlighted ? 11f : 8f, soil);
                continue;
            }
            Vector2 tangent = (b - a).normalized;
            float distance = Vector2.Distance(a, b);
            for (int step = 0; step < distance; step += 23)
                Segment(mesh, a + tangent * step, a + tangent * Mathf.Min(step + 13, distance), 7f, soil);
        }
    }

    private static void PaintMetro(VertexHelper mesh, Vector2[] points, State state)
    {
        Color signal = state switch
        {
            State.Open => new Color32(80, 238, 224, 255),
            State.Travelled => new Color32(60, 180, 163, 255),
            State.Selected => SurfaceRoutePresentation.Signal,
            State.Planned => new Color32(254, 182, 91, 255),
            State.Ahead => new Color32(85, 140, 171, 255),
            _ => new Color32(44, 71, 96, 255)
        };
        bool bright = state is State.Open or State.Selected or State.Planned or State.Travelled;
        float width = state == State.Selected ? 11f : bright ? 7f : 4f;
        var glow = signal;
        glow.a = .12f;
        if (bright)
        {
            Stroke(width + 27f, glow);
            Stroke(width + 14f, glow);
        }
        Stroke(width + 5f, new Color32(5, 15, 26, 255));
        Stroke(width, signal);
        if (bright) Stroke(width * .32f, Color.Lerp(signal, Color.white, .62f));

        void Stroke(float size, Color tint)
        {
            for (int i = 1; i < points.Length; i++)
                Segment(mesh, points[i - 1], points[i], size, tint);
        }
    }

    private static void Segment(VertexHelper mesh, Vector2 from, Vector2 to, float width, Color color)
    {
        Vector2 tangent = (to - from).normalized;
        Vector2 normal = new Vector2(-tangent.y, tangent.x) * (width * .5f);
        // Keep the joins filled at steep turns.
        from -= tangent * width * .2f;
        to += tangent * width * .2f;
        int vertex = mesh.currentVertCount;
        mesh.AddVert(from - normal, color, Vector2.zero);
        mesh.AddVert(from + normal, color, Vector2.zero);
        mesh.AddVert(to + normal, color, Vector2.zero);
        mesh.AddVert(to - normal, color, Vector2.zero);
        mesh.AddTriangle(vertex, vertex + 1, vertex + 2);
        mesh.AddTriangle(vertex, vertex + 2, vertex + 3);
    }
}
