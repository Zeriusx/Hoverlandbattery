using System.Drawing.Drawing2D;

namespace BatteryGlass;

internal sealed class SettingsForm : Form
{
    private static readonly Color SurfaceColor = Color.FromArgb(29, 35, 44);
    private static readonly Color CardColor = Color.FromArgb(40, 47, 58);
    private static readonly Color PrimaryText = Color.FromArgb(232, 237, 242);
    private static readonly Color SecondaryText = Color.FromArgb(158, 170, 182);
    private readonly ComboBox _themeBox = CreateComboBox();
    private readonly ComboBox _scaleBox = CreateComboBox();
    private readonly ComboBox _refreshBox = CreateComboBox();
    private readonly Button _accentButton = CreateButton("Акцентный цвет");
    private readonly ListView _deviceList = new();
    private readonly CheckBox _startupCheckBox = CreateCheckBox("Запускать приложение вместе с Windows");
    private readonly CheckBox _animationCheckBox = CreateCheckBox("Показывать анимацию подключения AirPods");
    private readonly CheckBox _musicPlayerCheckBox = CreateCheckBox("Показывать музыкальный мини-плеер");
    private readonly CheckBox _equalizerCheckBox = CreateCheckBox("Показывать эквалайзер под ритм музыки");
    private readonly CheckBox _autoCollapseCheckBox = CreateCheckBox("Сворачивать в компактную плашку при уходе курсора");
    private readonly CheckBox _hideUntilHoverCheckBox = CreateCheckBox("Скрывать плашку до наведения");
    private readonly Button _appearanceNav = CreateNavigationButton("Оформление");
    private readonly Button _devicesNav = CreateNavigationButton("Устройства");
    private readonly Button _systemNav = CreateNavigationButton("Система");
    private readonly Button _musicNav = CreateNavigationButton("Музыка");
    private readonly Panel _appearancePage = new();
    private readonly Panel _devicesPage = new();
    private readonly Panel _systemPage = new();
    private readonly Panel _musicPage = new();
    private readonly AppSettings _settings;
    private Color _accentColor;

    public AppSettings? UpdatedSettings { get; private set; }

