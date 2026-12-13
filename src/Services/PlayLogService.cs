using System.Globalization;
using IggPlayer.Data;
using Microsoft.EntityFrameworkCore;

namespace IggPlayer.Services;

public class PlayLogService
{
    private readonly IDbContextFactory<PlayLogDbContext> _dbFactory;
    private readonly FileStreamService _fileService;

    public PlayLogService(IDbContextFactory<PlayLogDbContext> dbFactory, FileStreamService fileService)
    {
        _dbFactory = dbFactory;
        _fileService = fileService;
    }

    public async Task LogPlayAsync(Track track)
    {
        string? resolvedPath = null;
        try
        {
            resolvedPath = _fileService.ResolvePath(track.RelativePath);
        }
        catch { }

        await using var db = await _dbFactory.CreateDbContextAsync();
        db.PlayHistory.Add(new PlayLogEntry
        {
            Id = Guid.NewGuid(),
            PlayedAt = DateTime.UtcNow.ToString("o"),
            FilePath = resolvedPath,
            FileName = track.FileName,
            Title = track.Title,
            Artist = track.Artist,
            Album = track.Album,
            Genre = track.Genre,
            TrackNumber = track.TrackNumber,
            Year = track.Year,
            DurationMs = (int)track.Duration.TotalMilliseconds
        });
        await db.SaveChangesAsync();
    }

