// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;
using Velopack.Locators;

namespace SweetPotatoManager.Views;

public sealed partial class ManagerUpdateWindow : Window
{
    private readonly ManagerContext _context;
    private readonly TaskCompletionSource<bool> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _installed, _closing;
    private ManagerSnapshot? _rendered;
    private string? _requestedTag;
    internal string DisplayedTag { get; private set; } = "";
    internal Task<bool> Completion => _closed.Task;

    internal ManagerUpdateWindow(ManagerContext context, bool installed)
    {
        _context = context;
        _installed = installed;
        InitializeComponent();
        Title = "管理器更新";
        WindowGlass.Apply(this, Layout);
        var locator = VelopackLocator.Current;
        Architecture.Text = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture + " · " +
            (locator.CurrentlyInstalledVersion == null ? "开发版" : locator.IsPortable ? "便携版" : "安装版");
        LoadOptions();
        Closed += (_, _) =>
        {
            _closing = true;
            _context.ManagerChanged -= Refresh;
            _closed.TrySetResult(_context.ApplyOnExit || _context.InstallingManager ||
                (_requestedTag != null && (_context.ManagerDownloading || _context.ManagerReady)));
        };
        _context.ManagerChanged += Refresh;
    }

    internal void Present(Window owner, bool manual)
    {
        WindowPlacement.Center(this, 1050, 735, owner);
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico")); } catch { }
        Layout.RequestedTheme = (owner.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default;
        Refresh();
        Activate();
        if (manual && !_context.State.Manager.UpdateAvailable && !_context.ManagerWorking)
            _ = _context.CheckManagerAsync();
    }

    private void LayoutChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 580;
        bool compact = e.NewSize.Width < 710 || e.NewSize.Height < 510;
        Rail.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(compact ? 296 : 348);
        UpdateRail.Padding = compact ? new Thickness(12) : new Thickness(24, 22, 22, 22);
        UpdateRail.RowSpacing = Commands.Spacing = compact ? 6 : 12;
        Options.Spacing = compact ? 8 : 16;
        Notes.Padding = compact ? new Thickness(14) : new Thickness(30, 24, 32, 40);
        Heading.FontSize = compact ? 20 : 28;
        Status.MaxLines = compact ? 2 : 4;
        ReadingColumn.Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        TopRow.Height = narrow ? new GridLength(Math.Min(375, e.NewSize.Height * .56)) : new GridLength(1, GridUnitType.Star);
        BottomRow.Height = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(Article, narrow ? 1 : 0);
        Grid.SetColumn(Article, narrow ? 0 : 1);
    }

    private void LoadOptions()
    {
        var config = ConfigStore.Current;
        AutoCheck.IsChecked = config.AutoCheckManager;
        AutoDownload.IsChecked = config.AutoDownloadManager;
        Preview.IsChecked = config.PreviewManager;
        AutoRestart.IsChecked = config.RestartAfterManagerDownload;
        ShowNotes.IsChecked = config.ShowManagerNotesAfterUpdate;
    }

