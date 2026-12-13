using IggPlayer.Data;

namespace IggPlayer.Services;

public static class PlayHistoryLink
{
    public static string Href(PlaySubjectKind kind, string name, string? artist = null, DateOnly? from = null, DateOnly? to = null)
    {
        var parts = new List<string>
        {
            $"kind={Uri.EscapeDataString(Token(kind))}",
            $"name={Uri.EscapeDataString(name)}"
        };

        if (kind is PlaySubjectKind.Track or PlaySubjectKind.Album)
            parts.Add($"artist={Uri.EscapeDataString(artist ?? "")}");

        if (from is DateOnly start)
            parts.Add($"from={start:yyyy-MM-dd}");
        if (to is DateOnly end)
            parts.Add($"to={end:yyyy-MM-dd}");

        return "/stats/history?" + string.Join('&', parts);
    }

    public static bool TryParseKind(string? token, out PlaySubjectKind kind)
    {
        switch (token?.Trim().ToLowerInvariant())
        {
            case "track":
                kind = PlaySubjectKind.Track;
                return true;
            case "album":
                kind = PlaySubjectKind.Album;
                return true;
            case "artist":
                kind = PlaySubjectKind.Artist;
                return true;
            case "genre":
                kind = PlaySubjectKind.Genre;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static string Token(PlaySubjectKind kind) => kind switch
    {
        PlaySubjectKind.Track => "track",
        PlaySubjectKind.Album => "album",
        PlaySubjectKind.Artist => "artist",
        PlaySubjectKind.Genre => "genre",
        _ => "track"
    };
}
