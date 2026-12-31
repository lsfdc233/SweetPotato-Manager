// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Numerics;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.Storage.Pickers;

namespace SweetPotatoModule;

public sealed partial class MainWindow : Window
{
    private readonly Grid _root;
    private readonly CanvasControl _stage = new();
    private readonly Projection _camera = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch _watch = new();
    private readonly List<string> _undo = [], _redo = [];
    private readonly List<Button> _tools = [];
    private readonly Dictionary<Button, string> _labels = [];
    private Scene _scene = new();
    private readonly Figure _pen = new();
    private int _frame = -1, _index = -1, _tool = 2;
    private int _face;
    private bool _loading, _three, _preview, _compact, _properties, _straight, _busy;
    private WorkPlane _plane;
    private float _layer, _depth = 3, _time, _resume;
    private Animation? _animation;
    private readonly Button _xy, _xyz, _planeButton, _snap, _propertiesButton;
    private readonly Button _back;
    private bool _snapped;
    private List<Figure> Objects => _frame < 0 ? _scene.Rise : _scene.Frames[_frame];
    private Figure? Selected => _index >= 0 && _index < Objects.Count ? Objects[_index] : null;
    private Figure Target => Selected ?? _pen;
    private static readonly string[] Shapes = ["点", "线条", "面", "多面体"];
    private static readonly uint[] Palette = [0xffb454, 0xff646c, 0xff85d2, 0xb593ff, 0x67ceff, 0x5be7c1, 0xffffff];

