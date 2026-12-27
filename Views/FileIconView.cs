using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Updates;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace SweetPotatoManager.Views;

/// <summary>列表虚拟化时立即还原类型图标，旧行的结果不得覆盖新行。</summary>
public sealed class FileIconView : Grid
{
    private readonly FontIcon _symbol = new() { FontSize = 21 };
    private readonly TextBlock _java = new()
    {
        Text = "☕", FontSize = 25, FontFamily = new FontFamily("Segoe UI Emoji"), IsColorFontEnabled = true,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private CancellationTokenSource? _load;

    public FileIconView()
    {
        Children.Add(_symbol);
        Children.Add(_java);
        Children.Add(_image);
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => _load?.Cancel();
        DataContextChanged += (_, _) => { if (IsLoaded) Refresh(); };
    }

    private async void Refresh()
    {
        _load?.Cancel();
        _image.Source = null;
        var request = DataContext switch
        {
            GameContentFileRow row => new IconRequest(Path.GetFileName(row.Item.FolderPath) + "/" + row.Item.RawName, row.Item.FullPath),
            UpdateItem item => new IconRequest(item.Name, item.IconPath, item.Info.Icon, item.Info.Id ?? item.Desired?.Id),
            _ => new IconRequest("", null)
        };
        var (glyph, description) = request.Symbol;
        var java = glyph == "☕";
        _symbol.Glyph = glyph;
        _symbol.Visibility = java ? Visibility.Collapsed : Visibility.Visible;
        _java.Visibility = java ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, description);
        ToolTipService.SetToolTip(this, description);
        if (request.Kind == null) return;
        using var load = new CancellationTokenSource();
        _load = load;
        var ct = load.Token;
        try
        {
            // 快速滚动时优先保持可读的类型标识。
            await Task.Delay(80, ct);
            var picture = await Decode(await FileIcons.LocalAsync(request, ct), ct);
            var fromWeb = picture == null;
            if (fromWeb && ConfigStore.Current.OnlineProjectIcons)
            {
                await Task.Delay(180, ct);
                var bytes = await Task.Run(() => ProjectIcons.Shared.Value.GetAsync(request, ct), ct);
                picture = await Decode(bytes, ct);
            }
            if (ct.IsCancellationRequested || picture == null) return;
            _image.Source = picture;
            _symbol.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(this, description + (fromWeb ? " · Modrinth" : " · 本地图标"));
        }
        catch (Exception) { /* 预览失败不影响执行更新或文件管理。 */ }
        finally { if (ReferenceEquals(_load, load)) _load = null; }
    }

    private static async Task<BitmapImage?> Decode(byte[]? bytes, CancellationToken ct)
    {
        if (bytes == null || ct.IsCancellationRequested) return null;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            if (decoder.PixelWidth is 0 or > 4096 || decoder.PixelHeight is 0 or > 4096 ||
                decoder.FrameCount != 1 || ct.IsCancellationRequested) return null;
            stream.Seek(0);
            var bitmap = new BitmapImage();
            if (decoder.PixelWidth >= decoder.PixelHeight) bitmap.DecodePixelWidth = 96;
            else bitmap.DecodePixelHeight = 96;
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch (Exception) { return null; }
    }
}
