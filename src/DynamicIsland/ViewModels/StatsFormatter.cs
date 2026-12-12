using System.Globalization;

namespace DynamicIsland.ViewModels;

/// <summary>Pure formatting of system stats for display (Ukrainian units, binary multiples like Windows).</summary>
public static class StatsFormatter
{
    public const string Placeholder = "—";

    private const double Kb = 1024;
    private const double Mb = Kb * 1024;
    private const double Gb = Mb * 1024;
    private const double Tb = Gb * 1024;

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>0..1 → "23 %".</summary>
    public static string Percent(double fraction) =>
        string.Create(Culture, $"{Math.Round(Math.Clamp(fraction, 0, 1) * 100):0} %");

    /// <summary>"7,9 / 16,0 ГБ".</summary>
    public static string Memory(ulong usedBytes, ulong totalBytes) =>
        string.Create(Culture, $"{usedBytes / Gb:0.0} / {totalBytes / Gb:0.0} ГБ");

    /// <summary>Drive size: "512 МБ", "8,5 ГБ", "120 ГБ", "1,8 ТБ".</summary>
    public static string Size(long bytes) => bytes switch
    {
        < (long)Gb => string.Create(Culture, $"{bytes / Mb:0} МБ"),
        < (long)(10 * Gb) => string.Create(Culture, $"{bytes / Gb:0.0} ГБ"),
        < (long)Tb => string.Create(Culture, $"{bytes / Gb:0} ГБ"),
        _ => string.Create(Culture, $"{bytes / Tb:0.0} ТБ"),
    };

    /// <summary>Throughput: "512 Б/с", "4,2 КБ/с", "380 КБ/с", "1,2 МБ/с".</summary>
    public static string Rate(double bytesPerSecond) => Math.Max(0, bytesPerSecond) switch
    {
        < Kb and var b => string.Create(Culture, $"{b:0} Б/с"),
        < 10 * Kb and var b => string.Create(Culture, $"{b / Kb:0.0} КБ/с"),
        < Mb and var b => string.Create(Culture, $"{b / Kb:0} КБ/с"),
        var b => string.Create(Culture, $"{b / Mb:0.0} МБ/с"),
    };
}
