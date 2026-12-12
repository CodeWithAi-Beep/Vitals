using System.IO;
using System.Text;

namespace Vitals.Core;

/// <summary>
/// Exercises the live release check and the download + SHA-256 verification
/// without touching the installed copy. Used by --updatetest.
/// </summary>
public static class UpdateSelfTest
{
    public static void Run()
    {
        var log = new StringBuilder();
        void Line(string text = "") => log.AppendLine(text);
        string downloaded = null;

        try
        {
            Line($"VITALS UPDATE SELF TEST  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line($"Current version: {UpdateService.DisplayVersion}");
            Line();

            var update = UpdateService.CheckAsync(CancellationToken.None).GetAwaiter().GetResult();
            Line($"Latest release:  {update.DisplayVersion}  ({update.Tag})");
            Line($"Release page:    {update.ReleaseUrl}");
            Line($"Installer:       {update.SetupUrl}");
            Line($"Checksum:        {update.ChecksumUrl}");
            Line($"Setup size:      {(update.SetupSize > 0 ? Fmt.Bytes(update.SetupSize) : "unknown")}");
            Line($"Is newer:        {UpdateService.IsNewer(update)}");
            Line();

            Line("Downloading and checking SHA-256...");
            downloaded = UpdateService.DownloadAsync(update, null, CancellationToken.None)
                .GetAwaiter().GetResult();

            var file = new FileInfo(downloaded);
            Line($"Downloaded:      {file.FullName}");
            Line($"Actual size:     {Fmt.Bytes(file.Length)}");
            Line("Checksum:        verified");
            Line();
            Line("RESULT: OK");
        }
        catch (Exception ex)
        {
            Line(ex.ToString());
            Line();
            Line("RESULT: FAILED");
        }
        finally
        {
            if (downloaded != null)
            {
                try { File.Delete(downloaded); } catch { }
            }

            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-updatetest.txt"), log.ToString());
            }
            catch { }

            try
            {
                if (Native.AttachConsole(-1))
                {
                    var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                    Console.SetOut(stdout);
                    Console.Write(log.ToString());
                }
            }
            catch { }
        }
    }
}
