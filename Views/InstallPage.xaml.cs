using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class InstallPage : Page
{
    private readonly ManagerContext _context;
    private InstallState? _saved;
    private bool _wasBusy;

    public InstallPage()
    {
        InitializeComponent();
        _context = AppServices.RequireContext();
        Loaded += (_, _) =>
        {
            _saved = ClientService.ActiveInstall ?? InstallState.Load();
            PathBox.Text = _saved is { CompletedAt: null } ? _saved.Target : _context.State.ClientPath;
            _context.StateChanged += RefreshProgress;
            RefreshProgress();
            RefreshCurrent();
        };
        Unloaded += (_, _) => _context.StateChanged -= RefreshProgress;
    }

    private string? ChosenTarget()
    {
        var path = PathBox.Text.Trim();
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            var chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return Path.GetFileName(chosen).Equals("SweetPotatoClient", StringComparison.OrdinalIgnoreCase)
                ? chosen : Path.Combine(chosen, "SweetPotatoClient");
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException) { return null; }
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
        PathBox.IsEnabled = BrowseButton.IsEnabled = SelectButton.IsEnabled = !state.Busy;
        InstallButton.IsEnabled = !state.Busy && target != null;
        InstallButtonLabel.Text = live != null ? "安装中" : pending ? "继续安装" : "开始安装";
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
        InstallButton.IsEnabled = false;
        try
        {
            var ok = await _context.InstallAsync(target);
            if (!IsLoaded) return;
            if (ok) AppServices.Navigate("home");
            else await UiHelpers.ShowAsync(XamlRoot, "安装未完成", string.Join(Environment.NewLine, _context.State.Logs.TakeLast(30)));
        }
        finally
        {
            if (IsLoaded) RefreshProgress();
        }
    }

    private async void SelectClicked(object sender, RoutedEventArgs e)
    {
        var folder = await UiHelpers.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        if (await _context.SelectAsync(folder))
        {
            AppServices.Navigate("home");
        }
        else
        {
            await UiHelpers.ShowAsync(XamlRoot, "不是有效客户端", "请检查目录中的 SweetPotatoClient.json 或 SweetPotatoClient.jar。");
        }
    }
}
