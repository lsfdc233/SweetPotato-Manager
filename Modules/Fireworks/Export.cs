// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace SweetPotatoModule;

public sealed partial class MainWindow
{
    private async Task Message(string text)
    {
        if (!_root.IsLoaded) return;
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "粒子烟花", Content = text, CloseButtonText = "知道了" };
        try { await dialog.ShowAsync(); } catch (System.Runtime.InteropServices.COMException) { }
    }

    private async Task Open()
    {
        if (_busy) return;
        Pause();
        try
        {
            var picker = new FileOpenPicker { FileTypeFilter = { ".json" } };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            if (new FileInfo(file.Path).Length > 32 * 1024 * 1024) throw new InvalidDataException("项目文件过大。");
            Reset(Scene.Load(await File.ReadAllTextAsync(file.Path)));
        }
        catch (Exception ex) { await Message("无法打开工程。 " + ex.Message); }
    }

    private string _showId = "sweetpotato:festival-star";

    private async Task SaveSpfw()
    {
        if (_busy) return;
        _busy = true;
        Pause();
        string? temp = null;
        try
        {
            var snapshot = Scene.Load(_scene.Serialize());
            var id = new TextBox { Header = "作品 ID", Text = _showId, MaxLength = 128 };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(id);
            panel.Children.Add(new TextBlock { TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                Text = "使用小写命名空间和路径，例如 sweetpotato:festival/star。\n\nSPFW v1 会按时间采样三维点云，以起笔位置为发射原点。没有上升路径时使用画板原点。运动、亮度和笔刷效果与预览略有不同。请另存 JSON 工程以便继续编辑。" });
            var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "导出 SweetPotato-Fireworks",
                Content = panel, PrimaryButtonText = "选择位置", CloseButtonText = "取消" };
            id.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = Spfw.ValidId(id.Text.Trim());
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            _showId = id.Text.Trim();
            var result = await Task.Run(() => Spfw.Create(snapshot, _showId));
            var picker = new FileSavePicker { SuggestedFileName = _showId.Split(':', '/')[^1] };
            picker.FileTypeChoices.Add("SweetPotato-Fireworks", new[] { ".spfw" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSaveFileAsync() is not { } file) return;
            temp = file.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temp, result.Json);
            File.Move(temp, file.Path, true);
            await Message($"已导出 {_showId}\n{result.Stages} 个阶段 · {result.Points} 个粒子 · {result.TotalTicks} 刻" +
                (result.Reduced ? "\n为满足格式上限，部分点云已降低采样密度。" : "") + $"\n\n{file.Path}");
        }
        catch (Exception ex) { await Message("SPFW 导出失败。 " + ex.Message); }
        finally
        {
            _busy = false;
            if (temp != null) try { File.Delete(temp); } catch (IOException) { }
        }
    }

    private async Task Save(bool render)
    {
        if (_busy) return;
        Pause();
        if (render && (!Compile() || _animation!.Duration <= 0)) { await Message("当前画板没有动画。"); return; }
        _busy = true;
        string? temp = null;
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = render ? "烟花动画" : "烟花工程" };
            picker.FileTypeChoices.Add(render ? "PNG 动画 (APNG)" : "烟花工程", new[] { render ? ".png" : ".json" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (await picker.PickSaveFileAsync() is not { } file) return;
            temp = file.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            _root.IsHitTestVisible = false;
            if (render)
            {
                var snapshot = Scene.Load(_scene.Serialize());
                var progress = new Progress<int>(p => Title = $"导出 PNG 动画  ·  {p}%");
                await Task.Run(() => Export(snapshot, temp, progress));
            }
            else await File.WriteAllTextAsync(temp, _scene.Serialize());
            File.Move(temp, file.Path, true);
        }
        catch (Exception ex) { await Message("保存失败。 " + ex.Message); }
        finally
        {
            _busy = false;
            _root.IsHitTestVisible = true;
            Title = "粒子烟花生成";
            if (temp != null) try { File.Delete(temp); } catch (IOException) { }
        }
    }

    internal static Projection Front(Scene scene, float width, float height)
    {
        Vector3 min = new(-1, -1, 0), max = new(1, 1, 0);
        foreach (var figure in scene.Rise.Concat(scene.Frames.SelectMany(f => f)))
        {
            foreach (var point in figure.Nodes) Include(point);
            if (figure.Shape >= Form.Plane)
                foreach (var (origin, u, v) in figure.Faces()) Include(origin + u + v);
        }
        void Include(Vector3 p) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        float scale = .78f * Math.Min(width / (max.X - min.X), height / (max.Y - min.Y));
        return new() { Scale = scale, Origin = new(width / 2 - (max.X + min.X) * scale / 2, height / 2 + (max.Y + min.Y) * scale / 2) };
    }

    internal static void Export(Scene scene, string file, IProgress<int>? progress = null)
    {
        const int width = 1280, height = 720, fps = 24;
        var animation = new Animation(scene);
        int frames = (int)Math.Ceiling(animation.Duration * fps) + 1;
        if (frames > 7201) throw new InvalidOperationException("单次导出最长 5 分钟。");
        var camera = Front(scene, width, height);
        using var surface = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
        using var output = File.Create(file);
        var png = new AnimatedPng(output, width, height, frames, fps);
        for (int frame = 0; frame < frames; frame++)
        {
            float t = Math.Min(frame / (float)fps, animation.Duration);
            using (var ds = surface.CreateDrawingSession())
            {
                ds.Clear(Rgb(0x0b1020));
                DrawParticles(ds, camera, animation.Sample(t), t);
            }
            png.Write(surface.GetPixelBytes());
            if (frame % 6 == 0) progress?.Report(100 * (frame + 1) / frames);
        }
        png.Finish();
    }
}

