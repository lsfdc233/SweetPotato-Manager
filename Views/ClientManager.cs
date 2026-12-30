// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;

namespace SweetPotatoManager.Views;

public sealed partial class ClientPage
{
    private void ShowManager()
    {
        var m = _context.State.Manager;
        var version = m.CurrentVersion + (m.UpdateAvailable ? " → " + m.LatestTag : "");
        var busy = _context.ManagerWorking || _context.InstallingManager;
        ManagerGlyph.Visibility = Visible(!busy);
        ManagerGlyph.Glyph = _context.ManagerReady ? "\uF107" : "\uE72C";
        ManagerBadge.Visibility = Visible(!busy && !_context.ManagerReady && m.UpdateAvailable);
        ManagerProgress.IsIndeterminate = !_context.ManagerDownloading;
        ManagerProgress.Value = Math.Clamp(_context.ManagerPercent, 0, 100);
        ManagerProgress.IsActive = busy && IsLoaded;
        ManagerStatus.Text = version + "   ·   " + (_context.ApplyOnExit ? "退出时安装" : _context.ManagerStatus);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(ManagerRow, ManagerStatus.Text);
    }

    private void ManagerClicked(object sender, RoutedEventArgs args) =>
        (AppServices.MainWindow as MainWindow)?.ShowManagerUpdate();
}
