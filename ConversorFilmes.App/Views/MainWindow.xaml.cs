using System.IO;
using System.Windows;
using System.Windows.Controls;
using ConversorFilmes.Models;
using ConversorFilmes.ViewModels;
using Microsoft.Win32;

namespace ConversorFilmes.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _viewModel.RequestBrowseSourceFolder += OnBrowseSourceFolder;
        _viewModel.RequestBrowseCustomOutputFolder += OnBrowseCustomOutputFolder;
        _viewModel.RequestBrowseFfmpegFolder += OnBrowseFfmpegFolder;
        _viewModel.RequestAddFiles += OnAddFiles;
        _viewModel.RequestEditTracks += OnEditTracks;
        _viewModel.RequestShutdownCountdown += OnRequestShutdownCountdown;

        Loaded += async (_, _) =>
        {
            _ = _viewModel.DetectHardwareAsync();

            if (!string.IsNullOrWhiteSpace(_viewModel.SourceFolder) && Directory.Exists(_viewModel.SourceFolder))
            {
                await _viewModel.ScanSourceFolderAsync();
            }
        };
    }

    private async void OnBrowseSourceFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Selecione a pasta onde estão os filmes (.mkv)",
            InitialDirectory = Directory.Exists(_viewModel.SourceFolder) ? _viewModel.SourceFolder : string.Empty
        };

        if (dialog.ShowDialog(this) == true)
        {
            await _viewModel.SetSourceFolderAndScanAsync(dialog.FolderName);
        }
    }

    private void OnBrowseCustomOutputFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Selecione a pasta de destino para os arquivos .mp4",
            InitialDirectory = Directory.Exists(_viewModel.CustomOutputFolder)
                ? _viewModel.CustomOutputFolder
                : (Directory.Exists(_viewModel.SourceFolder) ? _viewModel.SourceFolder : string.Empty)
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.CustomOutputFolder = dialog.FolderName;
        }
    }

    private void OnBrowseFfmpegFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Selecione a pasta do FFmpeg (onde ficam ffmpeg.exe e ffprobe.exe)"
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.SetCustomFfmpegDirectory(dialog.FolderName);
        }
    }

    private async void OnAddFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Adicionar arquivos MKV",
            Filter = "Arquivos MKV (*.mkv)|*.mkv|Todos os arquivos (*.*)|*.*",
            Multiselect = true,
            InitialDirectory = Directory.Exists(_viewModel.SourceFolder) ? _viewModel.SourceFolder : string.Empty
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
        {
            await _viewModel.AddFilesAsync(dialog.FileNames);
        }
    }

    private void OnEditTracks(VideoFileItem item)
    {
        var dlg = new TracksDialog(item) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            item.HasCustomTrackSelection = true;
            item.RefreshTracksSummary();
        }
    }

    private void OnRequestShutdownCountdown()
    {
        var dlg = new ShutdownCountdownDialog { Owner = this };
        var shouldShutdown = dlg.ShowDialog() == true;
        if (!shouldShutdown)
        {
            _viewModel.AppendLog("🛑 Desligamento automático cancelado pelo usuário.");
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && _viewModel.IsNotConverting)
        {
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            await _viewModel.HandleDroppedPathsAsync(paths);
        }
    }

    private void LogTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        LogTextBox.ScrollToEnd();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_viewModel.IsConverting)
        {
            var answer = MessageBox.Show(
                this,
                "Uma conversão está em andamento. Deseja cancelar e fechar o programa?",
                "Conversão em andamento",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _viewModel.CancelConversionCommand.Execute(null);
        }

        base.OnClosing(e);
    }
}
