using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SweetPotatoManager.Services;
using Windows.ApplicationModel.DataTransfer;
using Accounts = SweetPotatoManager.Services.PlayerAccountService;

namespace SweetPotatoManager.Views;

internal sealed partial class PlayerProfileDialogs
{
    private async Task OfflineAsync()
    {
        var name = await NameAsync(null);
        if (name is not null) Accounts.SetOffline(name);
    }

    private async Task<string?> NameAsync(string? previous)
    {
        int min = previous is null ? 1 : 3;
        var input = new TextBox { Header = "玩家名", Text = previous ?? "", MaxLength = 16 };
        var message = Note("");
        var panel = new StackPanel { Spacing = 8, MinWidth = 280 };
        panel.Children.Add(input);
        panel.Children.Add(message);
        var dialog = Dialog(previous == null ? "新建离线档案" : "修改玩家名", panel, previous == null ? "创建" : "下一步");
        var reserved = Accounts.ListArchives().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (previous != null) reserved.Remove(previous);
        void Validate()
        {
            var name = input.Text.Trim();
            string? error = name.Length < min || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
                ? $"请输入 {min}–16 位字母、数字或下划线。"
                : reserved.Contains(name) ? "已有同名档案，请选择其他名称。"
                : previous == name ? "请输入新的玩家名。" : null;
            dialog.IsPrimaryButtonEnabled = error == null;
            message.Text = error ?? (previous == null ? "该档案仅保存在本机。" : "正版改名可能会触发冷却期。");
        }
        input.TextChanged += (_, _) => Validate();
        dialog.Opened += (_, _) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
        Validate();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private async Task MicrosoftAsync()
    {
        if (!MicrosoftAuthService.HasClientId)
        {
            await UiHelpers.ShowAsync(_root, "无法使用正版登录", "尚未配置 Microsoft OAuth 客户端 ID。请设置 MS_CLIENT_ID 环境变量后重新打开管理器。");
            return;
        }
        var choice = Dialog("Microsoft 登录", new TextBlock
        {
            Text = "在系统浏览器中登录 Microsoft 账户，或在另一台设备上输入设备代码完成授权。",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 360
        }, "浏览器登录");
        choice.SecondaryButtonText = "设备码登录";
        var status = Note("请在浏览器中完成授权…");
        var feedback = new Progress<string>(value => status.Text = value);
        switch (await choice.ShowAsync())
        {
            case ContentDialogResult.Primary:
                await WorkingAsync("Microsoft 浏览器登录", ct => Accounts.LoginMicrosoftWithBrowserAsync(null, feedback, ct), status);
                break;
            case ContentDialogResult.Secondary:
                var code = await WorkingAsync("获取设备代码", Accounts.RequestMicrosoftDeviceCodeAsync);
                var panel = new StackPanel { Spacing = 10, MaxWidth = 376 };
                panel.Children.Add(new TextBlock
                {
                    Text = $"请在 Microsoft 验证页面输入设备代码。代码约 {Math.Max(1, code.ExpiresIn / 60)} 分钟内有效。",
                    TextWrapping = TextWrapping.Wrap
                });
                panel.Children.Add(new TextBlock
                {
                    Text = code.UserCode, CharacterSpacing = 100, FontSize = 28, FontWeight = FontWeights.SemiBold,
                    IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Center
                });
                panel.Children.Add(new TextBlock
                {
                    Text = code.VerificationUri, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
                });
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                var copy = new Button { Content = "复制代码" };
                var open = new Button { Content = "打开验证页面" };
                copy.Click += (_, _) =>
                {
                    try
                    {
                        var data = new DataPackage();
                        data.SetText(code.UserCode);
                        Clipboard.SetContent(data);
                        status.Text = "已复制设备代码。";
                    }
                    catch { status.Text = "复制失败，请手动选择并复制设备代码。"; }
                };
                open.Click += async (_, _) =>
                {
                    try { await OpenSiteAsync(code.VerificationUrl); }
                    catch { status.Text = "请在浏览器中手动打开上面的网址。"; }
                };
                buttons.Children.Add(copy);
                buttons.Children.Add(open);
                panel.Children.Add(buttons);
                panel.Children.Add(status);
                await WorkingAsync("Microsoft 设备码登录", ct => Accounts.LoginMicrosoftWithDeviceCodeAsync(code, feedback, ct), panel);
                break;
        }
    }

    private async Task ThirdPartyAsync()
    {
        var address = new TextBox { Header = "验证服务器", PlaceholderText = "https://littleskin.cn/api/yggdrasil" };
        var user = new TextBox { Header = "账户", PlaceholderText = "邮箱或用户名" };
        var password = new PasswordBox { Header = "密码" };
        var panel = new StackPanel { Spacing = 10, MinWidth = 280 };
        panel.Children.Add(address);
        panel.Children.Add(user);
        panel.Children.Add(password);
        panel.Children.Add(Note("验证服务器将收到本次登录凭据。请仔细核对地址，密码不会保存到档案中。"));
        var dialog = Dialog("第三方登录", panel, "登录");
        dialog.IsPrimaryButtonEnabled = false;
        void Validate() => dialog.IsPrimaryButtonEnabled =
            !string.IsNullOrWhiteSpace(address.Text) && !string.IsNullOrWhiteSpace(user.Text) && password.Password.Length > 0;
        address.TextChanged += (_, _) => Validate();
        user.TextChanged += (_, _) => Validate();
        password.PasswordChanged += (_, _) => Validate();
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await WorkingAsync("连接验证服务器", ct =>
                Accounts.LoginThirdPartyAsync(address.Text.Trim(), user.Text.Trim(), password.Password, ct));
        }
        finally { password.Password = ""; }
    }

