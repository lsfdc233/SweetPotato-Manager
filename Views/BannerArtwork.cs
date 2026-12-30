// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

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

    private static readonly HttpClient Http = new();
    private static CancellationTokenSource? _active;

    internal static async Task<bool> RefreshAsync(bool startup = false)
    {
        _active?.Cancel();
        using var request = _active = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var ct = request.Token;
        var cache = Path.Combine(AppEnvironment.ProfileRoot, "Cache", "landscape.img");
        try
        {
            if (startup)
            {
                try
                {
                    if (File.Exists(cache) && new FileInfo(cache).Length is > 0 and <= Limit)
                    {
                        var cached = await DecodeAsync(await File.ReadAllBytesAsync(cache, ct));
                        ct.ThrowIfCancellationRequested();
                        Brush.ImageSource = cached;
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }

            // A cache hit never suppresses the network request. A manual refresh supersedes startup.
            using var message = new HttpRequestMessage(HttpMethod.Get, "https://api.lsfstudio.top:65535/images/16-9");
            message.Headers.CacheControl = new() { NoCache = true };
            using var response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return false;
            await response.Content.LoadIntoBufferAsync(Limit, ct);
            var data = await response.Content.ReadAsByteArrayAsync(ct);
            var image = await DecodeAsync(data);
            ct.ThrowIfCancellationRequested();
            Brush.ImageSource = image;

            var temp = cache + "." + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                await File.WriteAllBytesAsync(temp, data, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, cache, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            finally { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
            return false;
        }
        finally { if (_active == request) _active = null; }
    }

    internal static async Task<BitmapImage> DecodeAsync(byte[] data)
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
        // XAML can release and recreate its surface after navigation. Keep an encoded
        // BitmapImage, never a SoftwareBitmapSource backed by a disposed SoftwareBitmap.
        using var encoded = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, encoded);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        encoded.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(encoded);
        return image;
    }
}
