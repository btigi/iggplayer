namespace IggPlayer.Data;

public class StatItem
{
    public required string Name { get; init; }
    public string? Subtitle { get; init; }
    public int PlayCount { get; init; }
}

public class BoundaryPlay
{
    public required string Name { get; init; }
    public string? Artist { get; init; }
    public DateTime PlayedAtLocal { get; init; }
}

public class ListeningStats
{
    public int TotalPlays { get; init; }
    public long TotalDurationMs { get; init; }
    public int UniqueTracks { get; init; }
    public int UniqueAlbums { get; init; }
    public int UniqueArtists { get; init; }
    public BoundaryPlay? FirstPlay { get; init; }
    public BoundaryPlay? LastPlay { get; init; }
    public PlaySeries DurationSeries { get; init; } = new();
    public List<StatItem> TopTracks { get; init; } = [];
    public List<StatItem> TopAlbums { get; init; } = [];
    public List<StatItem> TopArtists { get; init; } = [];
    public List<StatItem> TopGenres { get; init; } = [];
    public List<StatItem> DecadeBreakdown { get; init; } = [];
}

public class TrackPlayCounts
{
    public int Total { get; init; }
    public int Today { get; init; }
    public int Month { get; init; }
    public int Year { get; init; }
}

public enum PlaySubjectKind
{
    Track,
    Album,
    Artist,
    Genre
}

public enum PlayBucketGrain
{
    Day,
    Week,
    Month
}

public class PlayBucket
{
    public DateOnly Start { get; init; }
    public required string Label { get; init; }
    public int PlayCount { get; init; }
    public long DurationMs { get; init; }
}

public class PlaySeries
{
    public int TotalPlays { get; init; }
    public PlayBucketGrain Grain { get; init; }
    public List<PlayBucket> Buckets { get; init; } = [];

    public static PlayBucketGrain DefaultGrain(DateOnly from, DateOnly to)
    {
        if (from > to)
            return PlayBucketGrain.Day;

        var spanDays = to.DayNumber - from.DayNumber + 1;
        if (spanDays <= 62)
            return PlayBucketGrain.Day;
        if (to <= from.AddMonths(18))
            return PlayBucketGrain.Week;
        return PlayBucketGrain.Month;
    }
}
