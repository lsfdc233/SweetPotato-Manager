// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Accounts = SweetPotatoManager.Services.PlayerAccountService;

namespace SweetPotatoManager.Views;

/// <summary>首页唯一的档案入口。先关闭菜单或上一个对话框，再显示下一步。</summary>
internal sealed partial class PlayerProfileDialogs(XamlRoot root, ManagerContext context, Func<Task> refresh)
{
    private static bool _open;
    private readonly XamlRoot _root = root;

    public static async void Show(FrameworkElement anchor, ManagerContext manager, Func<Task> onChanged)
    {
        if (_open || anchor.XamlRoot is null) return;
        _open = true;
        try
        {
            var flow = new PlayerProfileDialogs(anchor.XamlRoot, manager, onChanged);
            await flow.ShowMenuAsync(anchor);
        }
        catch (Exception e)
        {
            if (anchor.XamlRoot is not null)
            {
                try { await UiHelpers.ShowAsync(anchor.XamlRoot, "档案操作未完成", Explain(e)); }
                catch (Exception) { /* 窗口正在关闭，无法再次显示对话框。 */ }
            }
        }
        finally { _open = false; }
    }

    private async Task ShowMenuAsync(FrameworkElement anchor)
    {
        if (context.SessionActive || context.State.Busy)
        {
            await UiHelpers.ShowAsync(_root, "暂时不能切换档案", "请在退出游戏并完成当前任务后操作。");
            return;
        }

        var records = Accounts.ListArchives();
        var active = Accounts.Current.Name;
        var list = new StackPanel { Spacing = 4 };
        var body = new StackPanel { Width = Math.Clamp(_root.Size.Width - 64, 224, 332), Spacing = 8 };
        var caption = Note("选择玩家档案");
        caption.FontWeight = FontWeights.SemiBold;
        body.Children.Add(caption);
        if (records.Length > 0) body.Children.Add(Scroll(list, 348));
        var menu = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft, Content = body };
        Func<Task>? action = null;
        void Choose(Func<Task> selected)
        {
            if (action is not null) return;
            action = selected;
            menu.Hide();
        }

        foreach (var record in records)
        {
            var current = record.Name.Equals(active, StringComparison.OrdinalIgnoreCase);
            var row = Row(3);
            var select = QuietButton("切换到 " + record.Name, Identity(record, current));
            select.HorizontalContentAlignment = HorizontalAlignment.Left;
            select.HorizontalAlignment = HorizontalAlignment.Stretch;
            select.Click += (_, _) => Choose(() =>
            {
                if (!current) Accounts.SelectArchive(record.Name);
                return Task.CompletedTask;
            });
            var edit = IconButton("编辑 " + record.Name, "\uE70F");
            edit.Click += (_, _) => Choose(() => EditAsync(record));
            var remove = IconButton("删除 " + record.Name, "\uE74D", danger: true);
            remove.Click += (_, _) => Choose(() => DeleteAsync(record.Name));
            Place(row, select, 0);
            Place(row, edit, 1);
            Place(row, remove, 2);
            list.Children.Add(row);
        }

        var add = ActionButton("新建档案", "\uF103");
        add.Click += (_, _) => Choose(CreateAsync);
        body.Children.Add(add);
        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        menu.Closed += (_, _) => dismissed.TrySetResult();
        menu.ShowAt(anchor);
        await dismissed.Task;
        if (action is null || context.SessionActive || context.State.Busy || anchor.XamlRoot is null) return;

