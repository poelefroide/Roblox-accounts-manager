using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace RobloxManager;

public partial class MainWindow : Window
{
    readonly Store _store;
    readonly ObservableCollection<Account> _accounts;
    bool _launching;

    internal MainWindow(Store store)
    {
        InitializeComponent();
        _store = store;
        _accounts = new(store.Accounts);
        List.ItemsSource = _accounts;
        Place.Text = store.Place;
        foreach (var account in _accounts) LoadAvatar(account);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Refresh();
        Closing += (_, _) => Save();
        // No focus outline, whichever key would reveal it. Tab is off too: it would move an invisible focus.
        PreviewGotKeyboardFocus += (_, e) => { if (e.NewFocus is FrameworkElement element) element.FocusVisualStyle = null; };
        PreviewKeyDown += (_, e) => e.Handled = e.Key == Key.Tab;
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HideIcon(this);
    }

    // WPF has no "no icon" option: the dialog-frame style without an icon makes Windows drop it and left-align the title.
    // The taskbar then falls back to the icon of the exe.
    internal static void HideIcon(Window target)
    {
        const int exStyle = -20, dialogFrame = 0x1, setIcon = 0x80;
        const uint noSizeMoveZOrderActivateFrameChanged = 0x37;
        var window = new WindowInteropHelper(target).Handle;
        SetWindowLong(window, exStyle, GetWindowLong(window, exStyle) | dialogFrame);
        SendMessage(window, setIcon, 0, 0);
        SendMessage(window, setIcon, 1, 0);
        SetWindowPos(window, 0, 0, 0, 0, 0, noSizeMoveZOrderActivateFrameChanged);
    }

    void Refresh()
    {
        Warning.Visibility = Roblox.AcquireLocks() ? Visibility.Collapsed : Visibility.Visible;
        var running = Roblox.RunningIds();
        foreach (var account in _accounts)
            if (account.ProcessId is int id && !running.Contains(id))
            {
                account.ProcessId = null;
                account.Status = "Hors ligne";
            }
        Empty.Visibility = _accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = $"Comptes : {_accounts.Count}  ·  En jeu : {_accounts.Count(a => a.IsRunning)}";
    }

    bool Save()
    {
        _store.Accounts = [.. _accounts];
        _store.Place = Place.Text.Trim();
        try
        {
            _store.Save();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossible d'enregistrer les comptes : " + ex.Message, Title);
            return false;
        }
    }

    static async void LoadAvatar(Account account)
    {
        try { account.Avatar = await Roblox.GetAvatar(account.Id); }
        catch { } // cosmetic: the initial stays visible
    }

    static Account AccountOf(object sender) => (Account)((FrameworkElement)sender).DataContext;

    void ShowAdd(object sender, RoutedEventArgs e)
    {
        AddError.Text = "";
        AddChoice.Visibility = Visibility.Visible;
        AddCookie.Visibility = AddButton.Visibility = Visibility.Collapsed;
        AddPanel.Visibility = Visibility.Visible;
    }

    void ShowCookie(object sender, RoutedEventArgs e)
    {
        AddChoice.Visibility = Visibility.Collapsed;
        AddCookie.Visibility = AddButton.Visibility = Visibility.Visible;
        Cookie.Focus();
    }

    void HideAdd(object sender, RoutedEventArgs e)
    {
        Cookie.Clear();
        AddPanel.Visibility = Visibility.Collapsed;
    }

    async void AddByLogin(object sender, RoutedEventArgs e)
    {
        HideAdd(sender, e);
        var login = new LoginWindow { Owner = this };
        if (login.ShowDialog() != true)
        {
            if (login.Error != null) Message.Text = login.Error;
            return;
        }
        Message.Text = "Connexion réussie, récupération du compte...";
        try { await AddAccount(login.Session); }
        catch (Exception ex) { Message.Text = "Impossible d'ajouter le compte : " + ex.Message; }
    }

    async void AddByCookie(object sender, RoutedEventArgs e)
    {
        var cookie = Cookie.Password.Trim().Trim('"');
        if (cookie.Length == 0)
        {
            AddError.Text = "Colle d'abord le cookie.";
            return;
        }
        AddButton.IsEnabled = false;
        AddError.Text = "";
        try
        {
            await AddAccount(cookie);
            ClearClipboard(cookie);
            HideAdd(sender, e);
        }
        catch (UnauthorizedAccessException) { AddError.Text = "Cookie refusé ou expiré. Copie-le à nouveau en entier."; }
        catch (Exception ex) { AddError.Text = ex.Message; }
        finally { AddButton.IsEnabled = true; }
    }

