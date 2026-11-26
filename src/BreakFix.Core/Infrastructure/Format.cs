namespace BreakFix.Core.Infrastructure;

public static class Format
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    /// <summary>Human-readable byte size, e.g. 1610612736 -> "1.5 GB".</summary>
    public static string Bytes(long bytes)
    {
        if (bytes < 0) return "n/a";
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < Units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{size:0} {Units[unit]}" : $"{size:0.0} {Units[unit]}";
    }

    /// <summary>Thousands-separated count, e.g. 1234 -> "1,234".</summary>
    public static string Count(long value) => value.ToString("N0");
}
