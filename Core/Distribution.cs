using System.IO;

namespace Vitals.Core;

/// <summary>
/// Where this copy of Vitals came from. The Microsoft Store build is compiled
/// with STORE_BUILD: the Store delivers its updates, and Windows manages its
/// sign-in launch through the package's StartupTask.
/// </summary>
public static class Distribution
{
#if STORE_BUILD
    public const bool IsStore = true;
#else
    public const bool IsStore = false;
#endif

    /// <summary>App execution alias declared in the MSIX manifest.</summary>
    public const string StoreAlias = "vitals.exe";

    /// <summary>
    /// The path used to start a fresh copy of Vitals. A packaged app is
    /// relaunched through its execution alias so the new process keeps its
    /// package identity; the install folder path changes with every update.
    /// </summary>
    public static string LaunchPath
    {
        get
        {
            if (IsStore)
            {
                var alias = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", StoreAlias);
                if (File.Exists(alias)) return alias;
            }
            return Environment.ProcessPath;
        }
    }
}
