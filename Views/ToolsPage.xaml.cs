// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI;

namespace SweetPotatoManager.Views;

public sealed partial class ToolsPage : Page
{
    public ToolsPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await Reload();
    }

    private async Task Reload()
    {
        try
        {
            var modules = await Task.Run(() => ModuleHost.Catalog.Installed().OrderBy(m => m.Name).ToArray());
            Cards.Children.Clear();
            foreach (var module in modules)
                Cards.Children.Add(Card(module));
            Empty.Visibility = modules.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { Message(ex.Message, InfoBarSeverity.Error); }
    }

    private void Message(string text, InfoBarSeverity severity)
    {
        Notice.Message = text;
        Notice.Severity = severity;
        Notice.IsOpen = true;
    }

    private Button Card(ToolModule module)
    {
        var layout = new Grid { CornerRadius = new CornerRadius(10), Height = 144, RequestedTheme = ElementTheme.Dark,
            Background = new SolidColorBrush(Color.FromArgb(255, 24, 36, 60)) };
        if (File.Exists(module.Background))
            layout.Children.Add(new Image { Source = new BitmapImage(new Uri(module.Background)) { DecodePixelWidth = 1400 },
                Stretch = Stretch.UniformToFill });
        var overlay = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        overlay.GradientStops.Add(new() { Color = Color.FromArgb(224, 11, 18, 38), Offset = 0 });
        overlay.GradientStops.Add(new() { Color = Color.FromArgb(169, 13, 22, 42), Offset = .55 });
        overlay.GradientStops.Add(new() { Color = Color.FromArgb(70, 10, 20, 40), Offset = 1 });
        var row = new Grid { ColumnSpacing = 18, Padding = new Thickness(20, 12, 20, 12), Background = overlay };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var icon = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Child = IconPack.Create("\uE7B8", 32) };
        if (File.Exists(module.Icon))
        {
            var art = new Image { Margin = new Thickness(6) };
            art.ImageFailed += (_, _) => icon.Child = IconPack.Create("\uE7B8", 32);
            art.Source = new SvgImageSource(new Uri(module.Icon));
            icon.Child = art;
        }
        row.Children.Add(icon);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
        foreach (string line in new[] { module.Name, "版本  " + module.Version, "作者  " + module.Author, module.Description })
        {
            bool title = info.Children.Count == 0;
            info.Children.Add(new TextBlock { Text = line, FontSize = title ? 20 : 13, MaxLines = 1,
                TextTrimming = TextTrimming.CharacterEllipsis, Opacity = title ? 1 : .9,
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                FontWeight = title ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal });
        }
        Grid.SetColumn(info, 1);
        row.Children.Add(info);
        var arrow = IconPack.Create("\uE76C", 16);
        Grid.SetColumn(arrow, 2);
        row.Children.Add(arrow);
        layout.Children.Add(row);
        var button = new Button { Padding = new Thickness(0), Content = layout, CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ToolTipService.SetToolTip(button, module.Name + "\n" + module.Description);
        AutomationProperties.SetName(button, "打开 " + module.Name);
        button.Click += async (_, _) =>
        {
            try { await ModuleHost.Launch(XamlRoot, module); }
            catch (Exception ex) { Message(ex.Message, InfoBarSeverity.Error); }
        };
        return button;
    }

    private async void AddClicked(object sender, RoutedEventArgs args)
    {
        var dialog = CreateDialog();
        await dialog.ShowAsync();
    }

    private ContentDialog CreateDialog()
    {
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12, MaxWidth = 530 };
        grid.ColumnDefinitions.Add(new());
        grid.ColumnDefinitions.Add(new());
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var dialog = new ContentDialog { Title = "添加模块", Content = grid, XamlRoot = XamlRoot, CloseButtonText = "取消" };
        dialog.Resources["ContentDialogMaxWidth"] = 600d;
        Button Tile(UIElement icon, string caption)
        {
            var stack = new StackPanel { Spacing = 14, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(icon);
            stack.Children.Add(new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
            var button = new Button { Content = stack, MinHeight = 142, Padding = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(12) };
            AutomationProperties.SetName(button, caption);
            grid.Children.Add(button);
            return button;
        }
        var drop = Tile(IconPack.Create("\uE710", 38), "将模块.zip文件拖入");
        var repo = Tile(new Border { CornerRadius = new CornerRadius(20), Width = 40, Height = 40,
            Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = new Image { Margin = new Thickness(2),
                Source = new SvgImageSource(new Uri("ms-appx:///Assets/IconPacks/Default/GitHub.svg")) } }, "预览模块仓库");
        Grid.SetColumn(repo, 1);
        repo.IsEnabled = false;
        ToolTipService.SetToolTip(repo, "仓库预览尚未开放");
        ToolTipService.SetToolTip(drop, "也可点击选择 ZIP 文件");
        drop.AllowDrop = true;
        drop.DragOver += (_, e) =>
        {
            e.AcceptedOperation = e.DataView.Contains(StandardDataFormats.StorageItems) ? DataPackageOperation.Copy : DataPackageOperation.None;
            e.Handled = true;
        };
        drop.Drop += async (_, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                var files = await e.DataView.GetStorageItemsAsync();
                await Install(dialog, files.Count == 1 && files[0] is StorageFile file ? file.Path : "");
            }
            catch (Exception ex) { dialog.Hide(); Message(ex.Message, InfoBarSeverity.Error); }
            finally { deferral.Complete(); }
        };
        drop.Click += async (_, _) =>
        {
            try
            {
                var picker = new FileOpenPicker { FileTypeFilter = { ".zip" } };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(AppServices.MainWindow!));
                if (await picker.PickSingleFileAsync() is { } file) await Install(dialog, file.Path);
            }
            catch (Exception ex) { dialog.Hide(); Message(ex.Message, InfoBarSeverity.Error); }
        };
        return dialog;
    }

    private async Task Install(ContentDialog dialog, string file)
    {
        dialog.Hide();
        AddModule.IsEnabled = false;
        try
        {
            var module = await Task.Run(() => ModuleHost.Catalog.Install(file));
            await Reload();
            Message("已安装 " + module.Name, InfoBarSeverity.Success);
        }
        catch (Exception ex) { Message(ex.Message, InfoBarSeverity.Error); }
        finally { AddModule.IsEnabled = true; }
    }
}
