// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace SweetPotatoModule;

public sealed partial class MainWindow
{
    private enum Drag { None, Paint, Move, Orbit, Pan }
    private Drag _drag;
    private int _handle;
    private Vector2 _lastPixel;
    private Vector3 _start;
    private bool _rotated;
    private Vector2 Pixel(Windows.Foundation.Point point) => new((float)point.X, (float)point.Y);

    private void Press(object sender, PointerRoutedEventArgs args)
    {
        if (_busy || _drag != Drag.None) return;
        var input = args.GetCurrentPoint(_stage);
        _lastPixel = Pixel(input.Position);
        _rotated = false;
        if (input.Properties.IsMiddleButtonPressed) _drag = Drag.Pan;
        else if (input.Properties.IsRightButtonPressed)
        {
            if (!_three) return;
            _drag = Drag.Orbit;
        }
        else if (input.Properties.IsLeftButtonPressed) BeginEdit(_lastPixel);
        if (_drag == Drag.None) return;
        _stage.CapturePointer(args.Pointer);
        Draw();
    }

    private void BeginEdit(Vector2 pixel)
    {
        _lastPixel = pixel;
        _handle = -1;
        if (_preview) { LeavePreview(); Refresh(); return; }
        if (_camera.Unproject(_lastPixel, _plane, _three ? _layer : 0, _snapped) is not { } point)
        { _ = Message("当前视角与绘制平面平行，请旋转视角或切换绘制平面。"); return; }
        _start = point;
        if (_tool == 0)
        {
            var hit = Hit(_lastPixel);
            if (Selected != null) _handle = NearestHandle(Selected, _lastPixel);
            if (_handle == -1) _index = hit.Index;
            if (Selected == null) { Refresh(); return; }
            if (_handle == -1) _handle = NearestHandle(Selected, _lastPixel);
            Checkpoint();
            _drag = Drag.Move;
        }
        else
        {
            if (Objects.Count >= 256) { _ = Message("当前画板最多支持 256 个对象。"); return; }
            Checkpoint();
            if (_frame < 0 && Objects.Count > 0) _start = Objects[^1].Nodes[^1];
            var figure = _pen.Copy();
            figure.Id = Guid.NewGuid();
            figure.Shape = _tool switch { 1 => Form.Point, 4 => Form.Plane, 5 => Form.Box, _ => Form.Stroke };
            figure.Nodes = figure.Shape switch
            {
                Form.Point => [point], Form.Stroke => [_start, point],
                _ => Projection.Rectangle(_start, point, _plane, _tool == 5 ? _depth : 0)
            };
            _index = Objects.Count;
            Objects.Add(figure);
            _drag = Drag.Paint;
        }
        _face = 0;
    }

    private void Move(object sender, PointerRoutedEventArgs args)
    {
        MoveTo(Pixel(args.GetCurrentPoint(_stage).Position));
    }

    private void MoveTo(Vector2 pixel)
    {
        if (_preview) return;
        var delta = pixel - _lastPixel;
        _lastPixel = pixel;
        if (_drag == Drag.Pan) _camera.Origin += delta;
        if (_drag == Drag.Orbit)
        {
            _rotated |= delta.LengthSquared() > .01f;
            _camera.Yaw += delta.X * .008f;
            _camera.Pitch = Math.Clamp(_camera.Pitch + delta.Y * .008f, -1.48f, 1.48f);
        }
        if (_camera.Unproject(pixel, _plane, _three ? _layer : 0, _snapped) is { } point)
        {
            Get<TextBlock>("Coordinates").Text = $"X {point.X,5:0.0}   Y {point.Y,5:0.0}   Z {point.Z,5:0.0}    ·    1 格 = 1 方块";
            if (_drag == Drag.Paint && Selected is { } target)
            {
                if (target.Shape == Form.Point) target.Nodes[0] = point;
                else if (target.Shape == Form.Stroke)
                {
                    if (!_straight && target.Nodes.Count < 2048 &&
                        Vector3.Distance(target.Nodes[^1], point) * _camera.Scale > 3 && target.Nodes[^1] != target.Nodes[0])
                        target.Nodes.Add(point);
                    else target.Nodes[^1] = point;
                }
                else target.Nodes = Projection.Rectangle(_start, point, _plane, target.Shape == Form.Box ? _depth : 0);
            }
            if (_drag == Drag.Move && Selected is { } item)
            {
                if (_handle < 0) item.Move(point - _start);
                else item.Nodes[_handle] += point - _start;
                if (_frame < 0) _scene.Join(_index);
                _start = point;
            }
        }
        if (_drag != Drag.None) Draw();
    }

