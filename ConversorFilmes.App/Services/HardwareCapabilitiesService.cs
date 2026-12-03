using System.Diagnostics;
using ConversorFilmes.Models;

namespace ConversorFilmes.Services;

public sealed record HardwareCapabilities(
    bool HasNvidiaNvenc,
    bool HasAmdAmf,
    bool HasIntelQsv)
{
    public static HardwareCapabilities CpuOnly { get; } = new(false, false, false);

    public bool HasAnyGpu => HasNvidiaNvenc || HasAmdAmf || HasIntelQsv;

    public string BestGpuEncoder =>
        HasNvidiaNvenc ? "h264_nvenc" :
        HasAmdAmf ? "h264_amf" :
        HasIntelQsv ? "h264_qsv" :
        "libx264";

    public string BestGpuDisplayName =>
        HasNvidiaNvenc ? "GPU NVIDIA (NVENC)" :
        HasAmdAmf ? "GPU AMD (AMF)" :
        HasIntelQsv ? "GPU Intel (QuickSync)" :
        "Apenas CPU";

    public string SummaryText
    {
        get
        {
            var gpus = new List<string>();
            if (HasNvidiaNvenc) gpus.Add("NVIDIA NVENC");
            if (HasAmdAmf) gpus.Add("AMD AMF");
            if (HasIntelQsv) gpus.Add("Intel QSV");

            return gpus.Count > 0
                ? $"GPU pronta: {string.Join(", ", gpus)}"
                : "Re-render: Apenas CPU (sem GPU suportada)";
        }
    }

    public string ResolveVideoEncoder(HardwareEncoderPreference preference)
    {
        return preference switch
        {
            HardwareEncoderPreference.Cpu => "libx264",
            HardwareEncoderPreference.NvidiaNvenc => HasNvidiaNvenc ? "h264_nvenc" : "libx264",
            HardwareEncoderPreference.AmdAmf => HasAmdAmf ? "h264_amf" : "libx264",
            HardwareEncoderPreference.IntelQsv => HasIntelQsv ? "h264_qsv" : "libx264",
            HardwareEncoderPreference.GpuAuto => BestGpuEncoder,
            _ => "libx264"
        };
    }

    public bool IsPreferenceAvailable(HardwareEncoderPreference preference) => preference switch
    {
        HardwareEncoderPreference.Cpu => true,
        HardwareEncoderPreference.GpuAuto => HasAnyGpu,
        HardwareEncoderPreference.NvidiaNvenc => HasNvidiaNvenc,
        HardwareEncoderPreference.AmdAmf => HasAmdAmf,
        HardwareEncoderPreference.IntelQsv => HasIntelQsv,
        _ => true
    };
}

public sealed class HardwareCapabilitiesService
{
    public async Task<HardwareCapabilities> DetectAsync(
        string ffmpegPath,
        CancellationToken cancellationToken = default)
    {
        var nvencTask = TestEncoderAsync(ffmpegPath, "h264_nvenc", cancellationToken);
        var amfTask = TestEncoderAsync(ffmpegPath, "h264_amf", cancellationToken);
        var qsvTask = TestEncoderAsync(ffmpegPath, "h264_qsv", cancellationToken);

        await Task.WhenAll(nvencTask, amfTask, qsvTask);

        return new HardwareCapabilities(
            await nvencTask,
            await amfTask,
            await qsvTask);
    }

    private static async Task<bool> TestEncoderAsync(
        string ffmpegPath,
        string encoderName,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("lavfi");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add("color=c=black:s=256x256:d=0.1");
        psi.ArgumentList.Add("-frames:v");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-c:v");
        psi.ArgumentList.Add(encoderName);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        try
        {
            using var process = new Process { StartInfo = psi };
            process.Start();
            await process.WaitForExitAsync(timeoutCts.Token);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
