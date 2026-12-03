namespace ConversorFilmes.Models;

public enum OutputFolderMode
{
    SubfolderConvertidos,
    SameAsSource,
    CustomFolder
}

public enum OutputContainerFormat
{
    Mkv,
    Mp4
}

public enum QualityProfile
{
    FastRemux,
    SmartTvSamsung,
    HighQuality,
    FastCompact,
    Custom
}

public enum VideoProcessingMode
{
    CopyVideo,
    ReencodeH264
}

public enum AudioProcessingMode
{
    CopyAudio,
    EncodeAac
}

public enum HardwareEncoderPreference
{
    Cpu,
    GpuAuto,
    NvidiaNvenc,
    AmdAmf,
    IntelQsv
}

public sealed class ConversionOptions
{
    public const int CurrentSettingsVersion = 2;

    public int SettingsVersion { get; set; } = CurrentSettingsVersion;

    public string SourceFolder { get; set; } = string.Empty;
    public bool IncludeSubfolders { get; set; } = false;

    public OutputFolderMode OutputMode { get; set; } = OutputFolderMode.SubfolderConvertidos;
    public string CustomOutputFolder { get; set; } = string.Empty;
    public OutputContainerFormat OutputFormat { get; set; } = OutputContainerFormat.Mkv;
    public bool SkipExisting { get; set; } = true;

    // Idiomas
    public bool KeepPortuguese { get; set; } = true;
    public bool KeepEnglish { get; set; } = true;
    public bool KeepSpanish { get; set; } = false;
    public bool KeepAllLanguages { get; set; } = false;
    public string ExtraLanguages { get; set; } = string.Empty;
    public bool IncludeSubtitles { get; set; } = true;
    public bool SkipIncompatibleBitmapSubtitles { get; set; } = true;

    // Vídeo, Áudio e Aceleração
    public QualityProfile Profile { get; set; } = QualityProfile.FastRemux;
    public VideoProcessingMode VideoMode { get; set; } = VideoProcessingMode.CopyVideo;
    public AudioProcessingMode AudioMode { get; set; } = AudioProcessingMode.CopyAudio;
    public HardwareEncoderPreference EncoderPreference { get; set; } = HardwareEncoderPreference.GpuAuto;

    public string VideoPreset { get; set; } = "fast";
    public int VideoCrf { get; set; } = 26;
    public string AudioBitrate { get; set; } = "128k";
    public bool ForceStereo { get; set; } = true;

    // Corte de créditos (igual conversor-tira-creditos.py: 180s = 3 minutos)
    public bool CutEndingCredits { get; set; } = false;
    public int CutEndingSeconds { get; set; } = 180;
    public bool ForceReencodeOnCutCredits { get; set; } = false;

    // Pós-conversão
    public bool ShutdownOnComplete { get; set; } = false;

    // Caminho personalizado opcional do FFmpeg
    public string CustomFfmpegDirectory { get; set; } = string.Empty;

    public string OutputExtension => OutputFormat == OutputContainerFormat.Mp4 ? ".mp4" : ".mkv";

    public bool WillReencodeVideo =>
        VideoMode == VideoProcessingMode.ReencodeH264 ||
        (CutEndingCredits && CutEndingSeconds > 0 && ForceReencodeOnCutCredits);

    public HashSet<string> GetAllowedLanguageCodes()
    {
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (KeepPortuguese)
        {
            foreach (var c in new[] { "por", "pt", "ptbr", "pt-br", "pob", "pb", "bra" })
                codes.Add(c);
        }

        if (KeepEnglish)
        {
            foreach (var c in new[] { "eng", "en", "en-us", "en-gb" })
                codes.Add(c);
        }

        if (KeepSpanish)
        {
            foreach (var c in new[] { "spa", "es", "esp" })
                codes.Add(c);
        }

        if (!string.IsNullOrWhiteSpace(ExtraLanguages))
        {
            foreach (var part in ExtraLanguages.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = part.Trim().ToLowerInvariant();
                if (trimmed.Length > 0)
                    codes.Add(trimmed);
            }
        }

        return codes;
    }

    public ConversionOptions Clone() => (ConversionOptions)MemberwiseClone();
}