        var phase = context.State.Phase;
        context.State.Phase = "管理玩家档案";
        context.State.Busy = true;
        try { await action(); }
        finally
        {
            context.State.Phase = phase;
            context.State.Busy = false;
            await refresh();
        }
    }

    private async Task DeleteAsync(string name)
    {
        if (await UiHelpers.ConfirmAsync(_root, "删除档案",
                $"要从本机删除「{name}」的档案和登录信息吗？皮肤库中的文件会保留。", "删除"))
            Accounts.DeleteArchive(name);
    }

    private async Task CreateAsync()
    {
        var choices = new StackPanel { Spacing = 8, MinWidth = 260 };
        var dialog = Dialog("新建档案", choices);
        Func<Task>? login = null;
        void Choice(string name, string glyph, Func<Task> handler)
        {
            var button = ActionButton(name, glyph);
            button.Click += (_, _) => { login = handler; dialog.Hide(); };
            choices.Children.Add(button);
        }
        Choice("正版", "\uE782", MicrosoftAsync);
        Choice("第三方", "\uE774", ThirdPartyAsync);
        Choice("离线", "\uE77B", OfflineAsync);
        await dialog.ShowAsync();
        if (login != null) await login();
    }

    private async Task EditAsync(PlayerAccount account)
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 260 };
        var dialog = Dialog("编辑档案", Scroll(panel, 490));
        dialog.CloseButtonText = "关闭";
        panel.Children.Add(Identity(account, false));
        Func<Task>? action = null;
        void Option(string name, string glyph, Func<Task> handler)
        {
            var button = ActionButton(name, glyph);
            button.Click += (_, _) => { action = handler; dialog.Hide(); };
            panel.Children.Add(button);
        }
        bool online = account.Mode != "offline";
        if (online)
        {
            panel.Children.Add(Note("账号"));
            Option("修改密码", "\uE72E", () => OpenSiteAsync(Accounts.GetPasswordManagementUrl()));
            Option("修改玩家名", "\uF104", RenameAsync);
            Option("刷新玩家名", "\uE72C", () => WorkingAsync("刷新玩家名", Accounts.RefreshNameAsync));
            panel.Children.Add(Note("外观"));
        }
        Option("修改皮肤", "\uE790", GalleryAsync);
        if (online)
        {
            Option("修改披风", "\uE771", CapeAsync);
            Option("刷新皮肤", "\uE72C", () => WorkingAsync("刷新皮肤", Accounts.RefreshSkinAsync));
            Option("刷新披风", "\uE72C", () => WorkingAsync("刷新披风", Accounts.RefreshCapeAsync));
        }
        await dialog.ShowAsync();
        if (action == null) return;

        await Accounts.EditArchiveAsync(account.Name, action);
    }

    private static Grid Identity(PlayerAccount account, bool current)
    {
        var row = Row(2, 10);
        row.ColumnDefinitions[0].Width = GridLength.Auto;
        row.ColumnDefinitions[1].Width = new GridLength(1, GridUnitType.Star);
        var avatar = Bitmap(Accounts.GetCachedAvatarPath(account)) ??
            Bitmap(Path.Combine(AppContext.BaseDirectory, "Assets", "HomeAvatar.png"));
        Place(row, new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(6),
            Background = new ImageBrush { ImageSource = avatar, Stretch = Stretch.UniformToFill }
        }, 0);
        string mode = account.Mode switch { "microsoft" => "正版", "thirdparty" => "第三方", _ => "离线" };
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = account.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        lines.Children.Add(Note(current ? $"{mode}  ·  当前" : mode));
        Place(row, lines, 1);
        return row;
    }

    private static BitmapImage? Bitmap(string? file)
    {
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
        return new BitmapImage { CreateOptions = BitmapCreateOptions.IgnoreImageCache, UriSource = new Uri(Path.GetFullPath(file)) };
    }

    private ContentDialog Dialog(string title, FrameworkElement content, string primary = "")
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _root, Title = title, Content = content, PrimaryButtonText = primary, CloseButtonText = "取消"
        };
        if (primary.Length > 0) dialog.DefaultButton = ContentDialogButton.Primary;
        return dialog;
    }

    private ScrollViewer Scroll(FrameworkElement content, double maxHeight) => new()
    {
        Content = content, MaxHeight = Math.Clamp(_root.Size.Height - 210, 128, maxHeight),
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    private static Grid Row(int count, double spacing = 4)
    {
        var row = new Grid { ColumnSpacing = spacing };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 1; i < count; i++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return row;
    }

    private static void Place(Grid row, FrameworkElement element, int column)
    {
        Grid.SetColumn(element, column);
        row.Children.Add(element);
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
    };

    private static Button QuietButton(string label, FrameworkElement content)
    {
        var button = new Button
        {
            Content = content, Padding = new Thickness(6), MinWidth = 32, MinHeight = 32,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"]
        };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static Button IconButton(string label, string glyph, bool danger = false)
    {
        var icon = IconPack.Create(glyph, 15);
        if (danger) icon.Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"];
        var button = QuietButton(label, icon);
        ToolTipService.SetToolTip(button, label);
        return button;
    }

    private static Button ActionButton(string text, string glyph)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        row.Children.Add(IconPack.Create(glyph, 16));
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 10, 14, 10)
        };
        AutomationProperties.SetName(button, text);
        return button;
    }

    private static string Explain(Exception error) => error switch
    {
        AuthException or AuthHttpException or IOException or ArgumentException or InvalidOperationException => error.Message,
        OperationCanceledException => "操作已取消。",
        UnauthorizedAccessException => "无法写入档案或皮肤，请检查文件访问权限。",
        System.Net.Http.HttpRequestException => "无法连接账号服务，请检查网络后重试。",
        _ => "无法完成操作，请稍后重试。"
    };
}
