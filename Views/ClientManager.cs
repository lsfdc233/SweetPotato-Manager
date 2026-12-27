using Microsoft.UI.Xaml;

namespace SweetPotatoManager.Views;

public sealed partial class ClientPage
{
    private void ShowManager()
    {
        var m = _context.State.Manager;
        var version = m.CurrentVersion + (m.UpdateAvailable ? " → " + m.LatestTag : "");
        ManagerStatus.Text = version + "   ·   " + (_context.ApplyOnExit ? "退出时安装" : _context.ManagerStatus);
    }

    private void ManagerClicked(object sender, RoutedEventArgs args) =>
        (AppServices.MainWindow as MainWindow)?.ShowManagerUpdate();
}
