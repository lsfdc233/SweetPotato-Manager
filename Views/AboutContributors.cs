using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.Foundation;

namespace SweetPotatoManager.Views;

public sealed partial class AboutPage
{
    private CancellationTokenSource? _refresh;
    private Contributor[] _ranking = [];
    private static string RankingPath => Path.Combine(AppEnvironment.DataRoot, "Cache", "contributors.json");
    private readonly Storyboard _float = new();
    private double _zoom = 1, _x, _y;

    private void CardsResized(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 900;
        RankColumn.Width = new GridLength(narrow ? 0 : 1.65, GridUnitType.Star);
        Grid.SetColumn(RankCard, narrow ? 0 : 1);
        Grid.SetColumnSpan(RankCard, narrow ? 3 : 1);
        Grid.SetRow(RankCard, narrow ? 1 : 0);
        RankCard.Margin = new Thickness(0, narrow ? 12 : 0, 0, 0);
    }

    private async void RefreshContributorsClicked(object sender, RoutedEventArgs e) => await LoadContributorsAsync();

    private async Task LoadContributorsAsync()
    {
        _refresh?.Cancel();
        using var request = _refresh = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        RefreshContributors.IsEnabled = false;
        ContributorBusy.IsActive = true;
        ContributorStatus.Visibility = Visibility.Collapsed;
        var service = ContributorService.GitHub;
        try
        {
            if (_ranking.Length == 0)
            {
                _ranking = service.Restore(RankingPath);
                ContributorList.ItemsSource = _ranking;
            }
            if (_ranking.Length > 0 && Wall.Children.Count == 0) BuildWall();
            var people = await service.Load(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (people.Length == 0) throw new InvalidDataException();
            if (people[0].Added == null)
            {
                ShowStatus("GitHub 暂未提供增删行数。");
                if (_ranking.FirstOrDefault()?.Added != null)
                {
                    ShowStatus("GitHub 正在生成统计，暂时显示上次排名。");
                    return;
                }
            }
            if (_ranking.SequenceEqual(people)) return;
            _ = Task.Run(() => ContributorService.Save(RankingPath, people));
            _ranking = people;
            ContributorList.ItemsSource = people;
            BuildWall();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException
                                   or InvalidDataException or KeyNotFoundException or InvalidOperationException or OverflowException or FormatException)
        {
            if (_refresh != request || !IsLoaded) return;
            var reason = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests }
                ? $"GitHub 请求受限，请在 {service.RetryAfter.ToLocalTime():HH:mm:ss} 后刷新。" : "暂时无法获取 GitHub 贡献统计。";
            ShowStatus(reason + (_ranking.Length == 0 ? "请稍后刷新。" : "已保留上次排名。"));
        }
        finally
        {
            if (_refresh == request)
            {
                _refresh = null;
                RefreshContributors.IsEnabled = true;
                ContributorBusy.IsActive = false;
            }
        }
    }

    private void ShowStatus(string message)
    {
        ContributorStatus.Text = message;
        ContributorStatus.Visibility = Visibility.Visible;
    }

    private void StopWall()
    {
        _float.Stop();
        _float.Children.Clear();
        Wall.Children.Clear();
    }

