// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SweetPotatoManager.Views;

// A finite list viewport preserves virtualization even if the commands and the
// summary alone would fill the window. Only the overflow scrolls with the page.
internal static class ListViewport
{
    internal static void ReflowActions(Grid row, double width)
    {
        var commands = (FrameworkElement)row.Children[2];
        bool stack = width < 575;
        Grid.SetRow(commands, stack ? 1 : 0);
        Grid.SetColumn(commands, stack ? 0 : 2);
        Grid.SetColumnSpan(commands, stack ? 3 : 1);
        row.RowSpacing = stack ? 8 : 0;
    }

    internal static void Attach(ScrollViewer scroll, int minimumListHeight)
    {
        var grid = (Grid)scroll.Content;
        var fixedRows = grid.Children.OfType<FrameworkElement>()
            .Where(child => grid.RowDefinitions[Grid.GetRow(child)].Height.IsAuto).ToArray();
        void Update()
        {
            double fixedHeight = grid.Padding.Top + grid.Padding.Bottom + grid.RowSpacing * (grid.RowDefinitions.Count - 1);
            foreach (var child in fixedRows)
                if (child.Visibility == Visibility.Visible)
                    fixedHeight += child.ActualHeight + child.Margin.Top + child.Margin.Bottom;
            var height = Math.Max(scroll.ActualHeight, fixedHeight + minimumListHeight);
            if (double.IsNaN(grid.Height) || Math.Abs(grid.Height - height) > 0.5) grid.Height = height;
        }
        grid.Height = 640;
        scroll.SizeChanged += (_, _) => Update();
        foreach (var child in fixedRows)
        {
            child.SizeChanged += (_, _) => Update();
            child.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Update());
        }
    }
}
