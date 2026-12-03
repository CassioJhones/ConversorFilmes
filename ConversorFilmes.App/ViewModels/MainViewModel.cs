using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using ConversorFilmes.Models;
using ConversorFilmes.Services;

namespace ConversorFilmes.ViewModels;

public sealed class EncoderChoiceItem
{
    public HardwareEncoderPreference Preference { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public bool IsAvailable { get; init; }

    public override string ToString() => DisplayName;
}

public sealed class MainViewModel : ViewModelBase
{
    private readonly FfprobeService _ffprobeService = new();
    private readonly FfmpegConverterService _converterService = new();
    private readonly HardwareCapabilitiesService _hardwareService = new();
    private readonly ConversionOptions _options;
    private readonly StringBuilder _logBuilder = new();

    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _convertCts;
    private CancellationTokenSource? _hardwareCts;

    private FfmpegLocation _ffmpegLocation = new(null, null, "Verificando FFmpeg...");
    private HardwareCapabilities _hardwareCapabilities = HardwareCapabilities.CpuOnly;
    private bool _isDetectingHardware;
    private bool _isBusyScanning;
    private bool _isConverting;
    private double _overallProgress;
    private string _overallStatusText = "Selecione uma pasta com arquivos .mkv ou arraste vídeos para a lista.";
    private string _logText = string.Empty;
    private bool _isApplyingProfile;
    private VideoFileItem? _selectedVideo;

    public event Action? RequestShutdownCountdown;
    public event Action<VideoFileItem>? RequestEditTracks;
    public event Action? RequestBrowseSourceFolder;
    public event Action? RequestBrowseCustomOutputFolder;
    public event Action? RequestBrowseFfmpegFolder;
    public event Action? RequestAddFiles;

    public MainViewModel()
    {
        _options = SettingsService.Load();

        Presets = new[] { "ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow" };
        AudioBitrates = new[] { "96k", "128k", "160k", "192k", "256k", "320k" };

        BrowseSourceFolderCommand = new RelayCommand(() => RequestBrowseSourceFolder?.Invoke(), () => !IsConverting);
        BrowseCustomOutputFolderCommand = new RelayCommand(() => RequestBrowseCustomOutputFolder?.Invoke(), () => !IsConverting);
        BrowseFfmpegFolderCommand = new RelayCommand(() => RequestBrowseFfmpegFolder?.Invoke(), () => !IsConverting);
        AddFilesCommand = new RelayCommand(() => RequestAddFiles?.Invoke(), () => !IsConverting);
        ScanFolderCommand = new AsyncRelayCommand(ScanSourceFolderAsync, () => !IsConverting && !string.IsNullOrWhiteSpace(SourceFolder));
        StartConversionCommand = new AsyncRelayCommand(StartConversionAsync, CanStartConversion);
        CancelConversionCommand = new RelayCommand(CancelConversion, () => IsConverting);
        SelectAllCommand = new RelayCommand(() => SetSelectionAll(true), () => !IsConverting && Videos.Count > 0);
        SelectNoneCommand = new RelayCommand(() => SetSelectionAll(false), () => !IsConverting && Videos.Count > 0);
        ClearListCommand = new RelayCommand(ClearList, () => !IsConverting && Videos.Count > 0);
        OpenOutputFolderCommand = new RelayCommand(OpenOutputFolder, CanOpenOutputFolder);
        EditTracksCommand = new RelayCommand(p =>
        {
            if (p is VideoFileItem item && !IsConverting)
                RequestEditTracks?.Invoke(item);
        });
        ClearLogCommand = new RelayCommand(ClearLog);
        CopyLogCommand = new RelayCommand(() =>
        {
            try { Clipboard.SetText(LogText); } catch { }
        });

        RebuildEncoderChoices();
        RefreshFfmpegLocation();
        AppendLog("Conversor de Filmes iniciado.");
        AppendLog(_ffmpegLocation.IsAvailable
            ? $"✅ {_ffmpegLocation.StatusDescription}"
            : $"⚠️ {_ffmpegLocation.StatusDescription}");
    }

    public ObservableCollection<VideoFileItem> Videos { get; } = new();
    public ObservableCollection<EncoderChoiceItem> EncoderChoices { get; } = new();

    public string[] Presets { get; }
    public string[] AudioBitrates { get; }

    public RelayCommand BrowseSourceFolderCommand { get; }
    public RelayCommand BrowseCustomOutputFolderCommand { get; }
    public RelayCommand BrowseFfmpegFolderCommand { get; }
    public RelayCommand AddFilesCommand { get; }
    public AsyncRelayCommand ScanFolderCommand { get; }
    public AsyncRelayCommand StartConversionCommand { get; }
    public RelayCommand CancelConversionCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public RelayCommand ClearListCommand { get; }
    public RelayCommand OpenOutputFolderCommand { get; }
    public RelayCommand EditTracksCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand CopyLogCommand { get; }

    public FfmpegLocation FfmpegLocation
    {
        get => _ffmpegLocation;
        private set
        {
            if (SetProperty(ref _ffmpegLocation, value))
            {
                OnPropertyChanged(nameof(IsFfmpegAvailable));
                OnPropertyChanged(nameof(FfmpegStatusText));
                OnPropertyChanged(nameof(FfmpegStatusColor));
                RaiseCommandStates();
            }
        }
    }

