using Windows.Media.Control;

namespace BatteryGlass;

internal enum MediaControlCommand
{
    Previous,
    TogglePlayPause,
    Next
}

internal sealed class MediaControlCommandEventArgs(MediaControlCommand command) : EventArgs
{
    public MediaControlCommand Command { get; } = command;
}

internal sealed record MediaPlaybackSnapshot(
    string Title,
    string Artist,
    bool IsPlaying,
    bool CanPrevious,
    bool CanTogglePlayback,
    bool CanNext);

internal sealed class MediaSessionController
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaPlaybackSnapshot? _snapshot;

    public async Task<MediaPlaybackSnapshot?> GetCurrentAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var currentSession = _manager.GetCurrentSession();
        var sessions = _manager.GetSessions();
        var session = currentSession is not null && IsPlaying(currentSession)
            ? currentSession
            : sessions.FirstOrDefault(IsPlaying);

        if (session is null &&
            currentSession is not null &&
            currentSession.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused)
        {
            session = currentSession;
        }

        if (session is null)
        {
            _session = null;
            _snapshot = null;
            return null;
        }

        var playback = session.GetPlaybackInfo();
        if (playback.PlaybackStatus is not (
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing or
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused))
        {
            _session = null;
            _snapshot = null;
            return null;
        }

        var properties = await session.TryGetMediaPropertiesAsync();
        if (string.IsNullOrWhiteSpace(properties.Title))
        {
            _session = null;
            _snapshot = null;
            return null;
        }

        _session = session;
        _snapshot = new MediaPlaybackSnapshot(
            properties.Title,
            properties.Artist,
            playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            playback.Controls.IsPreviousEnabled,
            playback.Controls.IsPlayPauseToggleEnabled ||
                (playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                    ? playback.Controls.IsPauseEnabled
                    : playback.Controls.IsPlayEnabled),
            playback.Controls.IsNextEnabled);
        return _snapshot;
    }

    public async Task<bool> ExecuteAsync(MediaControlCommand command)
    {
        if (_session is null || _snapshot is null)
            return false;

        switch (command)
        {
            case MediaControlCommand.Previous when _snapshot.CanPrevious:
                return await _session.TrySkipPreviousAsync();

            case MediaControlCommand.TogglePlayPause when _snapshot.CanTogglePlayback:
                return _snapshot.IsPlaying
                    ? await _session.TryPauseAsync()
                    : await _session.TryPlayAsync();

            case MediaControlCommand.Next when _snapshot.CanNext:
                return await _session.TrySkipNextAsync();

            default:
                return false;
        }
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo().PlaybackStatus ==
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
}
