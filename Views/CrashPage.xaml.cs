// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Diagnostics;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace SweetPotatoManager.Views;

public sealed partial class CrashPage : Page
{
    private readonly ManagerContext _context = AppServices.RequireContext();
    private CrashReport? _manual, _shown, _lastSeen;
    private CancellationTokenSource? _import;
    private bool _picking;
    private int _generation;

    public CrashPage()
    {
        InitializeComponent();
        ListViewport.Attach(Viewport, 155);
        ReportChoice.SelectedIndex = 0;
        ReportChoice.SelectionChanged += (_, _) =>
        {
            Notice.IsOpen = false;
            Render();
        };
        Loaded += (_, _) =>
        {
            _context.CrashChanged += CrashChanged;
            if (_context.DiagnosingCrash || _context.LastCrashReport != _lastSeen)
                ReportChoice.SelectedIndex = 0;
            Render();
        };
        Unloaded += (_, _) =>
        {
            _context.CrashChanged -= CrashChanged;
            ++_generation;
            _import?.Cancel();
            Activity.Finish();
            Notice.IsOpen = false;
        };
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void BodySizeChanged(object sender, SizeChangedEventArgs e)
    {
        Body.Padding = ListLayout.Padding(e.NewSize.Width);
        CopyLabel.Visibility = Show(e.NewSize.Width >= 450);
    }

    private void CrashChanged()
    {
        if (ReportChoice.SelectedIndex == 0)
        {
            Notice.IsOpen = false;
            Render();
        }
        else
        {
            // 手动报告阅读中不抢焦点，也不覆盖当前报告和展开状态。
            ShowCurrent.Visibility = Show(!_context.DiagnosingCrash && _context.LastCrashReport != null);
        }
    }

    private void ShowCurrentClicked(object sender, RoutedEventArgs e) => ReportChoice.SelectedIndex = 0;

    private void Render()
    {
        bool manual = ReportChoice.SelectedIndex == 1;
        bool pending = !manual && _context.DiagnosingCrash;
        _shown = manual ? _manual : pending ? null : _context.LastCrashReport;
        if (!manual)
        {
            _lastSeen = _shown;
            ShowCurrent.Visibility = Visibility.Collapsed;
        }
        CopyButton.IsEnabled = _shown != null;
        Analyzing.IsActive = pending;
        Analyzing.Visibility = Show(pending);
        EmptyIcon.Visibility = Show(!pending);
        EmptyTitle.Text = pending ? "正在分析本次运行…" : "还没有游戏退出记录";
        Welcome.Visibility = Show(_shown == null);
        ReportBody.Visibility = Show(_shown != null);
        ReportScroll.ChangeView(null, 0, null, true);
        if (_shown is not { } report) return;

        var meta = new List<string> { manual ? "本地导入" : "本次运行", report.Loader };
        if (report.StartedAt is { } start) meta.Add(start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        if (report.Elapsed is { } elapsed) meta.Add("运行 " + elapsed.ToString(@"hh\:mm\:ss"));
        if (report.ExitCode is { } code) meta.Add("退出码 " + code);
        Metadata.Text = string.Join("   ·   ", meta);
        StatusIcon.Glyph = report.StoppedByUser ? "\uE946" : report.NormalExit ? "\uF107" :
            report.Findings.Length > 0 ? "\uF105" : "\uE946";
        SummaryText.Text = report.Summary;
        OpenArchive.Visibility = Show(report.ExportPath != null);
        CauseBox.Visibility = Show(!string.IsNullOrWhiteSpace(report.RootCause));
        CauseText.Text = report.RootCause ?? "";
        Warnings.Message = string.Join(Environment.NewLine, report.Warnings);
        Warnings.IsOpen = report.Warnings.Length > 0;
        Warnings.Visibility = Show(Warnings.IsOpen);
        Findings.ItemsSource = report.Findings.Select((item, i) => new CrashFindingRow(item, i == 0, report.Summary)).ToArray();
        Findings.Visibility = Show(report.Findings.Length > 0);

        Chain.IsExpanded = Sources.IsExpanded = false;
        Chain.Visibility = Show(report.ExceptionChain.Length > 1);
        Chain.Header = $"异常链 · {report.ExceptionChain.Length} 层";
        ChainText.Text = string.Join("\n\n", report.ExceptionChain.Select((line, i) =>
            $"{i + 1} · {(i == report.ExceptionChain.Length - 1 ? "根异常" : "连锁异常")}\n{line}"));
        Sources.Visibility = Show(report.Sources.Length > 0);
        Sources.Header = $"分析来源 · {report.Sources.Length} 份";
        SourceText.Text = string.Join(Environment.NewLine, report.Sources);
    }

    private void Notify(InfoBarSeverity severity, string message)
    {
        Notice.Severity = severity;
        Notice.Message = message;
        Notice.IsOpen = true;
    }

    private async void ImportClicked(object sender, RoutedEventArgs e)
    {
        if (_picking || AppServices.MainWindow is not { } window) return;
        var generation = ++_generation;
        _picking = true;
        ImportButton.IsEnabled = false;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            foreach (var extension in new[] { ".log", ".txt", ".gz", ".zip" }) picker.FileTypeFilter.Add(extension);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
            var files = await picker.PickMultipleFilesAsync();
            if (files.Count > 0 && IsLoaded && generation == _generation)
                await ImportAsync(files.Select(f => f.Path).ToArray());
        }
        catch (Exception)
        {
            if (IsLoaded && generation == _generation)
                Notify(InfoBarSeverity.Error, "无法打开文件选择器。请尝试将本地报告拖入此页。");
        }
        finally
        {
            _picking = false;
            ImportButton.IsEnabled = _import == null;
        }
    }

    private void FilesDragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "在本机分析";
        e.Handled = true;
    }