    public HardwareCapabilities HardwareCapabilities
    {
        get => _hardwareCapabilities;
        private set
        {
            if (SetProperty(ref _hardwareCapabilities, value))
            {
                RebuildEncoderChoices();
                OnPropertyChanged(nameof(HardwareStatusText));
                OnPropertyChanged(nameof(HardwareStatusColor));
                OnPropertyChanged(nameof(ModeBannerText));
                OnPropertyChanged(nameof(SelectedEncoderChoice));
            }
        }
    }

    public bool IsDetectingHardware
    {
        get => _isDetectingHardware;
        private set
        {
            if (SetProperty(ref _isDetectingHardware, value))
            {
                OnPropertyChanged(nameof(HardwareStatusText));
                OnPropertyChanged(nameof(HardwareStatusColor));
            }
        }
    }

    public bool IsFfmpegAvailable => _ffmpegLocation.IsAvailable;
    public string FfmpegStatusText => _ffmpegLocation.StatusDescription;
    public string FfmpegStatusColor => _ffmpegLocation.IsAvailable ? "#10B981" : "#EF4444";

    public string HardwareStatusText =>
        !_ffmpegLocation.IsAvailable ? "GPU: aguardando FFmpeg" :
        _isDetectingHardware ? "Verificando GPU/CPU..." :
        _hardwareCapabilities.SummaryText;

    public string HardwareStatusColor =>
        !_ffmpegLocation.IsAvailable ? "#64748B" :
        _isDetectingHardware ? "#38BDF8" :
        _hardwareCapabilities.HasAnyGpu ? "#10B981" : "#F59E0B";

    public string HeaderModeBadgeText => WillReencodeVideo
        ? $"🎞️ Re-render → {_options.OutputExtension.TrimStart('.').ToUpperInvariant()}"
        : $"⚡ Remux → {_options.OutputExtension.TrimStart('.').ToUpperInvariant()}";

    public string HeaderModeBadgeColor => WillReencodeVideo ? "#D97706" : "#0284C7";

    public string SourceFolder
    {
        get => _options.SourceFolder;
        set
        {
            if (_options.SourceFolder == value) return;
            _options.SourceFolder = value;
            OnPropertyChanged();
            SaveSettings();
            RaiseCommandStates();
        }
    }

    public bool IncludeSubfolders
    {
        get => _options.IncludeSubfolders;
        set
        {
            if (_options.IncludeSubfolders == value) return;
            _options.IncludeSubfolders = value;
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public int OutputFormatIndex
    {
        get => (int)_options.OutputFormat;
        set
        {
            var fmt = (OutputContainerFormat)Math.Clamp(value, 0, 1);
            if (_options.OutputFormat == fmt) return;
            _options.OutputFormat = fmt;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMp4Output));
            OnPropertyChanged(nameof(CanConfigureBitmapSubtitleSkip));
            OnPropertyChanged(nameof(HeaderModeBadgeText));
            SaveSettings();
            ReapplyDefaultTrackSelection();
            RefreshOutputPathsAndExistingStatus();
        }
    }

    public bool IsMp4Output => _options.OutputFormat == OutputContainerFormat.Mp4;