    private async void OptionClicked(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, InstallLater))
        {
            _context.ScheduleManagerOnExit(InstallLater.IsChecked == true);
            return;
        }
        try
        {
            ConfigStore.Update(c =>
            {
                c.AutoCheckManager = AutoCheck.IsChecked == true;
                c.AutoDownloadManager = AutoDownload.IsChecked == true;
                c.PreviewManager = Preview.IsChecked == true;
                c.RestartAfterManagerDownload = AutoRestart.IsChecked == true;
                c.ShowManagerNotesAfterUpdate = ShowNotes.IsChecked == true;
            });
            if (ReferenceEquals(sender, Preview))
            {
                _installed = false;
                _context.ResetManager();
                await _context.CheckManagerAsync();
            }
            else Refresh();
        }
        catch (Exception ex)
        {
            LoadOptions();
            Status.Text = "未能保存设置，" + ex.Message;
        }
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Refresh()
    {
        if (_closing) return;
        var m = _context.State.Manager;
        bool offer = !_installed && m.UpdateAvailable;
        bool ready = offer && _context.ManagerReady;
        bool working = _context.ManagerWorking, installing = _context.InstallingManager;
        bool checking = working && !_context.ManagerDownloading;
        Heading.Text = _installed ? "更新完成" : checking ? "正在检查更新" : offer ? "新版本！" :
            _context.ManagerStatus == "已是最新版本" ? "已是最新版本" : "管理器更新";
        InstalledVersion.Text = AppInfo.Version;
        NewVersion.Text = offer ? m.LatestTag : "";
        Arrow.Visibility = NewVersion.Visibility = Show(offer);
        Channel.Text = Preview.IsChecked == true ? "预览版与稳定版" : "稳定版";
        var date = m.BuiltAt ?? m.PublishedAt;
        bool linked = !_installed && (offer || m.LatestTag == AppInfo.Version);
        DateLabel.Text = m.BuiltAt != null ? "构建时间" : "发布时间";
        DateLabel.Visibility = DateText.Visibility = Show(linked && date.HasValue);
        DateText.Text = date?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "";
        ReleaseLink.NavigateUri = linked ? ManagerReleaseNotes.SafeUrl(m.ReleaseUrl) :
            new Uri(_installed ? $"{AppInfo.ManagerMainRepo}/releases/tag/{AppInfo.Version}" : $"{AppInfo.ManagerMainRepo}/releases");
        PackageLink.Visibility = Show(linked && m.FullBytes > 0);
        PackageLink.Content = $"完整包（{ManagerReleaseNotes.Size(m.FullBytes)}）";
        PackageLink.NavigateUri = ManagerReleaseNotes.SafeUrl(m.AssetUrl);
        AutoRestart.Visibility = Show(!ready && !_installed && (!_context.ManagerDownloading || _requestedTag != null));
        AutoRestart.IsEnabled = !installing;
        InstallLater.Visibility = Show(ready);
        InstallLater.IsChecked = _context.ApplyOnExit;
        InstallLater.IsEnabled = !installing;
        AutoDownload.IsEnabled = AutoCheck.IsChecked == true;
        Preview.IsEnabled = Recheck.IsEnabled = !working && !installing;
        Progress.Visibility = Show(working || installing);
        Progress.IsIndeterminate = installing || _context.ManagerPercent == 0;
        Progress.Value = _context.ManagerPercent;
        Status.Text = _installed ? "已成功安装 " + AppInfo.Version : _context.ApplyOnExit ? "将在本次退出时安装" :
            _context.ManagerStatus + (_context.ManagerDownloading && m.DownloadBytes < m.FullBytes
                ? " · 差分包 " + ManagerReleaseNotes.Size(m.DownloadBytes) : "");
        ToolTipService.SetToolTip(Status, Status.Text);
        Primary.Content = installing ? "安装中…" : checking ? "取消检查" : working ? "取消下载" :
            ready ? "重启安装" : offer ? "现在更新" : "重新检查";
        Primary.IsEnabled = Later.IsEnabled = !installing;
        var canDefer = offer && !working && !installing && !_context.ApplyOnExit;
        Defer.Visibility = Show(canDefer);
        Later.Visibility = Show(!canDefer);
        Later.Content = working ? "后台继续" : "关闭";
        if (canDefer)
            Ignore.Text = ConfigStore.Current.IgnoredManagerVersion == m.LatestTag ? "恢复此版本提醒" : "忽略此版本";
        if (ReferenceEquals(_rendered, m)) return;
        _rendered = m;
        DisplayedTag = linked ? m.LatestTag : AppInfo.Version;
        var markdown = linked && !string.IsNullOrWhiteSpace(m.Body) ? m.Body :
            offer ? $"# {m.LatestTag}\n\n此版本未附带更新说明，请在发布页面查看详情。" : ManagerReleaseNotes.InstalledNotes();
        ReleaseArticle.Render(Notes, markdown, DisplayedTag);
        Article.ChangeView(null, 0, null, true);
    }

    private async void PrimaryClicked(object sender, RoutedEventArgs e)
    {
        if (_context.ManagerWorking)
        {
            _requestedTag = null;
            _context.CancelManager();
            return;
        }
        if (_installed || !_context.State.Manager.UpdateAvailable)
        {
            await RecheckAsync();
            return;
        }
        if (!_context.ManagerReady)
        {
            _requestedTag = _context.State.Manager.LatestTag;
            await _context.DownloadManagerAsync();
            if (_closing) return;
            var requested = _requestedTag;
            _requestedTag = null;
            if (!ManagerReleaseNotes.ShouldInstall(requested, AutoRestart.IsChecked == true,
                _context.ManagerReady, _context.State.Manager.LatestTag)) return;
        }
        await _context.InstallManagerAsync(true);
    }

    private void DeferClicked(SplitButton sender, SplitButtonClickEventArgs args) => Close();

    private void IgnoreClicked(object sender, RoutedEventArgs args)
    {
        var tag = _context.State.Manager.LatestTag;
        if (_context.ManagerWorking || _context.InstallingManager || !_context.State.Manager.UpdateAvailable || tag != DisplayedTag) return;
        try
        {
            ConfigStore.Update(c => c.IgnoredManagerVersion = c.IgnoredManagerVersion == tag ? "" : tag);
            Close();
        }
        catch (Exception ex) { Status.Text = "未能保存设置，" + ex.Message; }
    }

    private async Task RecheckAsync()
    {
        _installed = false;
        _rendered = null;
        await _context.CheckManagerAsync();
    }

    private async void RecheckClicked(object sender, RoutedEventArgs e) => await RecheckAsync();
    private void LaterClicked(object sender, RoutedEventArgs e) => Close();
}
