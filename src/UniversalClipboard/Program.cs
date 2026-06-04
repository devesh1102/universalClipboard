using System;
using System.Windows.Forms;

namespace UniversalClipboard;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleInstance = SingleInstanceGuard.Acquire();
        if (!singleInstance.HasHandle)
        {
            return;
        }

        ApplicationConfiguration.Initialize();
        using var context = new TrayApplicationContext();
        Application.Run(context);
    }
}