// APNG full frames. CanvasRenderTarget is opaque BGRA8, the encoder emits RGB8.
internal sealed class AnimatedPng
{
    private readonly Stream _output;
    private readonly int _width, _height, _fps;
    private int _sequence;
    private static void Put(Span<byte> dest, int value) => BinaryPrimitives.WriteInt32BigEndian(dest, value);

    public AnimatedPng(Stream output, int width, int height, int frames, int fps)
    {
        (_output, _width, _height, _fps) = (output, width, height, fps);
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        Put(header, width);
        Put(header[4..], height);
        header[8] = 8;
        header[9] = 2;
        Chunk("IHDR"u8, header);
        header.Clear();
        Put(header, frames);
        Chunk("acTL"u8, header[..8]);
    }

    private void Chunk(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> value = stackalloc byte[4];
        Put(value, data.Length);
        _output.Write(value);
        _output.Write(type);
        _output.Write(data);
        uint crc = Update(Update(uint.MaxValue, type), data);
        BinaryPrimitives.WriteUInt32BigEndian(value, ~crc);
        _output.Write(value);
    }

    private static uint Update(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0u);
        }
        return crc;
    }

    public void Write(byte[] bgra)
    {
        bool first = _sequence == 0;
        Span<byte> control = stackalloc byte[26];
        control.Clear();
        Put(control, _sequence++);
        Put(control[4..], _width);
        Put(control[8..], _height);
        control[21] = 1;
        control[23] = (byte)_fps;
        Chunk("fcTL"u8, control);
        using var buffer = new MemoryStream();
        if (!first)
        {
            Put(control, _sequence++);
            buffer.Write(control[..4]);
        }
        using (var compressor = new ZLibStream(buffer, CompressionLevel.Fastest, true))
        {
            var row = new byte[_width * 3 + 1];
            int offset = 0;
            for (int y = 0; y < _height; y++)
            {
                for (int x = 1; x < row.Length; x += 3, offset += 4)
                {
                    row[x] = bgra[offset + 2];
                    row[x + 1] = bgra[offset + 1];
                    row[x + 2] = bgra[offset];
                }
                compressor.Write(row);
            }
        }
        Chunk(first ? "IDAT"u8 : "fdAT"u8, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }
    public void Finish() => Chunk("IEND"u8, []);
}
