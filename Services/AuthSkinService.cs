// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SweetPotatoManager.Services;

/// <summary>
/// 皮肤/披风相关：拉取第三方 sessionserver 贴图、下载并缓存皮肤与头像、校验并准备上传的皮肤文件、
/// 生成披风正面预览。缓存命名参考 PCL-CE 的 Cache/Skin 思路，但文件放在配置目录的 Cache 下。
/// </summary>
public static class AuthSkinService
{
    public static string CacheDirectory => Path.Combine(ConfigStore.ConfigDirectory, "Cache", "Skins");
    public static string CapeDirectory => Path.Combine(ConfigStore.ConfigDirectory, "Cache", "Capes");

    public static string CacheKey(PlayerAccount account)
    {
        var key = (account.Uuid ?? "").Trim().ToLowerInvariant() + "|" +
                  (account.Mode ?? "").Trim().ToLowerInvariant();
        if (account.Mode == "thirdparty")
        {
            try { key += "|" + ThirdPartyAuthService.NormalizeServer(account.Server).ToLowerInvariant(); }
            catch { key += "|" + (account.Server ?? "").Trim().ToLowerInvariant(); }
        }
        return HashHex(Encoding.UTF8.GetBytes(key));
    }

    public static string? GetCachedSkinPath(PlayerAccount account) => PlayerAccountService.SkinPath(account.SkinFile);

    public static string? GetCachedAvatarPath(PlayerAccount account)
    {
        var path = GetCachedSkinPath(account);
        if (path == null) return null;
        try
        {
            var bytes = PrepareSkinUpload(path).Content;
            var avatar = Path.Combine(CacheDirectory, HashHex(bytes) + "-head.png");
            if (ExistingFile(avatar) == null) WriteAtomic(avatar, BuildHead(bytes));
            return avatar;
        }
        catch (Exception ex) when (ex is AuthException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string? GetCachedCapePath(PlayerAccount account) => CacheFile(account.CapeFile);

    private static string? CacheFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var name = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(name) || !string.Equals(name, fileName, StringComparison.Ordinal)) return null;
        return ExistingFile(Path.Combine(CacheDirectory, name));
    }