    private static async Task OpenSiteAsync(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            uri.UserInfo.Length > 0 || !await Windows.System.Launcher.LaunchUriAsync(uri))
            throw new InvalidOperationException("无法打开账户页面，请在浏览器中访问对应的账号网站。");
    }

    private async Task RenameAsync()
    {
        var account = Accounts.Current;
        if (account.Mode == "thirdparty")
        {
            await OpenSiteAsync(Accounts.GetPasswordManagementUrl());
            await UiHelpers.ShowAsync(_root, "在验证服务器上修改玩家名", "在网页中改名后，请返回档案点击「刷新玩家名」。");
            return;
        }
        var name = await NameAsync(account.Name);
        if (name is null) return;
        var status = await WorkingAsync("检查玩家名", ct => Accounts.GetMicrosoftNameStatusAsync(name, ct));
        if (status is "DUPLICATE" or "NOT_ALLOWED")
        {
            await UiHelpers.ShowAsync(_root, "玩家名不可用", status == "DUPLICATE" ? "这个名称已被占用。" : "这个名称不符合平台要求。");
            return;
        }
        if (await UiHelpers.ConfirmAsync(_root, "确认修改玩家名", $"将正版玩家名改为「{name}」？提交后可能暂时无法再次改名。", "确认修改"))
            await WorkingAsync("修改玩家名", ct => Accounts.ChangeMicrosoftNameAsync(name, ct));
    }

    private async Task CapeAsync()
    {
        if (Accounts.Current.Mode == "thirdparty")
        {
            await OpenSiteAsync(Accounts.GetSkinManagementUrl());
            await UiHelpers.ShowAsync(_root, "在验证服务器上修改披风", "在网页衣柜中选择披风后，请返回档案点击「刷新披风」。");
            return;
        }
        var profile = await WorkingAsync("获取披风", Accounts.GetProfileAsync);
        if (profile.Capes.Count == 0)
        {
            await UiHelpers.ShowAsync(_root, "选择披风", "这个账号暂无可用披风。");
            return;
        }
        var list = new StackPanel { Spacing = 4 };
        var group = Guid.NewGuid().ToString("N");
        list.Children.Add(new RadioButton { Content = "不使用披风", GroupName = group, IsChecked = profile.ActiveCape == null });
        foreach (var cape in profile.Capes)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            var image = Bitmap(await AuthSkinService.GetCapeFrontAsync(cape));
            if (image != null) row.Children.Add(new Image { Source = image, Width = 42, Height = 60, Stretch = Stretch.Uniform });
            row.Children.Add(new TextBlock { Text = AuthSkinService.GetCapeDisplayName(cape.Alias), VerticalAlignment = VerticalAlignment.Center });
            list.Children.Add(new RadioButton { GroupName = group, IsChecked = cape.IsActive, Content = row, Tag = cape.Id });
        }
        if (await Dialog("选择披风", Scroll(list, 388), "应用").ShowAsync() != ContentDialogResult.Primary) return;
        var selected = list.Children.OfType<RadioButton>().FirstOrDefault(item => item.IsChecked == true);
        if (selected != null && selected.Tag as string != profile.ActiveCape?.Id)
            await WorkingAsync("应用披风", ct => Accounts.ChangeMicrosoftCapeAsync(selected.Tag as string, ct));
    }

    /// <summary>网络请求和取消都在当前对话框内结束，返回后才能发起下一个对话框。</summary>
    private async Task<T> WorkingAsync<T>(string title, Func<CancellationToken, Task<T>> request, FrameworkElement? details = null)
    {
        using var stop = new CancellationTokenSource();
        var body = new StackPanel { Spacing = 12, MinWidth = 268 };
        body.Children.Add(new ProgressBar { IsIndeterminate = true });
        if (details != null) body.Children.Add(details);
        var dialog = Dialog(title, body);
        Task<T>? pending = null;
        async Task<T> ExecuteAsync()
        {
            await Task.Yield();
            try { return await request(stop.Token); }
            finally { if (!stop.IsCancellationRequested) dialog.Hide(); }
        }
        dialog.Opened += (_, _) => pending = ExecuteAsync();
        await dialog.ShowAsync();
        if (pending == null) throw new OperationCanceledException();
        if (!pending.IsCompleted) stop.Cancel();
        return await pending;
    }
}
