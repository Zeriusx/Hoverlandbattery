using System.Reflection;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace BatteryGlass;

internal enum PanelTheme
{
    Dark,
    Light
}

internal enum PanelScale
{
    Compact,
    Standard,
    Large
}

internal sealed record AppSettings
{
    public PanelTheme Theme { get; init; } = PanelTheme.Dark;
    public string AccentColor { get; init; } = "#89B1A4";
    public PanelScale PanelScale { get; init; } = PanelScale.Standard;
    public int RefreshIntervalSeconds { get; init; } = 15;
    public List<string> HiddenDevices { get; init; } = [];
    public List<string> DeviceOrder { get; init; } = [];
    public bool RunAtStartup { get; init; }
    public bool ShowConnectionAnimation { get; init; } = true;
    public bool ShowMusicPlayer { get; init; } = true;
    public bool ShowMusicEqualizer { get; init; } = true;
    public bool AutoCollapseMusicPlayer { get; init; } = true;
    public bool HideMusicPlayerUntilHover { get; init; } = true;
}

internal static class SettingsStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BatteryGlass",
        "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
            return new AppSettings();

        using var stream = File.OpenRead(SettingsPath);
        var settings = JsonSerializer.Deserialize<AppSettings>(stream, JsonOptions)
            ?? throw new InvalidDataException("Файл настроек пуст.");
        Validate(settings);
        return settings;
    }

    public static void Save(AppSettings settings)
    {
        Validate(settings);
        var directory = Path.GetDirectoryName(SettingsPath)
            ?? throw new InvalidOperationException("Не удалось определить папку настроек.");
        Directory.CreateDirectory(directory);

        var temporaryPath = $"{SettingsPath}.tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temporaryPath, SettingsPath, true);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private static void Validate(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.Theme) ||
            !Enum.IsDefined(settings.PanelScale) ||
            settings.RefreshIntervalSeconds is not (5 or 15 or 30 or 60))
        {
            throw new InvalidDataException("В файле настроек указано неподдерживаемое значение.");
        }

        try
        {
            _ = ColorTranslator.FromHtml(settings.AccentColor);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("В настройках указан некорректный акцентный цвет.", ex);
        }
    }
}

internal static class StartupRegistration
{
    private const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BatteryGlass";

    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath, writable: true)
            ?? throw new InvalidOperationException("Не удалось открыть раздел автозапуска Windows.");

        if (!enabled)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Не удалось определить путь к программе.");
        var command = Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? $"\"{processPath}\" \"{Assembly.GetEntryAssembly()?.Location ?? throw new InvalidOperationException("Не удалось определить сборку приложения.")}\""
            : $"\"{processPath}\"";
        key.SetValue(ValueName, command);
    }
}