    public SettingsForm(AppSettings settings, IReadOnlyList<string> devices)
    {
        _settings = settings;
        _accentColor = ColorTranslator.FromHtml(settings.AccentColor);

        Text = "Battery Glass — настройки";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(800, 620);
        MinimumSize = new Size(760, 560);
        BackColor = SurfaceColor;
        ForeColor = PrimaryText;
        ShowInTaskbar = false;
        DoubleBuffered = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = SurfaceColor
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 184));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
        Controls.Add(layout);

        var sidebar = CreateSidebar();
        layout.Controls.Add(sidebar, 0, 0);
        layout.SetRowSpan(sidebar, 3);
        layout.Controls.Add(CreateHeader(), 1, 0);

        var contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = SurfaceColor,
            Padding = new Padding(24, 8, 24, 8)
        };
        BuildAppearancePage();
        BuildDevicesPage(devices);
        BuildSystemPage();
        BuildMusicPage();
        contentHost.Controls.Add(_appearancePage);
        contentHost.Controls.Add(_devicesPage);
        contentHost.Controls.Add(_systemPage);
        contentHost.Controls.Add(_musicPage);
        layout.Controls.Add(contentHost, 1, 1);
        layout.Controls.Add(CreateFooter(), 1, 2);

        _themeBox.SelectedIndex = settings.Theme == PanelTheme.Light ? 1 : 0;
        _scaleBox.SelectedIndex = (int)settings.PanelScale;
        _refreshBox.SelectedIndex = settings.RefreshIntervalSeconds switch
        {
            5 => 0,
            30 => 2,
            60 => 3,
            _ => 1
        };
        _startupCheckBox.Checked = settings.RunAtStartup;
        _animationCheckBox.Checked = settings.ShowConnectionAnimation;
        _musicPlayerCheckBox.Checked = settings.ShowMusicPlayer;
        _equalizerCheckBox.Checked = settings.ShowMusicEqualizer;
        _autoCollapseCheckBox.Checked = settings.AutoCollapseMusicPlayer;
        _hideUntilHoverCheckBox.Checked = settings.HideMusicPlayerUntilHover;
        UpdateMusicOptionsEnabled();
        UpdateAccentButton();
        ShowPage(_appearancePage, _appearanceNav);
        Shown += (_, _) => SetRoundedCorners();
        Resize += (_, _) => SetRoundedCorners();
    }

    private Panel CreateSidebar()
    {
        var sidebar = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(23, 28, 36),
            Padding = new Padding(16, 0, 12, 0)
        };
        var brand = new Label
        {
            Text = "BATTERY\nGLASS",
            Font = new Font("Segoe UI", 13, FontStyle.Bold),
            ForeColor = PrimaryText,
            AutoSize = true,
            Location = new Point(18, 24)
        };
        var accentLine = new Panel
        {
            BackColor = _accentColor,
            Location = new Point(18, 80),
            Size = new Size(42, 3)
        };
        _appearanceNav.Location = new Point(10, 124);
        _devicesNav.Location = new Point(10, 174);
        _systemNav.Location = new Point(10, 224);
        _musicNav.Location = new Point(10, 274);
        _appearanceNav.Click += (_, _) => ShowPage(_appearancePage, _appearanceNav);
        _devicesNav.Click += (_, _) => ShowPage(_devicesPage, _devicesNav);
        _systemNav.Click += (_, _) => ShowPage(_systemPage, _systemNav);
        _musicNav.Click += (_, _) => ShowPage(_musicPage, _musicNav);
        sidebar.Controls.AddRange(new Control[]
        {
            brand,
            accentLine,
            _appearanceNav,
            _devicesNav,
            _systemNav,
            _musicNav
        });
        sidebar.MouseDown += DragWindow;
        brand.MouseDown += DragWindow;
        return sidebar;
    }

    private Control CreateHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = SurfaceColor,
            Padding = new Padding(24, 12, 18, 0)
        };
        var title = new Label
        {
            Text = "Настройки",
            Font = new Font("Segoe UI", 17, FontStyle.Bold),
            ForeColor = PrimaryText,
            AutoSize = true,
            Location = new Point(24, 11)
        };
        var close = new Button
        {
            Text = "×",
            Font = new Font("Segoe UI", 18),
            ForeColor = SecondaryText,
            BackColor = SurfaceColor,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(42, 42),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(header.ClientSize.Width - 54, 6)
        };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => Close();
        header.Resize += (_, _) => close.Location = new Point(header.ClientSize.Width - 54, 6);
        header.Controls.AddRange(new Control[] { title, close });
        header.MouseDown += DragWindow;
        title.MouseDown += DragWindow;
        return header;
    }

    private void BuildAppearancePage()
    {
        AddPageHeading(_appearancePage, "Оформление", "Подстрой цвета и размеры панели под себя.");

        var themeCard = CreateCard("Цветовая тема", "Выбери общий стиль панели и акцентный цвет.", 136);
        themeCard.Location = new Point(0, 98);
        _themeBox.Items.AddRange(new object[] { "Тёмная", "Светлая" });
        _themeBox.Location = new Point(20, 72);
        _themeBox.Size = new Size(170, 34);
        _accentButton.Location = new Point(208, 72);
        _accentButton.Size = new Size(160, 34);
        _accentButton.Click += (_, _) => ChooseAccentColor();
        themeCard.Controls.AddRange(new Control[] { _themeBox, _accentButton });

        var sizeCard = CreateCard("Размер панели", "Размер окна и текста в списке устройств.", 110);
        sizeCard.Location = new Point(0, 250);
        _scaleBox.Items.AddRange(new object[] { "Компактный", "Обычный", "Крупный" });
        _scaleBox.Location = new Point(20, 64);
        _scaleBox.Size = new Size(210, 34);
        sizeCard.Controls.Add(_scaleBox);

        _appearancePage.Controls.Add(themeCard);
        _appearancePage.Controls.Add(sizeCard);
    }

    private void BuildDevicesPage(IReadOnlyList<string> devices)
    {
        AddPageHeading(_devicesPage, "Устройства", "Выбери, что показывать, и расставь строки в нужном порядке.");
        var card = CreateCard("Список устройств", "Скрытые устройства останутся доступными для отображения в настройках.", 370);
        card.Location = new Point(0, 98);
        _deviceList.View = View.Details;
        _deviceList.HeaderStyle = ColumnHeaderStyle.None;
        _deviceList.FullRowSelect = true;
        _deviceList.CheckBoxes = true;
        _deviceList.BackColor = CardColor;
        _deviceList.ForeColor = PrimaryText;
        _deviceList.BorderStyle = BorderStyle.None;
        _deviceList.Font = new Font("Segoe UI", 10);
        _deviceList.Location = new Point(16, 74);
        _deviceList.Size = new Size(430, 270);
        _deviceList.Columns.Add("Устройство", 400);

        var hidden = new HashSet<string>(_settings.HiddenDevices, StringComparer.OrdinalIgnoreCase);
        var order = _settings.DeviceOrder
            .Select((name, index) => (name, index))
            .ToDictionary(item => item.name, item => item.index, StringComparer.OrdinalIgnoreCase);
        foreach (var name in devices.Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(name => order.TryGetValue(name, out var index) ? index : int.MaxValue))
        {
            _deviceList.Items.Add(new ListViewItem(name)
            {
                Checked = !hidden.Contains(name)
            });
        }

        var up = CreateButton("↑");
        up.Location = new Point(458, 78);
        up.Size = new Size(44, 38);
        up.Click += (_, _) => MoveSelectedDevice(-1);
        var down = CreateButton("↓");
        down.Location = new Point(458, 124);
        down.Size = new Size(44, 38);
        down.Click += (_, _) => MoveSelectedDevice(1);
        card.Controls.AddRange(new Control[] { _deviceList, up, down });
        _devicesPage.Controls.Add(card);
    }

    private void BuildSystemPage()
    {
        AddPageHeading(_systemPage, "Поведение", "Управляй обновлениями и уведомлениями.");

        var refreshCard = CreateCard("Обновление заряда", "Частота опроса аксессуаров и батареи ноутбука.", 124);
        refreshCard.Location = new Point(0, 98);
        _refreshBox.Items.AddRange(new object[] { "Каждые 5 секунд", "Каждые 15 секунд", "Каждые 30 секунд", "Каждые 60 секунд" });
        _refreshBox.Location = new Point(20, 64);
        _refreshBox.Size = new Size(230, 34);
        refreshCard.Controls.Add(_refreshBox);

        var startupCard = CreateCard("Запуск системы", "Приложение может запускаться вместе с Windows.", 92);
        startupCard.Location = new Point(0, 238);
        _startupCheckBox.Location = new Point(20, 56);
        _startupCheckBox.AutoSize = true;
        startupCard.Controls.Add(_startupCheckBox);

        var animationCard = CreateCard("Анимация AirPods", "Показывать наушники, кейс и проценты при изменении соединения.", 134);
        animationCard.Location = new Point(0, 344);
        _animationCheckBox.Location = new Point(20, 58);
        _animationCheckBox.AutoSize = true;
        var note = new Label
        {
            Text = "Срабатывает по Bluetooth-подключению; Windows не сообщает отдельно об открытии крышки.",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = SecondaryText,
            Location = new Point(20, 88),
            Size = new Size(470, 32)
        };
        animationCard.Controls.AddRange(new Control[] { _animationCheckBox, note });
        _systemPage.Controls.AddRange(new Control[] { refreshCard, startupCard, animationCard });
    }

    private void BuildMusicPage()
    {
        AddPageHeading(_musicPage, "Музыка", "Настрой мини-плеер в Dynamic Island.");

        var playerCard = CreateCard("Мини-плеер", "Название трека и кнопки управления медиасессиями Windows.", 88);
        playerCard.Location = new Point(0, 98);
        _musicPlayerCheckBox.Location = new Point(20, 54);
        _musicPlayerCheckBox.AutoSize = true;
        playerCard.Controls.Add(_musicPlayerCheckBox);

        var equalizerCard = CreateCard("Визуализация", "Пять полос анализируют системный звук в реальном времени.", 112);
        equalizerCard.Location = new Point(0, 194);
        _equalizerCheckBox.Location = new Point(20, 54);
        _equalizerCheckBox.AutoSize = true;
        var equalizerNote = new Label
        {
            Text = "Звук обрабатывается локально и не записывается.",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = SecondaryText,
            Location = new Point(20, 80),
            AutoSize = true
        };
        equalizerCard.Controls.AddRange(new Control[] { _equalizerCheckBox, equalizerNote });

        var behaviorCard = CreateCard("Поведение плашки", "Эквалайзер продолжает работать, даже когда плеер скрыт.", 98);
        behaviorCard.Location = new Point(0, 314);
        _hideUntilHoverCheckBox.Location = new Point(20, 52);
        _hideUntilHoverCheckBox.AutoSize = true;
        _autoCollapseCheckBox.Location = new Point(20, 74);
        _autoCollapseCheckBox.AutoSize = true;
        behaviorCard.Controls.AddRange(new Control[] { _hideUntilHoverCheckBox, _autoCollapseCheckBox });

        _musicPlayerCheckBox.CheckedChanged += (_, _) => UpdateMusicOptionsEnabled();
        _hideUntilHoverCheckBox.CheckedChanged += (_, _) => UpdateMusicOptionsEnabled();
        _musicPage.Controls.AddRange(new Control[] { playerCard, equalizerCard, behaviorCard });
    }

    private void UpdateMusicOptionsEnabled()
    {
        _equalizerCheckBox.Enabled = _musicPlayerCheckBox.Checked;
        _hideUntilHoverCheckBox.Enabled = _musicPlayerCheckBox.Checked;
        _autoCollapseCheckBox.Enabled = _musicPlayerCheckBox.Checked && !_hideUntilHoverCheckBox.Checked;
    }

    private Control CreateFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = SurfaceColor,
            Padding = new Padding(0, 8, 20, 10)
        };
        var save = CreateButton("Сохранить");
        save.BackColor = _accentColor;
        save.ForeColor = Color.FromArgb(18, 24, 29);
        save.Size = new Size(120, 38);
        save.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        save.Location = new Point(footer.ClientSize.Width - 148, 10);
        save.Click += (_, _) => SaveSettings();
        var cancel = CreateButton("Отмена");
        cancel.Size = new Size(100, 38);
        cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        cancel.Location = new Point(footer.ClientSize.Width - 260, 10);
        cancel.Click += (_, _) => Close();
        footer.Resize += (_, _) =>
        {
            save.Location = new Point(footer.ClientSize.Width - 148, 10);
            cancel.Location = new Point(footer.ClientSize.Width - 260, 10);
        };
        footer.Controls.AddRange(new Control[] { save, cancel });
        AcceptButton = save;
        CancelButton = cancel;
        return footer;
    }

    private static Panel CreateCard(string title, string description, int height)
    {
        var card = new Panel
        {
            BackColor = CardColor,
            Location = new Point(0, 98),
            Size = new Size(530, height),
            Padding = new Padding(16),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        var heading = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 10, FontStyle.Bold),
            ForeColor = PrimaryText,
            Location = new Point(18, 12),
            AutoSize = true
        };
        var helper = new Label
        {
            Text = description,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = SecondaryText,
            Location = new Point(18, 34),
            AutoSize = true
        };
        card.Controls.AddRange(new Control[] { heading, helper });
        return card;
    }

    private static void AddPageHeading(Control page, string title, string subtitle)
    {
        page.Dock = DockStyle.Fill;
        page.BackColor = SurfaceColor;
        var heading = new Label
        {
            Text = title,
            Font = new Font("Segoe UI", 20, FontStyle.Bold),
            ForeColor = PrimaryText,
            Location = new Point(0, 16),
            AutoSize = true
        };
        var description = new Label
        {
            Text = subtitle,
            Font = new Font("Segoe UI", 9),
            ForeColor = SecondaryText,
            Location = new Point(2, 54),
            AutoSize = true
        };
        page.Controls.AddRange(new Control[] { heading, description });
    }

    private void ChooseAccentColor()
    {
        using var dialog = new ColorDialog { Color = _accentColor, FullOpen = true };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        _accentColor = dialog.Color;
        UpdateAccentButton();
    }

    private void UpdateAccentButton()
    {
        _accentButton.BackColor = _accentColor;
        _accentButton.ForeColor = _accentColor.GetBrightness() < 0.55f ? Color.White : Color.Black;
    }

    private void MoveSelectedDevice(int offset)
    {
        if (_deviceList.SelectedIndices.Count == 0)
            return;

        var index = _deviceList.SelectedIndices[0];
        var target = index + offset;
        if (target < 0 || target >= _deviceList.Items.Count)
            return;

        var item = _deviceList.Items[index];
        _deviceList.Items.RemoveAt(index);
        _deviceList.Items.Insert(target, item);
        item.Selected = true;
        item.Focused = true;
    }

    private void SaveSettings()
    {
        UpdatedSettings = _settings with
        {
            Theme = _themeBox.SelectedIndex == 1 ? PanelTheme.Light : PanelTheme.Dark,
            AccentColor = ColorTranslator.ToHtml(_accentColor),
            PanelScale = (PanelScale)_scaleBox.SelectedIndex,
            RefreshIntervalSeconds = _refreshBox.SelectedIndex switch
            {
                0 => 5,
                2 => 30,
                3 => 60,
                _ => 15
            },
            HiddenDevices = _deviceList.Items.Cast<ListViewItem>()
                .Where(item => !item.Checked)
                .Select(item => item.Text)
                .ToList(),
            DeviceOrder = _deviceList.Items.Cast<ListViewItem>()
                .Select(item => item.Text)
                .ToList(),
            RunAtStartup = _startupCheckBox.Checked,
            ShowConnectionAnimation = _animationCheckBox.Checked,
            ShowMusicPlayer = _musicPlayerCheckBox.Checked,
            ShowMusicEqualizer = _equalizerCheckBox.Checked,
            AutoCollapseMusicPlayer = _autoCollapseCheckBox.Checked,
            HideMusicPlayerUntilHover = _hideUntilHoverCheckBox.Checked
        };
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowPage(Control page, Button activeButton)
    {
        _appearancePage.Visible = ReferenceEquals(page, _appearancePage);
        _devicesPage.Visible = ReferenceEquals(page, _devicesPage);
        _systemPage.Visible = ReferenceEquals(page, _systemPage);
        _musicPage.Visible = ReferenceEquals(page, _musicPage);
        foreach (var button in new[] { _appearanceNav, _devicesNav, _systemNav, _musicNav })
        {
            button.BackColor = ReferenceEquals(button, activeButton)
                ? Color.FromArgb(50, 61, 73)
                : Color.FromArgb(23, 28, 36);
            button.ForeColor = ReferenceEquals(button, activeButton) ? _accentColor : SecondaryText;
        }
        page.BringToFront();
    }

    private void SetRoundedCorners()
    {
        if (Width <= 0 || Height <= 0)
            return;

        using var path = new GraphicsPath();
        const int radius = 20;
        path.AddArc(0, 0, radius, radius, 180, 90);
        path.AddArc(Width - radius, 0, radius, radius, 270, 90);
        path.AddArc(Width - radius, Height - radius, radius, radius, 0, 90);
        path.AddArc(0, Height - radius, radius, radius, 90, 90);
        path.CloseFigure();
        var previousRegion = Region;
        Region = new Region(path);
        previousRegion?.Dispose();
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left)
            return;
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
    }

    private static ComboBox CreateComboBox() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = CardColor,
        ForeColor = PrimaryText,
        Font = new Font("Segoe UI", 9.5f)
    };

    private static Button CreateButton(string text)
    {
        return new Button
        {
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(53, 62, 74),
            ForeColor = PrimaryText,
            Font = new Font("Segoe UI", 9, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
    }

    private static Button CreateNavigationButton(string text)
    {
        var button = CreateButton(text);
        button.TextAlign = ContentAlignment.MiddleLeft;
        button.Size = new Size(154, 40);
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private static CheckBox CreateCheckBox(string text) => new()
    {
        Text = text,
        ForeColor = PrimaryText,
        BackColor = CardColor,
        Font = new Font("Segoe UI", 9),
        AutoSize = true
    };

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
}
