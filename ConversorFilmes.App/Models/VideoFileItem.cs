using System.Collections.ObjectModel;
using System.IO;
using ConversorFilmes.ViewModels;

namespace ConversorFilmes.Models;

public enum VideoConversionStatus
{
    Pending,
    Analyzing,
    Ready,
    Skipped,
    Converting,
    Completed,
    Error,
    Cancelled
}

public sealed class VideoFileItem : ViewModelBase
{
    private bool _isSelected = true;
    private VideoConversionStatus _status = VideoConversionStatus.Pending;
    private string _statusMessage = "Aguardando análise";
    private double _progressPercent;
    private string _speedText = string.Empty;
    private string _etaText = string.Empty;
    private TimeSpan? _duration;
    private bool _isProbed;
    private bool _hasCustomTrackSelection;
    private string _outputPath = string.Empty;

    public string SourcePath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(SourcePath);
    public string RelativeDisplay { get; init; } = string.Empty;
    public long FileSizeBytes { get; init; }

    public ObservableCollection<MediaStreamInfo> Streams { get; } = new();

    public string FileSizeDisplay
    {
        get
        {
            double size = FileSizeBytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1)
            {
                size /= 1024;
                unit++;
            }
            return $"{size:0.##} {units[unit]}";
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string OutputPath
    {
        get => _outputPath;
        set => SetProperty(ref _outputPath, value);
    }

    public VideoConversionStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(StatusColorHex));
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set
        {
            if (SetProperty(ref _progressPercent, Math.Clamp(value, 0, 100)))
            {
                OnPropertyChanged(nameof(ProgressDisplay));
            }
        }
    }

    public string SpeedText
    {
        get => _speedText;
        set
        {
            if (SetProperty(ref _speedText, value))
                OnPropertyChanged(nameof(ProgressDisplay));
        }
    }

    public string EtaText
    {
        get => _etaText;
        set
        {
            if (SetProperty(ref _etaText, value))
                OnPropertyChanged(nameof(ProgressDisplay));
        }
    }

    public TimeSpan? Duration
    {
        get => _duration;
        set
        {
            if (SetProperty(ref _duration, value))
                OnPropertyChanged(nameof(DurationDisplay));
        }
    }

    public bool IsProbed
    {
        get => _isProbed;
        set
        {
            if (SetProperty(ref _isProbed, value))
                OnPropertyChanged(nameof(TracksSummary));
        }
    }

    public bool HasCustomTrackSelection
    {
        get => _hasCustomTrackSelection;
        set
        {
            if (SetProperty(ref _hasCustomTrackSelection, value))
                OnPropertyChanged(nameof(TracksSummary));
        }
    }

    public string DurationDisplay => Duration.HasValue
        ? Duration.Value.TotalHours >= 1
            ? Duration.Value.ToString(@"hh\:mm\:ss")
            : Duration.Value.ToString(@"mm\:ss")
        : "--:--";

    public string VideoCodecDisplay
    {
        get
        {
            var video = Streams.FirstOrDefault(s => s.IsVideo);
            if (video is null || string.IsNullOrWhiteSpace(video.CodecName))
                return string.Empty;
            return video.CodecName.ToUpperInvariant();
        }
    }

    public string TracksSummary
    {
        get
        {
            if (!IsProbed)
                return "Não analisado";

            var audios = Streams.Where(s => s.IsAudio && s.IsSelected).ToList();
            var subs = Streams.Where(s => s.IsSubtitle && s.IsSelected).ToList();
            var totalAudios = Streams.Count(s => s.IsAudio);
            var totalSubs = Streams.Count(s => s.IsSubtitle);

            var audioLangs = audios.Select(a => a.LanguageDisplay).Distinct().Take(3);
            var subLangs = subs.Select(s => s.LanguageDisplay).Distinct().Take(3);

            var audioText = audios.Count > 0
                ? $"🔊 {audios.Count}/{totalAudios} ({string.Join(", ", audioLangs)})"
                : $"🔊 0/{totalAudios}";

            var subText = subs.Count > 0
                ? $"💬 {subs.Count}/{totalSubs} ({string.Join(", ", subLangs)})"
                : $"💬 0/{totalSubs}";

            var suffix = HasCustomTrackSelection ? " · Manual" : string.Empty;
            return $"{audioText}  {subText}{suffix}";
        }
    }

    public string ProgressDisplay
    {
        get
        {
            if (Status == VideoConversionStatus.Converting)
            {
                var extra = string.Empty;
                if (!string.IsNullOrWhiteSpace(SpeedText))
                    extra += $" · {SpeedText}";
                if (!string.IsNullOrWhiteSpace(EtaText))
                    extra += $" · ETA {EtaText}";
                return $"{ProgressPercent:0.0}%{extra}";
            }

            if (Status == VideoConversionStatus.Completed)
                return "100%";

            return StatusMessage;
        }
    }

    public string StatusBadgeText => Status switch
    {
        VideoConversionStatus.Pending => "Pendente",
        VideoConversionStatus.Analyzing => "Analisando...",
        VideoConversionStatus.Ready => "Pronto",
        VideoConversionStatus.Skipped => "Pulado",
        VideoConversionStatus.Converting => "Convertendo",
        VideoConversionStatus.Completed => "Concluído",
        VideoConversionStatus.Error => "Erro",
        VideoConversionStatus.Cancelled => "Cancelado",
        _ => Status.ToString()
    };

    public string StatusColorHex => Status switch
    {
        VideoConversionStatus.Pending => "#64748B",
        VideoConversionStatus.Analyzing => "#38BDF8",
        VideoConversionStatus.Ready => "#3B82F6",
        VideoConversionStatus.Skipped => "#F59E0B",
        VideoConversionStatus.Converting => "#8B5CF6",
        VideoConversionStatus.Completed => "#10B981",
        VideoConversionStatus.Error => "#EF4444",
        VideoConversionStatus.Cancelled => "#94A3B8",
        _ => "#64748B"
    };

    public void RefreshTracksSummary()
    {
        OnPropertyChanged(nameof(TracksSummary));
        OnPropertyChanged(nameof(VideoCodecDisplay));
    }
}
