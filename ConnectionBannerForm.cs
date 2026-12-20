using System.Drawing.Drawing2D;

namespace BatteryGlass;

internal sealed class ConnectionBannerForm : Form
{
    private static readonly Font TitleFont = new("Segoe UI", 10.5f, FontStyle.Bold);
    private static readonly Font DetailsFont = new("Segoe UI", 8.5f);
    private static readonly Font SymbolFont = new("Segoe UI Symbol", 11, FontStyle.Bold);
    private static readonly Font MediaControlFont = new("Segoe UI Symbol", 13, FontStyle.Bold);
    private const int AnimationInMilliseconds = 280;
    private const int HoldMilliseconds = 2100;
    private const int AnimationOutMilliseconds = 300;
    private const int TargetWidth = 390;
    private const int TargetHeight = 76;
    private const int MediaCompactWidth = 340;
    private const int MediaExpandedWidth = 500;
    private const int MediaTransitionMilliseconds = 220;
    private const int StartWidth = 116;
    private const int StartHeight = 18;
    private const int EqualizerBandCount = 5;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _hoverMonitorTimer;
    private DateTime _startedUtc;
    private string _deviceName = "AirPods";
    private string _details = string.Empty;
    private bool _showWelcome;
    private bool _mediaMode;
    private bool _mediaExpanded;
    private bool _connected;
    private bool _showMusicPlayer = true;
    private bool _showMusicEqualizer = true;
    private bool _autoCollapseMusicPlayer = true;
    private bool _hideMusicPlayerUntilHover = true;
    private bool _mediaHiddenUntilHover;
    private bool _mediaTransitionHiding;
    private MediaPlaybackSnapshot? _mediaSnapshot;
    private readonly float[] _equalizerLevels = new float[EqualizerBandCount];
    private int? _leftPercent;
    private int? _rightPercent;
    private int? _casePercent;
    private Color _accent = Color.FromArgb(137, 177, 164);
    private Rectangle _workArea;
    private int _targetWidth;
    private DateTime _mediaTransitionStartedUtc;
    private int _mediaTransitionStartWidth;
    private int _mediaTransitionTargetWidth;
    private int _mediaTransitionStartTop;
    private int _mediaTransitionTargetTop;
    private double _mediaTransitionStartOpacity;
    private double _mediaTransitionTargetOpacity;

    public event EventHandler<MediaControlCommandEventArgs>? MediaCommandRequested;

