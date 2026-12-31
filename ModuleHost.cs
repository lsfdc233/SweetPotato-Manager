// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SweetPotatoManager.Services;

namespace SweetPotatoManager;

internal static class ModuleHost
{
    private static readonly string[] Arguments = Environment.GetCommandLineArgs();
    internal static bool IsModule => Arguments is [_, "--module", _];
    internal static ToolModules Catalog => new(Path.Combine(AppEnvironment.ProfileRoot, "models"));
    private static string Approval(Guid id) => Path.Combine(AppEnvironment.ProfileRoot, "Config", "ModuleTrust", $"{id:N}.sha256");
    private static bool Approved(Guid id, string digest) => File.Exists(Approval(id)) && File.ReadAllText(Approval(id)) == digest;

    internal static async Task Launch(XamlRoot root, ToolModule module)
    {
        var digest = await Task.Run(() => ToolModule.Digest(module.ReadLibrary()));
        if (!Approved(module.Id, digest))
        {
            if (!await UiHelpers.ConfirmAsync(root, "信任并运行此模块？",
                $"{module.Name}  ·  {module.Version}\n作者（自行声明）：{module.Author}\n\n" +
                "原生模块拥有当前 Windows 用户的文件与网络权限。请只运行来源可信的模块。此授权仅记住当前 DLL，文件变化后会重新询问。\n\nSHA-256\n" + digest, "信任并运行")) return;
            Directory.CreateDirectory(Path.GetDirectoryName(Approval(module.Id))!);
            await File.WriteAllTextAsync(Approval(module.Id), digest);
        }
        using var process = Process.Start(new ProcessStartInfo(AppEnvironment.SelfExe)
        {
            UseShellExecute = false,
            ArgumentList = { "--module", module.Id.ToString("N") }
        });
    }

    // The child runs its own WinUI loop. Never resolve or run an assembly in the manager process.
    internal static Window CreateWindow()
    {
        try
        {
            var id = Guid.ParseExact(Arguments[2], "N");
            var module = Catalog.Installed().Single(m => m.Id == id);
            var bytes = module.ReadLibrary();
            if (!Approved(id, ToolModule.Digest(bytes))) throw new InvalidDataException("模块已更改，请从工具页重新确认。");
            var entry = Assembly.Load(bytes).GetType("SweetPotatoModule.MainWindow", throwOnError: true)!;
            if (!typeof(Window).IsAssignableFrom(entry)) throw new InvalidDataException("缺少 WinUI 3 窗口入口。");
            var window = (Window)Activator.CreateInstance(entry, module.Folder)!;
            Views.WindowPlacement.Center(window, 1320, 850);
            if (window.Content is FrameworkElement root) Views.WindowPlacement.Track(window, root);
            return window;
        }
        catch (Exception ex)
        {
            var error = new Window { Title = "模块无法启动", Content = new TextBlock
                { Text = ex.GetBaseException().Message, Margin = new Thickness(24), TextWrapping = TextWrapping.Wrap } };
            Views.WindowPlacement.Center(error, 520, 245);
            return error;
        }
    }
}
