using System.Drawing.Drawing2D;

namespace BatteryGlass;

internal sealed record BatteryPanelItem(string Name, string Status, string Charge);

internal sealed class BatteryPanelForm : Form
{
    private FontSet _fonts = FontSet.Create(PanelScale.Standard);
    private PanelColors _colors = PanelColors.Dark;
    private int _rowHeight = 76;
    private int _chargeWidth = 166;
    private readonly Panel _header;
    private readonly Label _title;
    private readonly Label _close;
    private readonly BufferedFlowLayoutPanel _rows;
    private readonly Dictionary<string, DeviceRow> _deviceRows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label _updatedLabel;
    private Label? _emptyLabel;

    public BatteryPanelForm()
    {
        Text = "Battery Glass";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(360, 430);
        MinimumSize = new Size(320, 280);
        BackColor = Color.FromArgb(32, 38, 47);
        ForeColor = Color.FromArgb(224, 230, 236);
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;

        _header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 88,
            BackColor = BackColor
        };
        _title = new Label
        {
            Text = "Устройства",
            Font = _fonts.Title,
            ForeColor = ForeColor,
            AutoSize = true,
            Location = new Point(20, 12)
        };
        _updatedLabel = new Label
        {
            Text = "Ожидание данных…",
            Font = _fonts.Updated,
            ForeColor = Color.FromArgb(160, 172, 184),
            AutoSize = true,
            Location = new Point(23, 55)
        };
        _close = new Label
        {
            Text = "×",
            Font = _fonts.Close,
            ForeColor = Color.FromArgb(174, 185, 196),
            AutoSize = true,
            Cursor = Cursors.Hand,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(_header.ClientSize.Width - 36, 8)
        };
        _close.Click += (_, _) => Hide();
        _header.Controls.AddRange(new Control[] { _title, _updatedLabel, _close });
        _header.Resize += (_, _) => _close.Location = new Point(_header.ClientSize.Width - 36, 8);

