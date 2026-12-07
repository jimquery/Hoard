using System.Windows;
using System.Windows.Controls;
using Hoard.Desktop.ViewModels;

namespace Hoard.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        VersionText.Text = $"Hoard {typeof(SettingsView).Assembly.GetName().Version?.ToString(3) ?? "dev"}";
        Loaded += async (_, _) =>
        {
            if (DataContext is not SettingsViewModel vm) return;
            await vm.LoadEmailAsync();
            try { await vm.Investments.LoadAsync(); } catch (Exception ex) { vm.Investments.Status = ex.Message; }
        };
    }

    private void OnSmtpPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm) vm.SmtpPassword = SmtpPasswordBox.Password;
    }

    private SettingsViewModel Vm => (SettingsViewModel)DataContext;

    private void OnDbPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm) vm.DbPassword = DbPasswordBox.Password;
    }

    /// <summary>
    /// Plaid update mode with additional consented products: the user allows investment data for this institution in
    /// the browser; then downloads switch on and the institution syncs (holdings and 24 months of activity).
    /// </summary>
    private async void OnAddInvestmentsClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not InvestmentInstitutionItem item) return;
        var inv = Vm.Investments;
        var owner = Window.GetWindow(this);
        const string title = "Hoard - Add investment data";
        try
        {
            var (session, keys) = await inv.InstitutionService.StartPlaidInvestmentsConsentAsync(item.Id);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(session.HostedLinkUrl) { UseShellExecute = true });
            MessageBox.Show(owner, $"Plaid Link is open in your browser. Sign in to {item.Name} there and allow investment data, then click OK.",
                title, MessageBoxButton.OK, MessageBoxImage.Information);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var status = await inv.InstitutionService.WaitForPlaidLinkAsync(keys, session.LinkToken, updateMode: true, cts.Token);
            if (status.State != Hoard.Core.Providers.Plaid.PlaidLinkState.Succeeded)
            {
                MessageBox.Show(owner, status.Message ?? "Plaid Link was closed before finishing.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            await inv.InstitutionService.EnableInvestmentsAsync(item.Id);
            inv.IsBusy = true;
            inv.Status = $"Downloading investment data from {item.Name}…";
            var r = await inv.Sync.SyncInstitutionAsync(item.Id);
            inv.Status = r.Error ?? $"Investment data downloaded from {item.Name}.";
            await inv.RefreshItemAsync(item);
            inv.NotifyDataChanged();
        }
        catch (OperationCanceledException)
        {
            MessageBox.Show(owner, "Plaid has not reported the sign-in as finished yet. Try again once you have completed it in the browser.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { inv.IsBusy = false; }
    }

    private void OnCreateDemoClick(object sender, RoutedEventArgs e)
    {
        var vm = new DemoDatabaseViewModel(Vm.Settings, Vm.Protector, Vm.CurrentDbPassword());
        var dlg = new DemoDatabaseWindow { Owner = Window.GetWindow(this), DataContext = vm };
        dlg.ShowDialog();
    }
}
