// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.IO.Compression;
using System.Net;
using SweetPotatoManager.Services.Updates;

internal static class FileIconTests
{
    private sealed class Source : HttpMessageHandler
    {
        internal readonly List<Uri> Requests = [];
        internal string Host = "cdn.modrinth.com";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Requests.Add(uri);
            HttpContent content = uri.Host == Host ? new ByteArrayContent([8, 9]) :
                uri.AbsolutePath.Contains("version_file") ? new StringContent("""{"project_id":"ABC"}""") :
                new StringContent("{\"project_type\":\"mod\",\"icon_url\":\"https://" + Host + "/logo.png\"}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    internal static async Task Run(string root, Action<bool, string> check)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "private.jar.disabled");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var manifest = new StreamWriter(zip.CreateEntry("fabric.mod.json").Open()))
                manifest.Write("""{"id":"demo","icon":{"16":"tiny.png","96":"large.png"}}""");
            using (var small = zip.CreateEntry("tiny.png").Open()) small.Write([1]);
            using (var large = zip.CreateEntry("large.png").Open()) large.Write([2]);
        }
        var fabric = ComponentDetails.ReadJar(path, new("fabric-1.21.1.jar", ""));
        check(fabric.Loader == "Fabric" && fabric.Minecraft == "1.21.1", "Fabric version fallback uses MC version in file name");
        foreach (var neo in new[] { false, true })
        {
            var jar = Path.Combine(root, (neo ? "neoforge" : "forge") + ".jar");
            using (var zip = ZipFile.Open(jar, ZipArchiveMode.Create))
            using (var descriptor = new StreamWriter(zip.CreateEntry(neo ? "META-INF/neoforge.mods.toml" : "META-INF/mods.toml").Open()))
                descriptor.Write("""
                    [[mods]] # mandatory
                    modId="apothic_enchanting"
                    displayName="Apothic Enchanting"
                    version="1.6.4"
                    [[dependencies.apothic_enchanting]]
                    modId="minecraft"
                    versionRange="[1.21.1,)"
                    """);
            var info = ComponentDetails.ReadJar(jar, new("图标测试/demo.jar", ""));
            var request = new IconRequest("图标测试/demo.jar", jar) { DeclaredMod = info.Loader != null };
            check(info.Loader == (neo ? "NeoForge" : "Forge") && info.Minecraft == "1.21.1+" &&
                info.ModVersion == "1.6.4" && request.Kind == "mod", "descriptor detects outside mods/ for " + info.Loader);
        }
        check(FilePreview.Video(FilePreview.Extension("test/clip.MP4")) && FilePreview.Image(FilePreview.Extension("图标测试/icon.png"))
            && !FilePreview.Supports("config.yaml"), "preview media types do not include config files");
        var mod = new IconRequest("mods/private.jar.disabled", path);
        check(await FileIcons.LocalAsync(mod, default) is [2], "disabled Fabric mod prefers a suitable icon size");
        var pack = Path.Combine(root,"pack.zip.old");
        using (var zip = ZipFile.Open(pack, ZipArchiveMode.Create))
        using (var image = zip.CreateEntry("folder/Pack.PNG").Open()) image.Write([3]);
        check(await FileIcons.LocalAsync(new("shaderpacks/pack.zip.old",pack),default) is [3], "nested shader pack cover");
        File.WriteAllBytes(Path.Combine(root, "pack.png"), [4]);
        check(await FileIcons.LocalAsync(new("resourcepacks/folder",root),default) is [4], "directory resource pack cover");
        check(new IconRequest("NeoForge-1.21.1-21.1.264.jar",null).Symbol.Glyph == "☕" &&
            mod.Symbol.Glyph != "☕" && new IconRequest("foo.JSON", null).Symbol.Description == "配置",
            "generic Java, mod and config fallbacks are distinct");
        var source = new Source();
        using var http = new HttpClient(source);
        var client = new ProjectIcons(http,Path.Combine(root, "cache"));
        check(await client.GetAsync(mod,default) is [8,9] && await client.GetAsync(mod,default) is [8,9] &&
            source.Requests.Count == 3 && source.Requests[0].AbsolutePath.StartsWith("/v2/version_file/") &&
            !source.Requests.Any(r => r.ToString().Contains("private")), "website fallback uses exact hash then cache, never local name");
        source.Host = "localhost";
        var remote = new IconRequest("mods/sodium-neoforge-0.8.13.jar",null);
        check(await client.GetAsync(remote,default) == null && source.Requests.Last().AbsolutePath == "/v2/project/sodium" &&
            source.Requests.Count == 4 && await client.GetAsync(remote,default) == null && source.Requests.Count == 4,
            "new remote mod uses public slug, off-CDN icon blocked and failure cached");
        check(await client.GetAsync(new("private/config.toml",path),default) == null && source.Requests.Count == 4,
            "ordinary updates never query project websites");
    }
}
