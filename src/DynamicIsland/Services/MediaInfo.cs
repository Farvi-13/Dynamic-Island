namespace DynamicIsland.Services;

/// <summary>
/// Snapshot of what is currently playing. Plain data, no UI types.
/// "Nothing is playing" is represented by a <c>null</c> <see cref="MediaInfo"/>, not by an empty instance.
/// </summary>
/// <param name="Title">Track title (never empty).</param>
/// <param name="Artist">Artist, may be empty.</param>
/// <param name="Thumbnail">
/// Encoded cover image bytes, or <c>null</c> if there is none.
/// The same array reference means the same picture: the service never mutates an array it has
/// handed out and always allocates a new one for a different cover. Consumers may compare with
/// <see cref="object.ReferenceEquals"/> to skip decoding it again.
/// </param>
/// <param name="IsPlaying">Whether playback is currently running (as opposed to paused/stopped).</param>
public sealed record MediaInfo(string Title, string Artist, byte[]? Thumbnail, bool IsPlaying);
