using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Windows.Devices.Enumeration;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Power;
using Windows.Storage.Streams;

namespace BatteryGlass;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const int ToolTipMaxLength = 63;
    private readonly NotifyIcon _trayIcon;
    private Icon _trayIconImage;
    private readonly BatteryPanelForm _panel;
    private readonly ConnectionBannerForm _connectionBanner;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly System.Windows.Forms.Timer _connectionChangeTimer;
    private readonly System.Windows.Forms.Timer _mediaRefreshTimer;
    private readonly System.Windows.Forms.Timer _equalizerRefreshTimer;
    private readonly BluetoothLEAdvertisementWatcher _airPodsWatcher;
    private readonly DeviceWatcher _pairedAirPodsWatcher;
    private readonly MediaSessionController _mediaSessionController = new();
    private readonly AudioLoopbackEqualizer _audioLoopbackEqualizer = new();
    private readonly Dictionary<string, ObservedAirPods> _observedAirPods = new();
    private readonly Dictionary<string, bool> _lastAirPodsConnections = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<BatteryPanelItem> _latestItems = [];
    private AppSettings _settings;
    private AirPodsBatteryReading? _airPodsReading;
    private string? _airPodsScanError;
    private bool _refreshing;
    private bool _mediaRefreshing;
    private bool _equalizerCaptureFaulted;
    private bool _isExiting;
    private bool _hasAirPodsConnectionSnapshot;
    private int _connectionChangePending;
    private long _lastAdvertisementRefreshTick;
    private bool _iconInitialized;
    private int? _lastIconPercent;

    public TrayApplicationContext()
    {
        _settings = LoadSettings();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Показать устройства", null, (_, _) => ShowPanel());
        menu.Items.Add("Обновить заряд", null, async (_, _) => await RefreshBatteryTextAsync());
        menu.Items.Add("Настройки", null, (_, _) => OpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());

        _trayIconImage = CreateTrayIcon(null);
        _trayIcon = new NotifyIcon
        {
            Icon = _trayIconImage,
            Text = "Battery Glass: проверка заряда…",
            ContextMenuStrip = menu,
            Visible = true
        };
        _panel = new BatteryPanelForm();
        _panel.ApplySettings(_settings);
        _connectionBanner = new ConnectionBannerForm();
        _connectionBanner.ApplySettings(_settings);
        _connectionBanner.MediaCommandRequested += OnMediaCommandRequested;
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ShowPanel();
        };

        _airPodsWatcher = new BluetoothLEAdvertisementWatcher
        {
            ScanningMode = BluetoothLEScanningMode.Active
        };
        _airPodsWatcher.Received += OnAirPodsAdvertisementReceived;
        try
        {
            _airPodsWatcher.Start();
            if (_airPodsWatcher.Status != BluetoothLEAdvertisementWatcherStatus.Started)
                _airPodsScanError = _airPodsWatcher.Status.ToString();
        }
        catch (COMException ex)
        {
            _airPodsScanError = ex.Message;
        }
        catch (UnauthorizedAccessException ex)
        {
            _airPodsScanError = ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            _airPodsScanError = ex.Message;
        }

        _pairedAirPodsWatcher = DeviceInformation.CreateWatcher(
            BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        _pairedAirPodsWatcher.Added += OnPairedAirPodsDeviceAdded;
        _pairedAirPodsWatcher.Removed += OnPairedAirPodsDeviceRemoved;
        try
        {
            _pairedAirPodsWatcher.Start();
        }
        catch (COMException ex)
        {
            _airPodsScanError ??= ex.Message;
        }
        catch (UnauthorizedAccessException ex)
        {
            _airPodsScanError ??= ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            _airPodsScanError ??= ex.Message;
        }

        _refreshTimer = new System.Windows.Forms.Timer { Interval = _settings.RefreshIntervalSeconds * 1000 };
        _refreshTimer.Tick += async (_, _) => await RefreshBatteryTextAsync();
        _refreshTimer.Start();

        _connectionChangeTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _connectionChangeTimer.Tick += async (_, _) =>
        {
            if (!_refreshing && Interlocked.Exchange(ref _connectionChangePending, 0) != 0)
                await RefreshBatteryTextAsync();
        };
        _connectionChangeTimer.Start();
        _mediaRefreshTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _mediaRefreshTimer.Tick += async (_, _) =>
        {
            _mediaRefreshTimer.Interval = 1500;
            await RefreshMediaPlayerAsync();
        };
        _mediaRefreshTimer.Start();
        _equalizerRefreshTimer = new System.Windows.Forms.Timer { Interval = 30 };
        _equalizerRefreshTimer.Tick += (_, _) =>
            _connectionBanner.UpdateEqualizerLevels(_audioLoopbackEqualizer.GetLevels());
        _ = RefreshBatteryTextAsync();
        _connectionBanner.ShowWelcome();
    }

    private async Task RefreshBatteryTextAsync()
    {
        if (_refreshing)
            return;

        _refreshing = true;
        try
        {
            var headphoneItems = new List<BatteryPanelItem>();
            var accessoryItems = new List<BatteryPanelItem>();
            var systemAirPodsBatteryFound = false;
            int? accessoryPercent = null;
            int? systemAirPodsPercent = null;
            int? airPodsBlePercent = null;
            var laptopPercent = SystemInformation.PowerStatus.BatteryLifePercent;

            var devices = await DeviceInformation.FindAllAsync(Battery.GetDeviceSelector());
            foreach (var device in devices)
            {
                var deviceName = device.Name.Trim();
                if (deviceName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                    continue;

                var battery = await Battery.FromIdAsync(device.Id);
                var report = battery?.GetReport();
                if (report is null)
                    continue;

                var remaining = report.RemainingCapacityInMilliwattHours;
                var full = report.FullChargeCapacityInMilliwattHours;
                int? percent = remaining.HasValue && full.HasValue && full.Value > 0
                    ? Math.Clamp((int)Math.Round(remaining.Value * 100d / full.Value), 0, 100)
                    : null;
                var isAirPods = IsAirPods(deviceName);
                if (isAirPods && percent.HasValue)
                {
                    headphoneItems.Add(new BatteryPanelItem(
                        deviceName,
                        "Подключены · кейс —",
                        FormatPercent(percent)));
                }
                else if (!isAirPods)
                {
                    var item = new BatteryPanelItem(
                        deviceName,
                        IsHeadphone(deviceName) ? "Наушники" : "Аксессуар",
                        FormatPercent(percent));
                    (IsHeadphone(deviceName) ? headphoneItems : accessoryItems).Add(item);
                }

                systemAirPodsBatteryFound |= isAirPods && percent.HasValue;
                if (isAirPods)
                    systemAirPodsPercent = percent;
                accessoryPercent ??= percent;
            }

            var pairedAirPods = await GetPairedAirPodsAsync();
            UpdateAirPodsConnectionStates(pairedAirPods);
            if (!systemAirPodsBatteryFound && pairedAirPods.Count > 0)
            {
                var connectedAirPods = pairedAirPods.FirstOrDefault(device => device.Connected);
                var reading = Volatile.Read(ref _airPodsReading);
                if (reading is not null &&
                    DateTimeOffset.UtcNow - reading.LastReceivedUtc > TimeSpan.FromMinutes(1))
                {
                    reading = null;
                }

                foreach (var airPods in pairedAirPods)
                {
                    if (!airPods.Connected)
                    {
                        headphoneItems.Add(new BatteryPanelItem(airPods.Name, "Отключены", "—"));
                        continue;
                    }

                    if (reading is not null && airPods == connectedAirPods)
                    {
                        headphoneItems.Add(new BatteryPanelItem(
                            airPods.Name,
                            reading.ToPanelStatus(),
                            reading.ToPanelCharge()));
                    }
                    else
                    {
                        headphoneItems.Add(new BatteryPanelItem(
                            airPods.Name,
                            _airPodsScanError is null
                                ? "Подключены · получаю данные"
                                : "Подключены · сканер недоступен",
                            "—"));
                    }
                }

                if (connectedAirPods is not null && reading is not null)
                    airPodsBlePercent = reading.MinimumPodPercent;
            }

            var laptopBatteryPercent = laptopPercent >= 0
                ? (int?)Math.Clamp((int)Math.Round(laptopPercent * 100), 0, 100)
                : null;
            var laptopStatus = SystemInformation.PowerStatus.PowerLineStatus switch
            {
                PowerLineStatus.Online => "Питание от сети",
                PowerLineStatus.Offline => "Работает от батареи",
                _ => "Состояние питания неизвестно"
            };
            var laptopItem = new BatteryPanelItem(
                "Ноутбук",
                laptopStatus,
                FormatPercent(laptopBatteryPercent));
            var panelItems = new List<BatteryPanelItem>(headphoneItems.Count + accessoryItems.Count + 1);
            panelItems.AddRange(headphoneItems);
            panelItems.Add(laptopItem);
            panelItems.AddRange(accessoryItems);

            _latestItems.Clear();
            _latestItems.AddRange(panelItems);
            var displayedItems = GetDisplayedItems();
            _panel.UpdateRows(displayedItems);
            var tooltipEntries = displayedItems
                .Select(item => $"{GetDeviceIcon(item.Name)} {ShortenName(item.Name)} {item.Charge}")
                .ToList();
            _trayIcon.Text = BuildToolTip(tooltipEntries);
            var displayedPercent = systemAirPodsPercent ?? airPodsBlePercent ?? laptopBatteryPercent ?? accessoryPercent;
            UpdateTrayIcon(displayedPercent);
        }
        catch (COMException ex)
        {
            ShowReadError($"Ошибка чтения батарей: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            ShowReadError($"Нет доступа к батареям: {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            ShowReadError($"Не удалось прочитать батареи: {ex.Message}");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task<List<PairedHeadphone>> GetPairedAirPodsAsync()
    {
        var pairedDevices = await DeviceInformation.FindAllAsync(
            BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        var currentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in pairedDevices.Where(device => IsAirPods(device.Name)))
        {
            currentIds.Add(device.Id);
            if (!_observedAirPods.TryGetValue(device.Id, out var observed))
            {
                var bluetoothDevice = await BluetoothDevice.FromIdAsync(device.Id);
                if (bluetoothDevice is null)
                    continue;

                observed = new ObservedAirPods(device.Id, device.Name.Trim(), bluetoothDevice);
                bluetoothDevice.ConnectionStatusChanged += OnAirPodsConnectionStatusChanged;
                _observedAirPods.Add(device.Id, observed);
            }
            else
            {
                observed.Name = device.Name.Trim();
            }
        }

        foreach (var staleId in _observedAirPods.Keys.Where(id => !currentIds.Contains(id)).ToArray())
        {
            var staleDevice = _observedAirPods[staleId].Device;
            staleDevice.ConnectionStatusChanged -= OnAirPodsConnectionStatusChanged;
            staleDevice.Dispose();
            _observedAirPods.Remove(staleId);
        }

        return _observedAirPods.Values
            .Select(device => new PairedHeadphone(
                device.Id,
                device.Name,
                device.Device.ConnectionStatus == BluetoothConnectionStatus.Connected))
            .ToList();
    }

    private void UpdateAirPodsConnectionStates(IReadOnlyList<PairedHeadphone> devices)
    {
        var currentIds = new HashSet<string>(devices.Select(device => device.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (_lastAirPodsConnections.TryGetValue(device.Id, out var wasConnected))
            {
                if (_hasAirPodsConnectionSnapshot && wasConnected != device.Connected)
                    ShowConnectionBanner(device);
            }
            else if (_hasAirPodsConnectionSnapshot && device.Connected)
            {
                ShowConnectionBanner(device);
            }

            _lastAirPodsConnections[device.Id] = device.Connected;
        }

        foreach (var staleId in _lastAirPodsConnections.Keys.Where(id => !currentIds.Contains(id)).ToArray())
            _lastAirPodsConnections.Remove(staleId);
        _hasAirPodsConnectionSnapshot = true;
    }

    private void ShowConnectionBanner(PairedHeadphone device)
    {
        if (!_settings.ShowConnectionAnimation)
            return;

        var reading = Volatile.Read(ref _airPodsReading);
        var hasRecentReading = reading is not null &&
            DateTimeOffset.UtcNow - reading.LastReceivedUtc <= TimeSpan.FromMinutes(1);
        _connectionBanner.ShowConnection(
            device.Name,
            device.Connected,
            hasRecentReading ? reading!.LeftPercent : null,
            hasRecentReading ? reading!.RightPercent : null,
            hasRecentReading ? reading!.CasePercent : null);
    }

    private async Task RefreshMediaPlayerAsync()
    {
        if (_mediaRefreshing)
            return;

        _mediaRefreshing = true;
        try
        {
            var snapshot = await _mediaSessionController.GetCurrentAsync();
            if (_isExiting)
                return;

            _connectionBanner.UpdateMediaPlayer(_settings.ShowMusicPlayer ? snapshot : null);
            UpdateAudioEqualizer(snapshot);
        }
        catch (COMException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
        finally
        {
            _mediaRefreshing = false;
        }
    }

    private void UpdateAudioEqualizer(MediaPlaybackSnapshot? snapshot)
    {
        var shouldCapture = _settings.ShowMusicPlayer &&
            _settings.ShowMusicEqualizer &&
            snapshot?.IsPlaying == true;
        if (!shouldCapture)
        {
            _equalizerCaptureFaulted = false;
            StopAudioEqualizer();
            return;
        }

        if (_equalizerCaptureFaulted)
            return;

        if (_audioLoopbackEqualizer.Failure is { } failure)
        {
            _equalizerCaptureFaulted = true;
            StopAudioEqualizer();
            ShowAudioEqualizerError(failure);
            return;
        }

        if (!_audioLoopbackEqualizer.IsCapturing)
        {
            try
            {
                _audioLoopbackEqualizer.Start();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or
                                       ArgumentException or NotSupportedException)
            {
                _equalizerCaptureFaulted = true;
                _equalizerRefreshTimer.Stop();
                _connectionBanner.UpdateEqualizerLevels(_audioLoopbackEqualizer.GetLevels());
                ShowAudioEqualizerError(ex);
                return;
            }
        }

        _equalizerRefreshTimer.Start();
        _connectionBanner.UpdateEqualizerLevels(_audioLoopbackEqualizer.GetLevels());
    }

    private void StopAudioEqualizer()
    {
        _equalizerRefreshTimer.Stop();
        try
        {
            _audioLoopbackEqualizer.Stop();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            ShowAudioEqualizerError(ex);
        }
        _connectionBanner.UpdateEqualizerLevels(_audioLoopbackEqualizer.GetLevels());
    }

    private void ShowAudioEqualizerError(Exception exception)
    {
        if (_isExiting)
            return;

        _trayIcon.ShowBalloonTip(
            5000,
            "Battery Glass — эквалайзер",
            $"Не удалось анализировать системный звук: {exception.Message}",
            ToolTipIcon.Error);
    }

    private async void OnMediaCommandRequested(object? sender, MediaControlCommandEventArgs e)
    {
        try
        {
            var succeeded = await _mediaSessionController.ExecuteAsync(e.Command);
            if (!_isExiting && !succeeded)
            {
                _trayIcon.ShowBalloonTip(
                    3000,
                    "Battery Glass",
                    "Эта команда недоступна в текущем плеере.",
                    ToolTipIcon.Info);
            }
        }
        catch (COMException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            if (!_isExiting)
                ShowMediaControlError(ex.Message);
        }
    }

    private void ShowMediaControlError(string message)
    {
        _mediaRefreshTimer.Stop();
        StopAudioEqualizer();
        _connectionBanner.UpdateMediaPlayer(null);
        _trayIcon.ShowBalloonTip(
            5000,
            "Battery Glass — управление музыкой",
            $"Не удалось управлять медиаплеером: {message}",
            ToolTipIcon.Error);
    }

    private List<BatteryPanelItem> GetDisplayedItems()
    {
        var hidden = new HashSet<string>(_settings.HiddenDevices, StringComparer.OrdinalIgnoreCase);
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < _settings.DeviceOrder.Count; index++)
            order.TryAdd(_settings.DeviceOrder[index], index);

        return _latestItems
            .Where(item => !hidden.Contains(item.Name))
            .OrderBy(item => order.TryGetValue(item.Name, out var index) ? index : int.MaxValue)
            .ToList();
    }

    private void OpenSettings()
    {
        using var dialog = new SettingsForm(
            _settings,
            _latestItems.Select(item => item.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        if (dialog.ShowDialog() != DialogResult.OK || dialog.UpdatedSettings is not { } updatedSettings)
            return;

        try
        {
            SettingsStore.Save(updatedSettings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(
                $"Не удалось сохранить настройки.\n{ex.Message}",
                "Battery Glass",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        _settings = updatedSettings;
        _refreshTimer.Interval = _settings.RefreshIntervalSeconds * 1000;
        _panel.ApplySettings(_settings);
        _connectionBanner.ApplySettings(_settings);
        _equalizerCaptureFaulted = false;
        _ = RefreshMediaPlayerAsync();
        var displayedItems = GetDisplayedItems();
        _panel.UpdateRows(displayedItems);
        _trayIcon.Text = BuildToolTip(displayedItems
            .Select(item => $"{GetDeviceIcon(item.Name)} {ShortenName(item.Name)} {item.Charge}")
            .ToList());

        try
        {
            StartupRegistration.SetEnabled(_settings.RunAtStartup);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            MessageBox.Show(
                $"Остальные настройки сохранены, но не удалось изменить автозапуск Windows.\n{ex.Message}",
                "Battery Glass",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private static AppSettings LoadSettings()
    {
        try
        {
            return SettingsStore.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            MessageBox.Show(
                $"Не удалось прочитать файл настроек. Будут использованы стандартные параметры.\n{ex.Message}",
                "Battery Glass",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return new AppSettings();
        }
    }

    private void OnAirPodsAdvertisementReceived(
        BluetoothLEAdvertisementWatcher sender,
        BluetoothLEAdvertisementReceivedEventArgs args)
    {
        foreach (var manufacturerData in args.Advertisement.ManufacturerData)
        {
            if (manufacturerData.CompanyId != 0x004C)
                continue;

            using var reader = DataReader.FromBuffer(manufacturerData.Data);
            var data = new byte[checked((int)reader.UnconsumedBufferLength)];
            reader.ReadBytes(data);
            if (!TryParseAirPodsAdvertisement(data, out var reading) || reading is null)
                continue;

            var previous = Volatile.Read(ref _airPodsReading);
            if (previous is not null &&
                previous.ModelName == reading.ModelName &&
                DateTimeOffset.UtcNow - previous.LastReceivedUtc <= TimeSpan.FromMinutes(1))
            {
                reading = reading.MergeMissingValues(previous);
            }
            Interlocked.Exchange(ref _airPodsReading, reading);
            var now = Environment.TickCount64;
            if (now - Interlocked.Read(ref _lastAdvertisementRefreshTick) >= 1000)
            {
                Interlocked.Exchange(ref _lastAdvertisementRefreshTick, now);
                Interlocked.Exchange(ref _connectionChangePending, 1);
            }
            return;
        }
    }

    private void OnAirPodsConnectionStatusChanged(BluetoothDevice sender, object args)
    {
        Interlocked.Exchange(ref _connectionChangePending, 1);
    }

    private void OnPairedAirPodsDeviceAdded(DeviceWatcher sender, DeviceInformation args)
    {
        if (IsAirPods(args.Name))
            Interlocked.Exchange(ref _connectionChangePending, 1);
    }

    private void OnPairedAirPodsDeviceRemoved(DeviceWatcher sender, DeviceInformationUpdate args)
    {
        Interlocked.Exchange(ref _connectionChangePending, 1);
    }

    private static bool TryParseAirPodsAdvertisement(byte[] data, out AirPodsBatteryReading? reading)
    {
        reading = null;
        if (data.Length != 27 || data[0] != 0x07 || data[1] != 0x19)
            return false;

        var modelId = (ushort)(data[3] | data[4] << 8);
        var modelName = modelId switch
        {
            0x2002 => "AirPods",
            0x200F => "AirPods 2",
            0x2013 => "AirPods 3",
            0x2019 => "AirPods 4",
            0x201B => "AirPods 4",
            0x200E => "AirPods Pro",
            0x2014 or 0x2024 => "AirPods Pro 2",
            0x2027 => "AirPods Pro 3",
            0x200A or 0x201F or 0x202D => "AirPods Max",
            _ => null
        };
        if (modelName is null)
            return false;

        var isLeftBroadcaster = (data[5] & 0x20) != 0;
        var current = data[6] & 0x0F;
        var other = data[6] >> 4;
        var left = ReadAirPodsPercent(isLeftBroadcaster ? current : other);
        var right = ReadAirPodsPercent(isLeftBroadcaster ? other : current);
        var caseLevel = ReadAirPodsPercent(data[7] & 0x0F);
        reading = new AirPodsBatteryReading(
            modelName,
            left,
            right,
            caseLevel,
            DateTimeOffset.UtcNow);
        return true;
    }

    private static int? ReadAirPodsPercent(int value) =>
        value <= 10 ? value * 10 : null;

    private static string BuildToolTip(IReadOnlyList<string> entries)
    {
        if (entries.Count == 0)
            return "Battery Glass: заряд недоступен";

        var visible = new List<string>();
        for (var index = 0; index < entries.Count; index++)
        {
            visible.Add(entries[index]);
            var text = $"Заряд: {string.Join(" · ", visible)}";
            if (index < entries.Count - 1)
                text += $" · +{entries.Count - index - 1}";

            if (text.Length <= ToolTipMaxLength)
                continue;

            visible.RemoveAt(visible.Count - 1);
            var remaining = entries.Count - index;
            while (visible.Count > 0)
            {
                text = $"Заряд: {string.Join(" · ", visible)} · +{remaining}";
                if (text.Length <= ToolTipMaxLength)
                    return text;
                remaining++;
                visible.RemoveAt(visible.Count - 1);
            }

            return FitToolTip($"Заряд: {entries[index]} · +{entries.Count - index - 1}");
        }

        return FitToolTip($"Заряд: {string.Join(" · ", visible)}");
    }

    private static string FormatPercent(int? percent) =>
        percent.HasValue ? $"{percent.Value}%" : "—";

    private static string ShortenName(string name)
    {
        const int maxLength = 16;
        var cleanName = string.IsNullOrWhiteSpace(name) ? "Устройство" : name.Trim();
        return cleanName.Length <= maxLength
            ? cleanName
            : TruncateTextElements(cleanName, maxLength);
    }

    private static string GetDeviceIcon(string name)
    {
        if (IsHeadphone(name))
            return "🎧";
        if (ContainsAny(name, "keyboard", "клав"))
            return "⌨";
        if (ContainsAny(name, "mouse", "мыш"))
            return "🖱";
        return "🔋";
    }

    private static bool IsHeadphone(string name) =>
        ContainsAny(name, "airpod", "headphone", "headset", "earbud", "науш", "гарнитур");

    private static bool IsAirPods(string name) =>
        name.Contains("airpod", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsAny(string value, params string[] terms) =>
        terms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    private void ShowPanel()
    {
        _panel.ShowNearTray();
    }

    private void ShowReadError(string message)
    {
        _trayIcon.Text = FitToolTip(message);
        _panel.ShowReadError(message);
    }

    private void UpdateTrayIcon(int? percent)
    {
        if (_iconInitialized && _lastIconPercent == percent)
            return;

        var updatedIcon = CreateTrayIcon(percent);
        var previousIcon = _trayIconImage;
        _trayIconImage = updatedIcon;
        _trayIcon.Icon = updatedIcon;
        previousIcon.Dispose();
        _lastIconPercent = percent;
        _iconInitialized = true;
    }

    private static Icon CreateTrayIcon(int? percent)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);

            using var body = CreateRoundedRectangle(new Rectangle(4, 8, 23, 17), 4);
            using var bodyFill = new SolidBrush(Color.FromArgb(39, 45, 54));
            using var outline = new Pen(Color.FromArgb(194, 203, 212), 2);
            using var terminal = new SolidBrush(Color.FromArgb(194, 203, 212));

            graphics.FillPath(bodyFill, body);
            graphics.DrawPath(outline, body);
            graphics.FillRectangle(terminal, 27, 13, 3, 7);

            var fillWidth = percent.HasValue
                    ? percent.Value == 0 ? 0 : Math.Clamp((int)Math.Round(15 * percent.Value / 100d), 2, 15)
                    : 9;
            if (fillWidth > 0)
            {
                var fillColor = percent switch
                {
                    <= 20 => Color.FromArgb(190, 133, 132),
                    <= 50 => Color.FromArgb(190, 169, 125),
                    _ => Color.FromArgb(137, 177, 164)
                };
                using var chargeFill = new SolidBrush(fillColor);
                using var chargeShape = CreateRoundedRectangle(new Rectangle(8, 12, fillWidth, 9), 2);
                graphics.FillPath(chargeFill, chargeShape);
            }
        }

        var iconHandle = bitmap.GetHicon();
        try
        {
            using var icon = Icon.FromHandle(iconHandle);
            return (Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(iconHandle);
        }
    }

    private static GraphicsPath CreateRoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, radius, radius, 180, 90);
        path.AddArc(bounds.Right - radius, bounds.Top, radius, radius, 270, 90);
        path.AddArc(bounds.Right - radius, bounds.Bottom - radius, radius, radius, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - radius, radius, radius, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static string FitToolTip(string text) =>
        text.Length <= ToolTipMaxLength ? text : TruncateTextElements(text, ToolTipMaxLength);

    private static string TruncateTextElements(string text, int maxLength)
    {
        var result = new StringBuilder(maxLength);
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (result.Length + element.Length > maxLength - 1)
                break;
            result.Append(element);
        }

        return $"{result}…";
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    protected override void ExitThreadCore()
    {
        _isExiting = true;
        _refreshTimer.Stop();
        _refreshTimer.Dispose();
        _connectionChangeTimer.Stop();
        _connectionChangeTimer.Dispose();
        _mediaRefreshTimer.Stop();
        _mediaRefreshTimer.Dispose();
        StopAudioEqualizer();
        _equalizerRefreshTimer.Dispose();
        _connectionBanner.MediaCommandRequested -= OnMediaCommandRequested;
        _airPodsWatcher.Received -= OnAirPodsAdvertisementReceived;
        if (_airPodsWatcher.Status == BluetoothLEAdvertisementWatcherStatus.Started)
            _airPodsWatcher.Stop();
        _pairedAirPodsWatcher.Added -= OnPairedAirPodsDeviceAdded;
        _pairedAirPodsWatcher.Removed -= OnPairedAirPodsDeviceRemoved;
        if (_pairedAirPodsWatcher.Status == DeviceWatcherStatus.Started)
            _pairedAirPodsWatcher.Stop();
        foreach (var observed in _observedAirPods.Values)
        {
            observed.Device.ConnectionStatusChanged -= OnAirPodsConnectionStatusChanged;
            observed.Device.Dispose();
        }
        _observedAirPods.Clear();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayIconImage.Dispose();
        _panel.Dispose();
        _connectionBanner.Dispose();
        base.ExitThreadCore();
    }

    private sealed record PairedHeadphone(string Id, string Name, bool Connected);

    private sealed class ObservedAirPods(string id, string name, BluetoothDevice device)
    {
        public string Id { get; } = id;
        public string Name { get; set; } = name;
        public BluetoothDevice Device { get; } = device;
    }

    private sealed record AirPodsBatteryReading(
        string ModelName,
        int? LeftPercent,
        int? RightPercent,
        int? CasePercent,
        DateTimeOffset LastReceivedUtc)
    {
        public int? MinimumPodPercent =>
            LeftPercent.HasValue && RightPercent.HasValue
                ? Math.Min(LeftPercent.Value, RightPercent.Value)
                : LeftPercent ?? RightPercent;

        public AirPodsBatteryReading MergeMissingValues(AirPodsBatteryReading previous) =>
            this with
            {
                LeftPercent = LeftPercent ?? previous.LeftPercent,
                RightPercent = RightPercent ?? previous.RightPercent,
                CasePercent = CasePercent ?? previous.CasePercent
            };

        public string ToPanelCharge()
        {
            return $"L {Format(LeftPercent)} · R {Format(RightPercent)}";
        }

        public string ToPanelStatus() => $"Подключены · Кейс {Format(CasePercent)}";

        public string ToBannerDetails() =>
            $"{ToPanelCharge()} · Кейс {Format(CasePercent)}";

        private static string Format(int? percent) => percent.HasValue ? $"{percent.Value}%" : "—";
    }
}
