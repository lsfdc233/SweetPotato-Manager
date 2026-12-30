// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SweetPotatoManager.Services;

public static partial class PlayerAccountService
{
    private const string NoSelection = "-";
    private const string ProtectedPrefix = "dpapi-v1:";
    private static string Archives => Path.Combine(AppEnvironment.ProfileRoot, "Archives");

    private static bool SafeBaseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 180 || name != name.Trim() || name.EndsWith('.') ||
            name.StartsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        return !Regex.IsMatch(name.Split('.')[0].TrimEnd(), @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static void ValidateOffline(string name)
    {
        if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_]{1,16}\z") || !SafeBaseName(name))
            throw new ArgumentException("离线玩家名需为 1 至 16 位字母、数字或下划线，且不能是 Windows 保留名称。");
    }

    private static string ArchivePath(string name)
    {
        if (!SafeBaseName(name) || name == NoSelection) throw new ArgumentException("玩家名无法用作档案文件名。");
        var path = Path.Combine(Archives, name + ".json");
        CheckLink(Archives);
        CheckLink(path);
        return path;
    }

    private static void CheckLink(string path)
    {
        if (new FileInfo(path).LinkTarget != null || new DirectoryInfo(path).LinkTarget != null)
            throw new IOException("玩家档案和皮肤不能使用链接路径。");
    }

    private static void ValidateAvailableName(string name, string? previous)
    {
        if (File.Exists(ArchivePath(name)) && !string.Equals(name, previous, StringComparison.OrdinalIgnoreCase))
            throw new IOException("已存在同名玩家档案，请先处理重名。");
    }

    private static bool SameIdentity(PlayerAccount a, PlayerAccount b) =>
        a.Mode == b.Mode && a.Server == b.Server && a.Uuid.Equals(b.Uuid, StringComparison.OrdinalIgnoreCase);

    private static void RequireCurrent(PlayerAccount account)
    {
        if (!SameIdentity(Current, account)) throw new InvalidOperationException("已切换玩家档案，本次操作已取消。");
    }