    private async void FilesDropped(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var generation = ++_generation;
        var deferral = e.GetDeferral();
        string[] paths;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            paths = items.OfType<StorageFile>().Select(f => f.Path).ToArray();
        }
        catch (Exception)
        {
            if (IsLoaded && generation == _generation)
                Notify(InfoBarSeverity.Error, "无法读取拖入的文件。请点击「导入报告」选择本地文件。");
            return;
        }
        finally { deferral.Complete(); }
        if (IsLoaded && generation == _generation) await ImportAsync(paths);
    }

    private async Task ImportAsync(string[] paths)
    {
        if (paths.Length == 0)
        {
            Notify(InfoBarSeverity.Warning, "请拖入日志或报告文件，不支持直接读取文件夹。");
            return;
        }

        // 只允许最近一次导入更新界面；新拖入的报告可以替换正在分析的任务。
        var generation = ++_generation;
        _import?.Cancel();
        using var source = _import = new CancellationTokenSource();
        Notice.IsOpen = false;
        ImportButton.IsEnabled = ReportChoice.IsEnabled = ShowCurrent.IsEnabled = false;
        Activity.Start("正在读取并分析本地报告…", source);
        try
        {
            var report = await _context.ImportCrashAsync(paths, source.Token);
            source.Token.ThrowIfCancellationRequested();
            if (generation != _generation || !IsLoaded) return;
            if (report.Sources.Length == 0)
            {
                Notify(InfoBarSeverity.Warning, report.Warnings.FirstOrDefault() ?? "文件中没有可分析的日志。");
                return;
            }
            _manual = report;
            ManualOption.IsEnabled = true;
            if (ReportChoice.SelectedIndex == 1) Render();
            else ReportChoice.SelectedIndex = 1;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            if (generation == _generation && IsLoaded) Notify(InfoBarSeverity.Informational, "已取消导入。");
        }
        catch (Exception)
        {
            // 异常文本可能包含路径、用户名或归档成员名。
            if (generation == _generation && IsLoaded)
                Notify(InfoBarSeverity.Error, "无法分析报告。请确认文件可读，或单独导入日志与崩溃报告。");
        }
        finally
        {
            if (_import == source)
            {
                _import = null;
                Activity.Finish();
                ImportButton.IsEnabled = !_picking;
                ReportChoice.IsEnabled = ShowCurrent.IsEnabled = true;
            }
        }
    }

    private void OpenArchiveClicked(object sender, RoutedEventArgs e)
    {
        if (_shown?.ExportPath is not { } path) return;
        try
        {
            if (!CrashReader.LocalFile(path)) throw new IOException();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetDirectoryName(path)!)
                { UseShellExecute = true })?.Dispose();
        }
        catch (Exception) { Notify(InfoBarSeverity.Warning, "无法打开目录，请检查错误报告是否已移动。"); }
    }

    private void CopyClicked(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } report) return;
        try
        {
            var data = new DataPackage();
            data.SetText(CrashPresentation.Format(report));
            var options = new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false };
            if (Clipboard.SetContentWithOptions(data, options))
            {
                Notify(InfoBarSeverity.Success, "已复制脱敏摘要。分享前请再次核对内容。");
                return;
            }
        }
        catch (Exception) { }
        Notify(InfoBarSeverity.Warning, "剪贴板暂时不可用，请稍后重试。");
    }
}

public sealed class CrashFindingRow(CrashFinding finding, bool first, string summary)
{
    public string Title => first && summary == finding.Title ? "建议操作" : finding.Title;
    public string ConfidenceText => $"置信度 {finding.Confidence}%";
    public double Confidence => finding.Confidence;
    public Visibility SuspectsVisible => finding.Suspects.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Suspects => "嫌疑模组　" + string.Join("、", finding.Suspects);
    public string Steps => string.Join("\n", finding.Solutions.Select((step, index) => $"{index + 1}. {step}"));
    public string EvidenceHeading => $"判断依据 · {finding.Evidence.Length} 条";
    public string Evidence => string.Join("\n\n", finding.Evidence);
    public bool ShowEvidence => first;
}
