using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace Vitals.Core;

public static class Admin
{
    public static bool IsElevated
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public static bool RelaunchElevated()
    {
        try
        {
            var exe = Environment.ProcessPath;
#if STORE_BUILD
            // A packaged exe started by its WindowsApps path loses its package
            // identity; the app execution alias relaunches it inside the package.
            var alias = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Microsoft\WindowsApps\vitals.exe");
            if (File.Exists(alias)) exe = alias;
#endif
            if (string.IsNullOrEmpty(exe)) return false;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
