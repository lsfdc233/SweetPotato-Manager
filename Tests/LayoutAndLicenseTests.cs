// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using SweetPotatoManager.Services;

internal static class LayoutAndLicenseTests
{
    internal static void Run(string root, Action<bool, string> check)
    {
        foreach (var (width, height) in new[] { (1024, 600), (1280, 720), (1366, 768), (1920, 1080),
                     (2560, 1440), (3840, 2160), (1080, 1920) })
        foreach (var dpi in new[] { 96, 120, 144, 168, 192, 240 })
        {
            var area = new WindowLayout(-width, 48, width, height - 88);
            var centered = area.Center(1050, 735, dpi / 96d);
            var moved = area.Fit(new WindowLayout(-20, -50, 1510, 1020));
            check(centered.X >= area.X && centered.Y >= area.Y && centered.Width > 0 && centered.Height > 0 &&
                  centered.Width == Math.Min((int)Math.Round(1050 * dpi / 96d), width - 24) &&
                  centered.Height == Math.Min((int)Math.Round(735 * dpi / 96d), area.Height - 24) &&
                  area.Fit(centered) == centered && moved.X + moved.Width <= 0 &&
                  moved.Y == 48 && moved.Y + moved.Height <= height - 40 && area.Fit(moved) == moved,
                $"window placement {width}x{height} at {dpi / .96:0}% with monitor offset and taskbar");
        }

        Directory.CreateDirectory(root);
        check(LicenseCatalog.Load(root) is [_, _, _] && LicenseCatalog.Load(root)[0].Read().Contains("无法"),
            "missing installation resources have a readable fallback");
        File.WriteAllText(Path.Combine(root, "LICENSE"), "GNU GENERAL PUBLIC LICENSE\n Version 3, 29 June 2007");
        var dir = Directory.CreateDirectory(Path.Combine(root, "licenses")).FullName;
        File.WriteAllText(Path.Combine(dir, "TailScale.txt"), "BSD 3-Clause License");
        File.WriteAllText(Path.Combine(dir, "PCL-CE.txt"), "Apache License\n    Version 2.0");
        File.WriteAllText(Path.Combine(dir, "Demo.md"), "# The MIT License");
        File.WriteAllText(Path.Combine(dir, "ignore.exe"), "");
        var map = Path.Combine(dir, "repositories.json");
        File.WriteAllText(map, """{"tailscale":"https://github.com/tailscale/tailscale","Demo":"file:///C:/demo","PCL-CE":"https://x:y@example.org/test"}""");
        var docs = LicenseCatalog.Load(root);
        check(docs.Count == 6 && docs[0].Type == "GPL-3.0" && docs[1].Markdown && !docs[2].Markdown &&
              docs[3] is { Name: "Demo", Markdown: true, Type: "MIT License", Repository: null } &&
              docs[4] is { Name: "PCL-CE", Type: "Apache License 2.0", Repository: null } &&
              docs[5] is { Name: "TailScale", Type: "BSD 3-Clause", Repository.Host: "github.com" },
              "dynamic licenses, type, casing, Markdown and safe project links");
        File.WriteAllText(map, "{");
        check(LicenseCatalog.Load(root) is { Count: 6 } offline && offline.All(d => d.Repository == null),
            "malformed map does not hide local notices");
    }
}
