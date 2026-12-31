// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoModule;

internal sealed record Spfw(byte[] Json, int Stages, int Points, int TotalTicks, bool Reduced)
{
    private sealed record Cloud(uint Color, BrushKind Brush, Vector3[] Positions, float Light);
    private sealed record Slice(int Start, int End, Cloud[] Clouds);

    public static bool ValidId(string id) =>
        id.Length <= 128 && Regex.IsMatch(id, @"\A[a-z0-9_.-]+:[a-z0-9_./-]+\z") &&
        id.Split(':', '/').All(part => part.Length != 0 && !part.EndsWith('.') &&
            !Regex.IsMatch(part, @"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)"));

    public static Spfw Create(Scene scene, string id)
    {
        if (!ValidId(id)) throw new InvalidDataException("请使用小写命名空间和路径，如 sweetpotato:festival/star。");
        var animation = new Animation(scene);
        static int Tick(float seconds) => (int)MathF.Round(seconds * 20);
        int total = Math.Max(1, Tick(animation.Duration));
        var origin = scene.Rise.Count == 0 ? Vector3.Zero : scene.Rise[0].Nodes[0];

        // v1 has one launch centre for all stages. Bake the path into local XYZ
        // rather than adding a second, vertical, SMOOTHSTEP displacement.
        Slice Sample(int start, int end)
        {
            float at = Math.Min((start + end) / 40f, animation.Duration);
            var groups = animation.Sample(at).Where(p => p.Light > 0)
                .GroupBy(p => (p.Color, p.Brush))
                .Select(g => new Cloud(g.Key.Color, g.Key.Brush, g.Select(p => p.Position - origin).ToArray(),
                    g.Average(p => p.Light))).ToArray();
            return new(start, end, groups);
        }

        // Preserve the user's boundaries first. Spend spare stages on temporal
        // resolution, accounting for all the colours active in each slice.
        var marks = new SortedSet<int> { 0, total };
        float elapsed = 0;
        foreach (var line in scene.Rise)
        {
            int previous = Tick(elapsed);
            elapsed += line.Duration;
            marks.Add(Tick(elapsed));
            if (Tick(elapsed) == previous)
                throw new InvalidDataException("上升段短于一游戏刻，请延长到至少 0.05 秒。");
        }
        for (int i = 0; i < scene.Frames.Count; i++) marks.Add(Math.Min(total, Tick(animation.LiftTime) + i * 20));
        var slices = new List<Slice>();
        int count = 0;
        foreach (var (start, end) in marks.Zip(marks.Skip(1)))
        {
            var slice = Sample(start, end);
            count += slice.Clouds.Length;
            if (count > 32) throw new InvalidDataException("作品超过 SPFW v1 的 32 阶段上限，请减少画板、上升分段或同时出现的颜色和画笔。");
            slices.Add(slice);
        }
        if (count == 0) throw new InvalidDataException("没有可见粒子，请检查画板和亮度。");
        var fixedSlices = new HashSet<Slice>();
        while (count < 32 && (scene.Rise.Count > 0 || scene.Frames.Count > 1))
        {
            var next = slices.Where(s => s.End - s.Start >= 4 && s.Clouds.Length > 0 && !fixedSlices.Contains(s))
                .MaxBy(s => s.End - s.Start);
            if (next == null) break;
            int mid = (next.Start + next.End) / 2;
            var left = Sample(next.Start, mid);
            var right = Sample(mid, next.End);
            int updated = count - next.Clouds.Length + left.Clouds.Length + right.Clouds.Length;
            if (updated > 32) { fixedSlices.Add(next); continue; }
            count = updated;
            int index = slices.IndexOf(next);
            slices[index] = left;
            slices.Insert(index + 1, right);
        }

        // Canonical v1 encodes three doubles per point. Leave headroom for the
        // header, ID, geometry, colour stops and motion within 512 KiB.
        const int budget = 21000;
        int available = budget, slots = count;
        bool reduced = false;
        var stages = new List<object>();
        foreach (var slice in slices)
        foreach (var cloud in slice.Clouds)
        {
            var source = cloud.Positions;
            float radius = Math.Max(1, source.Max(p => Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z)))));
            if (radius > 128) throw new InvalidDataException("粒子相对发射点的坐标超过 ±128 方块，请缩小图形或移动起点。");
            int n = Math.Min(source.Length, Math.Min(4096, available / slots));
            reduced |= n < source.Length;
            available -= n;
            slots--;
            var points = new float[n][];
            for (int i = 0; i < n; i++)
            {
                var p = source[(int)((long)i * (source.Length - 1) / Math.Max(1, n - 1))] / radius;
                points[i] = [p.X, p.Y, p.Z];
            }
            int alpha = Math.Clamp((int)MathF.Round(255 * cloud.Light), 1, 255);
            string rgba = $"#{cloud.Color:X6}{alpha:X2}";
            var size = cloud.Brush switch { BrushKind.Beads => .23, BrushKind.Sparks => .16, _ => .11 };
            // A short overlap compensates for the renderer's mandatory fade.
            int end = Math.Min(total, slice.End + Math.Min(2, (slice.End - slice.Start + 1) / 2));
            stages.Add(new
            {
                kind = slice.Start == 0 ? "BURST" : "SECONDARY",
                startTick = slice.Start, durationTicks = end - slice.Start, formationTicks = 0,
                geometry = new { kind = "POINT_CLOUD", radiusBlocks = radius, plane = "XY", points },
                particleCount = n,
                colorRamp = new[] { new { at = 0, rgba }, new { at = 1, rgba } },
                sizeBlocks = size * Math.Max(1, Math.Sqrt(cloud.Light)),
                motion = new { dragPerSecond = 0, gravityBlocksPerSecond2 = 0 },
                material = cloud.Brush == BrushKind.Dust ? "ALPHA_SPARK" : "ADDITIVE_SPARK"
            });
        }
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, compilerAbi = 1, id,
            launch = new { durationTicks = Tick(animation.LiftTime), heightBlocks = 0, curve = "SMOOTHSTEP" },
            stages
        });
        if (json.Length > 2 * 1024 * 1024) throw new InvalidDataException("作品超过 SPFW 文件大小限制。");
        return new(json, count, budget - available, total, reduced);
    }
}
