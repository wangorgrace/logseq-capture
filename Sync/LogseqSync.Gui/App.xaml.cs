using System.Windows;
using LogseqSync.Core;

namespace LogseqSync.Gui;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow(new ConfigStore());
        MainWindow = window;
        window.Show();
    }
}
