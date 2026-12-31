// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SweetPotatoModule;

internal enum Form { Point, Stroke, Plane, Box }
internal enum BrushKind { Dust, Sparks, Beads }
internal enum WorkPlane { XY, XZ, YZ }

internal sealed class Figure
{
    public Guid Id { get; set; } = Guid.NewGuid();
    // Subranges keep a stroke identifiable even when only one board is split.
    public Guid? Track { get; set; }
    public float Begin { get; set; }
    public float End { get; set; } = 1;
    [JsonIgnore] public Guid TrackId => Track ?? Id;
    public Form Shape { get; set; } = Form.Stroke;
    public BrushKind Brush { get; set; }
    public uint Color { get; set; } = 0xffb454;
    public float Light { get; set; } = 1;
    public float Duration { get; set; } = 1;
    public float Hold { get; set; } = .6f;
    public List<Vector3> Nodes { get; set; } = [];
    public float[] Density { get; set; } = [3, 3, 3, 3, 3, 3];

    public Figure Copy()
    {
        var copy = (Figure)MemberwiseClone();
        copy.Nodes = [.. Nodes];
        copy.Density = [.. Density];
        return copy;
    }

    public void Move(Vector3 offset)
    {
        for (int i = 0; i < Nodes.Count; i++) Nodes[i] += offset;
    }

    // Faces are parallelograms. Three edges from the origin describe the entire solid.
    public IEnumerable<(Vector3 Origin, Vector3 U, Vector3 V)> Faces()
    {
        var o = Nodes[0];
        var a = Nodes[1] - o;
        var b = Nodes[2] - o;
        yield return (o, a, b);
        if (Shape != Form.Box) yield break;
        var c = Nodes[3] - o;
        yield return (o + c, a, b);
        yield return (o, a, c);
        yield return (o + b, a, c);
        yield return (o, b, c);
        yield return (o + a, b, c);
    }

    public void ConvertTo(Form target)
    {
        if (Shape == target) return;
        var a = Nodes[0];
        var b = Shape == Form.Point ? a + Vector3.UnitX * 3 : Shape == Form.Stroke ? Nodes[^1] : Nodes[1];
        if (Vector3.DistanceSquared(a, b) < .0001f) b = a + Vector3.UnitX * 3;
        var axis = Vector3.Normalize(b - a);
        var perp = MathF.Abs(axis.Y) < .95f ? Vector3.UnitY : Vector3.UnitX;
        var c = Shape >= Form.Plane ? Nodes[2] : a + 3 * Vector3.Normalize(perp - axis * Vector3.Dot(perp, axis));
        var normal = Vector3.Cross(axis, c - a);
        if (normal.LengthSquared() < .0001f) normal = Vector3.UnitZ;
        Nodes = target switch
        {
            Form.Point => [a],
            Form.Stroke => [a, b],
            Form.Plane => [a, b, c],
            _ => [a, b, c, a + Vector3.Normalize(normal) * 3]
        };
        Shape = target;
    }

    public (Vector3 Point, int Edge) At(float fraction)
    {
        if (Nodes.Count == 1) return (Nodes[0], 0);
        var total = 0f;
        for (int i = 1; i < Nodes.Count; i++) total += Vector3.Distance(Nodes[i - 1], Nodes[i]);
        var left = total * Math.Clamp(fraction, 0, 1);
        for (int i = 1; i < Nodes.Count; i++)
        {
            float length = Vector3.Distance(Nodes[i - 1], Nodes[i]);
            if (left <= length && length > 0) return (Vector3.Lerp(Nodes[i - 1], Nodes[i], left / length), i);
            left -= length;
        }
        return (Nodes[^1], Nodes.Count - 1);
    }

    public Figure CutAt(float ratio)
    {
        var right = Copy();
        right.Id = Guid.NewGuid();
        right.Track = TrackId;
        var (point, edge) = At(ratio);
        right.Nodes = [point, .. Nodes.Skip(edge)];
        Nodes = [.. Nodes.Take(edge), point];
        if (right.Nodes.Count > 2 && right.Nodes[0] == right.Nodes[1]) right.Nodes.RemoveAt(1);
        End = right.Begin = Begin + (End - Begin) * ratio;
        return right;
    }

    public Vector3 Closest(Vector3 p)
    {
        if (Shape == Form.Point) return Nodes[0];
        var nearest = Nodes[0];
        void Try(Vector3 q)
        {
            if (Vector3.DistanceSquared(p, q) < Vector3.DistanceSquared(p, nearest)) nearest = q;
        }
        if (Shape == Form.Stroke)
        {
            for (int i = 1; i < Nodes.Count; i++)
            {
                var d = Nodes[i] - Nodes[i - 1];
                Try(Nodes[i - 1] + d * Math.Clamp(Vector3.Dot(p - Nodes[i - 1], d) / Math.Max(d.LengthSquared(), .00001f), 0, 1));
            }
        }
        else foreach (var (o, u, v) in Faces())
        {
            float a = 0, b = 0;
            for (int k = 0; k < 4; k++)
            {
                a = Math.Clamp(Vector3.Dot(p - o - v * b, u) / Math.Max(.00001f, u.LengthSquared()), 0, 1);
                b = Math.Clamp(Vector3.Dot(p - o - u * a, v) / Math.Max(.00001f, v.LengthSquared()), 0, 1);
            }
            Try(o + u * a + v * b);
        }
        return nearest;
    }
}

