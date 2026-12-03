using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ConversorFilmes.Models;

namespace ConversorFilmes.Services;

public sealed record ConversionProgressInfo(
    double Percent,
    string Speed,
    string Eta,
    TimeSpan ProcessedTime);

public sealed record ConversionResult(
    bool Success,
    bool Cancelled,
    string Message,
    string OutputPath);

public sealed class FfmpegConverterService
{
    public static string ResolveOutputPath(VideoFileItem item, ConversionOptions options)
    {
        var sourceDir = Path.GetDirectoryName(item.SourcePath) ?? options.SourceFolder;
        var extension = options.OutputExtension;
        var baseName = Path.GetFileNameWithoutExtension(item.SourcePath);

        string targetDir = options.OutputMode switch
        {
            OutputFolderMode.SameAsSource => sourceDir,
            OutputFolderMode.CustomFolder when !string.IsNullOrWhiteSpace(options.CustomOutputFolder) =>
                options.CustomOutputFolder.Trim(),
            _ => Path.Combine(sourceDir, "Convertidos")
        };

        var candidate = Path.Combine(targetDir, baseName + extension);

        // Safety guard: never overwrite the original source file in-place (e.g., MKV -> MKV in same folder)
        if (string.Equals(candidate, item.SourcePath, StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(targetDir, baseName + "_limpo" + extension);
        }

        return candidate;
    }

    public static TimeSpan? CalculateEffectiveTargetDuration(TimeSpan? originalDuration, ConversionOptions options)
    {
        if (!originalDuration.HasValue)
            return null;

        if (options.CutEndingCredits &&
            options.CutEndingSeconds > 0 &&
            originalDuration.Value.TotalSeconds > options.CutEndingSeconds)
        {
            return TimeSpan.FromSeconds(originalDuration.Value.TotalSeconds - options.CutEndingSeconds);
        }

        return originalDuration;
    }

    public static List<string> BuildFfmpegArguments(
        VideoFileItem item,
        string tempOutputPath,
        ConversionOptions options,
        HardwareCapabilities capabilities,
        out TimeSpan? targetDuration,
        out string activeVideoEncoder)
    {
        var args = new List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel", "warning",
            "-progress", "pipe:1",
            "-nostats",
            "-i", item.SourcePath
        };

        var selectedStreams = item.Streams.Where(s => s.IsSelected).ToList();
        bool hasAudio;
        bool hasSubtitle;
        string sourceVideoCodec = item.Streams.FirstOrDefault(s => s.IsVideo)?.CodecName ?? string.Empty;

        if (selectedStreams.Count > 0)
        {
            bool hasVideo = selectedStreams.Any(s => s.IsVideo);
            if (!hasVideo)
            {
                args.Add("-map");
                args.Add("0:v:0?");
            }

            foreach (var stream in selectedStreams)
            {
                args.Add("-map");
                args.Add($"0:{stream.Index}");
            }

            hasAudio = selectedStreams.Any(s => s.IsAudio);
            hasSubtitle = selectedStreams.Any(s => s.IsSubtitle);
        }
        else
        {
            // Fallback matching original Python scripts when ffprobe fails
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("0:a:0?");
            hasAudio = true;
            hasSubtitle = false;
        }

        // Video codec settings: Fast Copy (Remux) vs Re-encode (CPU or GPU)
        if (!options.WillReencodeVideo)
        {
            activeVideoEncoder = "copy";
            args.Add("-c:v");
            args.Add("copy");

            // Smart TVs & MP4 players require hvc1 tag for H.265/HEVC inside MP4
            if (options.OutputFormat == OutputContainerFormat.Mp4 &&
                (sourceVideoCodec.Equals("hevc", StringComparison.OrdinalIgnoreCase) ||
                 sourceVideoCodec.Equals("h265", StringComparison.OrdinalIgnoreCase)))
            {
                args.Add("-tag:v");
                args.Add("hvc1");
            }
        }
        else
        {
            activeVideoEncoder = capabilities.ResolveVideoEncoder(options.EncoderPreference);
            int crf = Math.Clamp(options.VideoCrf, 14, 36);
            string preset = string.IsNullOrWhiteSpace(options.VideoPreset) ? "fast" : options.VideoPreset;
            AppendVideoReencodeArgs(args, activeVideoEncoder, preset, crf);
        }

        // Container-specific optimizations
        if (options.OutputFormat == OutputContainerFormat.Mp4)
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        // Audio codec settings
        if (hasAudio)
        {
            if (options.AudioMode == AudioProcessingMode.CopyAudio)
            {
                args.Add("-c:a");
                args.Add("copy");
            }
            else
            {
                args.Add("-c:a");
                args.Add("aac");
                if (options.ForceStereo)
                {
                    args.Add("-ac");
                    args.Add("2");
                }
                args.Add("-b:a");
                args.Add(string.IsNullOrWhiteSpace(options.AudioBitrate) ? "128k" : options.AudioBitrate);
            }
        }

        // Subtitle codec settings
        if (hasSubtitle)
        {
            args.Add("-c:s");
            args.Add(options.OutputFormat == OutputContainerFormat.Mp4 ? "mov_text" : "copy");
        }

        // Cut ending credits if enabled and video is longer than cut duration
        targetDuration = CalculateEffectiveTargetDuration(item.Duration, options);
        if (options.CutEndingCredits &&
            options.CutEndingSeconds > 0 &&
            item.Duration.HasValue &&
            item.Duration.Value.TotalSeconds > options.CutEndingSeconds &&
            targetDuration.HasValue)
        {
            args.Add("-to");
            args.Add(targetDuration.Value.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
        }

        args.Add(tempOutputPath);
        return args;
    }

    private static void AppendVideoReencodeArgs(List<string> args, string encoder, string preset, int crf)
    {
        string crfStr = crf.ToString(CultureInfo.InvariantCulture);

        switch (encoder)
        {
            case "h264_amf":
                args.Add("-c:v");
                args.Add("h264_amf");
                args.Add("-quality");
                args.Add(MapPresetToAmfQuality(preset));
                args.Add("-rc");
                args.Add("cqp");
                args.Add("-qp_i");
                args.Add(crfStr);
                args.Add("-qp_p");
                args.Add(crfStr);
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;

            case "h264_nvenc":
                args.Add("-c:v");
                args.Add("h264_nvenc");
                args.Add("-preset");
                args.Add(MapPresetToNvenc(preset));
                args.Add("-rc");
                args.Add("vbr");
                args.Add("-cq");
                args.Add(crfStr);
                args.Add("-b:v");
                args.Add("0");
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;

            case "h264_qsv":
                args.Add("-c:v");
                args.Add("h264_qsv");
                args.Add("-preset");
                args.Add(preset is "ultrafast" or "superfast" ? "veryfast" : preset);
                args.Add("-global_quality");
                args.Add(crfStr);
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;

            default: // libx264 (CPU)
                args.Add("-c:v");
                args.Add("libx264");
                args.Add("-preset");
                args.Add(preset);
                args.Add("-crf");
                args.Add(crfStr);
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;
        }
    }

    private static string MapPresetToAmfQuality(string preset) => preset.ToLowerInvariant() switch
    {
        "ultrafast" or "superfast" or "veryfast" => "speed",
        "slow" => "quality",
        _ => "balanced"
    };

    private static string MapPresetToNvenc(string preset) => preset.ToLowerInvariant() switch
    {
        "ultrafast" or "superfast" => "p1",
        "veryfast" => "p2",
        "faster" => "p3",
        "fast" => "p4",
        "medium" => "p5",
        "slow" => "p6",
        _ => "p4"
    };

    public async Task<ConversionResult> ConvertAsync(
        string ffmpegPath,
        VideoFileItem item,
        ConversionOptions options,
        HardwareCapabilities capabilities,
        Action<ConversionProgressInfo> onProgress,
        Action<string> onLog,
        CancellationToken cancellationToken)
    {
        var finalOutputPath = ResolveOutputPath(item, options);
        var outputDir = Path.GetDirectoryName(finalOutputPath)!;
        Directory.CreateDirectory(outputDir);

        var tempOutputPath = Path.Combine(
            outputDir,
            Path.GetFileNameWithoutExtension(finalOutputPath) + ".converting" + options.OutputExtension);

        // Clean any leftover temp file from previous aborted run
        TryDeleteFile(tempOutputPath);

        var args = BuildFfmpegArguments(
            item,
            tempOutputPath,
            options,
            capabilities,
            out var targetDuration,
            out var activeEncoder);

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var a in args)
            psi.ArgumentList.Add(a);

        var modeLabel = activeEncoder == "copy"
            ? "⚡ Cópia direta de vídeo (sem re-renderização)"
            : $"🎞️ Re-renderização usando encoder: {activeEncoder}";
        onLog($"  {modeLabel}");
        onLog($"▶ Comando: ffmpeg {FormatArgsForLog(args)}");

        using var process = new Process { StartInfo = psi };
        var stderrLines = new List<string>();

        process.Start();

        var stderrTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    stderrLines.Add(line);
                    onLog($"  [ffmpeg] {line}");
                }
            }
        });

        var stdoutTask = Task.Run(async () =>
        {
            long outTimeUs = 0;
            string currentSpeed = string.Empty;

            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                var eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();

                if (key == "out_time_us" && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
                {
                    outTimeUs = us;
                }
                else if (key == "out_time_ms" && outTimeUs == 0 && long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms >= 0)
                {
                    outTimeUs = ms;
                }
                else if (key == "speed" && !value.Equals("N/A", StringComparison.OrdinalIgnoreCase))
                {
                    currentSpeed = value;
                }
                else if (key == "progress")
                {
                    var processed = TimeSpan.FromMicroseconds(outTimeUs);
                    double percent = 0;
                    string eta = string.Empty;

                    if (value.Equals("end", StringComparison.OrdinalIgnoreCase))
                    {
                        percent = 100;
                    }
                    else if (targetDuration.HasValue && targetDuration.Value.TotalSeconds > 0)
                    {
                        percent = Math.Clamp((processed.TotalSeconds / targetDuration.Value.TotalSeconds) * 100.0, 0, 99.9);
                        eta = EstimateEta(targetDuration.Value - processed, currentSpeed);
                    }

                    onProgress(new ConversionProgressInfo(percent, currentSpeed, eta, processed));
                }
            }
        });

        using var cancelReg = cancellationToken.Register(() => TryKill(process));

        try
        {
            await process.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdoutTask, stderrTask);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            try { await Task.WhenAll(stdoutTask, stderrTask); } catch { }
            TryDeleteFile(tempOutputPath);
            return new ConversionResult(false, true, "Conversão cancelada pelo usuário.", finalOutputPath);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            TryDeleteFile(tempOutputPath);
            return new ConversionResult(false, true, "Conversão cancelada pelo usuário.", finalOutputPath);
        }

        if (process.ExitCode != 0 || !File.Exists(tempOutputPath))
        {
            TryDeleteFile(tempOutputPath);
            var lastError = stderrLines.LastOrDefault() ?? $"FFmpeg finalizou com código {process.ExitCode}.";
            return new ConversionResult(false, false, lastError, finalOutputPath);
        }

        try
        {
            if (File.Exists(finalOutputPath))
                File.Delete(finalOutputPath);
            File.Move(tempOutputPath, finalOutputPath);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempOutputPath);
            return new ConversionResult(false, false, $"Erro ao mover arquivo final: {ex.Message}", finalOutputPath);
        }

        return new ConversionResult(true, false, "Concluído com sucesso!", finalOutputPath);
    }

    private static string EstimateEta(TimeSpan remainingMedia, string speedText)
    {
        if (remainingMedia.TotalSeconds <= 0 || string.IsNullOrWhiteSpace(speedText))
            return string.Empty;

        var clean = speedText.Trim().TrimEnd('x', 'X');
        if (!double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) || speed <= 0.01)
            return string.Empty;

        var wallSeconds = remainingMedia.TotalSeconds / speed;
        if (double.IsNaN(wallSeconds) || double.IsInfinity(wallSeconds) || wallSeconds > 86400 * 7)
            return string.Empty;

        var eta = TimeSpan.FromSeconds(wallSeconds);
        return eta.TotalHours >= 1
            ? eta.ToString(@"hh\:mm\:ss")
            : eta.ToString(@"mm\:ss");
    }

    private static string FormatArgsForLog(IEnumerable<string> args)
    {
        return string.Join(" ", args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore
        }
    }
}
