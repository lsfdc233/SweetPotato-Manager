// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Net;

namespace SweetPotatoManager.Services;

public sealed record SkinEntry(string FileName, string Path, bool Slim);

public static partial class PlayerAccountService
{
    private static string Skins => Path.Combine(AppEnvironment.ProfileRoot, "Skins");
    private static string Models => Path.Combine(AppEnvironment.ProfileRoot, "SkinModels");

    private static string SkinBase(string name) =>
        name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    public static string? ValidateSkinName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !SafeBaseName(SkinBase(name)))
            return "名称不符合 Windows 文件名规范，请勿使用保留名称、路径、尾部空格或句点。";
        if (File.Exists(Path.Combine(Skins, SkinBase(name) + ".png"))) return "皮肤库中已有同名文件。";
        return null;
    }

    internal static string? SkinPath(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            !SafeBaseName(SkinBase(fileName))) return null;
        var path = Path.Combine(Skins, fileName);
        if (!File.Exists(path)) return null;
        try
        {
            CheckLink(Skins);
            CheckLink(path);
            return path;
        }
        catch (IOException) { return null; }
    }

    private static string ModelFile(string fileName) => Path.Combine(Models, fileName + ".slim");

    public static SkinEntry[] ListSkins()
    {
        lock (Sync)
        {
            if (!Directory.Exists(Skins)) return [];
            CheckLink(Skins);
            var result = new List<SkinEntry>();
            foreach (var file in Directory.EnumerateFiles(Skins, "*.png"))
            {
                var name = Path.GetFileName(file);
                if (SkinPath(name) == null) continue;
                try { AuthSkinService.PrepareSkinUpload(file); }
                catch (AuthException) { continue; }
                result.Add(new SkinEntry(name, file, File.Exists(ModelFile(name))));
            }
            return result.OrderBy(f => f.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public static SkinEntry AddSkin(string sourcePath, string name, bool slim)
    {
        var (content, _) = AuthSkinService.PrepareSkinUpload(sourcePath);
        lock (Sync)
        {
            if (ValidateSkinName(name) is { } error) throw new ArgumentException(error);
            return StoreSkin(SkinBase(name) + ".png", content, slim, false);
        }
    }

    private static SkinEntry StoreSkin(string fileName, byte[] bytes, bool slim, bool replace)
    {
        var path = Path.Combine(Skins, fileName);
        var marker = ModelFile(fileName);
        CheckLink(Skins);
        CheckLink(Models);
        CheckLink(path);
        CheckLink(marker);
        Directory.CreateDirectory(Skins);
        Directory.CreateDirectory(Models);
        if (replace) AuthSkinService.WriteAtomic(path, bytes);
        else
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes);
        }
        if (slim) AuthSkinService.WriteAtomic(marker, []);
        else File.Delete(marker);
        return new SkinEntry(fileName, path, slim);
    }

    internal static void StoreDownloadedSkin(PlayerAccount account, byte[] content, bool slim)
    {
        AuthSkinService.ValidateSkin(content);
        if (!SafeBaseName(account.Name)) throw new IOException("无效的玩家名。");
        lock (Sync)
        {
            RequireCurrent(account);
            var entry = StoreSkin(account.Name + ".png", content, slim, true);
            account.SkinFile = entry.FileName;
            account.SkinVariant = slim ? "slim" : "classic";
            account.AvatarFile = "";
        }
    }

    private static void MigrateSkin(PlayerAccount account)
    {
        var file = account.SkinFile;
        account.SkinFile = account.AvatarFile = "";
        if (string.IsNullOrEmpty(file) || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            !SafeBaseName(SkinBase(file))) return;
        var path = Path.Combine(AuthSkinService.CacheDirectory, file);
        if (!File.Exists(path)) return;
        try
        {
            CheckLink(path);
            var (data, _) = AuthSkinService.PrepareSkinUpload(path);
            var name = account.Name + ".png";
            if (File.Exists(Path.Combine(Skins, name))) name = account.Name + "-" + Guid.NewGuid().ToString("N")[..8] + ".png";
            account.SkinFile = StoreSkin(name, data, account.SkinVariant == "slim", false).FileName;
        }
        catch (Exception ex) when (ex is IOException or AuthException or UnauthorizedAccessException)
        {
            AppEnvironment.Log("旧版头像无法导入，已保留原文件。");
        }
    }

    public static void DeleteSkin(string fileName)
    {
        lock (Sync)
        {
            var path = SkinPath(fileName) ?? throw new FileNotFoundException("找不到该皮肤。");
            var affected = ListArchives().Where(a => a.SkinFile.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                .Select(a => ReadArchive(a.Name)).ToArray();
            var changed = new List<PlayerAccount>();
            try
            {
                foreach (var account in affected)
                {
                    var updated = account.Copy();
                    updated.SkinFile = updated.AvatarFile = updated.SkinUrl = "";
                    updated.SkinVariant = "classic";
                    SaveCore(updated, activate: false);
                    changed.Add(account);
                }
                File.Delete(path);
            }
            catch
            {
                foreach (var previous in changed) SaveCore(previous, activate: false);
                throw;
            }
            if (_current != null && changed.Any(a => SameIdentity(a, _current))) _current = null;
            if (Editing.Value is { } edit && changed.Any(a => SameIdentity(a, edit.Account)))
                edit.Account = ReadArchive(edit.Account.Name);
            File.Delete(ModelFile(fileName));
        }
    }

    public static async Task ApplySkinAsync(string fileName, CancellationToken ct = default)
    {
        var account = Current;
        if (!account.LoggedIn) throw new InvalidOperationException("请先选择玩家档案。");
        var path = SkinPath(fileName) ?? throw new FileNotFoundException("找不到该皮肤。");
        var content = AuthSkinService.PrepareSkinUpload(path).Content;
        var slim = File.Exists(ModelFile(fileName));
        ct.ThrowIfCancellationRequested();
        if (account.Mode == "microsoft")
        {
            await WithMicrosoftTokenAsync(async (token, tokenCt) =>
            {
                RequireCurrent(account);
                await MicrosoftAccountService.UploadSkinAsync(token, content, fileName, slim, tokenCt).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);
        }
        else if (account.Mode == "thirdparty")
        {
            try { await ThirdPartyAuthService.UploadSkinAsync(account, content, fileName, slim, ct).ConfigureAwait(false); }
            catch (AuthHttpException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
            {
                RequireCurrent(account);
                await RefreshThirdPartyAsync(ct).ConfigureAwait(false);
                RequireCurrent(account);
                await ThirdPartyAuthService.UploadSkinAsync(Current, content, fileName, slim, ct).ConfigureAwait(false);
            }
        }
        lock (Sync)
        {
            RequireCurrent(account);
            if (SkinPath(fileName) == null || !File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
                throw new IOException("操作期间皮肤已变化，请重新选择。");
            var updated = Current.Copy();
            updated.SkinFile = fileName;
            updated.SkinVariant = slim ? "slim" : "classic";
            updated.AvatarFile = updated.SkinUrl = "";
            SaveCore(updated);
        }
    }

    public static async Task<string> RefreshNameAsync(CancellationToken ct = default)
    {
        var account = Current;
        var profile = await FetchProfileAsync(account, ct).ConfigureAwait(false);
        VerifyProfile(account, profile);
        if (string.IsNullOrWhiteSpace(profile.Name)) throw new AuthException("invalid_profile", "服务器未返回玩家名。");
        lock (Sync)
        {
            RequireCurrent(account);
            var next = Current.Copy();
            next.Name = profile.Name.Trim();
            SaveCore(next, Current.Name);
            return next.Name;
        }
    }

    private static void VerifyProfile(PlayerAccount account, MinecraftProfileInfo profile)
    {
        if (string.IsNullOrEmpty(profile.Id) ||
            !string.Equals(profile.Id.Replace("-", ""), account.Uuid.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
            throw new AuthException("invalid_profile", "服务器返回的档案与当前玩家 UUID 不一致。");
    }

    private static async Task UpdateTextureAsync(PlayerAccount account, MinecraftProfileInfo profile,
        bool skin, bool cape, CancellationToken ct)
    {
        VerifyProfile(account, profile);
        RequireCurrent(account);
        var updated = Current.Copy();
        await AuthSkinService.UpdateCacheAsync(updated, profile, skin, cape, ct).ConfigureAwait(false);
        lock (Sync)
        {
            RequireCurrent(account);
            var next = Current.Copy();
            if (skin)
            {
                next.SkinUrl = updated.SkinUrl;
                next.SkinVariant = updated.SkinVariant;
                next.SkinFile = updated.SkinFile;
                next.AvatarFile = updated.AvatarFile;
            }
            if (cape)
            {
                next.CapeUrl = updated.CapeUrl;
                next.CapeFile = updated.CapeFile;
            }
            SaveCore(next);
        }
    }
}
