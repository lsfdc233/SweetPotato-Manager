// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class AboutPage : Page
{
    private readonly ManagerContext _context;
    private bool _loadingServerSettings;

    public AboutPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) =>
        {
            RefreshPage();
            _ = LoadContributorsAsync();
        };
        Unloaded += (_, _) =>
        {
            _refresh?.Cancel();
            StopWall();
        };
    }

    private void RefreshPage()
    {
        VersionText.Text = AppInfo.Version;
        BuildInfoText.Text =
            $"版本：{AppInfo.Version}\n.NET：10 · WinUI 3 · Windows App SDK 1.8\n" +
            $"客户端：{(string.IsNullOrWhiteSpace(_context.State.ClientPath) ? "未设置" : _context.State.ClientPath)}\n" +
            $"开发人员模式：{(ConfigStore.Current.DeveloperMode ? "已启用" : "未启用")}\n" +
            $"服务器：{ServerLinkService.DisplayUrl(ConfigStore.Current.ServerAddress, ConfigStore.Current.ServerTls)}";
        ProjectIconsBox.IsOn = ConfigStore.Current.OnlineProjectIcons;
        _loadingServerSettings = true;
        ServerAddressBox.Text = ConfigStore.Current.ServerAddress;
        ServerTlsBox.IsOn = ConfigStore.Current.ServerTls;
        _loadingServerSettings = false;
        UpdateServerPreview();
        if (!string.IsNullOrWhiteSpace(_context.State.Manager.LatestTag))
        {
            UpdateInfoText.Text = $"当前 {AppInfo.Version} · 云端 {_context.State.Manager.LatestTag}";
        }
    }

    private async void ProjectIconsClicked(object sender, RoutedEventArgs e)
    {
        if (ProjectIconsBox.IsOn == ConfigStore.Current.OnlineProjectIcons) return;
        try { ConfigStore.Update(c => c.OnlineProjectIcons = ProjectIconsBox.IsOn); }
        catch (Exception ex)
        {
            ProjectIconsBox.IsOn = ConfigStore.Current.OnlineProjectIcons;
            await UiHelpers.ShowAsync(XamlRoot, "图标设置未保存", ex.Message);
        }
    }

    private void UpdateServerPreview()
    {
        ServerPreview.Header = "连接地址：" + ServerLinkService.DisplayUrl(ServerAddressBox.Text, ServerTlsBox.IsOn);
        var config = ConfigStore.Current;
        ServerPreview.Description = string.IsNullOrWhiteSpace(config.ServerCookie)
            ? "Cookie：未登录"
            : $"Cookie 有效期至 {config.ServerCookieExpiresAt}";
    }

    private void ServerSettingsChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingServerSettings) return;
        UpdateServerPreview();
    }

    private async void SaveServerClicked(object sender, RoutedEventArgs e)
    {
        if (!ServerLinkService.TryNormalizeAddress(ServerAddressBox.Text, out var address, out var error))
        {
            await UiHelpers.ShowAsync(XamlRoot, "服务器地址无效", error);
            return;
        }
        var old = ConfigStore.Current;
        var tls = ServerTlsBox.IsOn;
        var changed = !string.Equals(old.ServerAddress, address, StringComparison.OrdinalIgnoreCase) || old.ServerTls != tls;
        ConfigStore.Update(c =>
        {
            c.ServerAddress = address;
            c.ServerTls = tls;
            if (changed)
            {
                c.ServerCookie = "";
                c.ServerCookieExpiresAt = "";
            }
        });
        _context.AddLog("服务器设置已保存：" + ServerLinkService.DisplayUrl(address, tls) + (changed ? "（旧 Cookie 已清除）" : ""));
        RefreshPage();
        if (AppServices.MainWindow is MainWindow window)
        {
            await window.ReconnectServerAsync();
        }
    }

    private void CheckUpdateClicked(object sender, RoutedEventArgs e) => AppServices.Navigate("client");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // 忽略浏览器启动失败
        }
    }

    private void OpenMainRepoClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerMainRepo);
    private void OpenBackupRepoClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerBackupRepo);
    private void OpenProxyClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.GhProxyPrefix + AppInfo.ManagerMainRepo);
    private void OpenContributingClicked(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.ManagerMainRepo + "#贡献");
    private void OpenLicenseClicked(object sender, RoutedEventArgs e)
    {
        if (AppServices.MainWindow is Window owner) LicenseWindow.Open(owner);
    }
}
