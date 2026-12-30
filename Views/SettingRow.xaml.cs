// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace SweetPotatoManager.Views;

/// <summary>One setting, with the original input control kept alive through layout changes.</summary>
public sealed partial class SettingRow : UserControl
{
    public SettingRow() => InitializeComponent();

    public string Glyph
    {
        get => Symbol.Glyph;
        set => IconPack.Set(Symbol, value);
    }

    public string Header
    {
        get => Title.Text;
        set => Title.Text = value;
    }

    public string Description
    {
        get => Hint.Text;
        set
        {
            Hint.Text = value;
            Hint.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // The Expander already provides the interactive surface and chevron.
    public bool IsExpanderHeader
    {
        get => Surface.Style == null;
        set
        {
            Surface.Style = value ? null : (Style)Application.Current.Resources["CardSurface"];
            Surface.MinHeight = value ? 66 : 68;
        }
    }

    public UIElement? Action
    {
        get => Slot.Content as UIElement;
        set
        {
            Slot.Content = value;
            Slot.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void LayoutChanged(object sender, SizeChangedEventArgs e)
    {
        if (Slot.Content == null || Layout.ActualWidth <= 0) return;
        // Leave room for a 20 DIP icon, the two gaps, and at least 190 DIP of text.
        // Re-evaluate when asynchronous actions change width (e.g. Tailscale detection).
        var stack = Slot.DesiredSize.Width > 0 && Layout.ActualWidth < 242 + Slot.DesiredSize.Width;
        if (stack == (Grid.GetRow(Slot) == 1)) return;
        Grid.SetRow(Slot, stack ? 1 : 0);
        Grid.SetColumn(Slot, stack ? 1 : 2);
        Grid.SetColumnSpan(Slot, stack ? 2 : 1);
        Slot.Margin = new Thickness(0, stack ? 10 : 0, 0, 0);
        Slot.HorizontalAlignment = stack ? HorizontalAlignment.Left : HorizontalAlignment.Right;
    }
}
