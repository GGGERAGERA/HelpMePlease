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
            bool planned = plannedTracks.Contains(i);
            if (Metro && planned) continue;
            Paint(mesh, points, planned ? State.Planned : state);
        }
        // Keep the selected route and its next choices continuous through crossings.
        if (Metro)
            foreach (int i in plannedTracks) PaintMetro(mesh, tracks[i].points, State.Planned);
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
        Color32 signal = state switch
        {
            State.Open => new Color32(98, 182, 180, 255),
            State.Travelled => new Color32(75, 141, 139, 255),
            State.Selected => SurfaceRoutePresentation.Signal,
            State.Planned => new Color32(211, 157, 83, 255),
            State.Ahead => new Color32(77, 111, 137, 255),
            _ => new Color32(53, 74, 92, 255)
        };
        float width = state switch
        {
            State.Selected => 7f,
            State.Open or State.Planned => 5f,
            State.Travelled => 4f,
            _ => 3f
        };
        for (int i = 1; i < points.Length; i++)
            Segment(mesh, points[i - 1], points[i], width, signal);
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
