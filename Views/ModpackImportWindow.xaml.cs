// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace SweetPotatoManager.Views;

/// <summary>独立的整合包导入窗口，承载 ModpackImportPage；每次打开只保留一个窗口。</summary>
public sealed partial class ModpackImportWindow : Window
{
    internal static ModpackImportWindow? Active { get; private set; }

    public ModpackImportWindow(string gameDir)
    {
        InitializeComponent();
        Title = "导入整合包";
        WindowGlass.Apply(this, Root);
        WindowPlacement.Center(this, 1180, 900, AppServices.MainWindow);
        RootFrame.Navigate(typeof(ModpackImportPage), gameDir);
        Closed += (_, _) =>
        {
            if (ReferenceEquals(Active, this)) Active = null;
        };
    }

    public static void Open(string gameDir)
    {
        if (Active != null)
        {
            try { Active.Activate(); return; } catch { /* 旧窗口已关闭 */ }
        }
        Active = new ModpackImportWindow(gameDir);
        try { Active.Activate(); } catch { /* 允许在后台打开 */ }
    }

    internal static nint ActiveHandle => Active is { } window ? WindowNative.GetWindowHandle(window) : 0;

    internal static void CloseCurrent() => Active?.Close();
}
