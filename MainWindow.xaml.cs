using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SweetPotatoManager.Services;
using SweetPotatoManager.Views;
using SweetPotatoManager.Services.Updates;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;

namespace SweetPotatoManager;

public sealed partial class MainWindow : Window
{
    private readonly ManagerContext _context;
    private bool _initialized;
    private readonly Task<string?>? _startupCheck;
    private string _currentTag = "";
    internal event Action? WindowActivityChanged;
    public bool IsWindowActive { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        AppServices.MainWindow = this;
        _context = new ManagerContext(DispatcherQueue);
        AppServices.Context = _context;
        _context.StateChanged += UpdateChrome;
        _context.ManagerChanged += UpdateChrome;
        Activated += (_, e) =>
        {
            IsWindowActive = e.WindowActivationState != WindowActivationState.Deactivated;
            WindowActivityChanged?.Invoke();
        };
        _context.ConfirmNeoForgeAsync = () => UiHelpers.ConfirmAsync(RootGrid.XamlRoot,
            "NeoForge 安装不完整", "共享目录缺少 NeoForge 21.1.264 补丁或校验不符。是否从整合包补全？已有异常文件将备份。", "修复并重试");
        _context.PickAssetsAsync = async folder => await UiHelpers.ConfirmAsync(RootGrid.XamlRoot,
            "游戏资源不完整", $"默认资源目录：{folder}\n可用官方启动器完成 Minecraft 1.21.1 的资源安装，再选择对应的 .minecraft\\assets 文件夹。管理器将直接读取该目录。", "选择 assets")
            ? await UiHelpers.PickFolderAsync() : null;
        _context.ConfirmLibraryRepairAsync = (count, bytes, folder) => UiHelpers.ConfirmAsync(RootGrid.XamlRoot,
            "补全游戏依赖", $"发现 {count} 个可补全的库（{bytes / 1048576.0:F1} MB）。将从 Minecraft 或 NeoForged 下载到：\n{folder}\n校验通过后写入，仅补缺失文件，再次检查后继续启动。", "下载并重试");
        _context.ConfirmMemoryAsync = async maximum =>
        {
            LaunchPage.SampleMemory(out var used, out var total);
            var available = (total - used) / (1024 * 1024);
            if (total == 0 || available >= (ulong)maximum) return true;
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "可用内存偏低",
                Content = $"当前可用物理内存约 {available} MB，游戏最大内存为 {maximum} MB。继续启动可能影响系统响应。",
                PrimaryButtonText = "继续启动", SecondaryButtonText = "调整内存", CloseButtonText = "取消"
            };
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Secondary) Navigate("launch");
            return choice == ContentDialogResult.Primary;
        };
        _context.BeforeManagerRestart = () => _settingsPage?.ResolveDraftsAsync(RootGrid.XamlRoot, "更新管理器") ?? Task.FromResult(true);
        AppWindow.Closing += OnManagerClosing;
        _context.BeforeClientChange = () => _settingsPage?.ResolveDraftsAsync(RootGrid.XamlRoot, "切换客户端", refreshOnDiscard: true) ?? Task.FromResult(true);
        _context.AskProxyFailureAsync = async () =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "网络代理未就绪",
                Content = "本次直连可能无法到达服务器。可重试连接，或不带目标进入游戏主菜单。",
                PrimaryButtonText = "重试连接", SecondaryButtonText = "普通启动", CloseButtonText = "取消启动"
            };
            return await dialog.ShowAsync() switch
            {
                ContentDialogResult.Primary => ProxyFailureChoice.Retry,
                ContentDialogResult.Secondary => ProxyFailureChoice.Normal,
                _ => ProxyFailureChoice.Cancel
            };
        };

        Title = "神秘红薯管理器";
        PaneVersion.Text = AppInfo.Version;
        ResizeAndCenter(1280, 820);
        ApplyBackdrop();
        ConfigureCaption();
        InputFocus.Attach(RootGrid, ContentFrame);

        RootGrid.SizeChanged += (_, e) =>
        {
            if (_currentTag == "home" && (e.NewSize.Width < 1200) != (e.PreviousSize.Width < 1200))
                HomePane();
            if (_currentTag is "settings" or "content") SetSettingsPane();
        };
        _justUpdated = ManagerContext.ConfirmStartup();
        Closed += (_, _) => _updateWindow?.Close();
        // 已有配置时在激活窗口前发起检查，首次运行先让用户完成迁移。
        if (File.Exists(ConfigStore.ConfigFile)) _startupCheck = CheckStartupAsync();
        RootGrid.Loaded += MainWindow_Loaded;
    }

    private bool _closePrompt;
    private bool _exitConfirmed;
    private GameSettingsPage? _settingsPage;

    private async void OnManagerClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitConfirmed) return;
        if (_context.InstallingManager) { args.Cancel = true; return; }
        if (_context.ApplyOnExit && _context.ManagerReady && !_context.SessionActive && !_context.State.Busy)
        {
            args.Cancel = true;
            await _context.InstallManagerAsync(false);
            return;
        }
        if (_settingsPage is { HasPendingChanges: true } settings && !_context.SessionActive)
        {
            args.Cancel = true;
            if (_closePrompt) return;
            _closePrompt = true;
            try
            {
                if (await settings.ResolveDraftsAsync(RootGrid.XamlRoot, "退出管理器"))
                {
                    _exitConfirmed = true;
                    DispatcherQueue.TryEnqueue(Close);
                }
            }
            catch (Exception ex) { _context.AddLog("保留未保存的修改：" + ex.Message); }
            finally { _closePrompt = false; }
            return;
        }
        if (!_context.SessionActive) return;
        // 申请代理时不能直接退出，否则可能来不及回收本次申请的资源。
        args.Cancel = true;
        if (_closePrompt) return;
        if (_context.StartingGame)
        {
            if (sender.Presenter is OverlappedPresenter busy) busy.Minimize();
            return;
        }
        _closePrompt = true;
        try
        {
            var network = _context.EmbeddedProxy is { HasExited: false } || _context.OwnsLaunchProxy;
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "游戏仍在运行",
                Content = (network ? "完全退出可能中断游戏的代理连接。" : "") +
                    "最小化可继续记录游戏状态并在结束后清理本次启动的资源。",
                PrimaryButtonText = "最小化", SecondaryButtonText = "完全退出", CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && sender.Presenter is OverlappedPresenter presenter)
                presenter.Minimize();
            if (result != ContentDialogResult.Secondary) return;
            if (_settingsPage != null && !await _settingsPage.ResolveDraftsAsync(RootGrid.XamlRoot, "退出管理器")) return;
            await _context.ReleaseAutoProxyAsync();
            _exitConfirmed = true;
            Close();
        }
        catch (Exception ex) { _context.AddLog("关闭管理器未完成：" + ex.Message); }
        finally { _closePrompt = false; }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        var explicitClient = Environment.GetCommandLineArgs()
            .FirstOrDefault(a => a.StartsWith("--client=", StringComparison.OrdinalIgnoreCase))
            ?.Substring("--client=".Length);

        if (!File.Exists(ConfigStore.ConfigFile) && Velopack.Locators.VelopackLocator.Current.CurrentlyInstalledVersion != null)
            await OfferMigrationAsync();
        var check = _startupCheck ?? CheckStartupAsync();
        await _context.InitializeAsync(explicitClient);
        UpdateChrome();

        if (ConfigStore.IsNewConfig)
        {
            await ShowFirstRunSetupAsync();
        }

        if (!MinecraftLauncher.ReadableClient(_context.State.ClientPath))
        {
            ShowInstall();
            ShowInfo("没有找到 SweetPotatoClient，请先安装或选择已有客户端。", InfoBarSeverity.Warning);
        }
        else
        {
            ForceHome();
        }

        var welcome = ContentFrame.Content is OverviewPage home ? home.WelcomeTodayAsync() : Task.CompletedTask;
        await StartupUpdates.RunAsync(check, welcome, ShowStartupUpdateAsync,
            () => RootGrid.IsLoaded && _currentTag != "client" ? _context.CheckReleaseAsync() : Task.CompletedTask);
    }

    private async Task<string?> CheckStartupAsync()
    {
        var config = await Task.Run(() => ConfigStore.Current);
        var tag = config.AutoCheckManager ? await _context.CheckManagerAsync(true) : null;
        return tag ?? (_justUpdated && config.ShowManagerNotesAfterUpdate ? AppInfo.Version : null);
    }

    private readonly bool _justUpdated;
    private ManagerUpdateWindow? _updateWindow;
    private string? _lastShownTag;

    private async Task<bool> ShowStartupUpdateAsync(string tag)
    {
        var installed = _justUpdated && tag == AppInfo.Version;
        while (RootGrid.IsLoaded && (installed || _context.State.Manager is { UpdateAvailable: true } offer && offer.LatestTag == tag))
        {
            if (_updateWindow != null) return await _updateWindow.Completion;
            if (_lastShownTag == tag) break;
            if (IsWindowActive && RootGrid.XamlRoot is { } root &&
                ContentFrame.Content is not OverviewPage { ShowingWelcome: true } &&
                !VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => p.Child is ContentDialog))
                return await OpenUpdateWindow(false, installed);
            await Task.Delay(200);
        }
        return false;
    }

    internal void ShowManagerUpdate() => _ = OpenUpdateWindow(true, false);

    private Task<bool> OpenUpdateWindow(bool manual, bool installed)
    {
        if (_updateWindow is { } active)
        {
            active.Activate();
            return active.Completion;
        }
        try
        {
            var window = new ManagerUpdateWindow(_context, installed);
            _updateWindow = window;
            window.Closed += (_, _) =>
            {
                _lastShownTag = window.DisplayedTag;
                _updateWindow = null;
            };
            window.Present(this, manual);
            return window.Completion;
        }
        catch (Exception ex)
        {
            _updateWindow?.Close();
            _context.AddLog("无法打开管理器更新窗口：" + ex.Message);
            ShowInfo("无法打开更新窗口，请稍后重试。", InfoBarSeverity.Warning);
            return Task.FromResult(false);
        }
    }

    private async Task OfferMigrationAsync()
    {
        var root = Velopack.Locators.VelopackLocator.Current.RootAppDir!;
        var oldPath = Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{5A317F1C-F653-40C3-B14A-27042C98DA0F}_is1",
            "InstallLocation", null) as string;
        var found = new[] { root == null ? null : Path.Combine(root, "Data"), root, oldPath, Path.Combine(AppEnvironment.LocalAppData, "SweetPotatoClient-Manager"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SweetPotato Manager") }
            .OfType<string>().Where(p => Path.IsPathFullyQualified(p)).Select(p => Path.Combine(p, "Config"))
            .FirstOrDefault(p => File.Exists(Path.Combine(p, "config.yaml")));
        while (true)
        {
            var prompt = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "接续旧版管理器",
                Content = (found == null ? "可选择旧版安装目录或 Config 文件夹。" : "检测到旧配置：\n" + found) +
                    "\n将复制设置、账号登录信息和首页布局，保留原文件和游戏实例。请仅导入自己的配置。便携版和安装版共用当前 Windows 用户的配置。",
                PrimaryButtonText = found == null ? "选择旧版目录" : "导入此配置",
                SecondaryButtonText = found == null ? "" : "选择其他目录", CloseButtonText = "全新配置"
            };
            var choice = await prompt.ShowAsync();
            if (choice == ContentDialogResult.None) return;
            try
            {
                var path = choice == ContentDialogResult.Primary && found != null ? found : await UiHelpers.PickFolderAsync();
                if (path == null) continue;
                if (!File.Exists(Path.Combine(path, "config.yaml")))
                    path = File.Exists(Path.Combine(path, "Data", "Config", "config.yaml"))
                        ? Path.Combine(path, "Data", "Config") : Path.Combine(path, "Config");
                await Task.Run(() => ManagerMigration.Import(path, ConfigStore.ConfigDirectory));
                return;
            }
            catch (Exception ex) { await UiHelpers.ShowAsync(RootGrid.XamlRoot, "导入失败，原配置未改动", ex.Message); }
        }
    }

    private async Task ShowFirstRunSetupAsync()
    {
        var config = ConfigStore.Current;
        var pathBox = new TextBox
        {
            Text = config.ClientPath,
            PlaceholderText = @"例如 D:\minecraft\.minecraft\versions\SweetPotatoClient",
        };
        var repositoryBox = new TextBox
        {
            Text = AppInfo.NormalizeClientRepository(config.Repository),
            PlaceholderText = AppInfo.ClientRepositoryGit,
        };
        var errorText = new TextBlock
        {
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 185, 28, 28)),
            FontSize = 12,
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        var browse = new Button { Content = "浏览..." };
        browse.Click += async (_, _) =>
        {
            var folder = await UiHelpers.PickFolderAsync();
            if (!string.IsNullOrWhiteSpace(folder)) pathBox.Text = folder;
        };
        var pathRow = new Grid { ColumnSpacing = 8 };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathRow.Children.Add(pathBox);
        Grid.SetColumn(browse, 1);
        pathRow.Children.Add(browse);

        var firstPanel = new StackPanel { Spacing = 10, MinWidth = 500 };
        firstPanel.Children.Add(new TextBlock
        {
            Text = "选择已有整合包或留空，稍后可在安装页下载。玩家档案在首页选择。",
            TextWrapping = TextWrapping.Wrap,
        });
        firstPanel.Children.Add(FieldLabel("整合包路径"));
        firstPanel.Children.Add(pathRow);
        firstPanel.Children.Add(FieldLabel("Git 仓库地址"));
        firstPanel.Children.Add(repositoryBox);
        firstPanel.Children.Add(new TextBlock
        {
            Text = "默认使用 Forgejo 的 SweetPotatoClient Git 地址；可改为镜像或自建仓库。",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 116, 139)),
        });
        firstPanel.Children.Add(errorText);

        var first = new ContentDialog
        {
            Title = "首次启动 · 整合包与仓库",
            Content = firstPanel,
            PrimaryButtonText = "保存",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
        };
        if (await first.ShowAsync() != ContentDialogResult.Primary)
        {
            ConfigStore.MarkConfigured();
            return;
        }

        var client = pathBox.Text.Trim();
        var repository = repositoryBox.Text.Trim();
        if (!repository.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !repository.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(repository, UriKind.Absolute, out var repoUri) ||
            string.IsNullOrWhiteSpace(repoUri.Host))
        {
            errorText.Text = "Git 仓库地址必须是有效的 http(s) 地址。";
            errorText.Visibility = Visibility.Visible;
            await UiHelpers.ShowAsync(RootGrid.XamlRoot, "仓库地址无效", errorText.Text);
            return;
        }
        repository = AppInfo.NormalizeClientRepository(repository);
        ConfigStore.Update(c =>
        {
            c.ClientPath = client;
            c.Repository = repository;
        });
        if (!string.IsNullOrWhiteSpace(client) && Directory.Exists(client))
        {
            LegacyMigrator.MigrateClient(client);
        }

        ConfigStore.MarkConfigured();
        _context.State.ClientPath = client;
        await _context.RefreshClientAsync();
        _context.AddLog("首次配置已保存：" + ConfigStore.ConfigFile);
    }

    private static TextBlock FieldLabel(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 116, 139)),
    };

    private async Task EnsureServerSessionAsync()
    {
        var config = ConfigStore.Current;
        if (string.IsNullOrWhiteSpace(config.PlayerName) || string.IsNullOrWhiteSpace(config.ServerAddress)) return;
        ShowInfo("正在连接 SweetPotato 登录服务器…", InfoBarSeverity.Informational);
        var boot = await _context.ReportServerBootAsync();
        if (boot.IsNetworkError || boot.Status is "invalid_address" or "no_player" or "invalid_response")
        {
            ShowInfo(boot.Message.Length > 0 ? boot.Message : "服务器连接失败，已跳过本次上报。", InfoBarSeverity.Warning);
            return;
        }
        if (boot.Authenticated)
        {
            await VerifyServerSessionAsync();
            return;
        }
        if (boot.Status == "login_required")
        {
            if (await PromptServerLoginAsync()) await VerifyServerSessionAsync();
            return;
        }
        if (boot.Status == "registration_required")
        {
            if (await PromptServerRegisterAsync()) await VerifyServerSessionAsync();
            return;
        }
        ShowInfo(boot.Message.Length > 0 ? boot.Message : "服务器返回：" + boot.Status, InfoBarSeverity.Warning);
    }

    public Task ReconnectServerAsync() => EnsureServerSessionAsync();

    private async Task VerifyServerSessionAsync()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var session = await _context.CheckServerSessionAsync();
            if (session.Authenticated)
            {
                ShowInfo($"服务器已连接：{ConfigStore.Current.PlayerName} · {ServerLinkService.DisplayUrl(ConfigStore.Current.ServerAddress, ConfigStore.Current.ServerTls)}", InfoBarSeverity.Success);
                return;
            }
            if (session.Status == "cookie_expired" || session.ReloginRequired)
            {
                ShowInfo("登录 Cookie 已过期，请重新登录。", InfoBarSeverity.Warning);
                if (!await PromptServerLoginAsync()) return;
                continue;
            }
            ShowInfo(session.Message.Length > 0 ? session.Message : "服务器会话校验失败。", InfoBarSeverity.Warning);
            return;
        }
        ShowInfo("重新登录后仍无法通过 Cookie 校验。", InfoBarSeverity.Warning);
    }

    private async Task<bool> PromptServerLoginAsync()
    {
        var config = ConfigStore.Current;
        while (true)
        {
            var passwordBox = new PasswordBox { PlaceholderText = "AuthMe 密码" };
            var panel = new StackPanel { Spacing = 10, MinWidth = 420 };
            panel.Children.Add(new TextBlock
            {
                Text = $"请输入 {config.PlayerName} 的 AuthMe 密码，登录 {ServerLinkService.DisplayUrl(config.ServerAddress, config.ServerTls)}。",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(passwordBox);
            panel.Children.Add(new TextBlock
            {
                Text = "密码只用于本次 AuthMe 校验，不会写入配置文件或日志。",
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 116, 139)),
            });
            var dialog = new ContentDialog
            {
                Title = "登录 SweetPotato 服务器",
                Content = panel,
                PrimaryButtonText = "登录",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
            var result = await _context.LoginServerAsync(passwordBox.Password);
            if (result.Authenticated)
            {
                ShowInfo("登录成功，欢迎回来。", InfoBarSeverity.Success);
                return true;
            }
            if (result.Status == "registration_required" || result.Registered == false && result.HttpStatus == 409)
            {
                return await PromptServerRegisterAsync();
            }
            if (result.IsNetworkError || result.HttpStatus >= 500 || result.HttpStatus == 429)
            {
                await UiHelpers.ShowAsync(RootGrid.XamlRoot, "登录失败", result.Message.Length > 0 ? result.Message : "服务器暂不可用");
                return false;
            }
            await UiHelpers.ShowAsync(RootGrid.XamlRoot, "登录失败", result.Message.Length > 0 ? result.Message : "密码错误，请重试。");
        }
    }

    private async Task<bool> PromptServerRegisterAsync()
    {
        if (!await UiHelpers.ConfirmAsync(RootGrid.XamlRoot, "尚未注册",
                $"{ConfigStore.Current.PlayerName} 尚未在 AuthMe 注册。是否现在通过服务器注册接口设置密码？", "现在注册"))
            return false;
        while (true)
        {
            var passwordBox = new PasswordBox { PlaceholderText = "密码（4-128 字符）" };
            var confirmBox = new PasswordBox { PlaceholderText = "再次输入密码" };
            var panel = new StackPanel { Spacing = 8, MinWidth = 420 };
            panel.Children.Add(new TextBlock
            {
                Text = $"为 {ConfigStore.Current.PlayerName} 设置 AuthMe 密码。注册成功后会自动登录。",
                TextWrapping = TextWrapping.Wrap,
            });
            panel.Children.Add(passwordBox);
            panel.Children.Add(confirmBox);
            var dialog = new ContentDialog
            {
                Title = "注册 AuthMe 账号",
                Content = panel,
                PrimaryButtonText = "注册",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
            if (passwordBox.Password.Length < 4 || passwordBox.Password.Length > 128)
            {
                await UiHelpers.ShowAsync(RootGrid.XamlRoot, "密码长度不足", "密码长度需为 4 到 128 个字符。");
                continue;
            }
            if (passwordBox.Password != confirmBox.Password)
            {
                await UiHelpers.ShowAsync(RootGrid.XamlRoot, "密码不一致", "两次输入的密码不一致。");
                continue;
            }
            var result = await _context.RegisterServerAsync(passwordBox.Password, confirmBox.Password);
            if (result.Authenticated)
            {
                ShowInfo("注册并登录成功。", InfoBarSeverity.Success);
                return true;
            }
            if (result.Status == "already_registered")
            {
                return await PromptServerLoginAsync();
            }
            if (result.IsNetworkError || result.HttpStatus >= 500)
            {
                await UiHelpers.ShowAsync(RootGrid.XamlRoot, "注册失败", result.Message.Length > 0 ? result.Message : "服务器暂不可用");
                return false;
            }
            await UiHelpers.ShowAsync(RootGrid.XamlRoot, "注册失败", result.Message.Length > 0 ? result.Message : "AuthMe 拒绝注册。");
        }
    }
    internal Grid HomeOverlay => RootGrid;

    private void SetSettingsPane()
    {
        var narrow = RootGrid.ActualWidth < 1100;
        var mode = narrow ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
        if (NavView.PaneDisplayMode == mode) return;
        NavView.PaneDisplayMode = mode;
        NavView.IsPaneOpen = !narrow;
    }

    private void HomePane()
    {
        bool compact = RootGrid.ActualWidth is > 0 and < 1200;
        NavView.PaneDisplayMode = compact ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
        NavView.IsPaneOpen = !compact;
    }

    private void ForceHome()
    {
        if (NavView.MenuItems.Count == 0) return;
        var overview = NavView.MenuItems[0] as NavigationViewItem;
        if (overview == null) return;
        NavView.SelectedItem = overview;
        _currentTag = "home";
        if (ContentFrame.CurrentSourcePageType != typeof(OverviewPage))
        {
            ContentFrame.Navigate(typeof(OverviewPage));
        }
    }

    private void ApplyBackdrop()
    {
        try
        {
            SystemBackdrop = new MicaBackdrop();
        }
        catch
        {
            // Windows 10 / 不支持 Mica 时使用默认背景
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void ResizeAndCenter(int width, int height)
    {
        try
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            var scale = Math.Max(1, GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d);
            width = Math.Min((int)(width * scale), area.WorkArea.Width - 32);
            height = Math.Min((int)(height * scale), area.WorkArea.Height - 32);
            AppWindow.Resize(new SizeInt32(width, height));
            AppWindow.Move(new PointInt32(
                area.WorkArea.X + (area.WorkArea.Width - width) / 2,
                area.WorkArea.Y + (area.WorkArea.Height - height) / 2));
        }
        catch
        {
            // 原型不因窗口 API 失败而退出
        }
    }

    public void Navigate(string tag)
    {
        var section = tag.StartsWith("option:") ? tag : tag.ToLowerInvariant();
        if (section == "identity")
        {
            ShowHome();
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ContentFrame.Content is OverviewPage overview) overview.ShowProfiles();
            });
            return;
        }
        if (section is "install" or "launch" or "java" or "config" or "session" or "common" or "memory" or "fullscreen" or "size" or "proxy"
            || section.StartsWith("option:")) tag = "settings";
        var item = NavView.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
        if (item == null) return;
        NavView.SelectedItem = item;
        NavigateTag(tag);
        if (ContentFrame.Content is GameSettingsPage settings) settings.OpenSection(section);
    }

    private void NavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_initialized) return;
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            NavigateTag(tag);
        }
    }

    private HistoryEntry? _restore;
    private string? _versionPath;

    internal void ShowVersions(string path)
    {
        _versionPath = path;
        try { Navigate("history"); }
        finally { _versionPath = null; }
    }
    private readonly List<Page> _updatePages = [];

    internal void PreviewRestore(HistoryEntry entry)
    {
        _restore = entry;
        try { Navigate("client"); }
        finally { _restore = null; }
    }

    private void NavigateTag(string tag)
    {
        bool needsInstall = tag == "settings" && !MinecraftLauncher.ReadableClient(ConfigStore.Current.ClientPath);
        if ((tag != "settings" || needsInstall == (ContentFrame.Content is InstallPage)) &&
            string.Equals(_currentTag, tag, StringComparison.OrdinalIgnoreCase) &&
            ContentFrame.Content != null)
        {
            return;
        }
        _currentTag = tag;
        var pageType = tag switch
        {
            "client" => typeof(ClientPage),
            "history" => typeof(HistoryPage),
            "settings" => needsInstall ? typeof(InstallPage) : typeof(GameSettingsPage),
            "content" => typeof(GameOptionsPage),
            "launch" => typeof(GameSettingsPage),
            "install" => typeof(GameSettingsPage),
            "crash" => typeof(CrashPage),
            "tools" => typeof(ToolsPage),
            "about" => typeof(AboutPage),
            _ => typeof(OverviewPage),
        };
        // Keep the list wide enough for the item, state and actions at desktop scaling.
        var updates = tag is "client" or "history";
        if (!updates && !_context.State.Busy) ResetUpdatePages();
        NavView.PaneDisplayMode = updates ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
        NavView.IsPaneOpen = !updates;
        if (tag == "home") HomePane();
        if (tag is "settings" or "content") SetSettingsPane();
        ContentFrame.Navigate(pageType, tag == "client" ? (object?)_restore : tag == "history" ? (_homeBackup ? (object)true : _versionPath) : null);
        if (ContentFrame.Content is GameSettingsPage page) _settingsPage = page;
        if (updates && ContentFrame.Content is Page current && !_updatePages.Contains(current))
        {
            _updatePages.Add(current);
        }
    }

    internal void CreateHomeBackup()
    {
        _homeBackup = true;
        try { Navigate("history"); }
        finally { _homeBackup = false; }
    }
    private bool _homeBackup;

    public void ShowHome()
    {
        Navigate("home");
    }

    private void ResetUpdatePages()
    {
        foreach (var page in _updatePages) page.NavigationCacheMode = NavigationCacheMode.Disabled;
        _updatePages.Clear();
    }

    public void ShowInstall() => Navigate("install");

    public void ShowInfo(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        GlobalInfo.Severity = severity;
        GlobalInfo.Message = message;
        GlobalInfo.IsOpen = true;
    }

    private void ProfileSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < 110;
        CompactProfile.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        PlayerCard.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    private int _avatarRevision = -1;
    private void UpdateChrome()
    {
        PanePlayerName.Text = string.IsNullOrWhiteSpace(_context.State.PlayerName)
            ? "选择玩家档案"
            : _context.State.PlayerName;
        PaneVersion.Text = _context.ManagerReady ? "新版已就绪 · 更新和下载" : AppInfo.Version;
        CompactPlayer.DisplayName = _context.State.PlayerName;
        if (_avatarRevision != _context.AvatarRevision)
        {
            _avatarRevision = _context.AvatarRevision;
            CompactPlayer.ProfilePicture = UiHelpers.LoadBitmap(_context.AvatarPath);
        }
        ToolTipService.SetToolTip(CompactPlayer, PanePlayerName.Text);
        var updates = _currentTag is "client" or "history";
        if (!updates && !_context.State.Busy && _updatePages.Count > 0) ResetUpdatePages();
        if (_context.State.Busy && !updates)
        {
            GlobalInfo.Severity = InfoBarSeverity.Informational;
            GlobalInfo.Message = $"{_context.State.Phase} · {_context.State.Progress}%";
            GlobalInfo.IsOpen = true;
        }
        else if (GlobalInfo.Message?.StartsWith("没有找到", StringComparison.Ordinal) == true)
        {
            // 保留安装提示
        }
        else
        {
            GlobalInfo.IsOpen = false;
            GlobalInfo.Message = "";
        }
    }


}
