using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Isla.Services;

/// <summary>
/// Reads and controls whatever is playing (Spotify app, browsers, Media Player, VLC...)
/// through Windows' global media controls. All state is touched on the UI thread only.
/// </summary>
public sealed class MediaService
{
    private readonly Dispatcher _dispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private string? _sessionId;
    private int _propsVersion;

    private TimeSpan _position, _duration;
    private DateTimeOffset _positionAt;

    /// <summary>Track, art or playback state changed.</summary>
    public event Action? Changed;
    /// <summary>Only the position/duration changed.</summary>
    public event Action? TimelineChanged;

    public bool HasSession => _session != null;
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string SourceApp { get; private set; } = "";
    /// <summary>The player's app id (AUMID): "Spotify.exe", "Chrome", "SpotifyAB.SpotifyMusic_…!Spotify"…</summary>
    public string SourceAppId => _sessionId ?? "";
    public BitmapSource? Art { get; private set; }
    public Color ArtColor { get; private set; } = Color.FromRgb(90, 110, 255);
    public bool IsPlaying { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanSeek { get; private set; }
    /// <summary>null when the player doesn't support shuffle.</summary>
    public bool? Shuffle { get; private set; }
    /// <summary>null when the player doesn't support repeat.</summary>
    public MediaPlaybackAutoRepeatMode? Repeat { get; private set; }

    public TimeSpan Duration => _duration;
    public TimeSpan Position
    {
        get
        {
            var p = _position;
            if (IsPlaying) p += DateTimeOffset.Now - _positionAt;
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            return _duration > TimeSpan.Zero && p > _duration ? _duration : p;
        }
    }

    public MediaService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public async Task InitAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch
        {
            return; // media controls unavailable on this system
        }

        _manager.CurrentSessionChanged += (_, _) => _dispatcher.InvokeAsync(AttachCurrent);
        _manager.SessionsChanged += (_, _) => _dispatcher.InvokeAsync(AttachCurrent);
        AttachCurrent();
    }

    private void AttachCurrent()
    {
        GlobalSystemMediaTransportControlsSession? next = null;
        try { next = _manager?.GetCurrentSession(); } catch { }

        var nextId = next?.SourceAppUserModelId;
        if (next != null && _session != null && nextId == _sessionId) return;

        if (_session != null)
        {
            _session.MediaPropertiesChanged -= OnMediaProperties;
            _session.PlaybackInfoChanged -= OnPlaybackInfo;
            _session.TimelinePropertiesChanged -= OnTimeline;
        }

        _session = next;
        _sessionId = nextId;
        _propsVersion++;

        if (_session == null)
        {
            Title = Artist = SourceApp = "";
            Art = null;
            IsPlaying = false;
            _duration = _position = TimeSpan.Zero;
            Changed?.Invoke();
            return;
        }

        SourceApp = FriendlyAppName(nextId);
        _session.MediaPropertiesChanged += OnMediaProperties;
        _session.PlaybackInfoChanged += OnPlaybackInfo;
        _session.TimelinePropertiesChanged += OnTimeline;

        ReadTimeline();
        ReadPlayback();
        Changed?.Invoke();
        _ = ReadPropertiesAsync();
    }

    private void OnMediaProperties(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) =>
        _dispatcher.InvokeAsync(() => _ = ReadPropertiesAsync());

    private void OnPlaybackInfo(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) =>
        _dispatcher.InvokeAsync(() => { ReadPlayback(); Changed?.Invoke(); });

