// SPDX-FileCopyrightText: 2026 LiSFeDCo_ (lsfdc233)
// SPDX-License-Identifier: GPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SweetPotatoManager.Services;

namespace SweetPotatoManager.Views;

public sealed partial class OverviewPage
{
    private void CheckManagerClicked(object sender, RoutedEventArgs e) => (AppServices.MainWindow as MainWindow)?.ShowManagerUpdate();

    internal void ShowProfiles() => PlayerCardTapped(Profile, new RoutedEventArgs());

    private void PlayerCardTapped(object sender, RoutedEventArgs e)
    {
        if (_context.State.Busy || _context.SessionActive) return;
        PlayerProfileDialogs.Show(Profile, _context, async () =>
        {
            await _context.LoadAvatarAsync();
            Sync();
        });
    }
}
