// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class InstallPage : Page
{
    private readonly ManagerContext _context;
    private InstallState? _saved;
    private bool _wasBusy;
    private MainWindow Window => (MainWindow)AppServices.MainWindow!;

    private void HeaderResized(object sender, SizeChangedEventArgs args) =>
        Grid.SetRow(MigrationButton, args.NewSize.Width < 490 ? 1 : 0);

    private void CardsResized(object sender, SizeChangedEventArgs args)
    {
        bool narrow = args.NewSize.Width < 690;
        Grid.SetColumnSpan(PathCard, narrow ? 2 : 1);
        Grid.SetColumnSpan(CurrentCard, narrow ? 2 : 1);
        Grid.SetRow(CurrentCard, narrow ? 1 : 0);
        Grid.SetColumn(CurrentCard, narrow ? 0 : 1);
        ((Grid)sender).RowSpacing = narrow ? 12 : 0;
    }

    public InstallPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) =>
        {
            var locked = Window.InstallLocked;
            MissingPack.IsOpen = locked;
            BackButton.Visibility = UpdatesButton.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
            InstallScroll.VerticalScrollMode = locked ? ScrollMode.Auto : ScrollMode.Disabled;
            InstallScroll.VerticalScrollBarVisibility = locked ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            _saved = ClientService.ActiveInstall ?? InstallState.Load();
            PathBox.Text = _saved is { CompletedAt: null } ? _saved.Target :
                File.Exists(ConfigStore.ConfigFile) ? ConfigStore.Current.ClientPath : "";
            _context.StateChanged += RefreshProgress;
            RefreshProgress();
            RefreshCurrent();
        };
        Unloaded += (_, _) => _context.StateChanged -= RefreshProgress;
    }

    private string? ChosenTarget() => InstallPaths.Resolve(PathBox.Text, importing: false);

    private async void MigrateClicked(object sender, RoutedEventArgs e)
    {
        MigrationButton.IsEnabled = false;
        try
        {
            await Window.MigrateFromInstallAsync();
            if (IsLoaded && File.Exists(ConfigStore.ConfigFile)) PathBox.Text = ConfigStore.Current.ClientPath;
        }
        catch (Exception ex) { await UiHelpers.ShowAsync(XamlRoot, "迁移失败", ex.Message); }
        finally { if (IsLoaded) RefreshProgress(); }
    }

    private void PathChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) RefreshProgress();
    }

    private void RefreshProgress()
    {
        var state = _context.State;
        var live = ClientService.ActiveInstall;
        if (_wasBusy && !state.Busy)
        {
            _saved = InstallState.Load();
            RefreshCurrent();
        }
        _wasBusy = state.Busy;
        if (live != null && PathBox.Text != live.Target) PathBox.Text = live.Target;
        var target = ChosenTarget();
        var pending = _saved is { CompletedAt: null } && target != null && _saved.Matches(target);
        var job = live ?? (pending ? _saved : null);
        PathBox.IsEnabled = BrowseButton.IsEnabled = MigrationButton.IsEnabled = !state.Busy;
        MigrationButton.Visibility = Window.InstallLocked && !File.Exists(ConfigStore.ConfigFile)
            ? Visibility.Visible : Visibility.Collapsed;
        SelectButton.IsEnabled = !state.Busy && target != null;
        InstallButton.IsEnabled = !state.Busy && target != null;
        InstallButtonLabel.Text = live != null ? "安装中" : pending ? "继续安装" :
            target != null && AppEnvironment.IsClientCandidate(target) ? "重新安装" : "开始安装";
        InstallProgress.Visibility = job == null ? Visibility.Collapsed : Visibility.Visible;
        LogText.Text = state.Logs.Count == 0 ? "等待操作..." : string.Join(Environment.NewLine, state.Logs.TakeLast(40));
        if (job == null) return;
        InstallBar.Value = job.Progress;
        InstallPercent.Text = $"{job.Progress}%";
        InstallPhase.Text = live != null ? job.Step : "上次停在 · " + job.Step;
        var detail = live != null ? $"开始于 {job.StartedAt.LocalDateTime:HH:mm:ss}" :
            $"保存于 {job.UpdatedAt.LocalDateTime:MM-dd HH:mm} · 继续时会重新校验已下载的文件";
        var recent = job.Downloads.LastOrDefault();
        if (recent != null)
            detail += $" · {recent.Step}平均速度 {recent.AverageBytesPerSecond / 1048576.0:F2} MB/s";
        InstallDetail.Text = detail;
    }

    private void BackToLaunch(object sender, RoutedEventArgs e) => AppServices.Navigate("launch");

    private void RefreshCurrent()
    {
        var client = _context.State.Client;
        CurrentClientText.Text = string.IsNullOrWhiteSpace(client.Path)
            ? "当前没有已配置的 SweetPotatoClient。"
            : "目录：" + client.Path;
        CurrentVersionText.Text = string.IsNullOrWhiteSpace(client.LocalVersion)
            ? "版本：未设置"
            : "上次应用：" + client.LocalVersion + "\nPCL：" + (client.PclExists ? (client.PclReadOnly ? "只读锁定" : "已解锁") : "不存在");
    }

    private void CheckUpdateClicked(object sender, RoutedEventArgs e) => AppServices.Navigate("client");

    private async void BrowseClicked(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) PathBox.Text = folder;
    }

    private async void InstallClicked(object sender, RoutedEventArgs e)
    {
        if (_context.State.Busy || ChosenTarget() is not { } target) return;
        if (_saved is { CompletedAt: null } && !_saved.Matches(target) &&
            !await UiHelpers.ConfirmAsync(XamlRoot, "在新位置安装？",
                "此操作会替换上一次续装记录，原目录的文件会保留。\n" + _saved.Target, "开始新安装")) return;
        var reinstall = AppEnvironment.IsClientCandidate(target) && ClientService.PendingRuntime(target) == null;
        if (reinstall && !await UiHelpers.ConfirmAsync(XamlRoot, "重新安装整合包？",
            "下载完成后，原目录会改名为同级备份目录。存档和自定义文件保留在备份中，需要手动迁回。\n" + target, "重新安装")) return;
        InstallButton.IsEnabled = false;
        try
        {
            var ok = await _context.InstallAsync(target, reinstall);
            if (!IsLoaded) return;
            if (ok) await CompleteAsync();
            else await UiHelpers.ShowAsync(XamlRoot, "安装未完成", string.Join(Environment.NewLine, _context.State.Logs.TakeLast(30)));
        }
        finally
        {
            if (IsLoaded) RefreshProgress();
        }
    }

    private async void SelectClicked(object sender, RoutedEventArgs e)
    {
        if (_context.State.Busy || InstallPaths.Resolve(PathBox.Text, importing: true) is not { } target) return;
        try
        {
            if (await _context.SelectAsync(target)) await CompleteAsync();
            else await UiHelpers.ShowAsync(XamlRoot, "未能导入整合包",
                "请确认 SweetPotatoClient.json 和 SweetPotatoClient.jar 完整可读。未完成安装的目录请继续安装。");
        }
        catch (Exception ex) { await UiHelpers.ShowAsync(XamlRoot, "导入失败", ex.Message); }
    }

    private async Task CompleteAsync()
    {
        if (!_context.State.Client.Exists || !MinecraftLauncher.ReadableClient(_context.State.ClientPath))
        {
            await UiHelpers.ShowAsync(XamlRoot, "整合包仍不可用", _context.State.Client.Error ?? "请重新检查安装路径。");
            return;
        }
        if (Window.InstallLocked) await _context.LoadAvatarAsync();
        await Window.EnterClientAsync();
    }
}
