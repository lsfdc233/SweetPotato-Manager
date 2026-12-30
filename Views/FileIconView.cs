// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using SweetPotatoManager.Services.Updates;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI;
using Windows.Storage.Streams;

namespace SweetPotatoManager.Views;

/// <summary>列表虚拟化时立即还原类型图标，旧行的结果不得覆盖新行。</summary>
public sealed class FileIconView : Grid
{
    private readonly FontIcon _symbol = new() { FontSize = 21 };
    private const string Icons = "ms-appx:///Assets/IconPacks/Default/";
    private readonly Image _java = new()
    {
        Source = new BitmapImage(new Uri(Icons + "Java.png")) { DecodePixelWidth = 96 },
        Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed
    };
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private CancellationTokenSource? _load;
    private UpdateItem? _currentItem;

    public FileIconView()
    {
        Children.Add(_symbol);
        Children.Add(_java);
        Children.Add(_image);
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => { _load?.Cancel(); _load = null; };
        DataContextChanged += (_, _) => { if (IsLoaded) Refresh(); };
    }

    private async void Refresh()
    {
        var item = DataContext as UpdateItem;
        var sameItem = item != null && ReferenceEquals(item, _currentItem);
        if (sameItem && (_load != null || _image.Source != null)) return;
        _currentItem = item;
        _load?.Cancel();
        if (!sameItem)
        {
            Tag = item?.Info.Loader != null ? Badges(item.Info) : null;
            _image.Source = null;
        }
        var request = DataContext switch
        {
            GameContentFileRow row => new IconRequest(Path.GetFileName(row.Item.FolderPath) + "/" + row.Item.RawName, row.Item.FullPath),
            UpdateItem update => new IconRequest(update.Name, update.IconPath, update.Info.Icon, update.Info.Id ?? update.Desired?.Id),
            _ => new IconRequest("", null)
        };
        if (Tag != null) request = request with { DeclaredMod = true };
        ShowType(request);
        if (!FilePreview.Supports(request.Name)) return;
        using var load = new CancellationTokenSource();
        _load = load;
        var ct = load.Token;
        try
        {
            await Task.Delay(90, ct);
            var online = ConfigStore.Current.OnlineProjectIcons;
            if (item != null)
            {
                try { request = request with { LocalPath = await Task.Run(() => FilePreview.ResolveAsync(item, online, ct), ct) }; }
                catch (Exception) when (!ct.IsCancellationRequested) { /* 保留类型图标 */ }
            }
            ct.ThrowIfCancellationRequested();
            var ext = FilePreview.Extension(request.Name);
            if (FilePreview.Image(ext) || FilePreview.Video(ext))
            {
                if (request.LocalPath != null && await Thumbnail(request.LocalPath, FilePreview.Video(ext)) is { } preview &&
                    !ct.IsCancellationRequested)
                    ShowImage(preview, "本地缩略图");
                return;
            }
            if (ext == ".jar" && request.LocalPath is { } jar && File.Exists(jar))
            {
                var info = item?.Info.Loader != null ? item.Info : await Task.Run(() =>
                    ComponentDetails.ReadJar(jar, new(Path.GetFileName(request.Name), "")), ct);
                ct.ThrowIfCancellationRequested();
                request = request with { DeclaredMod = info.Loader != null, Embedded = info.Icon ?? request.Embedded,
                    Project = info.Id ?? request.Project };
                ShowType(request);
                item?.SetDeclaredMod(info.Loader != null);
                if (info.Loader != null && Tag == null) Tag = Badges(info);
            }
            if (request.Kind == null) return;
            var picture = await Decode(await FileIcons.LocalAsync(request, ct), ct);
            var fromWeb = picture == null;
            if (fromWeb && online)
            {
                await Task.Delay(180, ct);
                var bytes = await Task.Run(() => ProjectIcons.Shared.Value.GetAsync(request, ct), ct);
                picture = await Decode(bytes, ct);
            }
            if (ct.IsCancellationRequested || picture == null) return;
            ShowImage(picture, fromWeb ? "Modrinth" : "本地图标");
        }
        catch (Exception) { /* 预览失败或条目已回收，不影响文件操作。 */ }
        finally { if (ReferenceEquals(_load, load)) _load = null; }
    }

    private void ShowType(IconRequest request)
    {
        var (glyph, description) = request.Symbol;
        var java = description == "Java";
        IconPack.Set(_symbol, glyph);
        _symbol.Visibility = java ? Visibility.Collapsed : Visibility.Visible;
        _java.Visibility = java ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, description);
        ToolTipService.SetToolTip(this, description);
    }

    private void ShowImage(BitmapImage picture, string source)
    {
        _image.Source = picture;
        _symbol.Visibility = _java.Visibility = Visibility.Collapsed;
        ToolTipService.SetToolTip(this, source);
    }

    private static async Task<BitmapImage?> Thumbnail(string path, bool video)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var thumb = await file.GetThumbnailAsync(video ? ThumbnailMode.VideosView : ThumbnailMode.PicturesView,
            96, ThumbnailOptions.UseCurrentScale);
        if (thumb?.Type != ThumbnailType.Image) return null;
        var image = new BitmapImage { DecodePixelWidth = 96 };
        await image.SetSourceAsync(thumb);
        return image;
    }

    private static StackPanel Badges(ComponentDetails info)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 2, 0, 2) };
        void Add(string text, string? image, byte r, byte g, byte b)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            if (image != null) content.Children.Add(new Image
            {
                Width = 14, Height = 14, Source = new SvgImageSource(new Uri(Icons + image + ".svg"))
            });
            content.Children.Add(new TextBlock
            {
                Text = text, FontSize = 11, MaxWidth = 95, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            var badge = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, r, g, b)),
                Background = new SolidColorBrush(Color.FromArgb(40, r, g, b)),
                CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2, 7, 2), Child = content
            };
            ToolTipService.SetToolTip(badge, text);
            row.Children.Add(badge);
        }
        Add(string.IsNullOrWhiteSpace(info.Minecraft) ? "MC 未声明" : info.Minecraft, "Minecraft-Icon", 140, 208, 165);
        switch (info.Loader)
        {
            case "NeoForge": Add("NeoForge", "NeoForge", 255, 150, 63); break;
            case "Forge": Add("Forge", "Forge", 165, 178, 192); break;
            case "Fabric": Add("Fabric", "Fabric", 245, 235, 215); break;
        }
        Add(info.ModVersion ?? "版本未声明", null, 144, 196, 255);
        return row;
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