    public int OutputModeIndex
    {
        get => (int)_options.OutputMode;
        set
        {
            var mode = (OutputFolderMode)Math.Clamp(value, 0, 2);
            if (_options.OutputMode == mode) return;
            _options.OutputMode = mode;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCustomOutputMode));
            SaveSettings();
            RefreshOutputPathsAndExistingStatus();
            RaiseCommandStates();
        }
    }

    public bool IsCustomOutputMode => _options.OutputMode == OutputFolderMode.CustomFolder;

    public string CustomOutputFolder
    {
        get => _options.CustomOutputFolder;
        set
        {
            if (_options.CustomOutputFolder == value) return;
            _options.CustomOutputFolder = value;
            OnPropertyChanged();
            SaveSettings();
            RefreshOutputPathsAndExistingStatus();
            RaiseCommandStates();
        }
    }

    public bool SkipExisting
    {
        get => _options.SkipExisting;
        set
        {
            if (_options.SkipExisting == value) return;
            _options.SkipExisting = value;
            OnPropertyChanged();
            SaveSettings();
            RefreshOutputPathsAndExistingStatus();
        }
    }

    public bool KeepPortuguese
    {
        get => _options.KeepPortuguese;
        set
        {
            if (_options.KeepPortuguese == value) return;
            _options.KeepPortuguese = value;
            OnPropertyChanged();
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool KeepEnglish
    {
        get => _options.KeepEnglish;
        set
        {
            if (_options.KeepEnglish == value) return;
            _options.KeepEnglish = value;
            OnPropertyChanged();
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool KeepSpanish
    {
        get => _options.KeepSpanish;
        set
        {
            if (_options.KeepSpanish == value) return;
            _options.KeepSpanish = value;
            OnPropertyChanged();
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool KeepAllLanguages
    {
        get => _options.KeepAllLanguages;
        set
        {
            if (_options.KeepAllLanguages == value) return;
            _options.KeepAllLanguages = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSelectIndividualLanguages));
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool CanSelectIndividualLanguages => !_options.KeepAllLanguages;

    public string ExtraLanguages
    {
        get => _options.ExtraLanguages;
        set
        {
            if (_options.ExtraLanguages == value) return;
            _options.ExtraLanguages = value;
            OnPropertyChanged();
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool IncludeSubtitles
    {
        get => _options.IncludeSubtitles;
        set
        {
            if (_options.IncludeSubtitles == value) return;
            _options.IncludeSubtitles = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanConfigureBitmapSubtitleSkip));
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public bool CanConfigureBitmapSubtitleSkip => _options.IncludeSubtitles && _options.OutputFormat == OutputContainerFormat.Mp4;

    public bool SkipIncompatibleBitmapSubtitles
    {
        get => _options.SkipIncompatibleBitmapSubtitles;
        set
        {
            if (_options.SkipIncompatibleBitmapSubtitles == value) return;
            _options.SkipIncompatibleBitmapSubtitles = value;
            OnPropertyChanged();
            SaveSettings();
            ReapplyDefaultTrackSelection();
        }
    }

    public int ProfileIndex
    {
        get => (int)_options.Profile;
        set
        {
            var profile = (QualityProfile)Math.Clamp(value, 0, 4);
            if (_options.Profile == profile) return;
            _options.Profile = profile;
            OnPropertyChanged();
            ApplyProfile(profile);
            SaveSettings();
        }
    }

    public int VideoModeIndex
    {
        get => (int)_options.VideoMode;
        set
        {
            var mode = (VideoProcessingMode)Math.Clamp(value, 0, 1);
            if (_options.VideoMode == mode) return;
            _options.VideoMode = mode;
            OnPropertyChanged();
            NotifyVideoModeDependents();
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public int AudioModeIndex
    {
        get => (int)_options.AudioMode;
        set
        {
            var mode = (AudioProcessingMode)Math.Clamp(value, 0, 1);
            if (_options.AudioMode == mode) return;
            _options.AudioMode = mode;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEncodingAudio));
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public bool WillReencodeVideo => _options.WillReencodeVideo;
    public bool IsEncodingAudio => _options.AudioMode == AudioProcessingMode.EncodeAac;

    public string ModeBannerText
    {
        get
        {
            if (!WillReencodeVideo)
                return "⚡ Cópia direta de vídeo (-c:v copy): sem perda de qualidade, termina em segundos/minutos.";

            var resolved = _hardwareCapabilities.ResolveVideoEncoder(_options.EncoderPreference);
            var label = resolved switch
            {
                "h264_nvenc" => "GPU NVIDIA (h264_nvenc)",
                "h264_amf" => "GPU AMD (h264_amf)",
                "h264_qsv" => "GPU Intel (h264_qsv)",
                _ => "CPU (libx264)"
            };
            return $"🎞️ Re-renderização ativa usando {label}.";
        }
    }

    public string ModeBannerColor => WillReencodeVideo ? "#F59E0B" : "#38BDF8";

    public EncoderChoiceItem? SelectedEncoderChoice
    {
        get => EncoderChoices.FirstOrDefault(c => c.Preference == _options.EncoderPreference)
               ?? EncoderChoices.FirstOrDefault();
        set
        {
            if (value is null || _options.EncoderPreference == value.Preference)
                return;

            _options.EncoderPreference = value.Preference;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ModeBannerText));
            SaveSettings();
        }
    }

    public string VideoPreset
    {
        get => _options.VideoPreset;
        set
        {
            if (_options.VideoPreset == value) return;
            _options.VideoPreset = value;
            OnPropertyChanged();
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public int VideoCrf
    {
        get => _options.VideoCrf;
        set
        {
            var clamped = Math.Clamp(value, 16, 34);
            if (_options.VideoCrf == clamped) return;
            _options.VideoCrf = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VideoCrfLabel));
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public string VideoCrfLabel => $"CRF/QP {_options.VideoCrf} ({(_options.VideoCrf <= 21 ? "Alta" : _options.VideoCrf <= 26 ? "Equilibrada" : "Compacta")})";

    public string AudioBitrate
    {
        get => _options.AudioBitrate;
        set
        {
            if (_options.AudioBitrate == value) return;
            _options.AudioBitrate = value;
            OnPropertyChanged();
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public bool ForceStereo
    {
        get => _options.ForceStereo;
        set
        {
            if (_options.ForceStereo == value) return;
            _options.ForceStereo = value;
            OnPropertyChanged();
            MarkCustomProfileIfNeeded();
            SaveSettings();
        }
    }

    public bool CutEndingCredits
    {
        get => _options.CutEndingCredits;
        set
        {
            if (_options.CutEndingCredits == value) return;
            _options.CutEndingCredits = value;
            OnPropertyChanged();
            NotifyVideoModeDependents();
            SaveSettings();
        }
    }

    public int CutEndingSeconds
    {
        get => _options.CutEndingSeconds;
        set
        {
            var clamped = Math.Clamp(value, 0, 3600);
            if (_options.CutEndingSeconds == clamped) return;
            _options.CutEndingSeconds = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CutEndingFormatted));
            NotifyVideoModeDependents();
            SaveSettings();
        }
    }

    public bool ForceReencodeOnCutCredits
    {
        get => _options.ForceReencodeOnCutCredits;
        set
        {
            if (_options.ForceReencodeOnCutCredits == value) return;
            _options.ForceReencodeOnCutCredits = value;
            OnPropertyChanged();
            NotifyVideoModeDependents();
            SaveSettings();
        }
    }

    public string CutEndingFormatted
    {
        get
        {
            var ts = TimeSpan.FromSeconds(_options.CutEndingSeconds);
            return $"{(int)ts.TotalMinutes}m {ts.Seconds:00}s";
        }
    }

    public bool ShutdownOnComplete
    {
        get => _options.ShutdownOnComplete;
        set
        {
            if (_options.ShutdownOnComplete == value) return;
            _options.ShutdownOnComplete = value;
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public bool IsBusyScanning
    {
        get => _isBusyScanning;
        private set
        {
            if (SetProperty(ref _isBusyScanning, value))
                RaiseCommandStates();
        }
    }

    public bool IsConverting
    {
        get => _isConverting;
        private set
        {
            if (SetProperty(ref _isConverting, value))
            {
                OnPropertyChanged(nameof(IsNotConverting));
                RaiseCommandStates();
            }
        }
    }

    public bool IsNotConverting => !IsConverting;

    public double OverallProgress
    {
        get => _overallProgress;
        private set => SetProperty(ref _overallProgress, Math.Clamp(value, 0, 100));
    }

    public string OverallStatusText
    {
        get => _overallStatusText;
        private set => SetProperty(ref _overallStatusText, value);
    }

    public string LogText
    {
        get => _logText;
        private set => SetProperty(ref _logText, value);
    }

    public VideoFileItem? SelectedVideo
    {
        get => _selectedVideo;
        set => SetProperty(ref _selectedVideo, value);
    }

    public string QueueSummaryText
    {
        get
        {
            if (Videos.Count == 0)
                return "Nenhum arquivo .mkv na fila";

            var selected = Videos.Count(v => v.IsSelected);
            var totalBytes = Videos.Where(v => v.IsSelected).Sum(v => v.FileSizeBytes);
            double gb = totalBytes / (1024.0 * 1024.0 * 1024.0);
            return $"{Videos.Count} arquivo(s) · {selected} selecionado(s) ({gb:0.##} GB)";
        }
    }

    public async Task DetectHardwareAsync()
    {
        if (!_ffmpegLocation.IsAvailable || string.IsNullOrWhiteSpace(_ffmpegLocation.FfmpegPath))
        {
            HardwareCapabilities = HardwareCapabilities.CpuOnly;
            return;
        }

        _hardwareCts?.Cancel();
        _hardwareCts = new CancellationTokenSource();
        var ct = _hardwareCts.Token;

        IsDetectingHardware = true;
        try
        {
            var caps = await _hardwareService.DetectAsync(_ffmpegLocation.FfmpegPath, ct);
            if (!ct.IsCancellationRequested)
            {
                HardwareCapabilities = caps;
                AppendLog(caps.HasAnyGpu
                    ? $"🎮 Verificação de hardware: {caps.SummaryText} (disponível p/ re-renderização)."
                    : "💻 Verificação de hardware: nenhuma GPU compatível detectada — re-renderização usará CPU (libx264).");
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded
        }
        catch (Exception ex)
        {
            AppendLog($"⚠️ Erro ao verificar GPU: {ex.Message}");
            HardwareCapabilities = HardwareCapabilities.CpuOnly;
        }
        finally
        {
            IsDetectingHardware = false;
        }
    }

    public void SetCustomFfmpegDirectory(string folder)
    {
        _options.CustomFfmpegDirectory = folder;
        SaveSettings();
        RefreshFfmpegLocation();
        AppendLog(_ffmpegLocation.IsAvailable
            ? $"✅ {_ffmpegLocation.StatusDescription}"
            : $"⚠️ {_ffmpegLocation.StatusDescription}");
        _ = DetectHardwareAsync();
    }

    public void RefreshFfmpegLocation()
    {
        FfmpegLocation = FfmpegLocator.Locate(_options.CustomFfmpegDirectory);
        OnPropertyChanged(nameof(HardwareStatusText));
        OnPropertyChanged(nameof(HardwareStatusColor));
    }

    public async Task SetSourceFolderAndScanAsync(string folder)
    {
        SourceFolder = folder;
        await ScanSourceFolderAsync();
    }

    public async Task HandleDroppedPathsAsync(string[] paths)
    {
        if (IsConverting || paths.Length == 0)
            return;

        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            await SetSourceFolderAndScanAsync(paths[0]);
            return;
        }

        var filesToAdd = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                var opt = IncludeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                filesToAdd.AddRange(Directory.EnumerateFiles(path, "*.mkv", opt));
            }
            else if (File.Exists(path) && path.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
            {
                filesToAdd.Add(path);
            }
        }

        if (filesToAdd.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(SourceFolder))
                SourceFolder = Path.GetDirectoryName(filesToAdd[0]) ?? string.Empty;

            await AddFilesAsync(filesToAdd);
        }
    }

    public async Task AddFilesAsync(IEnumerable<string> filePaths)
    {
        if (IsConverting)
            return;

        var existingPaths = new HashSet<string>(Videos.Select(v => v.SourcePath), StringComparer.OrdinalIgnoreCase);
        var addedItems = new List<VideoFileItem>();

        foreach (var path in filePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path) || existingPaths.Contains(path))
                continue;

            var info = new FileInfo(path);
            var item = new VideoFileItem
            {
                SourcePath = path,
                RelativeDisplay = info.Name,
                FileSizeBytes = info.Length
            };
            AttachItemEvents(item);
            Videos.Add(item);
            addedItems.Add(item);
            existingPaths.Add(path);
        }

        RefreshOutputPathsAndExistingStatus();
        OnPropertyChanged(nameof(QueueSummaryText));
        RaiseCommandStates();

        if (addedItems.Count > 0)
        {
            AppendLog($"➕ {addedItems.Count} arquivo(s) adicionado(s) à fila.");
            await ProbeItemsAsync(addedItems);
        }
    }

    public async Task ScanSourceFolderAsync()
    {
        if (IsConverting)
            return;

        if (string.IsNullOrWhiteSpace(SourceFolder) || !Directory.Exists(SourceFolder))
        {
            OverallStatusText = "A pasta selecionada não existe.";
            AppendLog($"⚠️ Pasta não encontrada: {SourceFolder}");
            return;
        }

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        IsBusyScanning = true;
        Videos.Clear();
        OverallProgress = 0;

        try
        {
            var searchOption = IncludeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var mkvFiles = Directory.EnumerateFiles(SourceFolder, "*.mkv", searchOption)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var file in mkvFiles)
            {
                var info = new FileInfo(file);
                var relative = Path.GetRelativePath(SourceFolder, file);
                var item = new VideoFileItem
                {
                    SourcePath = file,
                    RelativeDisplay = relative,
                    FileSizeBytes = info.Length
                };
                AttachItemEvents(item);
                Videos.Add(item);
            }

            RefreshOutputPathsAndExistingStatus();
            OnPropertyChanged(nameof(QueueSummaryText));
            RaiseCommandStates();

            if (Videos.Count == 0)
            {
                OverallStatusText = "Nenhum arquivo .mkv encontrado nesta pasta.";
                AppendLog($"📂 Nenhum arquivo .mkv encontrado em: {SourceFolder}");
                return;
            }

            OverallStatusText = $"Analisando faixas de {Videos.Count} arquivo(s) com ffprobe...";
            AppendLog($"📂 Encontrados {Videos.Count} arquivo(s) .mkv em: {SourceFolder}");

            await ProbeItemsAsync(Videos.ToList(), ct);

            if (!ct.IsCancellationRequested)
            {
                OverallStatusText = $"Pronto! {Videos.Count} arquivo(s) analisado(s).";
                AppendLog($"✅ Análise concluída ({Videos.Count} arquivo(s)).");
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer scan
        }
        catch (Exception ex)
        {
            OverallStatusText = $"Erro ao ler pasta: {ex.Message}";
            AppendLog($"❌ Erro ao escanear pasta: {ex.Message}");
        }
        finally
        {
            IsBusyScanning = false;
            OnPropertyChanged(nameof(QueueSummaryText));
            RaiseCommandStates();
        }
    }

    private async Task ProbeItemsAsync(List<VideoFileItem> items, CancellationToken ct = default)
    {
        if (!_ffmpegLocation.IsAvailable || string.IsNullOrWhiteSpace(_ffmpegLocation.FfprobePath))
        {
            foreach (var item in items)
            {
                if (item.Status != VideoConversionStatus.Skipped)
                {
                    item.Status = VideoConversionStatus.Ready;
                    item.StatusMessage = "FFprobe indisponível (usará mapeamento padrão)";
                }
            }
            return;
        }

        using var semaphore = new SemaphoreSlim(4);
        var ffprobePath = _ffmpegLocation.FfprobePath;

        var tasks = items.Select(async item =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                await RunOnUiAsync(() =>
                {
                    if (item.Status != VideoConversionStatus.Skipped)
                    {
                        item.Status = VideoConversionStatus.Analyzing;
                        item.StatusMessage = "Analisando faixas...";
                    }
                });

                var probe = await _ffprobeService.ProbeAsync(ffprobePath, item.SourcePath, ct);

                await RunOnUiAsync(() =>
                {
                    item.Streams.Clear();
                    foreach (var s in probe.Streams)
                        item.Streams.Add(s);

                    FfprobeService.ApplyDefaultStreamSelection(item.Streams, _options);
                    item.Duration = probe.Duration;
                    item.IsProbed = true;
                    item.RefreshTracksSummary();

                    if (!string.IsNullOrWhiteSpace(probe.WarningMessage))
                        AppendLog($"⚠️ {item.FileName}: {probe.WarningMessage}");

                    UpdateItemInitialStatus(item);
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                await RunOnUiAsync(() =>
                {
                    AppendLog($"⚠️ Erro ao analisar {item.FileName}: {ex.Message}");
                    UpdateItemInitialStatus(item);
                });
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private async Task StartConversionAsync()
    {
        if (!CanStartConversion())
            return;

        var selectedItems = Videos.Where(v => v.IsSelected).ToList();
        if (selectedItems.Count == 0)
            return;

        _convertCts = new CancellationTokenSource();
        var ct = _convertCts.Token;
        var optionsSnapshot = _options.Clone();
        var capsSnapshot = _hardwareCapabilities;
        var ffmpegPath = _ffmpegLocation.FfmpegPath!;

        IsConverting = true;
        OverallProgress = 0;

        int convertedCount = 0;
        int skippedCount = 0;
        int errorCount = 0;
        bool wasCancelled = false;

        AppendLog("==============================================================");
        AppendLog($"🚀 Iniciando lote ({selectedItems.Count} arquivo(s)) → formato {optionsSnapshot.OutputExtension.ToUpperInvariant()}");
        AppendLog(optionsSnapshot.WillReencodeVideo
            ? $"🎞️ Modo: Re-renderização ({capsSnapshot.ResolveVideoEncoder(optionsSnapshot.EncoderPreference)})"
            : "⚡ Modo: Cópia direta de vídeo (-c:v copy · sem re-renderização)");
        if (optionsSnapshot.CutEndingCredits && optionsSnapshot.CutEndingSeconds > 0)
            AppendLog($"✂️ Corte automático ativo: removendo os últimos {optionsSnapshot.CutEndingSeconds}s ({CutEndingFormatted}).");
        AppendLog("==============================================================");

        try
        {
            for (int i = 0; i < selectedItems.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                var item = selectedItems[i];
                var outputPath = FfmpegConverterService.ResolveOutputPath(item, optionsSnapshot);
                item.OutputPath = outputPath;

                if (optionsSnapshot.SkipExisting && File.Exists(outputPath))
                {
                    item.Status = VideoConversionStatus.Skipped;
                    item.ProgressPercent = 100;
                    item.StatusMessage = "Já existe no destino (pulado)";
                    skippedCount++;
                    AppendLog($"⏭️ Pulando {item.FileName} — já existe em {outputPath}");
                    OverallProgress = ((i + 1) / (double)selectedItems.Count) * 100.0;
                    continue;
                }

                item.Status = VideoConversionStatus.Converting;
                item.ProgressPercent = 0;
                item.SpeedText = string.Empty;
                item.EtaText = string.Empty;
                item.StatusMessage = optionsSnapshot.WillReencodeVideo ? "Convertendo..." : "Remuxando...";
                OverallStatusText = $"Processando ({i + 1}/{selectedItems.Count}): {item.FileName}";

                AppendLog($"\n🎬 [{i + 1}/{selectedItems.Count}] {item.FileName} -> {Path.GetFileName(outputPath)}");
                if (optionsSnapshot.OutputFormat == OutputContainerFormat.Mp4 &&
                    item.Streams.Any(s => s.IsSubtitle && !s.IsMp4CompatibleSubtitle && !s.IsSelected))
                {
                    AppendLog("  ℹ️ Legendas bitmap (PGS/VobSub) ignoradas automaticamente para compatibilidade MP4 (mov_text).");
                }

                int currentIndex = i;
                var result = await _converterService.ConvertAsync(
                    ffmpegPath,
                    item,
                    optionsSnapshot,
                    capsSnapshot,
                    progress =>
                    {
                        Application.Current?.Dispatcher.BeginInvoke(() =>
                        {
                            item.ProgressPercent = progress.Percent;
                            item.SpeedText = progress.Speed;
                            item.EtaText = progress.Eta;

                            double overall = ((currentIndex + (progress.Percent / 100.0)) / selectedItems.Count) * 100.0;
                            OverallProgress = overall;
                            OverallStatusText = $"Processando ({currentIndex + 1}/{selectedItems.Count}): {item.FileName} — {item.ProgressDisplay}";
                        });
                    },
                    logLine => Application.Current?.Dispatcher.BeginInvoke(() => AppendLog(logLine)),
                    ct);

                if (result.Cancelled)
                {
                    item.Status = VideoConversionStatus.Cancelled;
                    item.StatusMessage = "Cancelado";
                    wasCancelled = true;
                    AppendLog($"🛑 Conversão cancelada em {item.FileName}.");
                    break;
                }

                if (result.Success)
                {
                    item.Status = VideoConversionStatus.Completed;
                    item.ProgressPercent = 100;
                    item.StatusMessage = "Concluído";
                    convertedCount++;
                    AppendLog($"✅ Sucesso: {Path.GetFileName(result.OutputPath)} salvo em {Path.GetDirectoryName(result.OutputPath)}");
                }
                else
                {
                    item.Status = VideoConversionStatus.Error;
                    item.StatusMessage = result.Message;
                    errorCount++;
                    AppendLog($"❌ Erro em {item.FileName}: {result.Message}");
                }

                OverallProgress = ((i + 1) / (double)selectedItems.Count) * 100.0;
            }
        }
        finally
        {
            IsConverting = false;
            _convertCts?.Dispose();
            _convertCts = null;
        }

        AppendLog("\n==============================================================");
        if (wasCancelled)
        {
            OverallStatusText = $"Conversão cancelada. Concluídos: {convertedCount} · Pulados: {skippedCount} · Erros: {errorCount}";
            AppendLog($"🛑 Lote interrompido. Concluídos: {convertedCount}, Pulados: {skippedCount}, Erros: {errorCount}.");
        }
        else
        {
            OverallProgress = 100;
            OverallStatusText = $"Finalizado! Concluídos: {convertedCount} · Pulados: {skippedCount} · Erros: {errorCount}";
            AppendLog($"🎉 LOTE FINALIZADO! Concluídos: {convertedCount}, Pulados: {skippedCount}, Erros: {errorCount}.");

            if (optionsSnapshot.ShutdownOnComplete && (convertedCount > 0 || skippedCount > 0))
            {
                AppendLog("🖥️ Desligamento automático ativado — abrindo contagem regressiva de 30s...");
                RequestShutdownCountdown?.Invoke();
            }
        }
        AppendLog("==============================================================");
    }

    private void CancelConversion()
    {
        if (!IsConverting) return;
        OverallStatusText = "Cancelando processamento atual...";
        _convertCts?.Cancel();
    }

    private void ApplyProfile(QualityProfile profile)
    {
        if (profile == QualityProfile.Custom)
            return;

        _isApplyingProfile = true;
        try
        {
            switch (profile)
            {
                case QualityProfile.FastRemux:
                    _options.VideoMode = VideoProcessingMode.CopyVideo;
                    _options.AudioMode = AudioProcessingMode.CopyAudio;
                    break;

                case QualityProfile.SmartTvSamsung:
                    _options.VideoMode = VideoProcessingMode.ReencodeH264;
                    _options.AudioMode = AudioProcessingMode.EncodeAac;
                    _options.VideoPreset = "fast";
                    _options.VideoCrf = 26;
                    _options.AudioBitrate = "128k";
                    _options.ForceStereo = true;
                    break;

                case QualityProfile.HighQuality:
                    _options.VideoMode = VideoProcessingMode.ReencodeH264;
                    _options.AudioMode = AudioProcessingMode.EncodeAac;
                    _options.VideoPreset = "fast";
                    _options.VideoCrf = 21;
                    _options.AudioBitrate = "192k";
                    _options.ForceStereo = false;
                    break;

                case QualityProfile.FastCompact:
                    _options.VideoMode = VideoProcessingMode.ReencodeH264;
                    _options.AudioMode = AudioProcessingMode.EncodeAac;
                    _options.VideoPreset = "veryfast";
                    _options.VideoCrf = 28;
                    _options.AudioBitrate = "128k";
                    _options.ForceStereo = true;
                    break;
            }

            OnPropertyChanged(nameof(VideoModeIndex));
            OnPropertyChanged(nameof(AudioModeIndex));
            OnPropertyChanged(nameof(IsEncodingAudio));
            OnPropertyChanged(nameof(VideoPreset));
            OnPropertyChanged(nameof(VideoCrf));
            OnPropertyChanged(nameof(VideoCrfLabel));
            OnPropertyChanged(nameof(AudioBitrate));
            OnPropertyChanged(nameof(ForceStereo));
            NotifyVideoModeDependents();
        }
        finally
        {
            _isApplyingProfile = false;
        }
    }

    private void NotifyVideoModeDependents()
    {
        OnPropertyChanged(nameof(WillReencodeVideo));
        OnPropertyChanged(nameof(ModeBannerText));
        OnPropertyChanged(nameof(ModeBannerColor));
        OnPropertyChanged(nameof(HeaderModeBadgeText));
        OnPropertyChanged(nameof(HeaderModeBadgeColor));
        OnPropertyChanged(nameof(CanConfigureBitmapSubtitleSkip));
    }

    private void RebuildEncoderChoices()
    {
        var currentPref = _options.EncoderPreference;
        EncoderChoices.Clear();

        EncoderChoices.Add(new EncoderChoiceItem
        {
            Preference = HardwareEncoderPreference.GpuAuto,
            DisplayName = _hardwareCapabilities.HasAnyGpu
                ? $"GPU Automática ({_hardwareCapabilities.BestGpuDisplayName})"
                : "GPU Automática (sem GPU → usará CPU)",
            IsAvailable = _hardwareCapabilities.HasAnyGpu
        });

        EncoderChoices.Add(new EncoderChoiceItem
        {
            Preference = HardwareEncoderPreference.Cpu,
            DisplayName = "CPU (libx264 · máxima compatibilidade)",
            IsAvailable = true
        });

        EncoderChoices.Add(new EncoderChoiceItem
        {
            Preference = HardwareEncoderPreference.NvidiaNvenc,
            DisplayName = _hardwareCapabilities.HasNvidiaNvenc
                ? "GPU NVIDIA (h264_nvenc · disponível ✓)"
                : "GPU NVIDIA (h264_nvenc · indisponível)",
            IsAvailable = _hardwareCapabilities.HasNvidiaNvenc
        });

        EncoderChoices.Add(new EncoderChoiceItem
        {
            Preference = HardwareEncoderPreference.AmdAmf,
            DisplayName = _hardwareCapabilities.HasAmdAmf
                ? "GPU AMD (h264_amf · disponível ✓)"
                : "GPU AMD (h264_amf · indisponível)",
            IsAvailable = _hardwareCapabilities.HasAmdAmf
        });

        EncoderChoices.Add(new EncoderChoiceItem
        {
            Preference = HardwareEncoderPreference.IntelQsv,
            DisplayName = _hardwareCapabilities.HasIntelQsv
                ? "GPU Intel (h264_qsv · disponível ✓)"
                : "GPU Intel (h264_qsv · indisponível)",
            IsAvailable = _hardwareCapabilities.HasIntelQsv
        });

        _options.EncoderPreference = currentPref;
        OnPropertyChanged(nameof(SelectedEncoderChoice));
    }

    private void MarkCustomProfileIfNeeded()
    {
        if (_isApplyingProfile)
            return;

        if (_options.Profile != QualityProfile.Custom)
        {
            _options.Profile = QualityProfile.Custom;
            OnPropertyChanged(nameof(ProfileIndex));
        }
    }

    private void ReapplyDefaultTrackSelection()
    {
        foreach (var item in Videos)
        {
            if (item.IsProbed && !item.HasCustomTrackSelection)
            {
                FfprobeService.ApplyDefaultStreamSelection(item.Streams, _options);
                item.RefreshTracksSummary();
            }
        }
    }

    private void RefreshOutputPathsAndExistingStatus()
    {
        foreach (var item in Videos)
        {
            item.OutputPath = FfmpegConverterService.ResolveOutputPath(item, _options);
            if (!IsConverting && item.Status is VideoConversionStatus.Pending or VideoConversionStatus.Ready or VideoConversionStatus.Skipped)
            {
                UpdateItemInitialStatus(item);
            }
        }
    }

    private void UpdateItemInitialStatus(VideoFileItem item)
    {
        item.OutputPath = FfmpegConverterService.ResolveOutputPath(item, _options);
        if (_options.SkipExisting && File.Exists(item.OutputPath))
        {
            item.Status = VideoConversionStatus.Skipped;
            item.StatusMessage = "Já convertido (será pulado)";
        }
        else
        {
            item.Status = VideoConversionStatus.Ready;
            item.StatusMessage = "Pronto para processar";
        }
    }

    private void AttachItemEvents(VideoFileItem item)
    {
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VideoFileItem.IsSelected))
            {
                OnPropertyChanged(nameof(QueueSummaryText));
                RaiseCommandStates();
            }
        };
    }

    private void SetSelectionAll(bool selected)
    {
        foreach (var item in Videos)
            item.IsSelected = selected;
        OnPropertyChanged(nameof(QueueSummaryText));
        RaiseCommandStates();
    }

    private void ClearList()
    {
        Videos.Clear();
        OverallProgress = 0;
        OverallStatusText = "Lista limpa. Selecione uma pasta ou arraste arquivos .mkv.";
        OnPropertyChanged(nameof(QueueSummaryText));
        RaiseCommandStates();
    }

    private bool CanStartConversion() =>
        !IsConverting &&
        !IsBusyScanning &&
        IsFfmpegAvailable &&
        Videos.Any(v => v.IsSelected);

    private bool CanOpenOutputFolder()
    {
        var dir = GetEffectiveOutputDirectory();
        return !string.IsNullOrWhiteSpace(dir);
    }

    private string? GetEffectiveOutputDirectory()
    {
        if (_options.OutputMode == OutputFolderMode.CustomFolder && !string.IsNullOrWhiteSpace(_options.CustomOutputFolder))
            return _options.CustomOutputFolder;

        var baseDir = !string.IsNullOrWhiteSpace(SourceFolder)
            ? SourceFolder
            : Videos.FirstOrDefault() is { } first ? Path.GetDirectoryName(first.SourcePath) : null;

        if (string.IsNullOrWhiteSpace(baseDir))
            return null;

        return _options.OutputMode == OutputFolderMode.SubfolderConvertidos
            ? Path.Combine(baseDir, "Convertidos")
            : baseDir;
    }

    private void OpenOutputFolder()
    {
        var dir = GetEffectiveOutputDirectory();
        if (string.IsNullOrWhiteSpace(dir))
            return;

        if (!Directory.Exists(dir))
        {
            var parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
                dir = parent;
            else
                return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppendLog($"⚠️ Não foi possível abrir a pasta: {ex.Message}");
        }
    }

    public void AppendLog(string message)
    {
        var timestamp = DateTime.Now.ToString("HH:mm:ss");
        _logBuilder.Append('[').Append(timestamp).Append("] ").AppendLine(message);

        if (_logBuilder.Length > 150_000)
        {
            _logBuilder.Remove(0, _logBuilder.Length - 120_000);
        }

        LogText = _logBuilder.ToString();
    }

    private void ClearLog()
    {
        _logBuilder.Clear();
        LogText = string.Empty;
    }

    private void SaveSettings() => SettingsService.Save(_options);

    private void RaiseCommandStates()
    {
        BrowseSourceFolderCommand.RaiseCanExecuteChanged();
        BrowseCustomOutputFolderCommand.RaiseCanExecuteChanged();
        BrowseFfmpegFolderCommand.RaiseCanExecuteChanged();
        AddFilesCommand.RaiseCanExecuteChanged();
        ScanFolderCommand.RaiseCanExecuteChanged();
        StartConversionCommand.RaiseCanExecuteChanged();
        CancelConversionCommand.RaiseCanExecuteChanged();
        SelectAllCommand.RaiseCanExecuteChanged();
        SelectNoneCommand.RaiseCanExecuteChanged();
        ClearListCommand.RaiseCanExecuteChanged();
        OpenOutputFolderCommand.RaiseCanExecuteChanged();
    }

    private static Task RunOnUiAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return dispatcher.InvokeAsync(action).Task;
    }
}
