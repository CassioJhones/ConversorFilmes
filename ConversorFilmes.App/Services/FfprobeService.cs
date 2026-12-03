using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ConversorFilmes.Models;

namespace ConversorFilmes.Services;

public sealed record MediaProbeResult(
    List<MediaStreamInfo> Streams,
    TimeSpan? Duration,
    string? WarningMessage = null);

public sealed class FfprobeService
{
    public async Task<MediaProbeResult> ProbeAsync(
        string ffprobePath,
        string mediaFilePath,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffprobePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add("stream=index,codec_type,codec_name,channels:stream_tags=language,title:stream_disposition=default,forced,attached_pic:format=duration");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add(mediaFilePath);

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return new MediaProbeResult(
                new List<MediaStreamInfo>(),
                null,
                string.IsNullOrWhiteSpace(stderr) ? $"ffprobe retornou código {process.ExitCode}" : stderr.Trim());
        }

        return ParseProbeJson(stdout);
    }

    public static MediaProbeResult ParseProbeJson(string json)
    {
        var streams = new List<MediaStreamInfo>();
        TimeSpan? duration = null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("streams", out var streamsEl) && streamsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in streamsEl.EnumerateArray())
            {
                var idx = s.TryGetProperty("index", out var idxEl) ? idxEl.GetInt32() : 0;
                var codecType = s.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() ?? "" : "";
                var codecName = s.TryGetProperty("codec_name", out var cnEl) ? cnEl.GetString() ?? "" : "";

                if (!codecType.Equals("video", StringComparison.OrdinalIgnoreCase) &&
                    !codecType.Equals("audio", StringComparison.OrdinalIgnoreCase) &&
                    !codecType.Equals("subtitle", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Skip embedded cover art images reported as video streams
                bool isAttachedPic = false;
                bool isDefault = false;
                bool isForced = false;
                if (s.TryGetProperty("disposition", out var dispEl) && dispEl.ValueKind == JsonValueKind.Object)
                {
                    isAttachedPic = dispEl.TryGetProperty("attached_pic", out var apEl) && apEl.GetInt32() == 1;
                    isDefault = dispEl.TryGetProperty("default", out var defEl) && defEl.GetInt32() == 1;
                    isForced = dispEl.TryGetProperty("forced", out var frcEl) && frcEl.GetInt32() == 1;
                }

                if (isAttachedPic)
                    continue;

                int? channels = null;
                if (s.TryGetProperty("channels", out var chEl) && chEl.ValueKind == JsonValueKind.Number)
                    channels = chEl.GetInt32();

                string language = string.Empty;
                string title = string.Empty;
                if (s.TryGetProperty("tags", out var tagsEl) && tagsEl.ValueKind == JsonValueKind.Object)
                {
                    language = GetTagCaseInsensitive(tagsEl, "language");
                    title = GetTagCaseInsensitive(tagsEl, "title");
                }

                streams.Add(new MediaStreamInfo
                {
                    Index = idx,
                    CodecType = codecType.ToLowerInvariant(),
                    CodecName = codecName,
                    Language = language.ToLowerInvariant(),
                    Title = title,
                    Channels = channels,
                    IsDefault = isDefault,
                    IsForced = isForced
                });
            }
        }

        if (root.TryGetProperty("format", out var formatEl) &&
            formatEl.ValueKind == JsonValueKind.Object &&
            formatEl.TryGetProperty("duration", out var durEl))
        {
            var durStr = durEl.ValueKind == JsonValueKind.String ? durEl.GetString() : durEl.GetRawText();
            if (double.TryParse(durStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
            {
                duration = TimeSpan.FromSeconds(seconds);
            }
        }

        return new MediaProbeResult(streams, duration);
    }

    public static void ApplyDefaultStreamSelection(IList<MediaStreamInfo> streams, ConversionOptions options)
    {
        var allowedLangs = options.GetAllowedLanguageCodes();

        // Video: select first video stream
        bool videoSelected = false;
        foreach (var s in streams.Where(x => x.IsVideo))
        {
            s.IsSelected = !videoSelected;
            videoSelected = true;
        }

        // Audio: match allowed languages; fallback to first audio track if none matched
        var audioStreams = streams.Where(x => x.IsAudio).ToList();
        bool anyAudioSelected = false;

        foreach (var s in audioStreams)
        {
            bool match = options.KeepAllLanguages ||
                         (!string.IsNullOrWhiteSpace(s.Language) && allowedLangs.Contains(s.Language));
            s.IsSelected = match;
            if (match)
                anyAudioSelected = true;
        }

        if (!anyAudioSelected && audioStreams.Count > 0)
        {
            audioStreams[0].IsSelected = true;
        }

        // Subtitles
        foreach (var s in streams.Where(x => x.IsSubtitle))
        {
            if (!options.IncludeSubtitles)
            {
                s.IsSelected = false;
                continue;
            }

            // Bitmap subtitles (PGS/VobSub) are incompatible with MP4 mov_text,
            // but work natively in MKV when copying streams (-c:s copy).
            if (options.OutputFormat == OutputContainerFormat.Mp4 &&
                options.SkipIncompatibleBitmapSubtitles &&
                !s.IsMp4CompatibleSubtitle)
            {
                s.IsSelected = false;
                continue;
            }

            bool match = options.KeepAllLanguages ||
                         (!string.IsNullOrWhiteSpace(s.Language) && allowedLangs.Contains(s.Language));
            s.IsSelected = match;
        }
    }

    private static string GetTagCaseInsensitive(JsonElement tagsEl, string name)
    {
        foreach (var prop in tagsEl.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                return prop.Value.GetString() ?? string.Empty;
        }
        return string.Empty;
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
            // Ignore cleanup errors
        }
    }
}
