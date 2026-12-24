// What is playing, and where in the song: Windows' media sessions (the ones the volume flyout shows). Spotify, TIDAL and
// Apple Music all publish one.
//
// MEMORY. Every question to Windows here returns objects that live outside .NET's own memory (the song's details carry the cover
// picture), and they are only given back when .NET collects, which it rarely does for a program this small. Asking twice a second
// grew the program by ~27 MB a minute. So Windows is asked only when it says something changed (its events), with a slow look as a
// safety net, and App collects once a minute.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace DockLyrics
{

record Playing(string App, string Title, string Artist, string Album, bool Running, double Seconds, double Length, DateTimeOffset At);

class Media
{
    Manager? _mgr;
    List<Session> _sessions = new List<Session>();
    volatile bool _sessionsDirty = true, _dirty = true, _propsDirty = true;
    // The song's details as last read: asked for again only when Windows says they changed (the answer carries the cover picture,
    // and a player reports its position every second or so, which must not fetch all that each time).
    string _propsOf = "", _title = "", _artist = "", _album = "";
    DateTime _propsAt;
    DateTime _readAt;
    Playing? _last;
    string _apps = "";

    // Our own clock for players that publish no position: the song starts at 0 when the title changes.
    string _key = "";
    bool _first = true;
    DateTimeOffset _changedAt;
    double _ownAccum; DateTimeOffset _ownSince; bool _ownRunning;
    string _source = "";

    /// True when Windows reported a change since the last Read, or the safety look is due.
    public bool Due => _dirty || _sessionsDirty || (DateTime.UtcNow - _readAt).TotalSeconds > (_last == null ? 10 : 4);

    public async Task<Playing?> Read(string[] apps)
    {
        try
        {
            _readAt = DateTime.UtcNow;
            if (_mgr == null)
            {
                _mgr = await Wait(Manager.RequestAsync());
                _mgr.SessionsChanged += (_, _) => _sessionsDirty = true;
                _mgr.CurrentSessionChanged += (_, _) => { _propsDirty = true; _dirty = true; };
                _sessionsDirty = true;
            }
            var wanted = string.Join("|", apps);
            if (_sessionsDirty || wanted != _apps)
            {
                _sessionsDirty = false; _apps = wanted; _propsDirty = true;
                Unhook();
                _sessions = _mgr.GetSessions().Where(s => apps.Any(a => s.SourceAppUserModelId.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                foreach (var s in _sessions) { s.MediaPropertiesChanged += OnProps; s.PlaybackInfoChanged += OnPlayback; s.TimelinePropertiesChanged += OnTimeline; }
            }
            _dirty = false;
            if (_sessions.Count == 0) { _key = ""; return _last = null; }
            var current = _mgr.GetCurrentSession()?.SourceAppUserModelId;
            var pick = _sessions.OrderByDescending(IsPlaying).ThenByDescending(s => s.SourceAppUserModelId == current).First();

            string app = pick.SourceAppUserModelId;
            if (_propsDirty || app != _propsOf || (DateTime.UtcNow - _propsAt).TotalSeconds > 15)
            {
                _propsDirty = false;
                var props = await Wait(pick.TryGetMediaPropertiesAsync());
                if (props == null) { _propsDirty = true; return _last = null; }
                _propsOf = app; _propsAt = DateTime.UtcNow;
                _title = props.Title ?? ""; _artist = props.Artist ?? ""; _album = props.AlbumTitle ?? "";
            }
            string title = _title, artist = _artist, album = _album;
            if (title.Length == 0) return _last = null;
            // Apple Music puts "Artist — Album" in the artist field.
            var dash = artist.IndexOf(" \u2014 ", StringComparison.Ordinal);
            if (dash > 0 && app.IndexOf("apple", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (album.Length == 0) album = artist.Substring(dash + 3).Trim();
                artist = artist.Substring(0, dash).Trim();
            }
            var running = IsPlaying(pick);
            var now = DateTimeOffset.UtcNow;

            var key = app + "|" + title + "|" + artist;
            if (key != _key)
            {
                _first = _key.Length == 0 && _first;
                _key = key; _changedAt = now;
                _ownAccum = 0; _ownSince = now; _ownRunning = running;
            }
            if (running != _ownRunning)
            {
                if (_ownRunning) _ownAccum += (now - _ownSince).TotalSeconds;
                _ownSince = now; _ownRunning = running;
            }
            var own = _ownAccum + (_ownRunning ? (now - _ownSince).TotalSeconds : 0);

            var tl = pick.GetTimelineProperties();
            double length = 0, seconds = own; var source = "own clock";
            if (tl != null)
            {
                length = (tl.EndTime - tl.StartTime).TotalSeconds;
                var stamped = tl.LastUpdatedTime.Year > 2000;
                if (length > 0 && stamped)
                {
                    var pos = tl.Position.TotalSeconds + (running ? (now - tl.LastUpdatedTime).TotalSeconds : 0);
                    // A position left over from the song before (some players never refresh it) is not this song's.
                    var stale = !_first && tl.LastUpdatedTime < _changedAt.AddSeconds(-2) && (now - _changedAt).TotalSeconds > 3 && Math.Abs(pos - own) > 5;
                    if (pos >= 0 && pos <= length + 3 && !stale) { seconds = pos; source = "player's position"; }
                }
            }
            if (source != _source) { _source = source; App.Log("position from: " + source + " (" + app + ")"); }
            return _last = new Playing(app, title, artist, album, running, seconds, length, now);
        }
        catch (Exception e)
        {
            App.Log("media read failed: " + e.GetType().Name + ": " + e.Message);
            Unhook(); _sessions = new List<Session>(); _mgr = null; _sessionsDirty = true; _propsDirty = true;
            return _last = null;
        }
    }

    static bool IsPlaying(Session s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    /// A Windows Runtime operation as a Task, without the helper library .NET Framework would otherwise need beside the program.
    static Task<T> Wait<T>(IAsyncOperation<T> op)
    {
        var done = new TaskCompletionSource<T>();
        op.Completed = (o, status) =>
        {
            try
            {
                if (status == AsyncStatus.Completed) done.TrySetResult(o.GetResults());
                else done.TrySetException(o.ErrorCode ?? new Exception(status.ToString()));
            }
            catch (Exception e) { done.TrySetException(e); }
        };
        return done.Task;
    }

    void OnProps(Session s, MediaPropertiesChangedEventArgs e) { _propsDirty = true; _dirty = true; }
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => _dirty = true;
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => _dirty = true;

    void Unhook()
    {
        foreach (var s in _sessions)
        {
            try { s.MediaPropertiesChanged -= OnProps; s.PlaybackInfoChanged -= OnPlayback; s.TimelinePropertiesChanged -= OnTimeline; } catch { }
        }
    }
}
}