internal sealed class Scene
{
    public List<Figure> Rise { get; set; } = [];
    public List<List<Figure>> Frames { get; set; } = [[]];
    [JsonIgnore] public float LiftTime => Rise.Sum(f => f.Duration);
    [JsonIgnore] public Vector3 Center => Rise.Count == 0 ? Vector3.Zero : Rise[^1].Nodes[^1];

    public static Scene Example()
    {
        var scene = new Scene();
        scene.Rise.Add(new() { Nodes = [new(0, -4, 0), new(-.6f, -1, 0), new(0, 2, 0)], Duration = .7f });
        scene.Rise.Add(new() { Nodes = [new(0, 2, 0), new(.35f, 4, 0), new(0, 5, 0)], Duration = .5f, Color = 0xffede0 });
        for (int i = 0; i < 36; i++)
            scene.Frames[0].Add(new() { Shape = Form.Point, Color = 0xffda80, Nodes = [scene.Center] });
        scene.AddSecond();
        for (int i = 0; i < 36; i++)
        {
            var ray = scene.Frames[1][i];
            float a = i * MathF.Tau / 36;
            var direction = new Vector3(MathF.Cos(a), MathF.Sin(a), MathF.Cos(3 * a) * .7f);
            float r = i % 2 == 0 ? 5.2f : 3.4f;
            ray.Shape = Form.Stroke;
            ray.Color = i % 2 == 0 ? 0xff9076u : 0x68e2ffu;
            ray.Brush = BrushKind.Sparks;
            ray.Nodes = [scene.Center + direction * (r * .55f), scene.Center + direction * r - new Vector3(0, .5f, 0)];
        }
        scene.AddSecond();
        foreach (var ray in scene.Frames[2])
        {
            ray.Move((ray.Nodes[1] - ray.Nodes[0]) * .45f - new Vector3(0, 2, 0));
            ray.Light = 0;
        }
        return scene;
    }

    public void AddSecond()
    {
        if (Frames.Count >= 121) throw new InvalidOperationException("最多可编辑 120 秒。");
        Frames.Add(Frames[^1].Select(f => f.Copy()).ToList());
    }

    public void Join(int index)
    {
        if (index > 0) Rise[index - 1].Nodes[^1] = Rise[index].Nodes[0];
        if (index + 1 < Rise.Count) Rise[index + 1].Nodes[0] = Rise[index].Nodes[^1];
    }

    public void Split(int frame, int index, float ratio)
    {
        var list = frame < 0 ? Rise : Frames[frame];
        var source = list[index];
        if (source.Shape != Form.Stroke || source.Duration < .1f && frame < 0) return;
        if (list.Count >= 256) throw new InvalidOperationException("拆分会超出单帧的 256 个对象上限。");
        if (ratio is <= 0 or >= 1 || source.End - source.Begin < .00001f)
            throw new InvalidOperationException("线段已经过短，无法继续拆分。");
        var right = source.CutAt(ratio);
        if (frame < 0)
        {
            source.Duration *= ratio;
            right.Duration -= source.Duration;
        }
        list.Insert(index + 1, right);
    }

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };
    public string Serialize() => JsonSerializer.Serialize(this, Json);
    public static Scene Load(string json)
    {
        var scene = JsonSerializer.Deserialize<Scene>(json, Json);
        if (scene is null || scene.Frames is not { Count: > 0 and <= 121 } || scene.Rise is null)
            throw new InvalidDataException("画板数据不完整。");
        foreach (var list in scene.Frames.Prepend(scene.Rise))
        {
            if (list is null || list.Count > 256 || list.Any(f => f is null || f.Nodes == null || f.Nodes.Count > 2048 ||
                !Enum.IsDefined(f.Shape) || !Enum.IsDefined(f.Brush) || f.Color > 0xffffff ||
                f.Begin < 0 || f.End > 1 || f.Begin >= f.End ||
                f.Light is < 0 or > 2 || f.Duration is <= 0 or > 30 || f.Hold is < 0 or > 30 ||
                f.Density is not { Length: 6 } || f.Density.Any(d => d is < .25f or > 12) ||
                f.Nodes.Any(p => !(p.Length() <= 10000)) ||
                (f.Shape == Form.Stroke ? f.Nodes.Count < 2 : f.Nodes.Count != (int)f.Shape + 1)) ||
                list.Select(f => f.Id).Distinct().Count() != list.Count ||
                list.Select(f => (f.TrackId, f.Begin)).Distinct().Count() != list.Count)
                throw new InvalidDataException("画板对象或参数无效。");
        }
        for (int i = 0; i < scene.Rise.Count; i++)
            if (scene.Rise[i].Shape != Form.Stroke || i > 0 && scene.Rise[i].Nodes[0] != scene.Rise[i - 1].Nodes[^1])
                throw new InvalidDataException("上升路径必须首尾相连。");
        return scene;
    }
}
