using System.Diagnostics;

namespace ConversorFilmes.Services;

public static class SystemPowerService
{
    public static void ShutdownNow()
    {
        RunShutdownCommand("/s /f /t 5");
    }

    public static void AbortShutdown()
    {
        RunShutdownCommand("/a");
    }

    private static void RunShutdownCommand(string arguments)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "shutdown",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            process.Start();
        }
        catch
        {
            // Ignore if system prevents shutdown
        }
    }
}