    // 绑定账户和服务器，避免档案中改写验证服务器后向其他站点发送旧令牌。
    private static PlayerAccount TransformCredentials(PlayerAccount source, bool protect)
    {
        var copy = source.Copy();
        string Transform(string value, string field)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var entropy = Encoding.UTF8.GetBytes($"SPCM|{source.Mode}|{source.Uuid}|{source.Server}|{field}");
            if (protect)
                return ProtectedPrefix + Convert.ToBase64String(ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(value), entropy, DataProtectionScope.CurrentUser));
            if (!value.StartsWith(ProtectedPrefix, StringComparison.Ordinal))
                throw new InvalidDataException("档案登录信息无法识别。");
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value[ProtectedPrefix.Length..]),
                entropy, DataProtectionScope.CurrentUser));
        }
        copy.AccessToken = Transform(copy.AccessToken, "access");
        copy.ClientToken = Transform(copy.ClientToken, "client");
        copy.RefreshToken = Transform(copy.RefreshToken, "refresh");
        return copy;
    }

    private static PlayerAccount ReadArchive(string name)
    {
        var account = ParseAccount(File.ReadAllText(ArchivePath(name)));
        if (!string.Equals(account.Name, name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("档案中的玩家名与文件名不一致。");
        return TransformCredentials(account, false);
    }

    private static PlayerAccount ParseAccount(string text)
    {
        var account = JsonSerializer.Deserialize<PlayerAccount>(text, JsonOptions) ?? throw new InvalidDataException("玩家档案为空。");
        account.Mode = NormalizeMode(account.Mode);
        account.Name = Clean(account.Name);
        account.Uuid = Clean(account.Uuid);
        account.AccessToken = Clean(account.AccessToken);
        account.ClientToken = Clean(account.ClientToken);
        account.RefreshToken = Clean(account.RefreshToken);
        account.Server = Clean(account.Server);
        account.ServerName = Clean(account.ServerName);
        account.SkinUrl = Clean(account.SkinUrl);
        account.CapeUrl = Clean(account.CapeUrl);
        account.SkinFile = Clean(account.SkinFile);
        account.SkinVariant = string.Equals(account.SkinVariant, "slim", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic";
        if (account.Mode == "offline" && account.LoggedIn) account.Uuid = OfflineUuid(account.Name);
        return account;
    }

    private static PlayerAccount Load()
    {
        try
        {
            var config = ConfigStore.Current;
            var active = Clean(config.ActiveArchive);
            if (active == NoSelection) return new();
            if (active.Length > 0) return ReadArchive(active);

            // 仅旧版未写过 ActiveArchive 时迁移；不从管理器服务器身份猜测游戏身份。
            var legacy = Path.Combine(ConfigStore.ConfigDirectory, "account.json");
            PlayerAccount account;
            if (File.Exists(legacy))
            {
                CheckLink(legacy);
                var text = File.ReadAllText(legacy);
                account = ParseAccount(text);
                if (!account.LoggedIn) return new();
                using var doc = JsonDocument.Parse(text);
                foreach (var property in doc.RootElement.EnumerateObject())
                    if (property.Name.Equals("SkinFile", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                        account.SkinFile = Clean(property.Value.GetString());
            }
            else
            {
                var name = Clean(config.GamePlayerName);
                if (name.Length == 0) return new();
                ValidateOffline(name);
                account = new PlayerAccount { Name = name, Uuid = OfflineUuid(name) };
            }
            if (File.Exists(ArchivePath(account.Name))) return new();
            MigrateSkin(account);
            SaveCore(account);
            return account;
        }
        catch (Exception ex)
        {
            AppEnvironment.Log("玩家档案加载失败，未覆盖原始文件：" + ex.GetType().Name);
            return new();
        }
    }

    public static PlayerAccount[] ListArchives()
    {
        lock (Sync)
        {
            _ = Current;
            if (!Directory.Exists(Archives)) return [];
            CheckLink(Archives);
            var results = new List<PlayerAccount>();
            foreach (var file in Directory.EnumerateFiles(Archives, "*.json"))
            {
                try
                {
                    var account = ReadArchive(Path.GetFileNameWithoutExtension(file));
                    account.AccessToken = account.ClientToken = account.RefreshToken = "";
                    results.Add(account);
                }
                catch (Exception ex) { AppEnvironment.Log("跳过无法读取的玩家档案：" + ex.GetType().Name); }
            }
            return results.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    // 编辑其他档案时，仅让该异步调用链访问编辑对象。主窗口和启动任务保持原选择。
    private sealed class ArchiveEdit(PlayerAccount account)
    {
        internal PlayerAccount Account = account;
    }
    private static readonly AsyncLocal<ArchiveEdit?> Editing = new();

    internal static async Task EditArchiveAsync(string name, Func<Task> action)
    {
        var previous = Editing.Value;
        lock (Sync)
        {
            if (!Current.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                Editing.Value = new ArchiveEdit(ReadArchive(name));
        }
        try { await action(); }
        finally { Editing.Value = previous; }
    }

    private static void SetActive(PlayerAccount account)
    {
        if (Editing.Value is { } edit)
        {
            edit.Account = account;
            return;
        }
        var selection = account.LoggedIn ? account.Name : NoSelection;
        if (ConfigStore.Current.ActiveArchive != selection || ConfigStore.Current.PlayerName != account.Name)
            ConfigStore.Update(c =>
            {
                c.ActiveArchive = selection;
                c.GamePlayerName = account.Name;
                if (c.PlayerName != account.Name)
                {
                    c.PlayerName = account.Name;
                    c.ServerCookie = "";
                    c.ServerCookieExpiresAt = "";
                }
            });
        _current = account;
    }

    public static void SelectArchive(string name)
    {
        lock (Sync) SetActive(name.Length == 0 ? new PlayerAccount() : ReadArchive(name));
    }

    public static void DeleteArchive(string name)
    {
        lock (Sync)
        {
            var account = ReadArchive(name);
            var path = ArchivePath(name);
            var active = string.Equals(Current.Name, account.Name, StringComparison.OrdinalIgnoreCase);
            var staged = path + "." + Guid.NewGuid().ToString("N") + ".deleting";
            File.Move(path, staged);
            try
            {
                if (active) SetActive(new());
                File.Delete(staged);
            }
            catch
            {
                File.Move(staged, path);
                if (active) SetActive(account);
                throw;
            }
        }
    }

    // 档案写入后再切换选择指针。保存配置失败时将新文件和改名操作一并回滚。
    private static void SaveCore(PlayerAccount account, string? previous = null, bool activate = true)
    {
        var path = ArchivePath(account.Name);
        var renamed = !string.IsNullOrEmpty(previous) && !previous.Equals(account.Name, StringComparison.OrdinalIgnoreCase);
        if (renamed) ValidateAvailableName(account.Name, previous);
        if (File.Exists(path) && !SameIdentity(ReadArchive(account.Name), account))
            throw new IOException("已存在其他同名玩家档案，无法覆盖。");
        Directory.CreateDirectory(Archives);
        var json = JsonSerializer.Serialize(TransformCredentials(account, true), JsonOptions);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backup = File.Exists(path) ? temp + ".previous" : null;
        var oldPath = renamed ? ArchivePath(previous!) : null;
        var renamedOld = false;
        try
        {
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            if (backup == null) File.Move(temp, path);
            else File.Replace(temp, path, backup);
            try
            {
                if (oldPath != null)
                {
                    File.Move(oldPath, temp);
                    renamedOld = true;
                }
                if (activate) SetActive(account);
            }
            catch
            {
                if (renamedOld)
                {
                    renamedOld = false;
                    File.Move(temp, oldPath!);
                }
                if (backup == null) File.Delete(path);
                else File.Move(backup, path, true);
                throw;
            }
        }
        finally
        {
            try { if (renamedOld || oldPath == null) File.Delete(temp); }
            catch (IOException) { AppEnvironment.Log("档案临时文件正在使用。"); }
        }
        if (backup != null)
        {
            try { File.Delete(backup); }
            catch (IOException) { AppEnvironment.Log("旧档案备份正在使用。"); }
        }
    }
}