    public async Task<List<PlayLogEntry>> GetRecentPlaysAsync(int count = 20)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        return await db.PlayHistory
            .OrderByDescending(e => e.PlayedAt)
            .Take(count)
            .ToListAsync();
    }

    public async Task<TrackPlayCounts> GetTrackPlayCountsAsync(Track track)
    {
        var trackKey = TrackKey(new PlayRow(track.Title, track.Artist, track.Album, track.Genre, track.Year, track.FileName, null));
        if (trackKey is null)
            return new TrackPlayCounts();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var todayStart = ToUtcIso(today);
        var monthStart = ToUtcIso(new DateOnly(today.Year, today.Month, 1));
        var yearStart = ToUtcIso(new DateOnly(today.Year, 1, 1));

        var title = Clean(track.Title);
        var fileName = Clean(track.FileName);

        await using var db = await _dbFactory.CreateDbContextAsync();
        var candidates = await db.PlayHistory
            .Where(e =>
                (title != null && (e.Title == title || e.FileName == title)) ||
                (fileName != null && (e.FileName == fileName || e.Title == fileName)))
            .Select(e => new { e.Title, e.Artist, e.FileName, e.PlayedAt })
            .ToListAsync();

        var playedAts = candidates
            .Where(e => string.Equals(
                TrackKey(new PlayRow(e.Title, e.Artist, null, null, null, e.FileName, null)),
                trackKey,
                StringComparison.OrdinalIgnoreCase))
            .Select(e => e.PlayedAt)
            .ToList();

        return new TrackPlayCounts
        {
            Total = playedAts.Count,
            Today = playedAts.Count(p => string.Compare(p, todayStart, StringComparison.Ordinal) >= 0),
            Month = playedAts.Count(p => string.Compare(p, monthStart, StringComparison.Ordinal) >= 0),
            Year = playedAts.Count(p => string.Compare(p, yearStart, StringComparison.Ordinal) >= 0)
        };
    }

    private static string ToUtcIso(DateOnly localDate) =>
        localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().ToString("o");

    public async Task<ListeningStats> GetListeningStatsAsync(DateOnly from, DateOnly to, int topN = 10, PlayBucketGrain? grain = null)
    {
        if (from > to)
            return new ListeningStats();

        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().ToString("o");
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().ToString("o");

        await using var db = await _dbFactory.CreateDbContextAsync();
        var rows = await db.PlayHistory
            .Where(e => string.Compare(e.PlayedAt, start) >= 0 && string.Compare(e.PlayedAt, end) < 0)
            .OrderBy(e => e.PlayedAt)
            .Select(e => new { e.Title, e.Artist, e.Album, e.Genre, e.Year, e.FileName, e.DurationMs, e.PlayedAt })
            .ToListAsync();

        var entries = new List<PlayRow>(rows.Count);
        var points = new List<PlayPoint>(rows.Count);
        BoundaryPlay? first = null;
        BoundaryPlay? last = null;

        foreach (var row in rows)
        {
            var entry = new PlayRow(row.Title, row.Artist, row.Album, row.Genre, row.Year, row.FileName, row.DurationMs);
            entries.Add(entry);
            if (!TryLocalPlayTime(row.PlayedAt, out var local))
                continue;

            var day = DateOnly.FromDateTime(local);
            if (day >= from && day <= to)
                points.Add(new PlayPoint(day, row.DurationMs ?? 0));

            var boundary = ToBoundary(entry, local);
            if (boundary is null)
                continue;

            first ??= boundary;
            last = boundary;
        }

        var tracks = TopGrouped(entries, TrackKey, TrackName, e => Clean(e.Artist), topN);
        var albums = TopGrouped(entries, AlbumKey, AlbumName, e => Clean(e.Artist), topN);
        var artists = TopGrouped(entries, e => Clean(e.Artist), e => Clean(e.Artist)!, subtitle: null, topN);
        var genres = TopGrouped(entries, e => Clean(e.Genre), e => Clean(e.Genre)!, subtitle: null, int.MaxValue);

        return new ListeningStats
        {
            TotalPlays = entries.Count,
            TotalDurationMs = entries.Sum(e => (long)(e.DurationMs ?? 0)),
            UniqueTracks = CountKeys(entries, TrackKey),
            UniqueAlbums = CountKeys(entries, AlbumKey),
            UniqueArtists = CountKeys(entries, e => Clean(e.Artist)),
            FirstPlay = first,
            LastPlay = last,
            DurationSeries = BuildSeries(from, to, points, grain),
            TopTracks = tracks,
            TopAlbums = albums,
            TopArtists = artists,
            TopGenres = genres,
            DecadeBreakdown = DecadeBuckets(entries)
        };
    }

    public async Task<PlaySeries> GetPlaySeriesAsync(
        PlaySubjectKind kind,
        string name,
        string? artist,
        DateOnly from,
        DateOnly to,
        PlayBucketGrain? grain = null)
    {
        if (from > to || Clean(name) is null)
            return new PlaySeries();

        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().ToString("o");
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().ToString("o");

        await using var db = await _dbFactory.CreateDbContextAsync();
        var rows = await db.PlayHistory
            .Where(e => string.Compare(e.PlayedAt, start) >= 0 && string.Compare(e.PlayedAt, end) < 0)
            .Select(e => new { e.Title, e.Artist, e.Album, e.Genre, e.Year, e.FileName, e.PlayedAt })
            .ToListAsync();

        var points = new List<PlayPoint>(rows.Count);
        foreach (var row in rows)
        {
            var entry = new PlayRow(row.Title, row.Artist, row.Album, row.Genre, row.Year, row.FileName, null);
            if (!MatchesSubject(kind, name, artist, entry))
                continue;
            if (LocalPlayDate(row.PlayedAt) is DateOnly day && day >= from && day <= to)
                points.Add(new PlayPoint(day, 0));
        }

        return BuildSeries(from, to, points, grain);
    }

    private static bool MatchesSubject(PlaySubjectKind kind, string name, string? artist, PlayRow row)
    {
        var wanted = Clean(name);
        if (wanted is null)
            return false;

        return kind switch
        {
            PlaySubjectKind.Track => string.Equals(
                TrackKey(row),
                $"{wanted}\u001f{Clean(artist) ?? ""}",
                StringComparison.OrdinalIgnoreCase),
            PlaySubjectKind.Album => string.Equals(
                AlbumKey(row),
                $"{wanted}\u001f{Clean(artist) ?? ""}",
                StringComparison.OrdinalIgnoreCase),
            PlaySubjectKind.Artist => string.Equals(Clean(row.Artist), wanted, StringComparison.OrdinalIgnoreCase),
            PlaySubjectKind.Genre => string.Equals(Clean(row.Genre), wanted, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    private static bool TryLocalPlayTime(string playedAt, out DateTime local)
    {
        local = default;
        if (!DateTime.TryParse(playedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            return false;

        local = parsed.Kind switch
        {
            DateTimeKind.Local => parsed,
            DateTimeKind.Utc => parsed.ToLocalTime(),
            _ => DateTime.SpecifyKind(parsed, DateTimeKind.Utc).ToLocalTime()
        };
        return true;
    }

    private static DateOnly? LocalPlayDate(string playedAt) =>
        TryLocalPlayTime(playedAt, out var local) ? DateOnly.FromDateTime(local) : null;

    private static BoundaryPlay? ToBoundary(PlayRow row, DateTime playedAtLocal)
    {
        var name = Clean(row.Title) ?? Clean(row.FileName);
        if (name is null)
            return null;

        return new BoundaryPlay
        {
            Name = name,
            Artist = Clean(row.Artist),
            PlayedAtLocal = playedAtLocal
        };
    }

    private static PlaySeries BuildSeries(DateOnly from, DateOnly to, List<PlayPoint> points, PlayBucketGrain? grain)
    {
        var resolved = grain ?? PlaySeries.DefaultGrain(from, to);
        var buckets = resolved switch
        {
            PlayBucketGrain.Day => DayBuckets(from, to, points),
            PlayBucketGrain.Week => WeekBuckets(from, to, points),
            _ => MonthBuckets(from, to, points)
        };

        return new PlaySeries
        {
            TotalPlays = points.Count,
            Grain = resolved,
            Buckets = buckets
        };
    }

    private static List<PlayBucket> DayBuckets(DateOnly from, DateOnly to, List<PlayPoint> points)
    {
        var grouped = SumBy(points, p => p.Day);
        var buckets = new List<PlayBucket>(to.DayNumber - from.DayNumber + 1);
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            grouped.TryGetValue(day, out var value);
            buckets.Add(new PlayBucket
            {
                Start = day,
                Label = day.ToString("MMM d, yyyy"),
                PlayCount = value.Count,
                DurationMs = value.DurationMs
            });
        }
        return buckets;
    }

    private static List<PlayBucket> WeekBuckets(DateOnly from, DateOnly to, List<PlayPoint> points)
    {
        var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var start = StartOfWeek(from, firstDay);
        var end = StartOfWeek(to, firstDay);
        var grouped = SumBy(points, p => StartOfWeek(p.Day, firstDay));
        var buckets = new List<PlayBucket>();
        for (var week = start; week <= end; week = week.AddDays(7))
        {
            var weekEnd = week.AddDays(6);
            var labelStart = week < from ? from : week;
            var labelEnd = weekEnd > to ? to : weekEnd;
            grouped.TryGetValue(week, out var value);
            buckets.Add(new PlayBucket
            {
                Start = week,
                Label = RangeLabel(labelStart, labelEnd),
                PlayCount = value.Count,
                DurationMs = value.DurationMs
            });
        }
        return buckets;
    }

    private static List<PlayBucket> MonthBuckets(DateOnly from, DateOnly to, List<PlayPoint> points)
    {
        var start = new DateOnly(from.Year, from.Month, 1);
        var end = new DateOnly(to.Year, to.Month, 1);
        var grouped = SumBy(points, p => new DateOnly(p.Day.Year, p.Day.Month, 1));
        var buckets = new List<PlayBucket>();
        for (var month = start; month <= end; month = month.AddMonths(1))
        {
            var monthEnd = month.AddMonths(1).AddDays(-1);
            var labelStart = month < from ? from : month;
            var labelEnd = monthEnd > to ? to : monthEnd;
            var fullMonth = labelStart == month && labelEnd == monthEnd;
            grouped.TryGetValue(month, out var value);
            buckets.Add(new PlayBucket
            {
                Start = month,
                Label = fullMonth ? month.ToString("MMMM yyyy") : RangeLabel(labelStart, labelEnd),
                PlayCount = value.Count,
                DurationMs = value.DurationMs
            });
        }
        return buckets;
    }

    private static Dictionary<DateOnly, BucketSum> SumBy(List<PlayPoint> points, Func<PlayPoint, DateOnly> key) =>
        points.GroupBy(key).ToDictionary(g => g.Key, g => new BucketSum(g.Count(), g.Sum(p => p.DurationMs)));

    private static DateOnly StartOfWeek(DateOnly date, DayOfWeek firstDay)
    {
        var diff = ((int)date.DayOfWeek - (int)firstDay + 7) % 7;
        return date.AddDays(-diff);
    }

    private static string RangeLabel(DateOnly start, DateOnly end)
    {
        if (start == end)
            return start.ToString("MMM d, yyyy");
        if (start.Year == end.Year)
            return $"{start:MMM d} – {end:MMM d, yyyy}";
        return $"{start:MMM d, yyyy} – {end:MMM d, yyyy}";
    }

    private readonly record struct BucketSum(int Count, long DurationMs);

    private sealed record PlayPoint(DateOnly Day, long DurationMs);

    private sealed record PlayRow(
        string? Title,
        string? Artist,
        string? Album,
        string? Genre,
        string? Year,
        string? FileName,
        int? DurationMs);

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? TrackKey(PlayRow e)
    {
        var name = Clean(e.Title) ?? Clean(e.FileName);
        if (name is null) return null;
        return $"{name}\u001f{Clean(e.Artist) ?? ""}";
    }

    private static string TrackName(PlayRow e) => Clean(e.Title) ?? Clean(e.FileName)!;

    private static string? AlbumKey(PlayRow e)
    {
        var album = Clean(e.Album);
        if (album is null) return null;
        return $"{album}\u001f{Clean(e.Artist) ?? ""}";
    }

    private static string AlbumName(PlayRow e) => Clean(e.Album)!;

    private static int CountKeys(List<PlayRow> entries, Func<PlayRow, string?> key) =>
        entries.Select(key).Where(k => k is not null).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private static List<StatItem> TopGrouped(
        List<PlayRow> entries,
        Func<PlayRow, string?> key,
        Func<PlayRow, string> name,
        Func<PlayRow, string?>? subtitle,
        int topN)
    {
        return entries
            .Select(e => (Key: key(e), Name: key(e) is null ? null : name(e), Sub: subtitle?.Invoke(e)))
            .Where(x => x.Key is not null && x.Name is not null)
            .GroupBy(x => x.Key!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new StatItem
            {
                Name = g.First().Name!,
                Subtitle = g.Select(x => x.Sub).FirstOrDefault(s => !string.IsNullOrEmpty(s)),
                PlayCount = g.Count()
            })
            .OrderByDescending(s => s.PlayCount)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .Take(topN)
            .ToList();
    }

    private static List<StatItem> DecadeBuckets(List<PlayRow> entries)
    {
        return entries
            .Select(e => ParseYear(e.Year))
            .Where(y => y is not null)
            .Select(y => (y!.Value / 10) * 10)
            .GroupBy(d => d)
            .Select(g => new StatItem { Name = $"{g.Key}s", PlayCount = g.Count() })
            .OrderBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static int? ParseYear(string? year)
    {
        if (string.IsNullOrWhiteSpace(year)) return null;
        var digits = new string(year.Trim().TakeWhile(char.IsDigit).ToArray());
        if (digits.Length >= 4 && int.TryParse(digits[..4], out var y) && y is >= 1900 and <= 2100)
            return y;
        return null;
    }
}