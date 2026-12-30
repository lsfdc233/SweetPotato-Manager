// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SweetPotatoManager.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;
using IOPath = System.IO.Path;

namespace SweetPotatoManager.Views;

public sealed partial class LaunchPage
{
    private void ApplyPackIcon()
    {
        PlayerAvatar.Source = UiHelpers.LoadBitmap(_context.AvatarPath)
            ?? UiHelpers.LoadBitmap(IOPath.Combine(AppContext.BaseDirectory, "Assets", "HomeAvatar.png"));
        PlayerAvatar.Visibility = Visibility.Visible;
        PackGlyph.Text = "";
    }

    // ---------- 性能监视器 ----------
    private DispatcherTimer? _perfTimer;
    private TextBlock? _cpuText, _ramText;
    private Polyline? _cpuLine, _ramLine;
    private Canvas? _cpuCanvas, _ramCanvas;
    private readonly double[] _cpuHistory = new double[60];
    private readonly double[] _ramHistory = new double[60];
    private ulong _lastIdle, _lastKernel, _lastUser;
    private bool _hasCpuSample;
    private int _perfTick;

    private void BuildPerformance()
    {
        PerformanceHost.Children.Clear();
        PerformanceHost.Children.Add(new TextBlock { Text = "性能监视器", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        _cpuText = new TextBlock { Text = "CPU: --%", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        _ramText = new TextBlock { Text = "RAM: -- / -- GB · --%", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        PerformanceHost.Children.Add(_cpuText);
        _cpuCanvas = new Canvas { Height = 68, HorizontalAlignment = HorizontalAlignment.Stretch };
        _cpuCanvas.SizeChanged += (_, _) => DrawPerformance();
        _cpuLine = new Polyline { Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 37, 99, 235)), StrokeThickness = 2 };
        _ramLine = new Polyline { Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 16, 185, 129)), StrokeThickness = 2 };
        _cpuCanvas.Children.Add(_cpuLine);
        PerformanceHost.Children.Add(_cpuCanvas);
        PerformanceHost.Children.Add(_ramText);
        _ramCanvas = new Canvas { Height = 68, HorizontalAlignment = HorizontalAlignment.Stretch };
        _ramCanvas.SizeChanged += (_, _) => DrawPerformance();
        _ramCanvas.Children.Add(_ramLine);
        PerformanceHost.Children.Add(_ramCanvas);
    }

    private void MonitorChanged(Expander sender, object args)
    {
        if (IsLoaded) StartPerformance();
    }

    private void StartPerformance()
    {
        if (!PerformanceExpander.IsExpanded && !SessionExpander.IsExpanded)
        {
            StopPerformance();
            return;
        }
        _perfTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _perfTimer.Tick -= PerformanceTick;
        _perfTimer.Tick += PerformanceTick;
        _perfTimer.Start();
        PerformanceTick(this, null!);
    }

    private void StopPerformance() => _perfTimer?.Stop();

    private void PerformanceTick(object? sender, object e)
    {
        RefreshLaunchLog();
        if (!PerformanceExpander.IsExpanded) return;
        var cpu = SampleCpu();
        SampleMemory(out var used, out var total);
        for (int i = 0; i < 59; i++) { _cpuHistory[i] = _cpuHistory[i + 1]; _ramHistory[i] = _ramHistory[i + 1]; }
        _cpuHistory[59] = cpu; _ramHistory[59] = total > 0 ? used / total * 100 : 0;
        if (_cpuText != null) _cpuText.Text = $"CPU: {cpu:F0}%";
        var ramPercent = total > 0 ? used * 100.0 / total : 0;
        if (_ramText != null) _ramText.Text = $"RAM: {used / 1024.0 / 1024 / 1024:F1} / {total / 1024.0 / 1024 / 1024:F1} GB · {ramPercent:F0}%";
        _perfTick++;
        DrawPerformance();
    }

    private void DrawPerformance()
    {
        if (_cpuCanvas == null || _ramCanvas == null || _cpuLine == null || _ramLine == null) return;
        _cpuLine.Points.Clear(); _ramLine.Points.Clear();
        for (int i = 0; i < 60; i++)
        {
            if (_cpuCanvas.ActualWidth > 1)
                _cpuLine.Points.Add(new Windows.Foundation.Point(_cpuCanvas.ActualWidth * i / 59, _cpuCanvas.ActualHeight - Math.Clamp(_cpuHistory[i], 0, 100) / 100 * _cpuCanvas.ActualHeight));
            if (_ramCanvas.ActualWidth > 1)
                _ramLine.Points.Add(new Windows.Foundation.Point(_ramCanvas.ActualWidth * i / 59, _ramCanvas.ActualHeight - Math.Clamp(_ramHistory[i], 0, 100) / 100 * _ramCanvas.ActualHeight));
        }
    }

    private double SampleCpu()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
            ulong idleT = ToUlong(idle), kernelT = ToUlong(kernel), userT = ToUlong(user);
            if (!_hasCpuSample || kernelT <= _lastKernel || userT <= _lastUser) { _lastIdle = idleT; _lastKernel = kernelT; _lastUser = userT; _hasCpuSample = true; return 0; }
            var idleD = idleT - _lastIdle; var total = (kernelT - _lastKernel) + (userT - _lastUser);
            _lastIdle = idleT; _lastKernel = kernelT; _lastUser = userT;
            return total == 0 ? 0 : Math.Clamp((1.0 - (double)idleD / total) * 100, 0, 100);
        }
        catch { return 0; }
    }

    internal static void SampleMemory(out ulong used, out ulong total)
    {
        used = 0; total = 0;
        try
        {
            var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref status)) return;
            total = status.ullTotalPhys; used = total - status.ullAvailPhys;
        }
        catch { }
    }

    private static ulong ToUlong(FileTime ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;
    [StructLayout(LayoutKind.Sequential)] private struct FileTime { public uint dwLowDateTime, dwHighDateTime; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
