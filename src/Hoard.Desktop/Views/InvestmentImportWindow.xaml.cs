using System.Windows;
using Hoard.Desktop.ViewModels;
using Microsoft.Win32;

namespace Hoard.Desktop.Views;

public partial class InvestmentImportWindow : Wpf.Ui.Controls.FluentWindow
{
    public InvestmentImportWindow()
    {
        InitializeComponent();
    }

    private InvestmentImportViewModel Vm => (InvestmentImportViewModel)DataContext;

    private void OnChooseClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*", Title = "Choose a positions or activity export" };
        if (dlg.ShowDialog(this) == true) Vm.LoadFile(dlg.FileName);
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (await Vm.ImportAsync()) DialogResult = true;
    }
}
