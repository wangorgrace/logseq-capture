using System.Drawing;
using System.Windows.Forms;

namespace LogseqSync.Desktop;

public sealed record DesktopMonitor(string DeviceName, bool IsPrimary, Rectangle Bounds);

public static class Monitors
{
    public static IReadOnlyList<DesktopMonitor> All() =>
        Screen.AllScreens
            .Select(screen => new DesktopMonitor(screen.DeviceName, screen.Primary, screen.Bounds))
            .ToArray();
}
