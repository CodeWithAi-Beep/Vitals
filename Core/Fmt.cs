namespace Vitals.Core;

public static class Fmt
{
    public static string Bytes(long b)
    {
        if (b < 0) b = 0;
        if (b < 1024) return b + " B";
        double kb = b / 1024.0;
        if (kb < 1024) return kb.ToString("0") + " KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return mb.ToString("0") + " MB";
        double gb = mb / 1024.0;
        return gb < 100 ? gb.ToString("0.0") + " GB" : gb.ToString("0") + " GB";
    }

    public static string Rate(double bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return bytesPerSecond.ToString("0") + " B/s";
        if (bytesPerSecond < 1048576) return (bytesPerSecond / 1024.0).ToString("0.0") + " KB/s";
        return (bytesPerSecond / 1048576.0).ToString("0.0") + " MB/s";
    }

    public static string Uptime(TimeSpan t)
    {
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        return $"{t.Minutes}m";
    }
}