    public ConnectionBannerForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Opacity = 0;
        Size = new Size(StartWidth, StartHeight);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer, true);

        _timer = new System.Windows.Forms.Timer { Interval = 15 };
        _timer.Tick += (_, _) => Animate();
        _hoverMonitorTimer = new System.Windows.Forms.Timer { Interval = 90 };
        _hoverMonitorTimer.Tick += (_, _) => MonitorMediaHover();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x08000000 | 0x00000080;
            return parameters;
        }
    }

    public void ApplySettings(AppSettings settings)
    {
        var wasHiddenUntilHover = _hideMusicPlayerUntilHover;
        _accent = ColorTranslator.FromHtml(settings.AccentColor);
        _showMusicPlayer = settings.ShowMusicPlayer;
        _showMusicEqualizer = settings.ShowMusicEqualizer;
        _autoCollapseMusicPlayer = settings.AutoCollapseMusicPlayer;
        _hideMusicPlayerUntilHover = settings.HideMusicPlayerUntilHover;
        if (!_showMusicPlayer && _mediaMode)
        {
            HideMediaPlayer();
        }
        else if (_mediaMode && wasHiddenUntilHover != _hideMusicPlayerUntilHover)
        {
            if (_hideMusicPlayerUntilHover)
            {
                _hoverMonitorTimer.Start();
                MonitorMediaHover();
            }
            else
            {
                _hoverMonitorTimer.Stop();
                if (_mediaHiddenUntilHover || _mediaTransitionHiding)
                    ShowMediaPlayerForHover();
            }
        }
        Invalidate();
    }

    public void ShowConnection(
        string deviceName,
        bool connected,
        int? leftPercent,
        int? rightPercent,
        int? casePercent)
    {
        _hoverMonitorTimer.Stop();
        _mediaHiddenUntilHover = false;
        _mediaTransitionHiding = false;
        _deviceName = deviceName;
        _showWelcome = false;
        _mediaMode = false;
        _mediaSnapshot = null;
        _mediaExpanded = false;
        _connected = connected;
        _leftPercent = leftPercent;
        _rightPercent = rightPercent;
        _casePercent = casePercent;
        _details = connected
            ? $"L {Format(_leftPercent)}  ·  R {Format(_rightPercent)}  ·  Кейс {Format(_casePercent)}"
            : "Bluetooth-соединение завершено";
        ShowAnimated();
    }

    public void ShowWelcome()
    {
        _hoverMonitorTimer.Stop();
        _mediaHiddenUntilHover = false;
        _mediaTransitionHiding = false;
        _showWelcome = true;
        _mediaMode = false;
        _mediaSnapshot = null;
        _mediaExpanded = false;
        _connected = true;
        _details = "Battery Glass готов к работе";
        ShowAnimated();
    }

    public void UpdateMediaPlayer(MediaPlaybackSnapshot? snapshot)
    {
        if (snapshot is null || !_showMusicPlayer)
        {
            if (!_mediaMode)
                return;

            HideMediaPlayer();
            return;
        }

        if (!_mediaMode && Visible && _timer.Enabled)
            return;

        _mediaSnapshot = snapshot;
        _deviceName = snapshot.Title;
        _details = string.IsNullOrWhiteSpace(snapshot.Artist) ? "Сейчас играет" : snapshot.Artist;
        _connected = true;
        if (_mediaMode)
        {
            Invalidate();
            return;
        }

        _mediaMode = true;
        _showWelcome = false;
        _mediaExpanded = false;
        _workArea = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(StartWidth, TargetHeight);
        Location = new Point(_workArea.Left + (_workArea.Width - Width) / 2, _workArea.Top + 8);
        Opacity = 0;
        UpdateRoundedRegion();
        if (_hideMusicPlayerUntilHover)
        {
            _mediaHiddenUntilHover = true;
            Location = new Point(Location.X, _workArea.Top + 8 - TargetHeight);
            _hoverMonitorTimer.Start();
            if (IsPointerInMediaHoverArea())
                ShowMediaPlayerForHover();
            return;
        }

        if (!Visible)
            Show();
        BringToFront();
        BeginMediaTransition(MediaCompactWidth);
        if (ClientRectangle.Contains(PointToClient(Cursor.Position)))
            SetMediaExpanded(true);
    }

    private void ShowAnimated()
    {
        _workArea = Screen.PrimaryScreen?.WorkingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
        _targetWidth = Math.Min(TargetWidth, _workArea.Width - 24);
        _startedUtc = DateTime.UtcNow;
        Size = new Size(StartWidth, StartHeight);
        Location = new Point(_workArea.Left + (_workArea.Width - Width) / 2, _workArea.Top - StartHeight);
        Opacity = 0;
        UpdateRoundedRegion();
        if (!Visible)
            Show();
        BringToFront();
        _timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (ClientSize.Width < 220 || ClientSize.Height < 48)
            return;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var bounds = new Rectangle(1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
        using var path = CreateCapsulePath(bounds);
        using var background = new LinearGradientBrush(
            bounds,
            Color.FromArgb(248, 34, 41, 52),
            Color.FromArgb(248, 13, 17, 24),
            LinearGradientMode.Vertical);
        using var outlinePen = new Pen(Color.FromArgb(110, _accent), 1.2f);
        using var highlightPen = new Pen(Color.FromArgb(32, 255, 255, 255), 1);
        using var accent = new SolidBrush(_connected ? _accent : Color.FromArgb(192, 139, 138));
        using var titleBrush = new SolidBrush(Color.FromArgb(240, 244, 248));
        using var detailsBrush = new SolidBrush(Color.FromArgb(165, 176, 187));
        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        using var symbolFormat = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        e.Graphics.FillPath(background, path);
        e.Graphics.DrawPath(outlinePen, path);
        if (ClientSize.Width > 2 && ClientSize.Height > 2)
            e.Graphics.DrawArc(highlightPen, bounds.Left + 1, bounds.Top + 1, bounds.Width - 2, bounds.Height - 2, 185, 170);
        if (!_mediaMode || !_showMusicEqualizer)
        {
            e.Graphics.FillEllipse(accent, 22, (ClientSize.Height - 18) / 2, 18, 18);
            e.Graphics.DrawString(
                _mediaMode ? "♫" : _connected ? "✓" : "−",
                SymbolFont,
                Brushes.White,
                new RectangleF(22, (ClientSize.Height - 20) / 2, 18, 20),
                symbolFormat);
        }
        e.Graphics.DrawString(
            _mediaMode
                ? _mediaSnapshot?.Title ?? string.Empty
                : _showWelcome ? GetWelcomeText() : $"{_deviceName} {(_connected ? "подключены" : "отключены")}",
            TitleFont,
            titleBrush,
            new RectangleF(54, 15, ClientSize.Width - (_mediaExpanded ? 190 : 72), 22),
            format);
        e.Graphics.DrawString(
            _details,
            DetailsFont,
            detailsBrush,
            new RectangleF(55, 40, ClientSize.Width - (_mediaExpanded ? 191 : 73), 20),
            format);
        if (_mediaMode && _mediaExpanded && _mediaSnapshot is { } media)
        {
            DrawMediaControl(e.Graphics, PreviousButtonBounds, "⏮", media.CanPrevious, false);
            DrawMediaControl(
                e.Graphics,
                PlayPauseButtonBounds,
                media.IsPlaying ? "⏸" : "▶",
                media.CanTogglePlayback,
                true);
            DrawMediaControl(e.Graphics, NextButtonBounds, "⏭", media.CanNext, false);
        }

        if (_mediaMode && _showMusicEqualizer)
            DrawEqualizer(e.Graphics);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetMediaExpanded(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hideMusicPlayerUntilHover)
        {
            if (IsPointerInMediaHoverArea())
                SetMediaExpanded(false);
            else
                HideMediaPlayerForHover();
        }
        else if (_autoCollapseMusicPlayer)
        {
            SetMediaExpanded(false);
        }
        Cursor = Cursors.Default;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _mediaMode && _mediaExpanded &&
            (PreviousButtonBounds.Contains(e.Location) ||
             PlayPauseButtonBounds.Contains(e.Location) ||
             NextButtonBounds.Contains(e.Location))
                ? Cursors.Hand
                : Cursors.Default;
    }

    public void UpdateEqualizerLevels(float[] levels)
    {
        if (levels.Length != EqualizerBandCount)
            throw new ArgumentException($"Эквалайзер должен содержать {EqualizerBandCount} полос.", nameof(levels));

        Array.Copy(levels, _equalizerLevels, EqualizerBandCount);
        if (_mediaMode && _showMusicEqualizer)
            Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left || !_mediaMode || !_mediaExpanded || _mediaSnapshot is null)
            return;

        if (PreviousButtonBounds.Contains(e.Location) && _mediaSnapshot.CanPrevious)
            MediaCommandRequested?.Invoke(this, new MediaControlCommandEventArgs(MediaControlCommand.Previous));
        else if (PlayPauseButtonBounds.Contains(e.Location) && _mediaSnapshot.CanTogglePlayback)
            MediaCommandRequested?.Invoke(this, new MediaControlCommandEventArgs(MediaControlCommand.TogglePlayPause));
        else if (NextButtonBounds.Contains(e.Location) && _mediaSnapshot.CanNext)
            MediaCommandRequested?.Invoke(this, new MediaControlCommandEventArgs(MediaControlCommand.Next));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hoverMonitorTimer.Stop();
            _hoverMonitorTimer.Dispose();
            _timer.Stop();
            _timer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Animate()
    {
        if (_mediaMode)
        {
            AnimateMediaTransition();
            return;
        }

        var elapsed = (DateTime.UtcNow - _startedUtc).TotalMilliseconds;
        var exitStart = AnimationInMilliseconds + HoldMilliseconds;
        if (elapsed >= exitStart + AnimationOutMilliseconds)
        {
            _timer.Stop();
            Hide();
            return;
        }

        var progress = elapsed < AnimationInMilliseconds
            ? Ease(elapsed / AnimationInMilliseconds)
            : elapsed < exitStart
                ? 1d
                : 1d - Ease((elapsed - exitStart) / AnimationOutMilliseconds);
        var width = (int)Math.Round(StartWidth + (_targetWidth - StartWidth) * progress);
        var height = (int)Math.Round(StartHeight + (TargetHeight - StartHeight) * progress);
        Size = new Size(width, height);
        Location = new Point(
            _workArea.Left + (_workArea.Width - width) / 2,
            _workArea.Top + 8 - (TargetHeight - height));
        Opacity = Math.Clamp(0.98 * progress, 0, 0.98);
        UpdateRoundedRegion();
        Invalidate();
    }

    private void SetMediaExpanded(bool expanded)
    {
        if (!_mediaMode || _mediaHiddenUntilHover || _mediaExpanded == expanded)
            return;

        _mediaExpanded = expanded;
        BeginMediaTransition(expanded ? MediaExpandedWidth : MediaCompactWidth);
        Invalidate();
    }

    private void MonitorMediaHover()
    {
        if (!_mediaMode || !_hideMusicPlayerUntilHover)
        {
            _hoverMonitorTimer.Stop();
            return;
        }

        var pointer = Cursor.Position;
        var insideWindow = Visible && Bounds.Contains(pointer);
        var insideHoverArea = GetMediaHoverArea().Contains(pointer);
        if (insideWindow || insideHoverArea)
        {
            if (_mediaHiddenUntilHover || _mediaTransitionHiding)
                ShowMediaPlayerForHover();

            if (insideWindow)
                SetMediaExpanded(true);
            else if (_mediaExpanded)
                SetMediaExpanded(false);
            return;
        }

        if (!_mediaHiddenUntilHover && !_mediaTransitionHiding)
            HideMediaPlayerForHover();
    }

    private void ShowMediaPlayerForHover()
    {
        if (!_mediaMode)
            return;

        var wasHidden = _mediaHiddenUntilHover;
        _mediaHiddenUntilHover = false;
        _mediaTransitionHiding = false;
        if (wasHidden)
        {
            Size = new Size(StartWidth, TargetHeight);
            Location = new Point(
                _workArea.Left + (_workArea.Width - Width) / 2,
                _workArea.Top + 8 - TargetHeight);
            Opacity = 0;
            UpdateRoundedRegion();
            if (!Visible)
                Show();
            BringToFront();
        }

        BeginMediaTransition(_mediaExpanded ? MediaExpandedWidth : MediaCompactWidth);
    }

    private void HideMediaPlayerForHover()
    {
        if (!_mediaMode || !_hideMusicPlayerUntilHover ||
            _mediaHiddenUntilHover || _mediaTransitionHiding)
        {
            return;
        }

        _mediaExpanded = false;
        BeginMediaTransition(StartWidth, hide: true);
    }

    private Rectangle GetMediaHoverArea()
    {
        var width = Math.Min(MediaCompactWidth, Math.Max(1, _workArea.Width - 24));
        return new Rectangle(
            _workArea.Left + (_workArea.Width - width) / 2,
            _workArea.Top,
            width,
            28);
    }

    private bool IsPointerInMediaHoverArea() => GetMediaHoverArea().Contains(Cursor.Position);

    private void BeginMediaTransition(int targetWidth, bool hide = false)
    {
        _mediaTransitionStartWidth = Width;
        _mediaTransitionTargetWidth = Math.Max(StartWidth, Math.Min(targetWidth, _workArea.Width - 24));
        _mediaTransitionStartTop = Top;
        _mediaTransitionTargetTop = hide ? _workArea.Top + 8 - TargetHeight : _workArea.Top + 8;
        _mediaTransitionStartOpacity = Opacity;
        _mediaTransitionTargetOpacity = hide ? 0 : 0.98;
        _mediaTransitionHiding = hide;
        _mediaTransitionStartedUtc = DateTime.UtcNow;
        _timer.Start();
    }

    private void AnimateMediaTransition()
    {
        var progress = Ease(
            (DateTime.UtcNow - _mediaTransitionStartedUtc).TotalMilliseconds / MediaTransitionMilliseconds);
        var width = (int)Math.Round(
            _mediaTransitionStartWidth +
            (_mediaTransitionTargetWidth - _mediaTransitionStartWidth) * progress);
        Size = new Size(width, TargetHeight);
        var top = (int)Math.Round(
            _mediaTransitionStartTop +
            (_mediaTransitionTargetTop - _mediaTransitionStartTop) * progress);
        Location = new Point(_workArea.Left + (_workArea.Width - width) / 2, top);
        Opacity = _mediaTransitionStartOpacity +
            (_mediaTransitionTargetOpacity - _mediaTransitionStartOpacity) * progress;
        UpdateRoundedRegion();
        Invalidate();
        if (progress >= 1)
        {
            _timer.Stop();
            if (_mediaTransitionHiding)
            {
                _mediaTransitionHiding = false;
                _mediaHiddenUntilHover = true;
                Hide();
            }
        }
    }

    private void DrawMediaControl(Graphics graphics, Rectangle bounds, string symbol, bool enabled, bool primary)
    {
        var hovered = bounds.Contains(PointToClient(Cursor.Position));
        using var fill = new SolidBrush(primary && enabled
            ? Color.FromArgb(hovered ? 240 : 210, _accent)
            : Color.FromArgb(enabled ? (hovered ? 64 : 38) : 18, 255, 255, 255));
        using var text = new SolidBrush(Color.FromArgb(enabled ? 245 : 95, 245, 248, 252));
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        graphics.FillEllipse(fill, bounds);
        graphics.DrawString(symbol, MediaControlFont, text, bounds, format);
    }

    private void DrawEqualizer(Graphics graphics)
    {
        using var brush = new SolidBrush(_accent);
        for (var index = 0; index < EqualizerBandCount; index++)
        {
            var height = 3 + (int)Math.Round(Math.Clamp(_equalizerLevels[index], 0, 1) * 15);
            graphics.FillRectangle(brush, 21 + index * 4, (ClientSize.Height - height) / 2, 2, height);
        }
    }

    private void HideMediaPlayer()
    {
        _hoverMonitorTimer.Stop();
        _mediaMode = false;
        _mediaSnapshot = null;
        _mediaExpanded = false;
        _mediaHiddenUntilHover = false;
        _mediaTransitionHiding = false;
        _timer.Stop();
        Hide();
    }

    private Rectangle PreviousButtonBounds => new(ClientSize.Width - 132, 21, 34, 34);
    private Rectangle PlayPauseButtonBounds => new(ClientSize.Width - 86, 21, 34, 34);
    private Rectangle NextButtonBounds => new(ClientSize.Width - 40, 21, 34, 34);

    private void UpdateRoundedRegion()
    {
        if (Width <= 0 || Height <= 0)
            return;

        using var path = CreateCapsulePath(new Rectangle(0, 0, Width, Height));
        var previousRegion = Region;
        Region = new Region(path);
        previousRegion?.Dispose();
    }

    private static GraphicsPath CreateCapsulePath(Rectangle bounds)
    {
        var diameter = Math.Min(bounds.Height, bounds.Width);
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 90, 180);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 180);
        path.CloseFigure();
        return path;
    }

    private static double Ease(double value)
    {
        var clamped = Math.Clamp(value, 0, 1);
        return clamped * clamped * (3 - 2 * clamped);
    }

    private string GetWelcomeText()
    {
        var writingMilliseconds = (DateTime.UtcNow - _startedUtc).TotalMilliseconds - AnimationInMilliseconds;
        var visibleCharacters = Math.Clamp((int)(writingMilliseconds / 140) + 1, 0, 5);
        return "Hello"[..visibleCharacters];
    }

    private static string Format(int? percent) => percent.HasValue ? $"{percent.Value}%" : "—";
}