    private void BuildWall()
    {
        StopWall();
        WallCard.Visibility = Visibility.Visible;
        WallCount.Text = _ranking.Length.ToString();
        var animate = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
        foreach (var person in _ranking)
        {
            var panel = new StackPanel { Spacing = 6, Width = 116 };
            panel.Children.Add(new PersonPicture
            {
                Width = 84, Height = 84, DisplayName = person.Name,
                ProfilePicture = new BitmapImage { DecodePixelWidth = 192, UriSource = person.Avatar },
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(new TextBlock
            {
                Text = person.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 13, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });
            var bubble = new Button
            {
                Content = panel, Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                Padding = new Thickness(2), CornerRadius = new CornerRadius(24),
                Width = 124, Height = 124, RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new ScaleTransform()
            };
            AutomationProperties.SetName(bubble, person.Summary + "，打开 GitHub 主页");
            ToolTipService.SetToolTip(bubble, person.Summary);
            bubble.Click += (_, _) => OpenUrl(person.Profile);
            Wall.Children.Add(bubble);
            if (!animate) continue;
            var offset = new TranslateTransform();
            panel.RenderTransform = offset;
            var index = Wall.Children.Count;
            var bob = new DoubleAnimation
            {
                From = -4, To = 4, Duration = TimeSpan.FromSeconds(1.9 + index % 4 * 0.24),
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds(index % 7 * 170),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            Storyboard.SetTarget(bob, offset);
            Storyboard.SetTargetProperty(bob, "Y");
            _float.Children.Add(bob);
        }
        LayoutWall();
        if (animate) _float.Begin();
    }

    private void WallResized(object sender, SizeChangedEventArgs e)
    {
        Wall.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        LayoutWall();
    }

    private void ZoomOutClicked(object sender, RoutedEventArgs e) => ScaleWall(0.8, Center);
    private void ZoomInClicked(object sender, RoutedEventArgs e) => ScaleWall(1.25, Center);
    private Point Center => new(Wall.ActualWidth / 2, Wall.ActualHeight / 2);

    private void ResetWallClicked(object sender, RoutedEventArgs e)
    {
        _x = _y = 0;
        _zoom = 1;
        LayoutWall();
    }

    private void WallWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)) return;
        var point = e.GetCurrentPoint(Wall);
        ScaleWall(Math.Pow(1.15, point.Properties.MouseWheelDelta / 120d), point.Position);
        e.Handled = true;
    }

    private void WallMoved(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        _x += e.Delta.Translation.X;
        _y += e.Delta.Translation.Y;
        ScaleWall(e.Delta.Scale, e.Position);
        e.Handled = true;
    }

    private void ScaleWall(double ratio, Point anchor)
    {
        var next = Math.Clamp(_zoom * ratio, 0.6, 3);
        _x += (anchor.X - Center.X - _x) * (1 - next / _zoom);
        _y += (anchor.Y - Center.Y - _y) * (1 - next / _zoom);
        _zoom = next;
        LayoutWall();
    }

    private void LayoutWall()
    {
        int count = Wall.Children.Count;
        double width = Wall.ActualWidth, height = Wall.ActualHeight;
        if (count == 0 || width <= 0 || height <= 0) return;
        ZoomLabel.Content = $"{Math.Round(_zoom * 100)}%";
        // Fill rows from the middle out. Keep the highest ranked contributor near the focal point.
        int columns = Math.Min(count, Math.Max(1, (int)(width / 92)));
        if (columns % 2 == 0 && columns < count) columns--;
        int rows = (count + columns - 1) / columns;
        var fit = rows > 1 ? Math.Clamp((height - 12) / 2, 72, 132) : 174;
        double pitch = Math.Clamp((width - 24) / columns, 72, fit) * _zoom;
        double step = Math.Min(142 * _zoom, pitch);
        double limitX = Math.Max(width * .12, (columns * pitch - width) / 2 + 32);
        double limitY = Math.Max(height * .18, (rows * step - height) / 2 + 28);
        _x = Math.Clamp(_x, -limitX, limitX);
        _y = Math.Clamp(_y, -limitY, limitY);
        for (int i = 0; i < count; i++)
        {
            int row = i / columns, size = Math.Min(columns, count - row * columns);
            int slot = i % columns;
            double col = (slot % 2 == 0 ? 1 : -1) * ((slot + 1) / 2) + (size % 2 == 0 ? .5 : 0);
            double x = _x + col * pitch;
            double rowOffset = (row % 2 == 0 ? 1 : -1) * ((row + 1) / 2) + (rows % 2 == 0 ? .5 : 0);
            double y = _y + rowOffset * step;
            if (rows == 1 && count > 2) y += (Math.Abs(col) % 2 - .5) * 36;
            var bubble = (Button)Wall.Children[i];
            var distance = Math.Min(1, Math.Sqrt(x * x + y * y) / (width * .52));
            double scale = Math.Min(pitch / 130, 1.15 * _zoom) * (1 - .27 * distance);
            var transform = (ScaleTransform)bubble.RenderTransform;
            transform.ScaleX = transform.ScaleY = scale;
            Canvas.SetLeft(bubble, width / 2 + x - 62);
            Canvas.SetTop(bubble, height / 2 + y - 62);
            var edge = Math.Min(width / 2 - Math.Abs(x), height / 2 - Math.Abs(y));
            bubble.Opacity = Math.Clamp(.70 + edge / 95, .1, 1);
        }
    }
}
