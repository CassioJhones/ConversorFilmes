using System.Windows;
using System.Windows.Threading;
using ConversorFilmes.Services;

namespace ConversorFilmes.Views;

public partial class ShutdownCountdownDialog : Window
{
    private readonly DispatcherTimer _timer;
    private int _secondsRemaining = 30;

    public ShutdownCountdownDialog()
    {
        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += Timer_Tick;
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _secondsRemaining--;
        CountdownProgress.Value = Math.Max(0, _secondsRemaining);
        CountdownText.Text = $"O Windows será desligado em {_secondsRemaining} segundo(s)...";

        if (_secondsRemaining <= 0)
        {
            _timer.Stop();
            SystemPowerService.ShutdownNow();
            DialogResult = true;
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        SystemPowerService.AbortShutdown();
        DialogResult = false;
        Close();
    }

    private void ShutdownNow_Click(object sender, RoutedEventArgs e)
    {
        _timer.Stop();
        SystemPowerService.ShutdownNow();
        DialogResult = true;
        Close();
    }
}