        _rows = new BufferedFlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(16, 0, 16, 14),
            BackColor = BackColor
        };
        _rows.Resize += (_, _) =>
        {
            foreach (var row in _deviceRows.Values)
            {
                row.Card.Width = Math.Max(200, _rows.ClientSize.Width - 34);
                LayoutRow(row);
            }
        };
        Controls.Add(_rows);
        Controls.Add(_header);
        MouseDown += DragWindow;
        _header.MouseDown += DragWindow;
        _title.MouseDown += DragWindow;
        _updatedLabel.MouseDown += DragWindow;
        Deactivate += (_, _) => Hide();
        Shown += (_, _) => SetRoundedCorners(this);
        Resize += (_, _) => SetRoundedCorners(this);
    }

    public void ApplySettings(AppSettings settings)
    {
        var oldFonts = _fonts;
        _fonts = FontSet.Create(settings.PanelScale);
        var metrics = settings.PanelScale switch
        {
            PanelScale.Compact => (new Size(320, 380), 68, 146),
            PanelScale.Large => (new Size(420, 520), 88, 192),
            _ => (new Size(360, 430), 76, 166)
        };
        Size = metrics.Item1;
        _rowHeight = metrics.Item2;
        _chargeWidth = metrics.Item3;

        _title.Font = _fonts.Title;
        _updatedLabel.Font = _fonts.Updated;
        _close.Font = _fonts.Close;
        if (_emptyLabel is not null)
            _emptyLabel.Font = _fonts.Empty;
        foreach (var row in _deviceRows.Values)
        {
            row.Name.Font = _fonts.DeviceName;
            row.Status.Font = _fonts.DeviceStatus;
            row.Charge.Font = _fonts.Charge;
            LayoutRow(row);
        }
        oldFonts.Dispose();

        var accent = ColorTranslator.FromHtml(settings.AccentColor);
        _colors = settings.Theme == PanelTheme.Light
            ? new PanelColors(
                Color.FromArgb(240, 243, 247),
                Color.FromArgb(255, 255, 255),
                Color.FromArgb(37, 43, 50),
                Color.FromArgb(102, 111, 120),
                accent)
            : new PanelColors(
                Color.FromArgb(32, 38, 47),
                Color.FromArgb(44, 51, 61),
                Color.FromArgb(226, 232, 238),
                Color.FromArgb(165, 176, 187),
                accent);
        BackColor = _colors.Background;
        ForeColor = _colors.PrimaryText;
        _header.BackColor = _colors.Background;
        _rows.BackColor = _colors.Background;
        _title.ForeColor = _colors.PrimaryText;
        _updatedLabel.ForeColor = _colors.SecondaryText;
        _close.ForeColor = _colors.SecondaryText;
        if (_emptyLabel is not null)
            _emptyLabel.ForeColor = _colors.SecondaryText;
        foreach (var row in _deviceRows.Values)
            ApplyRowColors(row);
    }

    public void ShowNearTray()
    {
        var workArea = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(
            Math.Max(workArea.Left + 8, workArea.Right - Width - 8),
            Math.Max(workArea.Top + 8, workArea.Bottom - Height - 8));
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    public void UpdateRows(IReadOnlyList<BatteryPanelItem> items)
    {
        SetTextIfChanged(_updatedLabel, $"Обновлено {DateTime.Now:HH:mm:ss} · мониторинг включён");

        if (items.Count == 0)
        {
            var emptyRowsChanged = _deviceRows.Count > 0 || _emptyLabel is null;
            if (emptyRowsChanged)
                _rows.SuspendLayout();
            foreach (var key in _deviceRows.Keys.ToArray())
            {
                var row = _deviceRows[key];
                _rows.Controls.Remove(row.Card);
                row.Card.Dispose();
                _deviceRows.Remove(key);
            }

            if (_emptyLabel is null)
            {
                _emptyLabel = new Label
                {
                    Text = "Нет устройств с данными о заряде.",
                    Font = _fonts.Empty,
                    ForeColor = _colors.SecondaryText,
                    AutoSize = true,
                    Margin = new Padding(8, 14, 0, 0)
                };
                _rows.Controls.Add(_emptyLabel);
            }
            if (emptyRowsChanged)
                _rows.ResumeLayout();
            return;
        }

        var currentNames = new HashSet<string>(items.Select(item => item.Name), StringComparer.OrdinalIgnoreCase);
        var staleKeys = _deviceRows.Keys.Where(key => !currentNames.Contains(key)).ToArray();
        var structureChanged = staleKeys.Length > 0 ||
            items.Any(item => !_deviceRows.ContainsKey(item.Name));
        if (!structureChanged)
        {
            for (var index = 0; index < items.Count; index++)
            {
                if (_rows.Controls.GetChildIndex(_deviceRows[items[index].Name].Card) == index)
                    continue;
                structureChanged = true;
                break;
            }
        }

        if (structureChanged)
            _rows.SuspendLayout();

        if (_emptyLabel is not null)
        {
            _rows.Controls.Remove(_emptyLabel);
            _emptyLabel.Dispose();
            _emptyLabel = null;
        }

        foreach (var key in staleKeys)
        {
            var staleRow = _deviceRows[key];
            _rows.Controls.Remove(staleRow.Card);
            staleRow.Card.Dispose();
            _deviceRows.Remove(key);
        }

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (!_deviceRows.TryGetValue(item.Name, out var row))
            {
                row = CreateRow(item);
                _deviceRows.Add(item.Name, row);
                _rows.Controls.Add(row.Card);
            }

            UpdateRow(row, item);
            if (_rows.Controls.GetChildIndex(row.Card) != index)
                _rows.Controls.SetChildIndex(row.Card, index);
        }
        if (structureChanged)
            _rows.ResumeLayout();
    }

    public void ShowReadError(string message)
    {
        SetTextIfChanged(_updatedLabel, message);
    }

    private DeviceRow CreateRow(BatteryPanelItem item)
    {
        var card = new BufferedPanel
        {
            Width = Math.Max(200, _rows.ClientSize.Width - 34),
            Height = _rowHeight,
            Margin = new Padding(0, 0, 0, 10),
            BackColor = _colors.Card
        };
        card.Resize += (_, _) => SetRoundedCorners(card);

        var name = new Label
        {
            Font = _fonts.DeviceName,
            ForeColor = _colors.PrimaryText,
            AutoEllipsis = true,
            Height = 23
        };
        var status = new Label
        {
            Font = _fonts.DeviceStatus,
            ForeColor = _colors.SecondaryText,
            AutoEllipsis = true,
            Height = 20
        };
        var charge = new Label
        {
            Font = _fonts.Charge,
            ForeColor = _colors.Accent,
            TextAlign = ContentAlignment.MiddleRight,
            AutoEllipsis = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        card.Controls.AddRange(new Control[] { name, status, charge });
        card.Resize += (_, _) => LayoutRow(new DeviceRow(card, name, status, charge));
        SetRoundedCorners(card);
        var row = new DeviceRow(card, name, status, charge);
        UpdateRow(row, item);
        LayoutRow(row);
        return row;
    }

    private void LayoutRow(DeviceRow row)
    {
        row.Card.Height = _rowHeight;
        row.Name.Location = new Point(14, 10);
        row.Name.Size = new Size(Math.Max(30, row.Card.Width - _chargeWidth - 38), 23);
        row.Status.Location = new Point(15, row.Card.Height - 28);
        row.Status.Size = new Size(row.Card.Width - 30, 20);
        row.Charge.Size = new Size(_chargeWidth, 23);
        row.Charge.Location = new Point(row.Card.Width - row.Charge.Width - 14, 11);
    }

    private void ApplyRowColors(DeviceRow row)
    {
        row.Card.BackColor = _colors.Card;
        row.Name.ForeColor = _colors.PrimaryText;
        row.Status.ForeColor = _colors.SecondaryText;
        row.Charge.ForeColor = _colors.Accent;
    }

    private static void UpdateRow(DeviceRow row, BatteryPanelItem item)
    {
        SetTextIfChanged(row.Name, item.Name);
        SetTextIfChanged(row.Status, item.Status);
        SetTextIfChanged(row.Charge, item.Charge);
    }

    private static void SetTextIfChanged(Label label, string text)
    {
        if (!string.Equals(label.Text, text, StringComparison.Ordinal))
            label.Text = text;
    }

    private static void SetRoundedCorners(Control control)
    {
        if (control.Width <= 0 || control.Height <= 0)
            return;

        using var path = new GraphicsPath();
        const int radius = 16;
        var rect = new Rectangle(0, 0, control.Width, control.Height);
        path.AddArc(rect.X, rect.Y, radius, radius, 180, 90);
        path.AddArc(rect.Right - radius, rect.Y, radius, radius, 270, 90);
        path.AddArc(rect.Right - radius, rect.Bottom - radius, radius, radius, 0, 90);
        path.AddArc(rect.X, rect.Bottom - radius, radius, radius, 90, 90);
        path.CloseFigure();
        var previousRegion = control.Region;
        control.Region = new Region(path);
        previousRegion?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _fonts.Dispose();
        base.Dispose(disposing);
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }

    private sealed record DeviceRow(Panel Card, Label Name, Label Status, Label Charge);

    private sealed record PanelColors(
        Color Background,
        Color Card,
        Color PrimaryText,
        Color SecondaryText,
        Color Accent)
    {
        public static PanelColors Dark { get; } = new(
            Color.FromArgb(32, 38, 47),
            Color.FromArgb(44, 51, 61),
            Color.FromArgb(226, 232, 238),
            Color.FromArgb(165, 176, 187),
            Color.FromArgb(137, 177, 164));
    }

    private sealed class FontSet : IDisposable
    {
        private FontSet(float scale)
        {
            Title = new Font("Segoe UI", 19 * scale, FontStyle.Bold);
            Updated = new Font("Segoe UI", 9 * scale);
            DeviceName = new Font("Segoe UI", 10 * scale, FontStyle.Bold);
            DeviceStatus = new Font("Segoe UI", 8.5f * scale);
            Charge = new Font("Segoe UI", 9 * scale, FontStyle.Bold);
            Empty = new Font("Segoe UI", 10 * scale);
            Close = new Font("Segoe UI", 20 * scale);
        }

        public Font Title { get; }
        public Font Updated { get; }
        public Font DeviceName { get; }
        public Font DeviceStatus { get; }
        public Font Charge { get; }
        public Font Empty { get; }
        public Font Close { get; }

        public static FontSet Create(PanelScale scale) => new(scale switch
        {
            PanelScale.Compact => 0.9f,
            PanelScale.Large => 1.15f,
            _ => 1f
        });

        public void Dispose()
        {
            Title.Dispose();
            Updated.Dispose();
            DeviceName.Dispose();
            DeviceStatus.Dispose();
            Charge.Dispose();
            Empty.Dispose();
            Close.Dispose();
        }
    }

    private sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
    {
        public BufferedFlowLayoutPanel()
        {
            DoubleBuffered = true;
        }
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
