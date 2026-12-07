using System.ComponentModel;
using System.IO;
using System.Windows;
using Hoard.Desktop.ViewModels;
using Microsoft.Win32;

namespace Hoard.Desktop.Views;

public partial class InvestmentAdvisorWindow : Wpf.Ui.Controls.FluentWindow
{
    public InvestmentAdvisorWindow()
    {
        InitializeComponent();
    }

    private InvestmentAdvisorViewModel Vm => (InvestmentAdvisorViewModel)DataContext;

    private async void OnLoaded(object sender, RoutedEventArgs e) => await Vm.LoadAsync();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (Vm.IsThinking) Vm.StopCommand.Execute(null);
    }

    private void OnSaveAsClick(object sender, RoutedEventArgs e)
    {
        if (Vm.ExportMarkdown() is not { } text) return;
        var dlg = new SaveFileDialog { Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt", FileName = $"Investment plan {DateTime.Today:yyyy-MM-dd}.md" };
        if (dlg.ShowDialog(this) == true) File.WriteAllText(dlg.FileName, text);
    }
}
