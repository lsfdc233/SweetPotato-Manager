// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SweetPotatoManager.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Accounts = SweetPotatoManager.Services.PlayerAccountService;

namespace SweetPotatoManager.Views;

internal sealed partial class PlayerProfileDialogs
{
    private async Task GalleryAsync()
    {
        while (true)
        {
            var skins = Accounts.ListSkins();
            int cols = Math.Clamp((int)(_root.Size.Width - 114) / 162, 1, 4);
            var grid = new Grid { RowSpacing = 10, ColumnSpacing = 10, Width = cols * 162 - 10 };
            for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(Note(Accounts.Current.Mode == "offline"
                ? "选择皮肤以更新正在编辑的档案。删除档案时会保留皮肤。"
                : "选择皮肤后将上传到正在编辑的账号。上传成功后才更新本地档案。"));
            body.Children.Add(Scroll(grid, 500));
            var dialog = Dialog("本地皮肤库", body);
            dialog.Resources["ContentDialogMaxWidth"] = grid.Width + 88;
            dialog.CloseButtonText = "关闭";
            string? selected = null, remove = null;
            bool add = false;

            void Tile(FrameworkElement card)
            {
                int i = grid.Children.Count;
                if (i % cols == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(card, i / cols);
                Place(grid, card, i % cols);
            }
            foreach (var skin in skins)
            {
                var fileName = skin.FileName;
                bool current = string.Equals(Accounts.Current.SkinFile, fileName, StringComparison.OrdinalIgnoreCase);
                var tile = new Grid();
                var image = new Image { Height = 124, Stretch = Stretch.Uniform };
                image.Loaded += (_, _) => image.Source ??= SkinPreview(skin.Path, skin.Slim);
                var label = skin.Slim ? "苗条" : "粗壮";
                var choice = TileButton(fileName, image, current ? label + " · 正在使用" : label);
                choice.Click += (_, _) => { selected = fileName; dialog.Hide(); };
                var delete = IconButton("删除 " + fileName, "\uE74D", danger: true);
                delete.HorizontalAlignment = HorizontalAlignment.Right;
                delete.VerticalAlignment = VerticalAlignment.Top;
                delete.Margin = new Thickness(0, 4, 4, 0);
                delete.Click += (_, _) => { remove = fileName; dialog.Hide(); };
                tile.Children.Add(choice);
                tile.Children.Add(delete);
                Tile(tile);
            }

            var plus = new FontIcon
            {
                FontFamily = IconPack.Family, Glyph = "\uE710", FontSize = 34, Height = 124,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 47, 137, 236))
            };
            var create = TileButton("添加", plus, "PNG");
            create.Click += (_, _) => { add = true; dialog.Hide(); };
            Tile(create);

            await dialog.ShowAsync();
            if (add) await AddSkinAsync();
            else if (remove != null)
            {
                if (await UiHelpers.ConfirmAsync(_root, "删除皮肤", $"确定从本地皮肤库永久删除「{remove}」吗？此操作无法撤销。", "删除"))
                {
                    try { Accounts.DeleteSkin(remove); }
                    catch (Exception e) { await UiHelpers.ShowAsync(_root, "未删除皮肤", Explain(e)); }
                }
            }
            else if (selected != null)
            {
                if (Accounts.Current.Mode == "offline") await Accounts.ApplySkinAsync(selected);
                else
                {
                    await WorkingAsync("上传皮肤", async ct =>
                    {
                        await Accounts.ApplySkinAsync(selected, ct);
                        return true;
                    });
                }
                return;
            }
            else return;
        }
    }

    private static Button TileButton(string name, FrameworkElement preview, string hint)
    {
        var panel = new StackPanel { Spacing = 5, Width = 130 };
        panel.Children.Add(preview);
        panel.Children.Add(new TextBlock
        {
            Text = name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        });
        var detail = Note(hint);
        detail.TextAlignment = TextAlignment.Center;
        panel.Children.Add(detail);
        var button = new Button
        {
            Content = panel, Padding = new Thickness(6, 12, 6, 10), CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    private async Task AddSkinAsync()
    {
        var path = new TextBox { PlaceholderText = "皮肤文件路径", MinWidth = 164 };
        var browse = new Button { Content = "预览" };
        ToolTipService.SetToolTip(browse, "浏览并预览 PNG 皮肤");
        var fields = Row(2, 8);
        Place(fields, path, 0);
        Place(fields, browse, 1);
        var type = new ComboBox
        {
            Header = "皮肤类型", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { "粗壮", "苗条" }, SelectedIndex = 0
        };
        var message = Note("仅支持 64 × 64 或 64 × 32 的 PNG 文件，最大 24 KB。");
        var view = new Image { Height = 128, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 10, Width = Math.Clamp(_root.Size.Width - 110, 260, 410) };
        panel.Children.Add(fields);
        panel.Children.Add(type);
        panel.Children.Add(view);
        panel.Children.Add(message);
        var dialog = Dialog("添加皮肤", panel, "下一步");
        string Source() => path.Text.Trim().Trim('"');
        void Preview()
        {
            var image = SkinPreview(Source(), type.SelectedIndex == 1);
            view.Source = image;
            view.Visibility = image == null ? Visibility.Collapsed : Visibility.Visible;
            message.Text = image is null ? "请检查 PNG 格式、尺寸和文件大小。" : Path.GetFileName(Source());
        }

        browse.Click += async (_, _) =>
        {
            if (AppServices.MainWindow is not { } window) return;
            browse.IsEnabled = false;
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
                picker.FileTypeFilter.Add(".png");
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(window));
                if (await picker.PickSingleFileAsync() is { } file)
                {
                    path.Text = file.Path;
                    Preview();
                }
            }
            catch (Exception e) { message.Text = Explain(e); }
            finally { browse.IsEnabled = true; }
        };
        type.SelectionChanged += (_, _) => { if (Source().Length > 0) Preview(); };
        path.TextChanged += (_, _) =>
        {
            view.Visibility = Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = Source().Length > 0;
        };
        dialog.IsPrimaryButtonEnabled = false;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { ValidateImage(Source()); }
            catch (Exception e) { args.Cancel = true; message.Text = Explain(e); path.Focus(FocusState.Programmatic); }
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RenameSkinAsync(Source(), type.SelectedIndex == 1);
    }

    private async Task RenameSkinAsync(string source, bool slim)
    {
        var input = new TextBox { Header = "文件名", Text = Path.GetFileNameWithoutExtension(source), MaxLength = 255 };
        var message = Note("");
        var body = new StackPanel { MinWidth = 270, Spacing = 8 };
        body.Children.Add(input);
        body.Children.Add(message);
        var dialog = Dialog("重命名文件", body, "下一步");
        var existing = Accounts.ListSkins().Select(x => x.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Validate()
        {
            var file = input.Text.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? input.Text : input.Text + ".png";
            var error = Accounts.ValidateSkinName(input.Text);
            if (error == null && existing.Contains(file)) error = "皮肤库中已有同名文件。";
            dialog.IsPrimaryButtonEnabled = error == null;
            message.Text = error ?? $"将保存为 {file}";
        }
        dialog.Opened += (_, _) => { input.Focus(FocusState.Programmatic); input.SelectAll(); };
        input.TextChanged += (_, _) => Validate();
        dialog.PrimaryButtonClick += (_, args) =>
        {
            try { Accounts.AddSkin(source, input.Text, slim); }
            catch (Exception e) { args.Cancel = true; message.Text = Explain(e); }
        };
        Validate();
        await dialog.ShowAsync();
    }

    private static void ValidateImage(string file)
    {
        if (!Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择 PNG 图片。");
        using var stream = File.OpenRead(file);
        if (stream.Length > 24 * 1024) throw new InvalidDataException("皮肤文件不能超过 24 KB。");
        Span<byte> signature = stackalloc byte[8];
        if (stream.Read(signature) != 8 || !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            throw new InvalidDataException("文件内容与 PNG 格式不符。");
        AuthSkinService.PrepareSkinUpload(file);
    }

    // 以像素对齐的正面展开图展示模型。只绘制预览，不改变皮肤文件。
    private static BitmapImage? SkinPreview(string path, bool slim)
    {
        try
        {
            ValidateImage(path);
            using var input = new System.Drawing.Bitmap(path);
            using var output = new System.Drawing.Bitmap(64, 128);
            using var canvas = System.Drawing.Graphics.FromImage(output);
            canvas.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            canvas.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            void Draw(int u, int v, int x, int y, int width, int height, bool mirror = false)
            {
                var target = new System.Drawing.Rectangle(x * 4, y * 4, width * 4, height * 4);
                canvas.DrawImage(input, target, mirror ? u + width : u, v, mirror ? -width : width, height,
                    System.Drawing.GraphicsUnit.Pixel);
            }
            Draw(8, 8, 4, 0, 8, 8);
            Draw(40, 8, 4, 0, 8, 8);
            Draw(20, 20, 4, 8, 8, 12);
            Draw(4, 20, 4, 20, 4, 12);
            int arm = slim ? 3 : 4;
            Draw(44, 20, 4 - arm, 8, arm, 12);
            if (input.Height == 64)
            {
                Draw(36, 52, 12, 8, arm, 12);
                Draw(20, 52, 8, 20, 4, 12);
                Draw(20, 36, 4, 8, 8, 12);
                Draw(44, 36, 4 - arm, 8, arm, 12);
                Draw(52, 52, 12, 8, arm, 12);
                Draw(4, 36, 4, 20, 4, 12);
                Draw(4, 52, 8, 20, 4, 12);
            }
            else
            {
                Draw(44, 20, 12, 8, arm, 12, mirror: true);
                Draw(4, 20, 8, 20, 4, 12, mirror: true);
            }
            using var bytes = new MemoryStream();
            output.Save(bytes, System.Drawing.Imaging.ImageFormat.Png);
            bytes.Position = 0;
            using var stream = bytes.AsRandomAccessStream();
            var image = new BitmapImage();
            image.SetSource(stream);
            return image;
        }
        catch (Exception) { return null; } // 损坏的图片也要保留文件名和删除入口。
    }
}
