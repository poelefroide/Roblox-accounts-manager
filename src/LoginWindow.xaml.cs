using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace RobloxManager;

/// <summary>Shows Roblox's own login page and returns the session it creates. Captcha and two-step codes work as usual.</summary>
public partial class LoginWindow : Window
{
    readonly string _folder = Path.Combine(Path.GetTempPath(), "RobloxManager-" + Guid.NewGuid().ToString("N"));
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public string Session { get; private set; } = "";
    public string? Error { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Web.Dispose();
        };
        _timer.Tick += (_, _) => CheckSession();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MainWindow.HideIcon(this);
    }

    async void Start()
    {
        try
        {
            // New folder and private mode each time: accounts never mix, and the login is not kept on disk.
            var environment = await CoreWebView2Environment.CreateAsync(null, _folder);
            environment.BrowserProcessExited += (_, _) => DeleteFolder();
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await Web.EnsureCoreWebView2Async(environment, options);

            var core = Web.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.NavigationStarting += (_, e) => e.Cancel = !IsRoblox(e.Uri);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.SourceChanged += (_, _) => Address.Text = new Uri(core.Source).GetLeftPart(UriPartial.Path);
            core.Navigate("https://www.roblox.com/login");
            _timer.Start();
        }
        catch (ObjectDisposedException) { } // closed while it was opening
        catch (Exception ex)
        {
            Error = ex is WebView2RuntimeNotFoundException
                ? "Il manque Microsoft Edge WebView2 sur ce PC. Installe-le depuis le site de Microsoft, ou ajoute le compte par cookie."
                : "Impossible d'ouvrir la page de connexion : " + ex.Message;
            if (IsLoaded) Close();
        }
    }

    /// <summary>Passwords are typed here, so the page can never leave roblox.com.</summary>
    internal static bool IsRoblox(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host == "roblox.com" || uri.Host.EndsWith(".roblox.com"));

    async void CheckSession()
    {
        try
        {
            var cookies = await Web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com/");
            if (!_timer.IsEnabled || cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY" && c.Value != "") is not { } cookie) return;
            _timer.Stop();
            Session = cookie.Value;
            DialogResult = true;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or NullReferenceException) { } // closed during the check
    }

    void DeleteFolder()
    {
        try { Directory.Delete(_folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // only empty browser files: private mode keeps the login in memory
    }
}
