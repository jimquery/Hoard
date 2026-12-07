using Hoard.Desktop.ViewModels;

namespace Hoard.Desktop.Views;

public partial class AiCategorizeWindow : Wpf.Ui.Controls.FluentWindow
{
    public AiCategorizeWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await ((AiCategorizeViewModel)DataContext).LoadAsync();
        // Closing mid-run stops the run (nothing is changed until Apply).
        Closing += (_, _) => ((AiCategorizeViewModel)DataContext).StopCommand.Execute(null);
    }
}
