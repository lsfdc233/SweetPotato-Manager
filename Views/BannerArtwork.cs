using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.Graphics.Imaging;

namespace SweetPotatoManager.Views;

internal static class BannerArtwork
{
    private const int Limit = 25_000_000;
    internal static ImageBrush Brush => (ImageBrush)Application.Current.Resources["LandscapeBrush"];

    // One shared brush for this session. Never wait for the network before showing a page.
    internal static async Task RefreshAsync()
    {
        var cache = Path.Combine(AppEnvironment.ProfileRoot, "Cache", "landscape.img");
        try
        {
            if (File.Exists(cache) && new FileInfo(cache).Length is > 0 and <= Limit)
                Brush.ImageSource = await DecodeAsync(await File.ReadAllBytesAsync(cache));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }

        try
        {
            using var http = new HttpClient();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            var ct = timeout.Token;
            using var response = await http.GetAsync("https://api.lsfstudio.top:65535/images/16-9",
                HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return;
            await response.Content.LoadIntoBufferAsync(Limit, ct);
            var data = await response.Content.ReadAsByteArrayAsync(ct);
            Brush.ImageSource = await DecodeAsync(data);
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            var temp = cache + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temp, data);
                File.Move(temp, cache, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    private static async Task<SoftwareBitmapSource> DecodeAsync(byte[] data)
    {
        using var bytes = new MemoryStream(data);
        using var stream = bytes.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var w = decoder.PixelWidth;
        var h = decoder.PixelHeight;
        if (w < h || h < 9 || w > h * 4L || (long)w * h > 64_000_000)
            throw new InvalidDataException("无效的横幅尺寸");
        // Some files in the landscape collection are wider or taller than 16:9.
        double scale = Math.Min(1, 1920d / w);
        uint width = (uint)(w * scale), height = (uint)(h * scale);
        uint unit = Math.Min(width / 16, height / 9);
        if (unit == 0) throw new InvalidDataException("图片尺寸过小");
        var transform = new BitmapTransform
        {
            ScaledWidth = width, ScaledHeight = height,
            Bounds = new BitmapBounds { X = (width - unit * 16) / 2, Y = (height - unit * 9) / 2,
                Width = unit * 16, Height = unit * 9 }
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.ColorManageToSRgb);
        var image = new SoftwareBitmapSource();
        await image.SetBitmapAsync(bitmap);
        return image;
    }
}
