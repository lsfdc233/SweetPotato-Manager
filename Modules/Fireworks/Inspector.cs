// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Globalization;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SweetPotatoModule;

public sealed partial class MainWindow
{
    private void ConfigureInspector()
    {
        var shape = Get<ComboBox>("Shape");
        shape.ItemsSource = Shapes;
        shape.SelectionChanged += (_, _) =>
        {
            if (_loading || Selected == null || shape.SelectedIndex < 0 || _frame < 0) return;
            Checkpoint();
            Selected.ConvertTo((Form)shape.SelectedIndex);
            if (Selected.Shape == Form.Box && !_three) SetMode(true);
            _face = 0;
            Refresh();
        };
        foreach (var axis in new[] { "X", "Y", "Z" })
        {
            var input = Get<NumberBox>(axis);
            ToolTipService.SetToolTip(input, "以第一个控制点为基准移动整个对象");
            input.ValueChanged += (_, e) =>
            {
                if (_loading || Selected == null || !double.IsFinite(e.NewValue)) return;
                var direction = axis == "X" ? Vector3.UnitX : axis == "Y" ? Vector3.UnitY : Vector3.UnitZ;
                var delta = (float)e.NewValue - Vector3.Dot(Selected.Nodes[0], direction);
                if (Math.Abs(delta) < .00001f) return;
                Checkpoint();
                Selected.Move(delta * direction);
                if (_frame < 0) _scene.Join(_index);
                Draw();
            };
        }
        var brush = Get<ComboBox>("Brush");
        brush.ItemsSource = new[] { "细尘", "星芒", "光珠" };
        brush.SelectionChanged += (_, _) =>
        {
            if (brush.SelectedIndex >= 0) SetProperty(f => f.Brush = (BrushKind)brush.SelectedIndex);
        };
        foreach (var color in Palette)
        {
            var swatch = new Button { Width = 26, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Rgb(color)) };
            ToolTipService.SetToolTip(swatch, $"#{color:X6}");
            swatch.Click += (_, _) => { SetProperty(f => f.Color = color); Refresh(); };
            Get<StackPanel>("Swatches").Children.Add(swatch);
        }
        var hex = Get<TextBox>("Hex");
        void ApplyColor()
        {
            var text = hex.Text.Trim().TrimStart('#');
            if (text.Length == 6 && uint.TryParse(text, NumberStyles.HexNumber, null, out uint color) && color != Target.Color)
                SetProperty(f => f.Color = color);
            hex.Text = $"#{Target.Color:X6}";
        }
        hex.LostFocus += (_, _) => ApplyColor();
        hex.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) ApplyColor(); };
        Get<Slider>("Light").ValueChanged += (_, e) => SetProperty(f => f.Light = (float)e.NewValue);
        Get<Slider>("Density").ValueChanged += (_, e) => SetProperty(f => f.Density[_face] = (float)e.NewValue);
        Get<NumberBox>("Duration").ValueChanged += (_, e) =>
        {
            if (!double.IsFinite(e.NewValue)) return;
            SetProperty(f => f.Duration = (float)e.NewValue);
            if (!_loading) { ShowTime(); ListObjects(); }
        };
        Get<NumberBox>("Hold").ValueChanged += (_, e) =>
        {
            if (double.IsFinite(e.NewValue)) SetProperty(f => f.Hold = (float)e.NewValue);
        };
        Get<NumberBox>("Depth").ValueChanged += (_, e) =>
        {
            if (_loading || !double.IsFinite(e.NewValue)) return;
            _depth = (float)e.NewValue;
            if (Selected is { Shape: Form.Box } box)
            {
                Checkpoint();
                var d = box.Nodes[3] - box.Nodes[0];
                box.Nodes[3] = box.Nodes[0] + (d.LengthSquared() > 0 ? Vector3.Normalize(d) : Vector3.UnitZ) * _depth;
                Draw();
            }
        };
        var faces = Get<ComboBox>("Face");
        faces.ItemsSource = Enumerable.Range(1, 6).Select(i => $"面 {i}").ToArray();
        faces.SelectionChanged += (_, _) =>
        {
            if (_loading || faces.SelectedIndex < 0) return;
            _face = faces.SelectedIndex;
            _loading = true;
            Get<Slider>("Density").Value = Target.Density[_face];
            _loading = false;
            Draw();
        };
        Action("EditBar", "拆分", () => Cut(.5f));
        Action("EditBar", "删除", Remove, "\uE74D");
        Action("EditBar", "取消选择", () => { _index = -1; Refresh(); }, "\uE711", true, true);
    }

    private void SetProperty(Action<Figure> edit)
    {
        if (_loading) return;
        if (Selected != null) Checkpoint();
        edit(Target);
        edit(_pen);
        Draw();
    }

    private void Cut(float ratio)
    {
        if (Selected?.Shape != Form.Stroke) return;
        if (_frame < 0 && Selected.Duration < .1f) { _ = Message("线段不足 0.1 秒，请先增加动画时间。"); return; }
        Checkpoint();
        try { _scene.Split(_frame, _index, Math.Clamp(ratio, .1f, .9f)); }
        catch (InvalidOperationException ex) { _ = Message(ex.Message); return; }
        _index++;
        Refresh();
    }

    private void Remove()
    {
        if (Selected == null) return;
        Checkpoint();
        Objects.RemoveAt(_index);
        if (_frame < 0 && _index > 0 && _index < Objects.Count)
            Objects[_index].Nodes[0] = Objects[_index - 1].Nodes[^1];
        _index = -1;
        Refresh();
    }

    private void Select(int index)
    {
        LeavePreview();
        _index = index;
        _tool = 0;
        _face = 0;
        _properties = true;
        Layout();
        Refresh();
        Get<ScrollViewer>("InspectorScroll").ChangeView(null, 0, null, true);
    }

    private void ListObjects()
    {
        var items = Get<StackPanel>("Items");
        items.Children.Clear();
        Get<TextBlock>("ListTitle").Text = _frame < 0 ? $"上升线段  ·  {_scene.LiftTime:0.##} 秒" : $"画板对象  ·  {Objects.Count}";
        for (int i = 0; i < Objects.Count; i++)
        {
            int slot = i;
            var obj = Objects[i];
            var row = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = _frame < 0 ? $"第 {i + 1} 段   ·   {obj.Duration:0.##} 秒" : $"{i + 1:D2}    {Shapes[(int)obj.Shape]}   ·   #{obj.Color:X6}" };
            Accent(row, i == _index);
            row.Click += (_, _) => Select(slot);
            row.RightTapped += (_, _) => Select(slot);
            items.Children.Add(row);
        }
    }

    private void Refresh()
    {
        _loading = true;
        bool rising = _frame < 0;
        var f = Target;
        if (f.Shape != Form.Box) _face = 0;
        Get<TextBlock>("Heading").Text = Selected != null
            ? (rising ? $"第 {_index + 1} 段" : $"{Shapes[(int)f.Shape]}  ·  {_index + 1:D2}")
            : rising ? "上升路径" : $"炸开画板  ·  第 {_frame} 秒";
        Get<TextBlock>("Help").Text = _preview ? "点击任意画板返回编辑。" :
            _tool == 0 ? "拖动对象或控制点。右键编辑，滚轮缩放，中键平移，3D 下右键拖动旋转。" :
            rising ? "按住左键绘制，下一笔从上一段终点接续。右键可拆分、单独调节时间与颜色。" :
            "在画布上绘制，右键编辑。加秒会复制最后一帧，切换形状可生成连续变化。";
        for (int i = 0; i < _tools.Count; i++)
        {
            _tools[i].Visibility = Show(!rising || i is 0 or 2 or 3);
            Accent(_tools[i], _tool == i);
        }
        var shape = Get<ComboBox>("Shape");
        shape.Visibility = Show(!rising && Selected != null);
        shape.SelectedIndex = (int)f.Shape;
        Get<Grid>("Position").Visibility = Show(Selected != null);
        if (Selected != null)
        {
            Get<NumberBox>("X").Value = Math.Round(f.Nodes[0].X, 2);
            Get<NumberBox>("Y").Value = Math.Round(f.Nodes[0].Y, 2);
            Get<NumberBox>("Z").Value = Math.Round(f.Nodes[0].Z, 2);
        }
        Get<ComboBox>("Brush").SelectedIndex = (int)f.Brush;
        Get<TextBox>("Hex").Text = $"#{f.Color:X6}";
        Get<Slider>("Light").Value = f.Light;
        Get<StackPanel>("Timing").Visibility = Show(rising);
        Get<NumberBox>("Duration").Value = f.Duration;
        Get<NumberBox>("Hold").Value = f.Hold;
        Get<ComboBox>("Face").Visibility = Show(f.Shape == Form.Box);
        Get<ComboBox>("Face").SelectedIndex = _face;
        Get<Slider>("Density").Visibility = Show(f.Shape != Form.Point);
        Get<Slider>("Density").Value = f.Density[_face];
        Get<NumberBox>("Depth").Visibility = Show(f.Shape == Form.Box || _tool == 5);
        Get<NumberBox>("Depth").Value = f.Shape == Form.Box ? Vector3.Distance(f.Nodes[0], f.Nodes[3]) : _depth;
        var edit = Get<StackPanel>("EditBar");
        edit.Visibility = Show(Selected != null);
        edit.Children[0].Visibility = Show(f.Shape == Form.Stroke);
        ListObjects();
        var seconds = Get<StackPanel>("Seconds");
        seconds.Children.Clear();
        Accent(Get<Button>("Lift"), rising);
        for (int i = 0; i < _scene.Frames.Count; i++)
        {
            int index = i;
            var button = new Button { Content = $"{i} 秒" };
            Accent(button, i == _frame);
            button.Click += (_, _) => Switch(index);
            seconds.Children.Add(button);
        }
        _time = rising ? 0 : _scene.LiftTime + _frame;
        _loading = false;
        ShowTime();
        Draw();
    }
}
