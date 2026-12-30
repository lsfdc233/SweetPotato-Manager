// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class LicenseWindow : Window
{
    private static LicenseWindow? _active;
    private readonly Dictionary<LicenseDocument, RadioButton> _items = new();
    private bool _compact;

    internal static LicenseWindow Open(Window owner)
    {
        _active ??= new LicenseWindow(owner);
        if (_active.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        _active.Activate();
        return _active;
    }

    private LicenseWindow(Window owner)
    {
        InitializeComponent();
        Title = "开源许可证与声明";
        Layout.RequestedTheme = (owner.Content as FrameworkElement)?.RequestedTheme ?? ElementTheme.Default;
        WindowGlass.Apply(this, Layout);
        WindowPlacement.Center(this, 1050, 735, owner);
        try { AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico")); } catch { }
        owner.Closed += OwnerClosed;
        Closed += (_, _) => { owner.Closed -= OwnerClosed; _active = null; };

        foreach (var doc in LicenseCatalog.Load(AppContext.BaseDirectory))
            AddDocument(_items.Count < 3 ? Primary : Projects, doc);
        References.Visibility = Projects.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _items.Values.First().IsChecked = true;
    }

    private void OwnerClosed(object sender, WindowEventArgs args) => Close();

    private void LayoutChanged(object sender, SizeChangedEventArgs args)
    {
        var compact = args.NewSize.Width < 680;
        Reader.OpenPaneLength = Math.Clamp(args.NewSize.Width - 44, 1, 286);
        if (_compact == compact) return;
        _compact = compact;
        Reader.DisplayMode = compact ? SplitViewDisplayMode.Overlay : SplitViewDisplayMode.Inline;
        Reader.IsPaneOpen = !compact;
        if (compact) Reader.ClearValue(SplitView.PaneBackgroundProperty);
        else Reader.PaneBackground = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Menu.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowDirectory(object sender, RoutedEventArgs args) => Reader.IsPaneOpen = true;

    private void ToggleReferences(object sender, RoutedEventArgs args)
    {
        SetReferences(Projects.Visibility != Visibility.Visible);
    }

    private void SetReferences(bool show)
    {
        Projects.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Chevron.Glyph = show ? "\uE70D" : "\uE76C";
    }

    private void AddDocument(StackPanel section, LicenseDocument doc)
    {
        var row = new Grid { ColumnSpacing = 2 };
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var label = new StackPanel { Spacing = 3 };
        label.Children.Add(new TextBlock { Text = doc.Name, TextWrapping = TextWrapping.Wrap });
        if (doc.Type != null)
        {
            var type = new Grid { ColumnSpacing = 6, Opacity = .78 };
            type.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            type.ColumnDefinitions.Add(new());
            type.Children.Add(new TextBlock { Text = "⚖", FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 14 });
            var description = new TextBlock { Text = doc.Type, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(description, 1);
            type.Children.Add(description);
            label.Children.Add(type);
        }

        var item = new RadioButton
        {
            Template = (ControlTemplate)Layout.Resources["DocumentTemplate"],
            Content = label, GroupName = "Documents", HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0
        };
        AutomationProperties.SetName(item, doc.Name + " " + doc.Type);
        item.Checked += (_, _) => Display(doc);
        item.Click += (_, _) => { if (_compact) Reader.IsPaneOpen = false; };
        _items.Add(doc, item);
        row.Children.Add(item);
        if (doc.Repository != null)
        {
            var link = new HyperlinkButton { Content = IconPack.Create("\uE723", 16),
                NavigateUri = doc.Repository, Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(link, $"打开 {doc.Name} 仓库");
            ToolTipService.SetToolTip(link, doc.Repository.AbsoluteUri);
            Grid.SetColumn(link, 1);
            row.Children.Add(link);
        }
        section.Children.Add(row);
    }

    private void Display(LicenseDocument doc)
    {
        Heading.Text = doc.Name;
        Subtitle.Text = string.Join("   ·   ", new[] { Path.GetFileName(doc.FilePath), doc.Type }.OfType<string>());
        if (doc.Markdown)
            ReleaseArticle.Render(Body, doc.Read(), "", OpenDocument);
        else
        {
            Body.Children.Clear();
            Body.Children.Add(new TextBlock { Text = doc.Read(), IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap, LineHeight = 23 });
        }
        Article.ChangeView(null, 0, null, true);
    }

    private void OpenDocument(string path)
    {
        foreach (var (doc, item) in _items)
        {
            var relative = Path.GetRelativePath(AppContext.BaseDirectory, doc.FilePath).Replace('\\', '/');
            if (!path.Equals(relative, StringComparison.OrdinalIgnoreCase)) continue;
            if (path.Contains('/')) SetReferences(true);
            item.IsChecked = true;
            item.StartBringIntoView();
            break;
        }
    }
}