    private void Release(object sender, PointerRoutedEventArgs args)
    {
        if (_drag is Drag.Paint or Drag.Move) MoveTo(Pixel(args.GetCurrentPoint(_stage).Position));
        FinishDrag();
        _stage.ReleasePointerCapture(args.Pointer);
    }

    private void FinishDrag()
    {
        if (_drag is Drag.Paint or Drag.Move)
        {
            if (_drag == Drag.Paint && Selected is { } f &&
                (f.Shape == Form.Stroke && f.Nodes.All(p => p == f.Nodes[0]) ||
                 f.Shape >= Form.Plane && (f.Nodes[1] == f.Nodes[0] || f.Nodes[2] == f.Nodes[0])))
            {
                Objects.RemoveAt(_index);
                _index = -1;
            }
            _drag = Drag.None;
            Refresh();
        }
        _drag = Drag.None;
    }

    private void Wheel(object sender, PointerRoutedEventArgs args)
    {
        var input = args.GetCurrentPoint(_stage);
        if (_preview) return;
        var point = Pixel(input.Position);
        float old = _camera.Scale;
        _camera.Scale = Math.Clamp(old * MathF.Pow(1.15f, input.Properties.MouseWheelDelta / 120f), 6, 130);
        _camera.Origin = point + (_camera.Origin - point) * _camera.Scale / old;
        args.Handled = true;
        Draw();
    }

    private static bool VisibleHandle(Figure figure, int i) =>
        figure.Shape != Form.Stroke || i == 0 || i == figure.Nodes.Count - 1 ||
        i % Math.Max(1, figure.Nodes.Count / 6) == 0;

    private int NearestHandle(Figure f, Vector2 pixel)
    {
        float min = 9;
        int result = -1;
        for (int i = 0; i < f.Nodes.Count; i++)
        {
            if (!VisibleHandle(f, i)) continue;
            float dist = Vector2.Distance(pixel, _camera.Map(f.Nodes[i]));
            if (dist < min) { min = dist; result = i; }
        }
        return result;
    }

    private (int Index, float Ratio, int Face) Hit(Vector2 pixel)
    {
        float nearest = 10;
        var result = (-1, .5f, 0);
        for (int i = Objects.Count - 1; i >= 0; i--)
        {
            var figure = Objects[i];
            if (figure.Shape >= Form.Plane)
            {
                int face = 0;
                foreach (var (o, u, v) in figure.Faces())
                {
                    var origin = _camera.Map(o);
                    var a = _camera.Map(o + u) - origin;
                    var b = _camera.Map(o + v) - origin;
                    float Cross(Vector2 x, Vector2 y) => x.X * y.Y - x.Y * y.X;
                    var det = Cross(a, b);
                    if (Math.Abs(det) > .01f && Cross(pixel - origin, b) / det is >= 0 and <= 1 &&
                        Cross(a, pixel - origin) / det is >= 0 and <= 1) return (i, .5f, face);
                    face++;
                }
            }
            var nodes = figure.Nodes;
            float length = 0, best = nearest, at = 0;
            for (int k = 0; k < nodes.Count; k++)
            {
                var prev = nodes[Math.Max(0, k - 1)];
                var a = _camera.Map(prev);
                var d = _camera.Map(nodes[k]) - a;
                var size = Vector3.Distance(prev, nodes[k]);
                float t = Math.Clamp(Vector2.Dot(pixel - a, d) / Math.Max(.001f, d.LengthSquared()), 0, 1);
                var distance = Vector2.Distance(pixel, a + d * t);
                if (distance < best) { best = distance; at = length + t * size; }
                length += size;
            }
            if (best < nearest)
            {
                nearest = best;
                result = (i, length > 0 ? at / length : .5f, 0);
            }
        }
        return result;
    }

    private void Context(object sender, RightTappedRoutedEventArgs args)
    {
        if (_preview || _rotated) return;
        var position = args.GetPosition(_stage);
        var hit = Hit(Pixel(position));
        if (hit.Index < 0) return;
        Select(hit.Index);
        _face = hit.Face;
        Refresh();
        var menu = new MenuFlyout();
        void Item(string label, Action action)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("编辑属性", () => Get<ScrollViewer>("InspectorScroll").ChangeView(null, 0, null, true));
        if (Selected?.Shape == Form.Stroke) Item("在此拆分", () => Cut(hit.Ratio));
        Item("删除", Remove);
        menu.ShowAt(_stage, position);
        args.Handled = true;
    }
}
