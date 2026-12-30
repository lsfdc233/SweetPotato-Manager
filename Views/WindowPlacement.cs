// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using SweetPotatoManager.Services;
using Windows.Graphics;

namespace SweetPotatoManager.Views;

internal static class WindowPlacement
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private static WindowLayout WorkArea(AppWindow window)
    {
        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        return new(area.X, area.Y, area.Width, area.Height);
    }

    private static void Place(AppWindow window, WindowLayout rect) =>
        window.MoveAndResize(new RectInt32(rect.X, rect.Y, rect.Width, rect.Height));

    internal static void Center(Window window, int width, int height, Window? owner = null)
    {
        try
        {
            owner ??= window;
            var scale = (owner.Content as FrameworkElement)?.XamlRoot?.RasterizationScale
                ?? Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(owner)) / 96d);
            Place(window.AppWindow, WorkArea(owner.AppWindow).Center(width, height, scale));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    // Only adjust on monitor/work-area or DPI transitions. Never undo an ordinary drag or snap.
    internal static void Track(Window window, FrameworkElement root)
    {
        var app = window.AppWindow;
        WindowLayout? previous = null;
        double lastScale = 0;
        bool closed = false, queued = false;
        XamlRoot? xaml = null;

        void Recheck()
        {
            if (closed || queued) return;
            queued = root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                queued = false;
                if (closed || app.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
                var work = WorkArea(app);
                var scale = xaml?.RasterizationScale ?? 1;
                if (previous == work && lastScale == scale) return;
                previous = work;
                lastScale = scale;
                var bounds = new WindowLayout(app.Position.X, app.Position.Y, app.Size.Width, app.Size.Height);
                var visible = work.Fit(bounds);
                if (visible != bounds) Place(app, visible);
            });
        }

        void Changed(XamlRoot sender, XamlRootChangedEventArgs args) => Recheck();
        void Moved(AppWindow sender, AppWindowChangedEventArgs args) => Recheck();
        root.Loaded += (_, _) =>
        {
            if (closed || xaml != null) return;
            xaml = root.XamlRoot;
            xaml.Changed += Changed;
            app.Changed += Moved;
            Recheck();
        };
        window.Closed += (_, _) =>
        {
            closed = true;
            if (xaml != null) xaml.Changed -= Changed;
            app.Changed -= Moved;
        };
    }
}