    async Task AddAccount(string cookie)
    {
        var (id, name, displayName) = await Roblox.GetUser(cookie);
        var account = _accounts.FirstOrDefault(a => a.Id == id);
        if (account == null)
        {
            account = new Account { Id = id, Name = name, DisplayName = displayName };
            _accounts.Add(account);
            LoadAvatar(account);
        }
        account.EncryptedCookie = Store.Encrypt(cookie);
        if (Save()) Message.Text = $"{name} est enregistré.";
        Refresh();
    }

    static void ClearClipboard(string cookie)
    {
        try
        {
            if (Clipboard.GetText().Trim().Trim('"') == cookie) Clipboard.Clear();
        }
        catch (ExternalException) { } // another program is holding the clipboard
    }

    void Remove(object sender, RoutedEventArgs e)
    {
        var account = AccountOf(sender);
        if (MessageBox.Show(this, $"Retirer {account.Name} du manager ? Sa connexion enregistrée sera effacée.", Title,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _accounts.Remove(account);
        Save();
        Refresh();
    }

    void ShowSettings(object sender, RoutedEventArgs e)
    {
        var account = AccountOf(sender);
        var current = account.Settings ?? new(9999, 10, 100);
        SettingsPanel.DataContext = account;
        SettingsTitle.Text = "Réglages de " + account.Name;
        OwnSettings.IsChecked = account.Settings != null;
        Fps.Text = current.Fps.ToString();
        Quality.Value = current.Quality;
        Volume.Value = current.Volume / 10; // 0-10 like the Roblox menu, stored in percent
        SettingsError.Text = "";
        SettingsPanel.Visibility = Visibility.Visible;
    }

    void HideSettings(object sender, RoutedEventArgs e) => SettingsPanel.Visibility = Visibility.Collapsed;

    void SaveSettings(object sender, RoutedEventArgs e)
    {
        var account = (Account)SettingsPanel.DataContext;
        if (OwnSettings.IsChecked == true)
        {
            if (!int.TryParse(Fps.Text, out var fps) || fps < 10)
            {
                SettingsError.Text = "Les FPS doivent être un nombre entre 10 et 9999.";
                return;
            }
            try { _store.DefaultSettings ??= PlayerSettings.ReadCurrent(); }
            catch (Exception ex)
            {
                SettingsError.Text = "Réglages Roblox actuels illisibles : " + ex.Message;
                return;
            }
            account.Settings = new(fps, (int)Quality.Value, (int)Volume.Value * 10);
        }
        else account.Settings = null;
        if (Save()) Message.Text = $"Réglages de {account.Name} enregistrés.";
        HideSettings(sender, e);
    }

    void CloseGame(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AccountOf(sender).ProcessId is int id) Roblox.Close(id);
        }
        catch (Exception ex) { Message.Text = "Impossible de fermer le jeu : " + ex.Message; }
    }

    async void LaunchOne(object sender, RoutedEventArgs e) => await Launch([AccountOf(sender)]);

    async void LaunchSelected(object sender, RoutedEventArgs e) =>
        await Launch([.. _accounts.Where(a => a.Selected && !a.IsRunning)]);

    // One at a time: the new Roblox window is how we know which process belongs to which account.
    async Task Launch(List<Account> accounts)
    {
        if (_launching)
        {
            Message.Text = "Un lancement est déjà en cours.";
            return;
        }
        if (Roblox.ParsePlace(Place.Text) is not string place)
        {
            Message.Text = "Colle le lien d'un jeu (roblox.com/games/...) ou son Place ID.";
            Place.Focus();
            return;
        }
        if (accounts.Count == 0)
        {
            Message.Text = "Coche au moins un compte qui n'est pas déjà en jeu.";
            return;
        }

        _launching = true;
        LaunchButton.IsEnabled = false;
        Save();
        var errors = new List<string>();
        var outdated = false;
        foreach (var account in accounts)
        {
            account.Status = "Lancement...";
            Message.Text = $"Lancement de {account.Name}...";
            try
            {
                var (id, upToDate) = await Roblox.Launch(Store.Decrypt(account.EncryptedCookie), place, account.Settings ?? _store.DefaultSettings);
                account.ProcessId = id;
                account.Status = "En jeu";
                if (!upToDate) outdated = true;
            }
            catch (Exception ex)
            {
                account.Status = "Échec";
                errors.Add($"{account.Name} : {ex.Message}");
            }
        }
        if (outdated) errors.Add("Roblox n'est pas à jour. Si le jeu refuse de s'ouvrir, lance Roblox une fois normalement pour le mettre à jour.");
        Message.Text = errors.Count == 0 ? "Lancement terminé." : string.Join("\n", errors);
        _launching = false;
        LaunchButton.IsEnabled = true;
        Refresh();
    }
}
