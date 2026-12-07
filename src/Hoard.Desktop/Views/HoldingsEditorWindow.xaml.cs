using System.Windows;
using Hoard.Desktop.ViewModels;

namespace Hoard.Desktop.Views;

public partial class HoldingsEditorWindow : Wpf.Ui.Controls.FluentWindow
{
    public HoldingsEditorWindow()
    {
        InitializeComponent();
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (await ((HoldingsEditorViewModel)DataContext).SaveAsync()) DialogResult = true;
    }
}
