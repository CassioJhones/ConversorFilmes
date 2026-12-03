using System.IO;

namespace ConversorFilmes.Services;

public sealed record FfmpegLocation(
    string? FfmpegPath,
    string? FfprobePath,
    string StatusDescription)
{
    public bool IsAvailable =>
        !string.IsNullOrWhiteSpace(FfmpegPath) &&
        !string.IsNullOrWhiteSpace(FfprobePath) &&
        File.Exists(FfmpegPath) &&
        File.Exists(FfprobePath);
}

public static class FfmpegLocator
{
    public static FfmpegLocation Locate(string? customDirectory = null)
    {
        var candidateDirs = new List<string>();

        if (!string.IsNullOrWhiteSpace(customDirectory))
        {
            var trimmed = customDirectory.Trim().Trim('"');
            if (File.Exists(trimmed))
                trimmed = Path.GetDirectoryName(trimmed) ?? trimmed;
            candidateDirs.Add(trimmed);
            candidateDirs.Add(Path.Combine(trimmed, "bin"));
        }

        // App folder
        candidateDirs.Add(AppContext.BaseDirectory);
        candidateDirs.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg", "bin"));

        // PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            candidateDirs.Add(dir.Trim());
        }

        // Common Windows installation folders
        candidateDirs.Add(@"C:\ffmpeg\bin");
        candidateDirs.Add(@"C:\ffmpeg");
        candidateDirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin"));
        candidateDirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "ffmpeg", "bin"));
        candidateDirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ffmpeg", "bin"));
        candidateDirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"));

        string? foundFfmpeg = null;
        string? foundFfprobe = null;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in candidateDirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !seen.Add(dir))
                continue;

            try
            {
                if (!Directory.Exists(dir))
                    continue;

                var ffmpegCandidate = Path.Combine(dir, "ffmpeg.exe");
                var ffprobeCandidate = Path.Combine(dir, "ffprobe.exe");

                if (foundFfmpeg is null && File.Exists(ffmpegCandidate))
                    foundFfmpeg = ffmpegCandidate;

                if (foundFfprobe is null && File.Exists(ffprobeCandidate))
                    foundFfprobe = ffprobeCandidate;

                if (foundFfmpeg is not null && foundFfprobe is not null)
                    break;
            }
            catch
            {
                // Ignore invalid or inaccessible paths
            }
        }

        if (foundFfmpeg is not null && foundFfprobe is not null)
        {
            var folder = Path.GetDirectoryName(foundFfmpeg) ?? foundFfmpeg;
            return new FfmpegLocation(foundFfmpeg, foundFfprobe, $"FFmpeg pronto ({folder})");
        }

        return new FfmpegLocation(
            foundFfmpeg,
            foundFfprobe,
            "FFmpeg/FFprobe não encontrados — selecione a pasta bin do FFmpeg");
    }
}
