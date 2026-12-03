using ConversorFilmes.ViewModels;

namespace ConversorFilmes.Models;

public sealed class MediaStreamInfo : ViewModelBase
{
    private static readonly HashSet<string> TextSubtitleCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "subrip", "srt", "ass", "ssa", "webvtt", "mov_text", "text", "tx3g", "ttml"
    };

    private bool _isSelected;

    public int Index { get; init; }
    public string CodecType { get; init; } = string.Empty; // video, audio, subtitle
    public string CodecName { get; init; } = string.Empty;
    public string Language { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public int? Channels { get; init; }
    public bool IsDefault { get; init; }
    public bool IsForced { get; init; }

    public bool IsVideo => CodecType.Equals("video", StringComparison.OrdinalIgnoreCase);
    public bool IsAudio => CodecType.Equals("audio", StringComparison.OrdinalIgnoreCase);
    public bool IsSubtitle => CodecType.Equals("subtitle", StringComparison.OrdinalIgnoreCase);

    public bool IsMp4CompatibleSubtitle =>
        !IsSubtitle || string.IsNullOrEmpty(CodecName) || TextSubtitleCodecs.Contains(CodecName);

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string TypeLabel => CodecType.ToLowerInvariant() switch
    {
        "video" => "Vídeo",
        "audio" => "Áudio",
        "subtitle" => "Legenda",
        _ => CodecType
    };

    public string LanguageDisplay => string.IsNullOrWhiteSpace(Language) ? "indefinido" : Language.ToUpperInvariant();

    public string DetailsDisplay
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(CodecName))
                parts.Add(CodecName.ToUpperInvariant());
            if (IsAudio && Channels.HasValue && Channels.Value > 0)
                parts.Add(Channels.Value == 2 ? "Estéreo (2.0)" : Channels.Value == 6 ? "5.1" : $"{Channels.Value} ch");
            if (!string.IsNullOrWhiteSpace(Title))
                parts.Add(Title);
            if (IsForced)
                parts.Add("Forçada");
            if (IsDefault)
                parts.Add("Padrão");
            if (IsSubtitle && !IsMp4CompatibleSubtitle)
                parts.Add("Bitmap (incompatível com MP4 mov_text)");

            return string.Join(" · ", parts);
        }
    }
}
