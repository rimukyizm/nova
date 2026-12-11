using System;

namespace Nova.Music;

/// <summary>Windows'un medya kontrollerinde görünen bir uygulamanın anlık durumu.</summary>
public sealed record MediaSessionInfo(
    string AppId,
    string AppName,
    string Title,
    string Artist,
    bool Playing,
    bool IsYouTubeMusic,
    string Reason,
    bool IsBrowser);

/// <summary>Paylaşılacak şarkı. <see cref="StartedAt"/> küçük sapmalarda sabit tutulur ki Discord'a boşuna güncelleme gitmesin.</summary>
public sealed record MusicTrack(
    string AppId,
    string AppName,
    string Title,
    string Artist,
    string Album,
    TimeSpan Duration,
    bool Playing,
    DateTimeOffset StartedAt,
    TimeSpan PausedAt)
{
    public bool HasDuration => Duration > TimeSpan.FromSeconds(1);

    /// <summary>Şu anki konum (çalıyorsa zamanla ilerler).</summary>
    public TimeSpan Position
    {
        get
        {
            var pos = Playing ? DateTimeOffset.Now - StartedAt : PausedAt;
            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
            if (HasDuration && pos > Duration) pos = Duration;
            return pos;
        }
    }

    public DateTimeOffset EndsAt => StartedAt + Duration;

    /// <summary>Aynı şarkı mı (konumdan bağımsız)?</summary>
    public bool SameSong(MusicTrack? other) =>
        other != null && other.AppId == AppId && other.Title == Title && other.Artist == Artist &&
        other.Album == Album && other.Duration == Duration;
}
