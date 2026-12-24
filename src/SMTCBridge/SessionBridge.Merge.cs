using System.Globalization;

namespace SmtcBridge;

public sealed partial class SessionBridge
{
    sealed record Snapshot(string AppId, MediaSnap Media, PlaybackSnap Playback, TimelineSnap Timeline,
        string? LastError = null, bool DirectOnly = false);

    static bool SamePlayer(string id, string app)
    {
        var name = id[(id.LastIndexOf('!') + 1)..];
        return name.Equals(app, StringComparison.OrdinalIgnoreCase) ||
               name.Equals(app[..^4], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Uses a newer position than the player gave Windows. An older one may belong to the previous track.
    /// </summary>
    static TimelineSnap MovePosition(TimelineSnap timeline, double fraction, DateTimeOffset sampled) =>
        timeline.EndTime > 0 && DateTimeOffset.TryParse(timeline.LastUpdatedTime, CultureInfo.InvariantCulture, out var updated) &&
        sampled > updated
            ? timeline with { Position = (long)(timeline.EndTime * fraction), LastUpdatedTime = PythonTime(sampled) }
            : timeline;

    // Work on copies. Losing a direct source immediately restores the unmodified Windows session.
    static void MergePlayers(List<Snapshot> all, DirectTrack[] samples)
    {
        foreach (var track in samples)
        {
            int index = all.FindIndex(s => SamePlayer(s.AppId, track.App));
            var existing = index < 0 ? null : all[index];
            if (track.Fraction is { } fraction)
            {
                if (existing != null) all[index] = existing with { Timeline = MovePosition(existing.Timeline, fraction, track.Sampled) };
                continue;
            }
            var media = existing?.Media;
            var missing = media == null || media == MediaSnap.Missing || media.Title.Length == 0;
            if (missing && track.Title.Length == 0) continue;
            bool winamp = track.App is "winamp.exe" or "wacup.exe";

            // A direct poll and a Windows track change may straddle a skip. Don't put the previous
            // song's position or artwork on the new song. Winamp captions can contain custom formatting.
            if (!missing && !winamp && !string.Equals(media!.Title, track.Title, StringComparison.OrdinalIgnoreCase))
                continue;
            if (missing)
                media = new MediaSnap(track.Title, track.Artist, track.Album, "", 0, 0, [], "", track.Cover);
            else
                media = media! with
                {
                    Artist = media.Artist.Length == 0 ? track.Artist : media.Artist,
                    AlbumTitle = media.AlbumTitle.Length == 0 ? track.Album : media.AlbumTitle,
                    Thumbnail = media.Thumbnail ?? track.Cover
                };

            var playback = existing?.Playback ?? new PlaybackSnap(0, null, track.Rate, track.Playing ? 4 : 5, 1);
            var timeline = existing?.Timeline ?? TimelineSnap.Missing;
            if (existing == null || playback.PlaybackStatus is not (4 or 5))
                playback = playback with { PlaybackStatus = track.Playing ? 4 : 5, PlaybackRate = track.Rate };
            if (existing == null || (track.Playing == (playback.PlaybackStatus == 4) &&
                (timeline.EndTime <= 0 || track.App == "wacup.exe")))
            {
                var duration = track.Duration > 0 ? track.Duration : timeline.EndTime;
                var position = duration > 0 ? Math.Min(track.Position, duration) : track.Position;
                timeline = new TimelineSnap(duration, PythonTime(track.Sampled), duration, 0, position, 0);
            }

            if (existing == null)
                all.Add(new Snapshot(track.App, media, playback, timeline, DirectOnly: true));
            else
                all[index] = existing with { Media = media, Playback = playback, Timeline = timeline };
        }
    }
}
