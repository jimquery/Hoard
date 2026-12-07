using System.Windows;
using System.Windows.Controls;
using Hoard.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Hoard.Desktop.Views;

public partial class InvestmentsView : UserControl
{
    public InvestmentsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Wire();
    }

    private Window Owner => Window.GetWindow(this)!;

    private void Wire()
    {
        if (DataContext is not InvestmentsViewModel vm) return;
        vm.OpenAdvisor = () =>
        {
            var dlg = new InvestmentAdvisorWindow { Owner = Owner, DataContext = App.Services.GetRequiredService<InvestmentAdvisorViewModel>() };
            dlg.ShowDialog();
            return vm.LoadAsync();
        };
        vm.OpenManualAccount = async () =>
        {
            var editor = App.Services.GetRequiredService<HoldingsEditorViewModel>();
            await editor.StartNewAccountAsync();
            if (new HoldingsEditorWindow { Owner = Owner, DataContext = editor }.ShowDialog() == true) await Changed(vm);
        };
        vm.OpenEditHoldings = async () =>
        {
            var editor = App.Services.GetRequiredService<HoldingsEditorViewModel>();
            await editor.StartEditAsync();
            if (new HoldingsEditorWindow { Owner = Owner, DataContext = editor }.ShowDialog() == true) await Changed(vm);
        };
        vm.OpenImport = async () =>
        {
            var import = App.Services.GetRequiredService<InvestmentImportViewModel>();
            await import.LoadAsync();
            if (new InvestmentImportWindow { Owner = Owner, DataContext = import }.ShowDialog() == true) await Changed(vm);
        };
    }

    private static async Task Changed(InvestmentsViewModel vm)
    {
        await vm.LoadAsync();
        vm.NotifyDataChanged();
    }
}