    /// <summary>
    /// 读取第三方验证服务器的 sessionserver 档案并解析 textures（SKIN / CAPE）。
    /// 地址与 PCL-CE 的 GetOnlineSkinAddressAsync 一致：{apiRoot}/sessionserver/session/minecraft/profile/{uuid}。
    /// </summary>
    public static async Task<MinecraftProfileInfo> FetchThirdPartyProfileAsync(string server, string uuid,
        CancellationToken ct = default)
    {
        var root = ThirdPartyAuthService.NormalizeServer(server);
        if (string.IsNullOrWhiteSpace(uuid))
            throw new AuthException("invalid_profile", "当前账户缺少 UUID，无法获取皮肤。");
        var url = $"{root}/sessionserver/session/minecraft/profile/{Uri.EscapeDataString(uuid)}";
        var response = await AuthHttp.GetAsync(url, null, ct).ConfigureAwait(false);
        if (!response.IsSuccess)
            throw new AuthException("skin_unavailable",
                $"验证服务器未提供皮肤档案（{(int)response.StatusCode}），该服务器可能未启用 sessionserver。");

        var profile = new MinecraftProfileInfo();
        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var rootElement = document.RootElement;
            if (rootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("档案不是 JSON 对象。");
            profile.Id = GetString(rootElement, "id") ?? uuid;
            profile.Name = GetString(rootElement, "name") ?? "";
            string? texturesValue = null;
            if (rootElement.TryGetProperty("properties", out var properties) &&
                properties.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in properties.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object &&
                        string.Equals(GetString(item, "name"), "textures", StringComparison.Ordinal))
                    {
                        texturesValue = GetString(item, "value");
                        break;
                    }
                }
            }
            if (string.IsNullOrWhiteSpace(texturesValue)) return profile;

            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(texturesValue!));
            using var textureDocument = JsonDocument.Parse(decoded);
            if (textureDocument.RootElement.ValueKind != JsonValueKind.Object ||
                !textureDocument.RootElement.TryGetProperty("textures", out var textures) ||
                textures.ValueKind != JsonValueKind.Object) return profile;

            if (textures.TryGetProperty("SKIN", out var skin) && skin.ValueKind == JsonValueKind.Object)
            {
                var skinUrl = GetString(skin, "url");
                if (!string.IsNullOrWhiteSpace(skinUrl))
                {
                    string? model = null;
                    if (skin.TryGetProperty("metadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object)
                        model = GetString(metadata, "model");
                    profile.Skins.Add(new MinecraftSkinInfo
                    {
                        Id = "thirdparty-skin",
                        State = "ACTIVE",
                        Url = skinUrl!,
                        Variant = string.Equals(model, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic",
                    });
                }
            }
            if (textures.TryGetProperty("CAPE", out var cape) && cape.ValueKind == JsonValueKind.Object)
            {
                var capeUrl = GetString(cape, "url");
                if (!string.IsNullOrWhiteSpace(capeUrl))
                {
                    profile.Capes.Add(new MinecraftCapeInfo
                    {
                        Id = "thirdparty-cape",
                        State = "ACTIVE",
                        Url = capeUrl!,
                        Alias = "Cape",
                    });
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            throw new AuthException("invalid_response", "验证服务器返回的皮肤档案无法解析。", ex);
        }
        return profile;
    }

    /// <summary>
    /// 把档案中的皮肤/披风下载到缓存并更新账号的缓存元数据。
    /// 皮肤使用玩家名，头像按内容哈希缓存，刷新后自动使用新图。
    /// </summary>
    public static async Task UpdateCacheAsync(PlayerAccount account, MinecraftProfileInfo profile, bool skin, bool cape,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(CacheDirectory);
        var key = CacheKey(account);
        if (skin)
        {
            var active = profile.ActiveSkin;
            if (active is null || string.IsNullOrWhiteSpace(active.Url))
            {
                account.SkinUrl = "";
                account.SkinVariant = "classic";
                account.SkinFile = "";
                account.AvatarFile = "";
            }
            else
            {
                var bytes = await AuthHttp.DownloadBytesAsync(active.Url, 2 * 1024 * 1024, ct).ConfigureAwait(false);
                var slim = string.Equals(active.Variant, "slim", StringComparison.OrdinalIgnoreCase);
                PlayerAccountService.StoreDownloadedSkin(account, bytes, slim);
                account.SkinUrl = active.Url;
            }
        }
        if (cape)
        {
            var activeCape = profile.ActiveCape;
            if (activeCape is null || string.IsNullOrWhiteSpace(activeCape.Url))
            {
                account.CapeUrl = "";
                account.CapeFile = "";
            }
            else
            {
                account.CapeUrl = activeCape.Url;
                account.CapeFile = "";
                try
                {
                    var bytes = await AuthHttp.DownloadBytesAsync(activeCape.Url, 1024 * 1024, ct).ConfigureAwait(false);
                    var hash = HashHex(bytes)[..12];
                    var capeFile = $"{key}-{hash}-cape.png";
                    var path = Path.Combine(CacheDirectory, capeFile);
                    if (ExistingFile(path) is null) WriteAtomic(path, bytes);
                    account.CapeFile = capeFile;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    AppEnvironment.Log("下载披风纹理失败：" + ex.Message);
                }
            }
        }
    }

    /// <summary>本地只接受原生 PNG。先检查体积和 IHDR 尺寸，再交由解码器校验内容。</summary>
    public static (byte[] Content, string FileName) PrepareSkinUpload(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new AuthException("file_not_found", "找不到所选的皮肤文件。");
        if (!Path.GetExtension(filePath).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new AuthException("invalid_skin", "只支持 PNG 皮肤文件。");
        try
        {
            if (new FileInfo(filePath).Length > 24 * 1024)
                throw new AuthException("skin_too_large", "皮肤文件不能超过 24 KB。");
            var bytes = File.ReadAllBytes(filePath);
            ValidateSkin(bytes);
            return (bytes, Path.GetFileName(filePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AuthException("file_unreadable", "无法读取皮肤文件：" + ex.Message, ex);
        }
    }

    internal static void ValidateSkin(byte[] bytes)
    {
        if (bytes.Length > 24 * 1024) throw new AuthException("skin_too_large", "皮肤文件不能超过 24 KB。");
        if (bytes.Length < 45 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] {137, 80, 78, 71, 13, 10, 26, 10}) ||
            !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8) || !bytes.AsSpan(bytes.Length - 8, 4).SequenceEqual("IEND"u8))
            throw new AuthException("invalid_skin", "需要完整有效的 PNG 图片。");
        var width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
        var height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        if (width != 64 || height is not (32 or 64))
            throw new AuthException("invalid_skin_size", "皮肤图片必须为 64×32 或 64×64 像素。");
        try
        {
            using var stream = new MemoryStream(bytes);
            using var image = Image.FromStream(stream, false, true);
            if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Width != width || image.Height != height)
                throw new InvalidDataException();
        }
        catch (Exception ex)
        {
            throw new AuthException("invalid_skin", "无法识别皮肤图片，请选择有效的 PNG 文件。", ex);
        }
    }

    /// <summary>下载并生成披风正面预览（12×17 → 60×85），用于“修改披风”列表；失败返回 null。</summary>
    public static async Task<string?> GetCapeFrontAsync(MinecraftCapeInfo cape, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cape.Url)) return null;
        try
        {
            Directory.CreateDirectory(CapeDirectory);
            var hash = HashHex(Encoding.UTF8.GetBytes(cape.Url))[..16];
            var frontPath = Path.Combine(CapeDirectory, $"front-{hash}.png");
            if (ExistingFile(frontPath) is not null) return frontPath;
            var bytes = await AuthHttp.DownloadBytesAsync(cape.Url, 1024 * 1024, ct).ConfigureAwait(false);
            if (ExistingFile(frontPath) is null) WriteAtomic(frontPath, BuildCapeFront(bytes));
            return ExistingFile(frontPath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppEnvironment.Log("获取披风预览失败：" + ex.Message);
            return null;
        }
    }

    /// <summary>常见披风别名 → 中文显示名；未知别名原样返回。</summary>
    public static string GetCapeDisplayName(string? alias)
    {
        var value = (alias ?? "").Trim();
        if (value.Length == 0) return "披风";
        return value switch
        {
            "Cape" => "披风",
            "Migrator" => "迁移者披风",
            "Vanilla" or "Vanilla Cape" => "原版披风",
            "Founder's Cape" or "Founder" => "创始人披风",
            "Cherry Blossom" => "樱花披风",
            "15th Anniversary" => "15 周年披风",
            "Purple Heart" => "紫心披风",
            "MCC15Year" => "MCC 15 周年披风",
            "Pan" => "煎饼披风",
            "Twitch" => "Twitch 披风",
            "Follower's Cape" => "关注者披风",
            "Mojang" or "Mojang Cape" => "Mojang 披风",
            "MineCon 2011" or "MineCon 2012" or "MineCon 2013" or "MineCon 2015" or "MineCon 2016" => value,
            _ => value,
        };
    }

    // ---------------- 图像处理 ----------------

    private static byte[] BuildHead(byte[] skinBytes)
    {
        try
        {
            using var stream = new MemoryStream(skinBytes);
            using var source = Image.FromStream(stream);
            if (source.Width < 64 || source.Height < 32)
                throw new AuthException("invalid_skin", "皮肤图片尺寸不足（至少 64×32）。");
            var scale = Math.Max(1, (int)Math.Round(source.Width / 64d));
            var faceSize = Math.Max(1, source.Width / 8);
            using var bitmap = new Bitmap(128, 128, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.Transparent);
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.DrawImage(source, new Rectangle(0, 0, 128, 128),
                    new Rectangle(scale * 8, scale * 8, faceSize, faceSize), GraphicsUnit.Pixel);
                var hatX = scale * 40;
                var hatY = scale * 8;
                if (source.Width >= hatX + faceSize && source.Height >= hatY + faceSize)
                    graphics.DrawImage(source, new Rectangle(0, 0, 128, 128),
                        new Rectangle(hatX, hatY, faceSize, faceSize), GraphicsUnit.Pixel);
            }
            using var output = new MemoryStream();
            bitmap.Save(output, ImageFormat.Png);
            return output.ToArray();
        }
        catch (AuthException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AuthException("invalid_skin", "下载的皮肤图片无法解析。", ex);
        }
    }

    private static byte[] BuildCapeFront(byte[] capeBytes)
    {
        using var stream = new MemoryStream(capeBytes);
        using var source = Image.FromStream(stream);
        if (source.Width < 11 || source.Height < 17)
            throw new InvalidDataException("披风纹理尺寸无效。");
        using var bitmap = new Bitmap(60, 85, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(source, new Rectangle(5, 0, 50, 85), new Rectangle(1, 0, 10, 17), GraphicsUnit.Pixel);
        }
        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    // ---------------- 缓存文件 ----------------

    private static string? ExistingFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length > 0 ? path : null;
        }
        catch
        {
            return null;
        }
    }

    internal static void WriteAtomic(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temp, path, true);
                    return;
                }
                catch (IOException) when (attempt < 4)
                {
                    Thread.Sleep(80);
                }
            }
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static string HashHex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string? GetString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }
}
