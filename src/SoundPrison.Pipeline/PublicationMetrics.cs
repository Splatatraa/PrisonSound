using SoundPrison.Core;

namespace SoundPrison.Pipeline;

public record RetentionPoint(double Seconds, double Fraction);
public record PublicationMetrics(long Views, double AverageSeconds, double Completion, long Shares, long Comments,
    long Saves, decimal? Revenue = null, RetentionPoint[]? Retention = null, DateTimeOffset? Recorded = null);

public static class PublicationLibrary
{
    public static void Store(string manifest, PublicationMetrics data)
    {
        var export = StudioJson.Read<ExportManifest>(manifest);
        double duration = export.Validation.VideoSeconds;
        if (data.Views < 0 || data.Shares < 0 || data.Comments < 0 || data.Saves < 0 || data.Revenue is < 0 ||
            !double.IsFinite(data.AverageSeconds) || data.AverageSeconds < 0 ||
            !double.IsFinite(data.Completion) || data.Completion is < 0 or > 1 ||
            data.Retention?.Any(point => !double.IsFinite(point.Seconds) || point.Seconds < 0 || point.Seconds > duration ||
                !double.IsFinite(point.Fraction) || point.Fraction < 0) == true)
            throw new ArgumentException("Publication metrics or retention timestamps are invalid.");
        StudioJson.Write(MetricsPath(manifest), data with { Recorded = data.Recorded ?? DateTimeOffset.Now });
    }

    public static object Compare(string folder)
    {
        var rows = new List<(ExportManifest Export, PublicationMetrics Metrics)>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.metrics.json", SearchOption.AllDirectories))
        {
            string manifest = file[..^".metrics.json".Length] + ".json";
            if (File.Exists(manifest))
                rows.Add((StudioJson.Read<ExportManifest>(manifest), StudioJson.Read<PublicationMetrics>(file)));
        }
        return new
        {
            Videos = rows.Select(row => new { row.Export.Video, row.Export.Seed, row.Export.Variant, row.Export.Visual.Theme,
                row.Export.Music.Title, row.Export.Audio.Filter, row.Metrics }).ToArray(),
            Groups = rows.GroupBy(row => new { row.Export.Variant, row.Export.Visual.Theme, row.Export.Audio.Filter })
                .Select(group => new { group.Key, Videos = group.Count(), Views = group.Sum(item => item.Metrics.Views),
                    AverageSeconds = group.Average(item => item.Metrics.AverageSeconds),
                    MeanCompletion = group.Average(item => item.Metrics.Completion) }).ToArray()
        };
    }

    private static string MetricsPath(string manifest) => Path.ChangeExtension(manifest, "metrics.json");
}
