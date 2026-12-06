using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Hoard.Desktop.Reports;
using Hoard.Desktop.Services;
using Microsoft.Web.WebView2.Core;

namespace Hoard.Desktop.Controls;

/// <summary>
/// Hosts the ECharts dashboards (Reports/Web) in a WebView2 and connects the page to an <see cref="IWebDashboardBridge"/>
/// (the control's DataContext). Used by the Dashboard and Reports pages.
/// </summary>
public partial class WebDashboardHost : UserControl
{
    /// <summary>The dashboards are served from the install folder under this host name (never a network request).</summary>
    private const string DashboardHost = "hoard.reports";

    private IWebDashboardBridge? _bridge;
    private bool _initStarted;

    public WebDashboardHost()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as IWebDashboardBridge);
        // The browser starts the first time the control is actually shown, not when the main window builds its pages.
        IsVisibleChanged += async (_, e) => { if (e.NewValue is true) await InitializeAsync(); };
    }

    private void Attach(IWebDashboardBridge? bridge)
    {
        if (_bridge is not null) _bridge.PostToWeb -= OnPostToWeb;
        _bridge = bridge;
        if (_bridge is not null) _bridge.PostToWeb += OnPostToWeb;
    }

    private async Task InitializeAsync()
    {
        if (_initStarted) return;
        _initStarted = true;
        try
        {
            // The browser profile lives under the user's local app data: the install folder is not writable.
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hoard", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userData);
            Browser.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            await Browser.EnsureCoreWebView2Async(env);

            var core = Browser.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = Debugger.IsAttached;
            settings.AreDefaultContextMenusEnabled = Debugger.IsAttached;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = true;
            settings.AreBrowserAcceleratorKeysEnabled = Debugger.IsAttached; // no F5 page reloads or Ctrl+P in the app
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;

            var root = Path.Combine(AppContext.BaseDirectory, "Reports", "Web");
            core.SetVirtualHostNameToFolderMapping(DashboardHost, root, CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += OnWebMessageReceived;
            // The dashboards are self-contained: anything that tries to leave the local host opens in the default browser instead.
            core.NavigationStarting += (_, e) =>
            {
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Host != DashboardHost)
                {
                    e.Cancel = true;
                    if (uri.Scheme is "https" or "http") OpenExternal(uri);
                }
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") OpenExternal(uri);
            };
            core.ProcessFailed += (_, e) => ErrorLog.Write(new InvalidOperationException($"WebView2 process failed: {e.ProcessFailedKind}"), "Dashboards");
            core.Navigate($"https://{DashboardHost}/index.html");
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            ShowUnavailable("Windows normally includes it. Install it, then restart Hoard.", ex);
        }
        catch (Exception ex)
        {
            ShowUnavailable(ex.Message, ex);
        }
    }

    private void ShowUnavailable(string message, Exception ex)
    {
        ErrorLog.Write(ex, "Dashboards");
        Browser.Visibility = Visibility.Collapsed;
        UnavailableText.Text = message;
        Unavailable.Visibility = Visibility.Visible;
    }

    private static void OpenExternal(Uri uri)
    {
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) { ErrorLog.Write(ex, "Dashboard link"); }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Only the local dashboard may talk to Hoard.
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var source) || source.Host != DashboardHost || _bridge is null) return;
        string json;
        try { json = e.WebMessageAsJson; }
        catch (Exception) { return; }
        try { await _bridge.HandleWebMessageAsync(json); }
        catch (Exception ex) { ErrorLog.Write(ex, "Dashboards"); }
    }

    private void OnPostToWeb(string json)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => OnPostToWeb(json)); return; }
        try { Browser.CoreWebView2?.PostWebMessageAsJson(json); }
        catch (Exception ex) { ErrorLog.Write(ex, "Dashboards"); }
    }
}
