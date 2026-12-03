using System.IO;
using System.Text.Json;
using ConversorFilmes.Models;

namespace ConversorFilmes.Services;

public static class SettingsService
{
    private static readonly string SettingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ConversorFilmes");

    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static ConversionOptions Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<ConversionOptions>(json, JsonOptions);
                if (loaded is not null)
                {
                    if (loaded.SettingsVersion < ConversionOptions.CurrentSettingsVersion)
                    {
                        // Migrate v1 settings to v2 defaults (FastRemux + MKV + GpuAuto)
                        loaded.Profile = QualityProfile.FastRemux;
                        loaded.OutputFormat = OutputContainerFormat.Mkv;
                        loaded.VideoMode = VideoProcessingMode.CopyVideo;
                        loaded.AudioMode = AudioProcessingMode.CopyAudio;
                        loaded.EncoderPreference = HardwareEncoderPreference.GpuAuto;
                        loaded.ForceReencodeOnCutCredits = false;
                        loaded.SettingsVersion = ConversionOptions.CurrentSettingsVersion;
                        Save(loaded);
                    }
                    return loaded;
                }
            }
        }
        catch
        {
            // Fallback to defaults if config file is corrupt
        }

        return new ConversionOptions();
    }

    public static void Save(ConversionOptions options)
    {
        try
        {
            options.SettingsVersion = ConversionOptions.CurrentSettingsVersion;
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(options, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore persistence failures
        }
    }
}
