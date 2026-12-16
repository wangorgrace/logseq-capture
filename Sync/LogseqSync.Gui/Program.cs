using LogseqSync.Core;

namespace LogseqSync.Gui;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(new ConfigStore()));
    }
}
