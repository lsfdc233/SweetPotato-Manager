// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using SweetPotatoManager.Services;

namespace SweetPotatoManager;

public partial class App : Application
{
    [STAThread]
    static void Main()
    {
        Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }

    private Window? _window;

    public App()
    {
        InitializeComponent();
        if (!ModuleHost.IsModule) NotificationService.Initialize();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = ModuleHost.IsModule ? ModuleHost.CreateWindow() : new MainWindow();
        _window.Activate();
    }
}