    private void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) =>
        _dispatcher.InvokeAsync(() => { ReadTimeline(); TimelineChanged?.Invoke(); });

    private void ReadPlayback()
    {
        if (_session == null) return;
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? info;
        try { info = _session.GetPlaybackInfo(); } catch { return; }
        if (info == null) return;

        // Freeze the interpolated position before the play state flips.
        _position = Position;
        _positionAt = DateTimeOffset.Now;

        IsPlaying = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var c = info.Controls;
        CanPrevious = c.IsPreviousEnabled;
        CanNext = c.IsNextEnabled;
        CanSeek = c.IsPlaybackPositionEnabled;
        Shuffle = c.IsShuffleEnabled ? info.IsShuffleActive ?? false : null;
        Repeat = c.IsRepeatEnabled ? info.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None : null;
    }

    private void ReadTimeline()
    {
        if (_session == null) return;
        GlobalSystemMediaTransportControlsSessionTimelineProperties? t;
        try { t = _session.GetTimelineProperties(); } catch { return; }
        if (t == null) return;

        _duration = t.EndTime - t.StartTime;
        _position = t.Position - t.StartTime;
        // Some apps never fill LastUpdatedTime; treat the reading as fresh.
        _positionAt = t.LastUpdatedTime.Year < 2000 ? DateTimeOffset.Now : t.LastUpdatedTime;
    }

    private async Task ReadPropertiesAsync()
    {
        var session = _session;
        if (session == null) return;
        int version = ++_propsVersion;

        GlobalSystemMediaTransportControlsSessionMediaProperties? props;
        try { props = await session.TryGetMediaPropertiesAsync(); } catch { return; }
        if (props == null || version != _propsVersion) return;

        Title = props.Title ?? "";
        Artist = !string.IsNullOrWhiteSpace(props.Artist) ? props.Artist : props.AlbumArtist ?? "";

        BitmapSource? art = null;
        Color color = ArtColor;
        if (props.Thumbnail != null)
        {
            try { (art, color) = await LoadArtAsync(props.Thumbnail); } catch { }
        }
        if (version != _propsVersion) return;

        Art = art;
        ArtColor = color;
        Changed?.Invoke();
    }

    // ---- Controls -------------------------------------------------------

    public async Task TogglePlayPauseAsync() { try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { } }
    public async Task NextAsync() { try { if (_session != null) await _session.TrySkipNextAsync(); } catch { } }
    public async Task PreviousAsync() { try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { } }

    public async Task SeekAsync(TimeSpan position)
    {
        if (_session == null || !CanSeek) return;
        try
        {
            var start = _session.GetTimelineProperties().StartTime;
            if (await _session.TryChangePlaybackPositionAsync((start + position).Ticks))
            {
                _position = position;
                _positionAt = DateTimeOffset.Now;
                TimelineChanged?.Invoke();
            }
        }
        catch { }
    }

    public async Task ToggleShuffleAsync()
    {
        try { if (_session != null && Shuffle is bool s) await _session.TryChangeShuffleActiveAsync(!s); } catch { }
    }

    public async Task CycleRepeatAsync()
    {
        if (_session == null || Repeat is not { } mode) return;
        var next = mode switch
        {
            MediaPlaybackAutoRepeatMode.None => MediaPlaybackAutoRepeatMode.List,
            MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
            _ => MediaPlaybackAutoRepeatMode.None,
        };
        try { await _session.TryChangeAutoRepeatModeAsync(next); } catch { }
    }

    // ---- Helpers --------------------------------------------------------

    private static async Task<(BitmapSource art, Color color)> LoadArtAsync(IRandomAccessStreamReference reference)
    {
        byte[] bytes;
        using (var ras = await reference.OpenReadAsync())
        using (var stream = ras.AsStreamForRead())
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms);
            bytes = ms.ToArray();
        }

        var art = Decode(bytes, 160);
        return (art, DominantColor(Decode(bytes, 16)));
    }

    private static BitmapImage Decode(byte[] bytes, int width)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(bytes);
        bmp.DecodePixelWidth = width;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Average colour weighted towards vivid pixels, brightened for use as a glow.</summary>
    private static Color DominantColor(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight;
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);

        double r = 0, g = 0, b = 0, total = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            double B = px[i], G = px[i + 1], R = px[i + 2];
            double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
            double saturation = max == 0 ? 0 : (max - min) / max;
            double weight = 0.05 + saturation * saturation * (max / 255.0);
            r += R * weight; g += G * weight; b += B * weight; total += weight;
        }
        r /= total; g /= total; b /= total;

        double peak = Math.Max(r, Math.Max(g, b));
        double scale = peak < 1 ? 1 : 230 / peak;
        return Color.FromRgb((byte)Math.Min(255, r * scale), (byte)Math.Min(255, g * scale), (byte)Math.Min(255, b * scale));
    }

    private static string FriendlyAppName(string? id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        var lower = id.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("msedge")) return "Microsoft Edge";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("opera")) return "Opera";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("zunemusic")) return "Media Player";
        if (lower.Contains("applemusic")) return "Apple Music";
        if (lower.Contains("vlc")) return "VLC";

        var name = id;
        int bang = name.IndexOf('!');
        if (bang > 0) name = name[..bang];
        name = Path.GetFileName(name);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        int underscore = name.IndexOf('_');
        if (underscore > 0) name = name[..underscore];
        return name;
    }
}
