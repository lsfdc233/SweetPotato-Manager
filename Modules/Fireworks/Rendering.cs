// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace SweetPotatoModule;

public sealed partial class MainWindow
{
    private readonly CanvasTextFormat _small = new() { FontSize = 12, FontFamily = "Segoe UI" };
    private readonly CanvasTextFormat _axis = new() { FontSize = 14, FontFamily = "Segoe UI Semibold" };

    private void Render(CanvasDrawingSession ds)
    {
        float w = (float)_stage.ActualWidth, h = (float)_stage.ActualHeight;
        ds.Clear(Rgb(0x0b1020));
        if (_preview && _animation != null)
        {
            DrawParticles(ds, Front(_scene, w, h), _animation.Sample(_time), _time);
            return;
        }
        DrawGrid(ds, w, h);
        if (_frame > 0)
        {
            foreach (var f in _scene.Frames[_frame - 1])
                foreach (var p in Geometry.Sample(f)) ds.FillCircle(_camera.Map(p), 1, Rgb(f.Color, 58));
        }
        if (_frame >= 0 && _scene.Rise.Count > 0)
        {
            var o = _camera.Map(_scene.Center);
            ds.DrawCircle(o, 8, Rgb(0xffc58e, 175), 1);
            ds.DrawText("上升终点", o + new Vector2(12, 1), Rgb(0xffc58e, 190), _small);
        }
        foreach (var f in Objects)
        {
            bool selected = f == Selected;
            if (f.Shape >= Form.Plane)
            {
                int k = 0;
                foreach (var (o, u, v) in f.Faces())
                {
                    var tint = selected && k++ == _face ? Rgb(0xffffff, 214) : Rgb(f.Color, 85);
                    var origin = _camera.Map(o);
                    var p = _camera.Map(o + u);
                    var q = _camera.Map(o + v);
                    var corner = _camera.Map(o + u + v);
                    ds.DrawLine(origin, p, tint);
                    ds.DrawLine(origin, q, tint);
                    ds.DrawLine(p, corner, tint);
                    ds.DrawLine(q, corner, tint);
                }
            }
            else if (f.Shape == Form.Stroke)
                for (int i = 1; i < f.Nodes.Count; i++)
                    ds.DrawLine(_camera.Map(f.Nodes[i - 1]), _camera.Map(f.Nodes[i]), Rgb(f.Color, selected ? (byte)175 : (byte)65), 1);
            var points = Geometry.Sample(f);
            DrawParticles(ds, _camera, points.Select((p, i) => new Particle(p, f.Color, f.Light, f.Brush, i)), 0);
            if (selected)
                for (int k = 0; k < f.Nodes.Count; k++)
                {
                    if (!VisibleHandle(f, k)) continue;
                    var pt = _camera.Map(f.Nodes[k]);
                    ds.FillCircle(pt, 4, Rgb(0x121e36));
                    ds.DrawCircle(pt, 4, Rgb(0xfafcff), 1.5f);
                }
        }
        if (_three)
        {
            var at = new Vector2(w - 57, h - 56);
            foreach (var (axis, color, label) in new[] { (Vector3.UnitX, 0xff7987u, "X"), (Vector3.UnitY, 0x68eec3u, "Y"), (Vector3.UnitZ, 0x72b7ffu, "Z") })
            {
                var dir = (_camera.Map(axis) - _camera.Origin) / _camera.Scale;
                ds.DrawLine(at, at + dir * 32, Rgb(color), 2);
                ds.DrawText(label, at + dir * 44 - new Vector2(4, 9), Rgb(color), _axis);
            }
            ds.FillCircle(at, 3, Rgb(0xffffff));
        }
    }

    private void DrawGrid(CanvasDrawingSession ds, float width, float height)
    {
        Vector3 u = _plane == WorkPlane.YZ ? Vector3.UnitZ : Vector3.UnitX;
        Vector3 v = _plane == WorkPlane.XZ ? Vector3.UnitZ : Vector3.UnitY;
        var normal = Projection.Normal(_plane);
        var o = (_three ? _layer : 0) * normal;
        float extent = Math.Min(1800, (width + height + _camera.Origin.Length()) / _camera.Scale * 2);
        int last = (int)Math.Ceiling(extent);
        var fade = Math.Abs(Vector3.Dot(normal, _camera.Forward));
        if (fade > .075f)
            for (int i = -last; i <= last; i++)
            {
                if (i == 0) continue;
                var c = Rgb(0x7999cb, (byte)((i % 5 == 0 ? 57 : 24) * MathF.Sqrt(fade)));
                ds.DrawLine(_camera.Map(o + u * i - v * extent), _camera.Map(o + u * i + v * extent), c);
                ds.DrawLine(_camera.Map(o + v * i - u * extent), _camera.Map(o + v * i + u * extent), c);
                if (!_three && i % 5 == 0)
                {
                    ds.DrawText(i.ToString(), _camera.Map(u * i) + new Vector2(4, 5), Rgb(0x8194b6), _small);
                    ds.DrawText(i.ToString(), _camera.Map(v * i) + new Vector2(5, 1), Rgb(0x8194b6), _small);
                }
            }
        ds.DrawLine(_camera.Map(o - u * extent), _camera.Map(o + u * extent), Rgb(u == Vector3.UnitX ? 0xff7987u : 0x72b7ffu, 120));
        ds.DrawLine(_camera.Map(o - v * extent), _camera.Map(o + v * extent), Rgb(v == Vector3.UnitY ? 0x68eec3u : 0x72b7ffu, 120));
        if (!_three)
        {
            ds.DrawText("X", new Vector2(width - 21, _camera.Origin.Y + 3), Rgb(0xff7987), _axis);
            ds.DrawText("Y", new Vector2(_camera.Origin.X + 6, 10), Rgb(0x68eec3), _axis);
        }
        ds.FillCircle(_camera.Map(o), 3, Rgb(0xc8ddff));
    }

    private static void DrawParticles(CanvasDrawingSession ds, Projection camera, IEnumerable<Particle> particles, float time)
    {
        foreach (var dot in particles)
        {
            if (dot.Light <= 0) continue;
            var p = camera.Map(dot.Position);
            float flicker = dot.Brush == BrushKind.Sparks ? .77f + .23f * MathF.Sin(dot.Seed * 7.31f + time * 13) : 1;
            float energy = Math.Clamp(dot.Light * flicker, 0, 2);
            float r = (dot.Brush == BrushKind.Beads ? 3 : 1.65f) * MathF.Sqrt(energy) * Math.Clamp(camera.Scale / 28, .5f, 1.7f);
            ds.FillCircle(p, r * 4, Rgb(dot.Color, (byte)(15 * energy)));
            ds.FillCircle(p, r * 2, Rgb(dot.Color, (byte)(42 * energy)));
            ds.FillCircle(p, r, Rgb(dot.Color, (byte)Math.Min(255, energy * 235)));
            if (energy > .85f) ds.FillCircle(p, r * .5f, Rgb(0xfff8eb, (byte)Math.Min(255, energy * 185)));
            if (dot.Brush == BrushKind.Sparks && dot.Seed % 3 == 0)
            {
                var c = Rgb(dot.Color, (byte)(energy * 118));
                ds.DrawLine(p - Vector2.UnitX * r * 3, p + Vector2.UnitX * r * 3, c);
                ds.DrawLine(p - Vector2.UnitY * r * 3, p + Vector2.UnitY * r * 3, c);
            }
        }
    }
}
