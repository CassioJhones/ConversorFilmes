using System.Windows;
using ConversorFilmes.Models;

namespace ConversorFilmes.Views;

public partial class TracksDialog : Window
{
    private readonly VideoFileItem _item;
    private readonly List<bool> _originalSelections;

    public TracksDialog(VideoFileItem item)
    {
        InitializeComponent();
        _item = item;
        _originalSelections = item.Streams.Select(s => s.IsSelected).ToList();

        FileTitleText.Text = item.FileName;
        StreamsListBox.ItemsSource = item.Streams;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _item.Streams.Count && i < _originalSelections.Count; i++)
        {
            _item.Streams[i].IsSelected = _originalSelections[i];
        }
        DialogResult = false;
        Close();
    }
}
