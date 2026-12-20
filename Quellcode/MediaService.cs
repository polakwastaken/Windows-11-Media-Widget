using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace MediaWidget
{
    [Flags]
    public enum MediaChange { None = 0, Session = 1, Track = 2, Cover = 4, Playback = 8, Timeline = 16, Sources = 32 }

    public sealed class MediaSource
    {
        public string Id { get; init; }
        public string Name { get; set; }
        public ImageSource Icon { get; set; }
        public bool IsPlaying { get; set; }
        public string Title { get; set; } = "";
        public bool IsSpotify => Id.Contains("spotify", StringComparison.OrdinalIgnoreCase);
        internal GlobalSystemMediaTransportControlsSession Session;
    }

    public sealed class MediaService
    {
        private readonly Dispatcher _ui;
        private readonly DispatcherTimer _fallback;
        private readonly DispatcherTimer _lostTimer;
        private MediaSource _lost;
        private readonly Dictionary<string, MediaSource> _sources = new();
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private GlobalSystemMediaTransportControlsSession _session;
        private MediaSource _active;
        private string _pinned;
        private bool _coverLoaded;
        private bool _trackTimeline;
        private int _mediaRequest;

        public event Action<MediaChange> Changed;

        public MediaSource Active => _active;
        public bool HasSession => _session != null;
        public int Direction { get; private set; } = 1;

        public IReadOnlyList<MediaSource> Sources => _sources.Values
            .OrderByDescending(s => s == _active)
            .ThenByDescending(s => s.IsPlaying)
            .ThenBy(s => s.Name)
            .ToList();

        public string Title { get; private set; } = "";
        public string Artist { get; private set; } = "";
        public ImageSource Cover { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool CanPrevious { get; private set; }
        public bool CanNext { get; private set; }
        public bool CanSeek { get; private set; }
        public bool ShuffleSupported { get; private set; }
        public bool ShuffleActive { get; private set; }
        public bool RepeatSupported { get; private set; }
        public MediaPlaybackAutoRepeatMode RepeatMode { get; private set; }
        public TimeSpan Duration { get; private set; }

        private TimeSpan _position;
        private DateTimeOffset _positionTime;

        public TimeSpan Position
        {
            get
            {
                var p = _position;
                if (IsPlaying) p += DateTimeOffset.Now - _positionTime;
                if (p < TimeSpan.Zero) p = TimeSpan.Zero;
                if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
                return p;
            }
        }

        public MediaService(Dispatcher ui)
        {
            _ui = ui;
            _fallback = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(60) };
            _fallback.Tick += async (_, _) =>
            {
                SyncSources();
                RefreshPlayback();
                if (!_coverLoaded) await RefreshMediaAsync();
            };
            _lostTimer = new DispatcherTimer(DispatcherPriority.Normal, ui) { Interval = TimeSpan.FromSeconds(5) };
            _lostTimer.Tick += (_, _) =>
            {
                _lostTimer.Stop();
                var src = _lost;
                _lost = null;
                if (src == null || !_sources.ContainsKey(src.Id)) return;
                App.Log($"Medien: {src.Id} nicht zurückgekehrt");
                if (src.Session != null) src.Session.PlaybackInfoChanged -= OnAnyPlaybackChanged;
                _sources.Remove(src.Id);
                PickActive();
                Changed?.Invoke(MediaChange.Sources);
            };
        }

        public async Task InitAsync()
        {
            try
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _manager.SessionsChanged += (_, _) => _ui.BeginInvoke(SyncSources);
            }
            catch { return; }

            SyncSources();
            _fallback.Start();
        }

        public async Task ReconnectAsync()
        {
            try
            {
                var fresh = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (fresh != null && !ReferenceEquals(fresh, _manager))
                {
                    _manager = fresh;
                    _manager.SessionsChanged += (_, _) => _ui.BeginInvoke(SyncSources);
                }
            }
            catch { }

            foreach (var src in _sources.Values)
                if (src.Session != null) src.Session.PlaybackInfoChanged -= OnAnyPlaybackChanged;
            _sources.Clear();
            _lost = null;
            _lostTimer.Stop();
            var previous = _active;
            _active = null;
            _session = null;
            SyncSources();
            if (_active == null && previous != null) Changed?.Invoke(MediaChange.Session);
        }

        public void SyncSources()
        {
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
            try { sessions = _manager?.GetSessions(); }
            catch { return; }
            if (sessions == null) return;
            App.Log($"Medien: SyncSources, {sessions.Count} Sitzungen");

            var seen = new HashSet<string>();
            var hidden = new HashSet<string>();

            var ordered = sessions.OrderByDescending(IsSessionPlaying).ToList();
            foreach (var extra in _extraSessions) extra.PlaybackInfoChanged -= OnExtraPlaybackChanged;
            _extraSessions.Clear();

            foreach (var s in ordered)
            {
                string id;
                try { id = s.SourceAppUserModelId; } catch { continue; }
                if (string.IsNullOrEmpty(id)) continue;
                if (!seen.Add(id))
                {
                    s.PlaybackInfoChanged += OnExtraPlaybackChanged;
                    _extraSessions.Add(s);
                    continue;
                }
                if (id.Contains("Windows.Explorer", StringComparison.OrdinalIgnoreCase) || id.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
                {
                    seen.Remove(id);
                    continue;
                }

                if (!App.Settings.KnownSources.ContainsKey(id))
                    App.Settings.RememberSource(id, SourceInfo.FallbackName(id));
                if (App.Settings.IsHidden(id)) { seen.Remove(id); hidden.Add(id); continue; }

                if (!_sources.TryGetValue(id, out var src))
                {
                    src = new MediaSource { Id = id, Name = App.Settings.KnownSources[id] };
                    _sources[id] = src;
                    _ = DescribeAsync(src);
                }

                if (src == _lost)
                {
                    _lost = null;
                    _lostTimer.Stop();
                }

                if (!ReferenceEquals(src.Session, s))
                {
                    if (src.Session != null) src.Session.PlaybackInfoChanged -= OnAnyPlaybackChanged;
                    src.Session = s;
                    s.PlaybackInfoChanged += OnAnyPlaybackChanged;
                    App.Log($"Medien: neue Sitzung für {id}, aktiv={src == _active}");
                    if (src == _active) Attach(src, force: true);
                }
                src.IsPlaying = IsSessionPlaying(s);
            }

            foreach (var gone in _sources.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                var src = _sources[gone];
                if (src == _active && !hidden.Contains(gone))
                {
                    if (_lost == null)
                    {
                        App.Log($"Medien: aktive Quelle {gone} kurz weg, warte");
                        _lost = src;
                        _lostTimer.Start();
                    }
                    continue;
                }
                if (src.Session != null) src.Session.PlaybackInfoChanged -= OnAnyPlaybackChanged;
                _sources.Remove(gone);
            }

            PickActive();
            Changed?.Invoke(MediaChange.Sources);
        }

        public void Select(string id)
        {
            _pinned = id;
            PickActive();
            Changed?.Invoke(MediaChange.Sources);
        }

        public void SimulateTrack(string title, string artist)
        {
            Title = title;
            Artist = artist;
            Changed?.Invoke(MediaChange.Track);
        }

        public void SelectNext()
        {
            var list = _sources.Values.OrderBy(s => s.Name).ToList();
            if (list.Count < 2) return;
            int i = list.IndexOf(_active);
            Select(list[(i + 1) % list.Count].Id);
        }

        public async Task LoadSourceTitlesAsync()
        {
            foreach (var src in _sources.Values.ToList())
            {
                try
                {
                    var p = await src.Session.TryGetMediaPropertiesAsync();
                    if (p == null) continue;
                    src.Title = string.IsNullOrWhiteSpace(p.Artist) ? p.Title ?? "" : $"{p.Title} – {p.Artist}";
                }
                catch { }
            }
            Changed?.Invoke(MediaChange.Sources);
        }

        private void PickActive()
        {
            if (_lost != null && _lost == _active && _pinned == null) return;
            MediaSource pick = null;
            if (_pinned != null && !_sources.TryGetValue(_pinned, out pick)) _pinned = null;

            pick ??= _sources.Values.Where(s => s.IsPlaying).OrderByDescending(s => s.IsSpotify).FirstOrDefault();
            if (pick == null && _active != null && _sources.ContainsKey(_active.Id)) pick = _active;
            pick ??= _sources.Values.OrderByDescending(s => s.IsSpotify).FirstOrDefault();

            if (pick != _active) Attach(pick, force: false);
        }

        private void Attach(MediaSource src, bool force)
        {
            if (!force && src == _active) return;

            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaChanged;
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }

            bool sourceChanged = src != _active;
            App.Log($"Medien: Attach {src?.Id} neueQuelle={sourceChanged} force={force}");
            _active = src;
            _session = src?.Session;

            if (sourceChanged)
            {
                Title = Artist = "";
                Cover = null;
                _coverLoaded = false;
            }

            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnMediaChanged;
                if (_trackTimeline) _session.TimelinePropertiesChanged += OnTimelineChanged;
                RefreshPlayback(raise: false);
                RefreshTimeline(raise: false);
                _ = RefreshMediaAsync();
            }

            Changed?.Invoke(sourceChanged
                ? MediaChange.Session | MediaChange.Track | MediaChange.Playback | MediaChange.Timeline
                : MediaChange.Session | MediaChange.Playback | MediaChange.Timeline);
        }

        private static bool IsSessionPlaying(GlobalSystemMediaTransportControlsSession s)
        {
            try { return s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
            catch { return false; }
        }

        private readonly List<GlobalSystemMediaTransportControlsSession> _extraSessions = new();
        private bool _extraSyncPending;

        private void OnExtraPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs a)
        {
            _ui.BeginInvoke(async () =>
            {
                if (_extraSyncPending) return;
                _extraSyncPending = true;
                await Task.Delay(300);
                _extraSyncPending = false;
                SyncSources();
            });
        }

        private void OnAnyPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs a)
        {
            _ui.BeginInvoke(() =>
            {
                var src = _sources.Values.FirstOrDefault(x => ReferenceEquals(x.Session, s));
                if (src == null) return;

                bool playing = IsSessionPlaying(s);
                bool changed = src.IsPlaying != playing;
                src.IsPlaying = playing;

                if (src == _active) RefreshPlayback();
                if (changed)
                {
                    PickActive();
                    Changed?.Invoke(MediaChange.Sources);
                }
            });
        }

        private void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs a) =>
            _ui.BeginInvoke(async () => await RefreshMediaAsync());

        private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs a) =>
            _ui.BeginInvoke(() => RefreshTimeline());

        private int _timelineUsers;

        public void UseTimeline(bool use)
        {
            _timelineUsers = Math.Max(0, _timelineUsers + (use ? 1 : -1));
            SetTimelineTracking(_timelineUsers > 0);
        }

        private void SetTimelineTracking(bool enabled)
        {
            if (_trackTimeline == enabled) return;
            _trackTimeline = enabled;
            if (_session == null) return;
            if (enabled)
            {
                _session.TimelinePropertiesChanged += OnTimelineChanged;
                RefreshTimeline(raise: false);
            }
            else
            {
                _session.TimelinePropertiesChanged -= OnTimelineChanged;
            }
        }

        private async Task DescribeAsync(MediaSource src)
        {
            var (name, icon) = await SourceInfo.DescribeAsync(src.Id);
            if (!string.IsNullOrWhiteSpace(name))
            {
                src.Name = name;
                App.Settings.RememberSource(src.Id, name);
            }
            if (icon != null) src.Icon = icon;
            Changed?.Invoke(MediaChange.Sources);
        }

        private async Task RefreshMediaAsync()
        {
            var session = _session;
            if (session == null) return;
            int request = ++_mediaRequest;

            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (props == null || request != _mediaRequest || session != _session) return;

                var change = MediaChange.None;
                string title = props.Title ?? "";
                string artist = props.Artist ?? "";
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(artist) && !string.IsNullOrEmpty(Title)) return;
                bool trackChanged = title != Title || artist != Artist;

                ImageSource img = null;
                long sig = 0;
                if (props.Thumbnail != null)
                {
                    (img, sig) = await SourceInfo.LoadImageWithSignatureAsync(props.Thumbnail, 160);
                    if (request != _mediaRequest || session != _session) return;
                }

                if (trackChanged)
                {
                    Title = title;
                    Artist = artist;
                    Cover = null;
                    _coverLoaded = false;
                    change |= MediaChange.Track;
                    if (_active != null) _active.Title = string.IsNullOrWhiteSpace(artist) ? title : $"{title} – {artist}";
                }

                if (img != null && (!_coverLoaded || sig != _coverSignature))
                {
                    _coverSignature = sig;
                    Cover = img;
                    _coverLoaded = true;
                    change |= MediaChange.Cover;
                }

                if (change != MediaChange.None) App.Log($"Medien: {change} \"{title}\"");
                if (change != MediaChange.None) Changed?.Invoke(change);
                if (change.HasFlag(MediaChange.Track))
                {
                    Direction = 1;
                    _ = RecheckCoverAsync(session, title, artist);
                }
            }
            catch { }
        }

        private long _coverSignature;

        private int _recheckGeneration;

        private async Task RecheckCoverAsync(GlobalSystemMediaTransportControlsSession session, string title, string artist)
        {
            int generation = ++_recheckGeneration;
            foreach (int delay in new[] { 900, 2500 })
            {
                await Task.Delay(delay);
                if (generation != _recheckGeneration || session != _session || Title != title || Artist != artist) return;
                try
                {
                    var props = await session.TryGetMediaPropertiesAsync();
                    if (props?.Thumbnail == null || props.Title != title) continue;
                    var (img, sig) = await SourceInfo.LoadImageWithSignatureAsync(props.Thumbnail, 160);
                    if (img == null || sig == _coverSignature || session != _session || Title != title) continue;
                    _coverSignature = sig;
                    Cover = img;
                    _coverLoaded = true;
                    Changed?.Invoke(MediaChange.Cover);
                }
                catch { }
            }
        }

        private void RefreshPlayback(bool raise = true)
        {
            try
            {
                var info = _session?.GetPlaybackInfo();
                if (info == null) return;
                bool wasPlaying = IsPlaying;
                var pos = Position;

                IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                CanPrevious = info.Controls.IsPreviousEnabled;
                CanNext = info.Controls.IsNextEnabled;
                CanSeek = info.Controls.IsPlaybackPositionEnabled;
                ShuffleSupported = info.Controls.IsShuffleEnabled;
                ShuffleActive = info.IsShuffleActive == true;
                RepeatSupported = info.Controls.IsRepeatEnabled;
                RepeatMode = info.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None;

                if (wasPlaying != IsPlaying)
                {
                    _position = pos;
                    _positionTime = DateTimeOffset.Now;
                }

                if (raise) Changed?.Invoke(MediaChange.Playback);
            }
            catch { }
        }

        private void RefreshTimeline(bool raise = true)
        {
            try
            {
                var t = _session?.GetTimelineProperties();
                if (t == null) return;
                var duration = t.EndTime - t.StartTime;
                if (duration > TimeSpan.Zero) Duration = duration;
                var now = DateTimeOffset.Now;
                var reported = t.Position - t.StartTime;
                var updated = t.LastUpdatedTime;

                bool stale = updated.Year <= 2000 || updated > now.AddSeconds(2);
                if (!stale && IsPlaying)
                {
                    var projected = reported + (now - updated);
                    if (projected < TimeSpan.Zero || (Duration > TimeSpan.Zero && projected > Duration + TimeSpan.FromSeconds(1))) stale = true;
                }
                var positionTime = stale ? now : updated;

                if (_seekTarget is { } target && now - _seekAt < TimeSpan.FromSeconds(6))
                {
                    var expected = target + (IsPlaying ? now - _seekAt : TimeSpan.Zero);
                    var actual = reported + (IsPlaying ? now - positionTime : TimeSpan.Zero);
                    if ((actual - expected).Duration() > TimeSpan.FromSeconds(2))
                    {
                        bool confirmed = _seekOutlier is { } prev && (actual - prev.position - (now - prev.at)).Duration() < TimeSpan.FromSeconds(2);
                        _seekOutlier = (actual, now);
                        if (!confirmed)
                        {
                            App.Log($"Medien: Ausreißer {actual:mm\\:ss} nach Vorspulen auf {target:mm\\:ss} ignoriert");
                            if (raise) Changed?.Invoke(MediaChange.Timeline);
                            return;
                        }
                        _seekTarget = null;
                    }
                }
                else _seekTarget = null;
                if (_seekTarget == null) _seekOutlier = null;

                _position = reported;
                _positionTime = positionTime;
                if (raise) Changed?.Invoke(MediaChange.Timeline);
            }
            catch { }
        }

        private DateTime _lastCommand;

        private async void Run(Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> action)
        {
            var s = _session;
            if (s == null) return;
            if ((DateTime.Now - _lastCommand).TotalMilliseconds < 200) return;
            _lastCommand = DateTime.Now;
            try
            {
                bool ok = await action(s);
                App.Log($"Befehl an {s.SourceAppUserModelId}: {ok}");
            }
            catch (Exception e) { App.Log("Befehl fehlgeschlagen: " + e.Message); }
        }

        public void TogglePlayPause() => Run(s => s.TryTogglePlayPauseAsync());

        public void Next()
        {
            Direction = 1;
            Run(s => s.TrySkipNextAsync());
        }

        public void Previous()
        {
            Direction = -1;
            Run(s => s.TrySkipPreviousAsync());
        }

        public void ToggleShuffle() => Run(s => s.TryChangeShuffleActiveAsync(!ShuffleActive));

        public void CycleRepeat()
        {
            var next = RepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List,
                MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
                _ => MediaPlaybackAutoRepeatMode.None
            };
            Run(s => s.TryChangeAutoRepeatModeAsync(next));
        }

        private TimeSpan? _seekTarget;
        private DateTimeOffset _seekAt;
        private (TimeSpan position, DateTimeOffset at)? _seekOutlier;

        public void Seek(TimeSpan position)
        {
            _position = position;
            _positionTime = DateTimeOffset.Now;
            _seekTarget = position;
            _seekAt = DateTimeOffset.Now;
            _seekOutlier = null;
            Run(s => s.TryChangePlaybackPositionAsync(position.Ticks));
        }
    }
}
