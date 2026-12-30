// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SweetPotatoManager.Views;

internal static class WindowGlass
{
    // XAML roots start with a theme-aware solid brush. Only uncover the compositor
    // after the desktop material has attached. WinUI tracks system policy and theme.
    internal static void Apply(Window window, Panel root)
    {
        WindowPlacement.Track(window, root);
        try
        {
            if (!DesktopAcrylicController.IsSupported()) return;
            window.SystemBackdrop = new DesktopAcrylicBackdrop();
            root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Desktop acrylic unavailable: {ex.Message}");
        }
    }
}
