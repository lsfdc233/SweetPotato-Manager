// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SweetPotatoManager.Views;

// 保留原字形编号，按语义选取 Default 里的图标。修改映射或 SVG 后执行 uv run build-icons.py。
internal static class IconPack
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["\uE706"] = "sun",
        ["\uE70F"] = "pencil",
        ["\uE710"] = "circle-plus",
        ["\uE711"] = "x",
        ["\uE713"] = "settings",
        ["\uE718"] = "grid-2x2",
        ["\uE71B"] = "link-2",
        ["\uE721"] = "search",
        ["\uE8C8"] = "copy",
        ["\uE72A"] = "arrow-right",
        ["\uE72B"] = "arrow-left",
        ["\uE72C"] = "refresh-cw",
        ["\uE72E"] = "key-round",
        ["\uE74C"] = "puzzle",
        ["\uE74D"] = "trash-2",
        ["\uE74E"] = "save",
        ["\uE767"] = "music",
        ["\uE768"] = "play",
        ["\uE769"] = "loader",
        ["\uE76B"] = "chevron-left",
        ["\uE76C"] = "chevron-right",
        ["\uE774"] = "globe",
        ["\uE777"] = "rotate-ccw",
        ["\uE77B"] = "user-round",
        ["\uE790"] = "shirt",
        ["\uE792"] = "upload",
        ["\uE7B8"] = "package",
        ["\uE7F4"] = "monitor",
        ["\uE8A5"] = "scroll-text",
        ["\uE8A9"] = "boxes",
        ["\uE8B7"] = "folder-open",
        ["\uE8B9"] = "package",
        ["\uE8BD"] = "message-circle",
        ["\uE8D6"] = "music",
        ["\uE8F1"] = "save",
        ["\uE895"] = "refresh-cw",
        ["\uE896"] = "download",
        ["\uE90F"] = "wrench",
        ["\uE91B"] = "image",
        ["\uE946"] = "info",
        ["\uE968"] = "network",
        ["\uE9D5"] = "list",
        ["\uE9D9"] = "scroll-text",
        ["\uE9F9"] = "scroll-text",
        ["\uEA18"] = "shield-check",
        ["\uEB9F"] = "image",
        ["\uED1A"] = "list-x",
        ["\uF012"] = "file-archive",
        ["\uF101"] = "server",
        ["\uF102"] = "tool-case",
        ["\uF103"] = "user-plus",
        ["\uF104"] = "user-pen",
        ["\uF105"] = "triangle-alert",
        ["\uF106"] = "eye",
        ["\uF107"] = "check",
        ["\uF108"] = "move-down",
        ["\uF10A"] = "book-marked",
        ["\uF10D"] = "list",
        ["\uF10E"] = "arrow-up-narrow-wide",
        ["\uF10F"] = "minus",
        ["\uF110"] = "coffee",
        ["\uF111"] = "monitor-cog",
        ["\uF112"] = "rocket",
        ["\uF113"] = "settings-2",
    };

    public static FontFamily Family => (FontFamily)Application.Current.Resources["ManagerIcons"];

    public static FontIcon Create(string glyph, double size)
    {
        var icon = new FontIcon { FontSize = size };
        Set(icon, glyph);
        return icon;
    }

    public static void Set(FontIcon icon, string glyph)
    {
        if (Names.ContainsKey(glyph)) icon.FontFamily = Family;
        else icon.ClearValue(FontIcon.FontFamilyProperty);
        icon.Glyph = glyph;
    }
}
