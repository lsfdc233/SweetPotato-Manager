// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;

namespace SweetPotatoModule;

internal readonly record struct Particle(Vector3 Position, uint Color, float Light, BrushKind Brush, int Seed);

internal static class Geometry
{
    internal static Vector3[] Sample(Figure figure)
    {
        var points = new List<Vector3>();
        var nodes = figure.Nodes;
        if (figure.Shape == Form.Point) return [nodes[0]];
        if (figure.Shape == Form.Stroke)
        {
            points.Add(nodes[0]);
            var step = figure.Density[0] * (figure.Brush == BrushKind.Beads ? .65f : 1.8f);
            float carry = 1;
            for (int k = 1; k < nodes.Count && points.Count < 4096; k++)
            {
                float length = Vector3.Distance(nodes[k - 1], nodes[k]) * step;
                for (; carry <= length && points.Count < 4096; carry++)
                    points.Add(Vector3.Lerp(nodes[k - 1], nodes[k], carry / length));
                carry -= length;
            }
            if (points[^1] != nodes[^1]) points.Add(nodes[^1]);
            return points.ToArray();
        }
        int face = 0;
        foreach (var (o, u, v) in figure.Faces())
        {
            float density = figure.Density[face++];
            int nx = Math.Clamp((int)MathF.Round(u.Length() * density), 1, 48);
            int ny = Math.Clamp((int)MathF.Round(v.Length() * density), 1, 48);
            for (int y = 0; y <= ny; y++)
                for (int x = 0; x <= nx; x++)
                    points.Add(o + u * (x / (float)nx) + v * (y / (float)ny));
        }
        return points.ToArray();
    }

    public static uint Blend(uint a, uint b, float t)
    {
        uint Channel(int shift) => (uint)MathF.Round(((a >> shift) & 255) * (1 - t) + ((b >> shift) & 255) * t);
        return Channel(16) << 16 | Channel(8) << 8 | Channel(0);
    }
}

internal sealed class Animation
{
    private sealed record Trail(Figure Style, float Start, Vector3[] Dots, float[] At);
    private sealed record Morph(Figure A, Figure B, Vector3[] From, Vector3[] To, bool Appears, bool Vanishes);
    private readonly List<Trail> _trails = [];
    private readonly List<List<Morph>> _steps = [];
    public float LiftTime { get; }
    public float Duration { get; }

    public Animation(Scene scene)
    {
        int budget = 1_500_000;
        void Reserve(int count)
        {
            budget -= count;
            if (budget < 0) throw new InvalidOperationException("粒子过多，请降低面密度或缩短动画。");
        }
        float start = 0;
        foreach (var line in scene.Rise)
        {
            var dots = Geometry.Sample(line);
            Reserve(dots.Length);
            float[] at = new float[dots.Length];
            for (int i = 1; i < at.Length; i++) at[i] = at[i - 1] + Vector3.Distance(dots[i], dots[i - 1]);
            float scale = line.Duration / Math.Max(.0001f, at[^1]);
            for (int i = 0; i < at.Length; i++) at[i] = start + at[i] * scale;
            _trails.Add(new(line, start, dots, at));
            start += line.Duration;
        }
        LiftTime = start;
        Duration = Math.Max(start + (scene.Frames.Count > 1 ? scene.Frames.Count - 1 : scene.Frames[0].Count > 0 ? 1 : 0),
            _trails.Count == 0 ? 0 : _trails.Max(l => l.Start + l.Style.Duration + l.Style.Hold));
        for (int i = 0; i < Math.Max(1, scene.Frames.Count - 1); i++)
        {
            var aFrame = scene.Frames[i];
            var bFrame = scene.Frames[Math.Min(i + 1, scene.Frames.Count - 1)];
            var boundaries = aFrame.Concat(bFrame).GroupBy(f => f.TrackId).ToDictionary(
                group => group.Key, group => group.SelectMany(f => new[] { f.Begin, f.End }).Distinct().Order().ToArray());
            var before = Align(aFrame, boundaries);
            var after = Align(bFrame, boundaries);
            List<Morph> step = [];
            _steps.Add(step);
            foreach (var id in before.Keys.Union(after.Keys))
            {
                var a = before.GetValueOrDefault(id) ?? after[id];
                var b = after.GetValueOrDefault(id) ?? before[id];
                var first = Geometry.Sample(a);
                var last = Geometry.Sample(b);
                Reserve(Math.Max(first.Length, last.Length));
                // Growing a shape starts on the actual old geometry, not its bounding-box center.
                if (a.Shape < b.Shape) first = last.Select(a.Closest).ToArray();
                else if (a.Shape > b.Shape) last = first.Select(b.Closest).ToArray();
                step.Add(new(a, b, first, last, !before.ContainsKey(id), !after.ContainsKey(id)));
            }
        }
    }

    // Only cut temporary geometry for interpolation. Never mutate a neighbouring board.
    private static Dictionary<(Guid, float), Figure> Align(List<Figure> frame, Dictionary<Guid, float[]> boundaries)
    {
        var result = new Dictionary<(Guid, float), Figure>();
        foreach (var original in frame)
        {
            var f = original;
            if (f.Shape == Form.Stroke)
                foreach (float boundary in boundaries[f.TrackId])
                {
                    if (boundary <= f.Begin || boundary >= f.End) continue;
                    if (ReferenceEquals(f, original)) f = original.Copy();
                    var tail = f.CutAt((boundary - f.Begin) / (f.End - f.Begin));
                    f.End = tail.Begin = boundary;
                    result[(f.TrackId, f.Begin)] = f;
                    f = tail;
                }
            result[(f.TrackId, f.Begin)] = f;
        }
        return result;
    }

    public IEnumerable<Particle> Sample(float seconds)
    {
        foreach (var trail in _trails)
        {
            var f = trail.Style;
            if (seconds < trail.Start || seconds > trail.Start + f.Duration + f.Hold) continue;
            for (int i = 0; i < trail.Dots.Length && trail.At[i] <= seconds; i++)
            {
                float age = seconds - trail.At[i];
                if (age <= f.Hold)
                    yield return new(trail.Dots[i], f.Color, f.Light * (1 - .86f * age / Math.Max(.001f, f.Hold)), f.Brush, i);
            }
            float t = (seconds - trail.Start) / f.Duration;
            if (t <= 1) yield return new(f.At(t).Point, f.Color, f.Light * 1.7f, BrushKind.Beads, 0);
        }
        if (seconds < LiftTime) yield break;
        float clock = seconds - LiftTime;
        int frame = Math.Min((int)clock, _steps.Count - 1);
        float mix = Math.Clamp(clock - frame, 0, 1);
        foreach (var m in _steps[frame])
        {
            float light = (m.A.Light * (1 - mix) + m.B.Light * mix) * (m.Appears ? mix : m.Vanishes ? 1 - mix : 1);
            if (light <= 0) continue;
            uint color = Geometry.Blend(m.A.Color, m.B.Color, mix);
            int count = Math.Max(m.From.Length, m.To.Length);
            for (int j = 0; j < count; j++)
            {
                var p = Vector3.Lerp(m.From[j * m.From.Length / count], m.To[j * m.To.Length / count], mix);
                yield return new(p, color, light, mix < .5f ? m.A.Brush : m.B.Brush, j);
            }
        }
    }
}