    private T Get<T>(string name) where T : class => (T)_root.FindName(name);
    private static Visibility Show(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private static Color Rgb(uint color, byte a = 255) => Color.FromArgb(a, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
    private static Style Style(string key) => (Style)Application.Current.Resources[key];
    private static void Accent(Button b, bool selected) =>
        b.Style = Style(selected ? "AccentButtonStyle" : "DefaultButtonStyle");

    private Button Action(string bar, string label, Action action, string glyph = "", bool semantic = true, bool iconOnly = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (glyph != "")
        {
            var icon = new FontIcon { FontSize = 16, Glyph = glyph };
            if (semantic) icon.FontFamily = (FontFamily)Application.Current.Resources["ManagerIcons"];
            content.Children.Add(icon);
        }
        var btn = new Button { Content = content, Padding = new Thickness(9, 6, 9, 6), MinHeight = 32 };
        if (!iconOnly)
        {
            content.Children.Add(new TextBlock { Text = label });
            if (glyph != "") _labels.Add(btn, label);
        }
        ToolTipService.SetToolTip(btn, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => action();
        Get<StackPanel>(bar).Children.Add(btn);
        return btn;
    }

    public MainWindow(string moduleDirectory)
    {
        Title = "粒子烟花生成";
        using var input = new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("Editor.xml")!);
        Content = _root = (Grid)XamlReader.Load(input.ReadToEnd());
        Get<Border>("Stage").Child = _stage;
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico")); } catch { }
        Action("FileBar", "新建", () => Reset(new Scene()), "\uE710");
        Action("FileBar", "打开", () => _ = Open(), "\uE8B7");
        Action("FileBar", "保存", () => _ = Save(false), "\uE74E");
        Action("FileBar", "撤销", () => History(_undo, _redo), "\uE7A7", false, true);
        Action("FileBar", "重做", () => History(_redo, _undo), "\uE7A6", false, true);
        Action("FileBar", "示例", () => Reset(Scene.Example()));
        _propertiesButton = Action("RunBar", "属性", () => { _properties = !_properties; Layout(); });
        Accent(Action("RunBar", "生成", Generate, "\uE768"), true);
        Action("RunBar", "导出 .spfw", () => _ = SaveSpfw(), "\uE943");
        Action("RunBar", "导出 PNG 动画", () => _ = Save(true), "\uE896");
        _back = Action("CameraBar", "返回编辑", () => { LeavePreview(); Refresh(); }, "\uE72B");
        _back.Visibility = Visibility.Collapsed;
        _xy = Action("CameraBar", "2D", () => SetMode(false));
        _xyz = Action("CameraBar", "3D", () => SetMode(true));
        _planeButton = Action("CameraBar", "XY", CyclePlane);
        _snap = Action("CameraBar", "吸附", () => { _snapped = !_snapped; Accent(_snap!, _snapped); });
        Action("CameraBar", "居中", Center, "\uE777", true, true);
        var layers = Get<StackPanel>("CameraBar");
        var layer = new NumberBox { Name = "Layer", Width = 86, Value = 0, Minimum = -999, Maximum = 999,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact, Visibility = Visibility.Collapsed };
        layers.Children.Add(layer);
        ToolTipService.SetToolTip(layer, "绘图平面偏移（方块）");
        layer.ValueChanged += (_, e) => { if (double.IsFinite(e.NewValue)) { _layer = (float)e.NewValue; Draw(); } };
        string[] tools = ["选择 / 移动顶点", "点", "自由线", "直线", "面", "多面体"];
        string[] icons = ["\uE7C9", "\uEA3A", "\uE70F", "\uE8FE", "\uE739", "\uF158"];
        for (int i = 0; i < tools.Length; i++)
        {
            int tool = i;
            var b = Action("Tools", tools[i], () => SetTool(tool), icons[i], i == 2, true);
            if (i is 0 or 1 or 3)
                b.Content = new TextBlock { Text = i == 0 ? "↖" : i == 1 ? "●" : "╱", FontSize = 16 };
            b.Width = 38;
            _tools.Add(b);
        }
        ConfigureInspector();
        Get<Button>("Lift").Click += (_, _) => Switch(-1);
        Get<Button>("Add").Click += (_, _) => AddFrame();
        Get<Button>("Play").Click += (_, _) =>
        {
            if (_timer.IsEnabled) Pause();
            else if (_preview && _animation != null && _time < _animation.Duration) Play();
            else Generate();
        };
        Get<Slider>("Clock").ValueChanged += (_, e) =>
        {
            if (_loading) return;
            if (Compile()) { Pause(); SetPreview(true); _time = (float)e.NewValue; ShowTime(); Draw(); }
        };
        _timer.Tick += (_, _) =>
        {
            if (_animation == null) { Pause(); return; }
            _time = Math.Min(_animation.Duration, _resume + (float)_watch.Elapsed.TotalSeconds);
            ShowTime();
            Draw();
            if (_time >= _animation.Duration) Pause();
        };
        _stage.Draw += (_, e) => Render(e.DrawingSession);
        _stage.PointerPressed += Press;
        _stage.PointerMoved += Move;
        _stage.PointerReleased += Release;
        _stage.PointerCaptureLost += (_, _) => FinishDrag();
        _stage.PointerWheelChanged += Wheel;
        _stage.RightTapped += Context;
        _stage.Loaded += (_, _) => Center();
        _stage.SizeChanged += (_, e) =>
        {
            if (e.PreviousSize.Width > 0 && e.PreviousSize.Height > 0)
                _camera.Origin += new Vector2((float)(e.NewSize.Width - e.PreviousSize.Width) * .5f,
                    (float)(e.NewSize.Height - e.PreviousSize.Height) * .65f);
            Draw();
        };
        _root.SizeChanged += (_, _) => Layout();
        Closed += (_, _) => { Pause(); _stage.RemoveFromVisualTree(); };
        SetMode(false);
        Switch(-1);
        StartSmoke(moduleDirectory);
    }

    partial void StartSmoke(string directory);

    private void Layout()
    {
        if (_root.ActualWidth <= 0) return;
        _compact = _root.ActualWidth < 820;
        var inspector = Get<Border>("Inspector");
        inspector.Visibility = Show(!_compact || _properties);
        Grid.SetColumn(inspector, _compact ? 0 : 1);
        inspector.HorizontalAlignment = _compact ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        inspector.Width = _compact ? 264 : double.NaN;
        inspector.Background = (Brush)Application.Current.Resources[_compact ? "ApplicationPageBackgroundThemeBrush" : "CardBackgroundFillColorDefaultBrush"];
        Get<ColumnDefinition>("InspectorWidth").Width = new GridLength(_compact ? 0 : 276);
        _propertiesButton.Visibility = Show(_compact);
        foreach (var (b, _) in _labels)
            ((StackPanel)b.Content).Children[1].Visibility = Show(_root.ActualWidth >= 880);
        _root.Padding = new Thickness(_root.ActualHeight < 500 ? 4 : 12);
        _root.RowSpacing = _root.ActualHeight < 500 ? 4 : 10;
    }

    private void Draw() => _stage.Invalidate();

    private void Center()
    {
        _camera.Origin = new((float)_stage.ActualWidth * .5f, (float)_stage.ActualHeight * .65f);
        _camera.Scale = Math.Clamp((float)_stage.ActualHeight / 18, 9, 50);
        Get<TextBlock>("Coordinates").Text = "1 格 = 1 方块    ·    滚轮缩放    中键平移" + (_three ? "    右键旋转" : "");
        _camera.Yaw = _three ? .67f : 0;
        _camera.Pitch = _three ? .49f : 0;
        Draw();
    }

    private void SetMode(bool three)
    {
        _three = three;
        _plane = WorkPlane.XY;
        Accent(_xy, !three);
        Accent(_xyz, three);
        _planeButton.Visibility = Show(three);
        ((TextBlock)((StackPanel)_planeButton.Content).Children[0]).Text = "XY";
        Get<StackPanel>("CameraBar").Children[^1].Visibility = Show(three);
        Center();
    }

    private void CyclePlane()
    {
        _plane = (WorkPlane)(((int)_plane + 1) % 3);
        ((TextBlock)((StackPanel)_planeButton.Content).Children[0]).Text = _plane.ToString();
        Draw();
    }

    private void SetTool(int tool)
    {
        LeavePreview();
        _tool = tool;
        _straight = tool == 3;
        _index = -1;
        if (tool == 5 && !_three) SetMode(true);
        Refresh();
    }

    private void Switch(int frame)
    {
        LeavePreview();
        _frame = frame;
        _index = -1;
        _tool = frame < 0 ? 2 : 0;
        _straight = false;
        Refresh();
    }

    private void Checkpoint()
    {
        LeavePreview();
        var copy = _scene.Serialize();
        if (_undo.Count == 0 || _undo[^1] != copy) _undo.Add(copy);
        if (_undo.Count > 48) _undo.RemoveAt(0);
        _redo.Clear();
        _animation = null;
    }

    private void History(List<string> from, List<string> to)
    {
        if (from.Count == 0) return;
        to.Add(_scene.Serialize());
        _scene = Scene.Load(from[^1]);
        from.RemoveAt(from.Count - 1);
        _animation = null;
        Switch(Math.Min(_frame, _scene.Frames.Count - 1));
    }

    private void Reset(Scene scene)
    {
        Checkpoint();
        _scene = scene;
        Switch(-1);
        Center();
    }

    private void AddFrame()
    {
        if (_scene.Frames.Count >= 121) { _ = Message("最多可编辑 120 秒。"); return; }
        Checkpoint();
        _scene.AddSecond();
        Switch(_scene.Frames.Count - 1);
        Get<ScrollViewer>("SecondsScroll").UpdateLayout();
        var scroll = Get<ScrollViewer>("SecondsScroll");
        scroll.ChangeView(scroll.ScrollableWidth, null, null, true);
    }

    private void LeavePreview()
    {
        Pause();
        SetPreview(false);
    }

    private void SetPreview(bool active)
    {
        if (_preview == active) return;
        _preview = active;
        Get<StackPanel>("Tools").Visibility = Show(!active);
        var bar = Get<StackPanel>("CameraBar");
        foreach (var child in bar.Children) child.Visibility = Show(!active);
        _back.Visibility = Show(active);
        _planeButton.Visibility = bar.Children[^1].Visibility = Show(!active && _three);
        Get<TextBlock>("Coordinates").Text = active ? "动画预览    ·    从正 Z 方向观看" : "1 格 = 1 方块";
        Get<ScrollViewer>("InspectorScroll").IsEnabled = !active;
    }

    private bool Compile()
    {
        try { _animation ??= new Animation(_scene); return true; }
        catch (Exception ex) { _ = Message(ex.Message); return false; }
    }

    private void Generate()
    {
        if (_scene.Rise.Count == 0 && !_scene.Frames.Any(x => x.Count > 0))
        { _ = Message("先绘制上升路径或炸开画板，也可以打开示例。"); return; }
        _animation = null;
        if (!Compile()) return;
        _time = 0;
        _properties = false;
        Layout();
        Play();
    }

    private void Play()
    {
        SetPreview(true);
        _resume = _time;
        _watch.Restart();
        _timer.Start();
        Get<Button>("Play").Content = "暂停";
        Draw();
    }

    private void Pause()
    {
        _timer.Stop();
        Get<Button>("Play").Content = "播放";
    }

    private void ShowTime()
    {
        _loading = true;
        var slider = Get<Slider>("Clock");
        slider.Maximum = Math.Max(.01, _animation?.Duration ?? (_scene.LiftTime + Math.Max(1, _scene.Frames.Count - 1)));
        slider.Value = Math.Min(_time, slider.Maximum);
        Get<TextBlock>("Stamp").Text = $"{_time:0.00} / {slider.Maximum:0.00} s";
        _loading = false;
    }
}
