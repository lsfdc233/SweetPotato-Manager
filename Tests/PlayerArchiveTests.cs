// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Text.Json;
using SweetPotatoManager.Services;
using Accounts = SweetPotatoManager.Services.PlayerAccountService;

internal static partial class PlayerArchiveTests
{
    private static void Reset(Type type, string field, object? value = null) =>
        type.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, value);

    private static void Reload(string root)
    {
        Reset(typeof(ConfigStore), "_configDirectory", root);
        Reset(typeof(ConfigStore), "_config");
        Reset(typeof(Accounts), "_current");
    }

    private static byte[] Skin(Color color)
    {
        using var image = new Bitmap(64, 64);
        using (var graphics = Graphics.FromImage(image)) graphics.Clear(color);
        using var memory = new MemoryStream();
        image.Save(memory, ImageFormat.Png);
        return memory.ToArray();
    }

    internal static async Task Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        Reload(root);
        try
        {
            var archives = Path.Combine(AppEnvironment.ProfileRoot, "Archives");
            string PathOf(string name) => Path.Combine(archives, name + ".json");
            File.WriteAllText(ConfigStore.ConfigFile, "playerName: ServerOnly\n");
            check(!Accounts.Current.LoggedIn && Accounts.ListArchives().Length == 0,
                "new profile selection never falls back to manager authentication");
            var legacy = Path.Combine(root, "account.json");
            File.WriteAllText(legacy, """{"Mode":"offline","Name":"Legacy"}""");
            Reload(root);
            check(Accounts.Current.Name == "Legacy" && File.Exists(PathOf("Legacy")) && File.Exists(legacy),
                "legacy account migrated exactly once, original preserved");
            Accounts.SetOffline("Alex");
            Accounts.SelectArchive("Legacy");
            Reload(root);
            check(Accounts.Current.Name == "Legacy" && Accounts.ListArchives().Length == 2,
                "selection survives restart and keeps other profiles");
            Accounts.DeleteArchive("Legacy");
            Reload(root);
            check(!Accounts.Current.LoggedIn && !File.Exists(PathOf("Legacy")),
                "deleted active profile cannot return from old account.json");
            Accounts.SelectArchive("Alex");
            static bool Reject(Action act)
            {
                try { act(); return false; }
                catch (Exception ex) when (ex is ArgumentException or IOException or AuthException) { return true; }
            }
            check(Reject(() => Accounts.SetOffline("aLEX")) && Reject(() => Accounts.SetOffline("CON")) &&
                Reject(() => Accounts.SelectArchive("../escape")) && Accounts.Current.Name == "Alex",
                "conflicting, reserved and traversal archive names rejected");
            var source = Path.Combine(root, "source.png");
            File.WriteAllBytes(source, Skin(Color.Navy));
            var added = Accounts.AddSkin(source, "我的皮肤", true);
            check(added.FileName == "我的皮肤.png" && Accounts.ListSkins().Single().Slim &&
                Accounts.ValidateSkinName("我的皮肤.png") != null &&
                new[] { "aux.png", "../a", "oops ", "NUL.foo", "a:b", "x.", "lpt1", ".png" }.All(n => Accounts.ValidateSkinName(n) != null),
                "skin library persists arm type and validates Windows names in real time");
            File.WriteAllText(source, "not an image");
            check(Reject(() => Accounts.AddSkin(source, "invalid", false)) && Accounts.ListSkins().Length == 1,
                "file with renamed PNG extension rejected");
            Accounts.SetOffline("Other");
            var unchanged = File.ReadAllText(ConfigStore.ConfigFile);
            await Accounts.EditArchiveAsync("Alex", async () =>
            {
                await Task.Yield();
                await Accounts.ApplySkinAsync(added.FileName);
            });
            check(Accounts.Current.Name == "Other" && Accounts.Current.SkinFile == "" &&
                unchanged == File.ReadAllText(ConfigStore.ConfigFile) &&
                Accounts.ListArchives().Single(a => a.Name == "Alex").SkinFile == added.FileName,
                "editing another profile persists its skin without switching launch identity");
            Accounts.SelectArchive("Alex");
            Reload(root);
            var avatar = Accounts.GetCachedAvatarPath(Accounts.Current);
            using var saved = JsonDocument.Parse(File.ReadAllText(PathOf("Alex")));
            check(File.Exists(avatar) && saved.RootElement.GetProperty("skin").GetString() == added.FileName &&
                Accounts.Current.SkinVariant == "slim", "offline profile uses library filename and derives its avatar from PNG");
            Accounts.DeleteArchive("Alex");
            check(File.Exists(added.Path) && !Accounts.Current.LoggedIn, "archive deletion never deletes skins");
            Accounts.SetOffline("Tester");
            await Accounts.ApplySkinAsync(added.FileName);
            Accounts.DeleteSkin(added.FileName);
            check(!File.Exists(added.Path) && Accounts.Current.SkinFile == "" && Accounts.GetCachedAvatarPath(Accounts.Current) == null,
                "explicit library deletion detaches skin and cached avatar");
        }
        finally
        {
            Reset(typeof(ConfigStore), "_configDirectory");
            Reset(typeof(ConfigStore), "_config");
            Reset(typeof(Accounts), "_current");
        }
    }
}
