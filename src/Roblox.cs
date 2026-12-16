using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RobloxManager;

static class Roblox
{
    static readonly HttpClient Http = CreateClient();
    static Mutex? _mutex, _event;
    static FileStream? _cookieFile;

    static HttpClient CreateClient()
    {
        var http = new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false // a redirect would resend the login cookie to the new address
        }) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        http.DefaultRequestHeaders.Referrer = new Uri("https://www.roblox.com/");
        return http;
    }

    /// <summary>Takes the names Roblox uses to detect another client. False while something else holds them.</summary>
    public static bool AcquireLocks()
    {
        _mutex ??= TryMutex("ROBLOX_singletonMutex");
        _event ??= TryMutex("ROBLOX_singletonEvent");
        try
        {
            // Clients sharing this file overwrite each other's login, which breaks teleports (error 773).
            _cookieFile ??= new FileStream(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Roblox\LocalStorage\RobloxCookies.dat"), FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return _mutex != null && _event != null;
    }

    static Mutex? TryMutex(string name)
    {
        try
        {
            var mutex = new Mutex(true, name, out var created);
            if (created) return mutex;
            mutex.Dispose();
        }
        catch (Exception e) when (e is WaitHandleCannotBeOpenedException or UnauthorizedAccessException) { }
        return null;
    }

    static async Task<HttpResponseMessage> Send(HttpMethod method, string url, string cookie, string? csrf = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Cookie", ".ROBLOSECURITY=" + cookie);
        if (csrf != null) request.Headers.Add("X-CSRF-TOKEN", csrf);
        if (method == HttpMethod.Post) request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new UnauthorizedAccessException("Connexion expirée. Clique sur « Ajouter un compte » et reconnecte-toi à ce compte, ses réglages seront gardés.");
        return response;
    }

    public static async Task<(long Id, string Name, string DisplayName)> GetUser(string cookie)
    {
        using var response = await Send(HttpMethod.Get, "https://users.roblox.com/v1/users/authenticated", cookie);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var user = json.RootElement;
        return (user.GetProperty("id").GetInt64(), user.GetProperty("name").GetString()!, user.GetProperty("displayName").GetString()!);
    }

    public static async Task<string?> GetAvatar(long userId)
    {
        using var json = JsonDocument.Parse(await Http.GetStringAsync(
            $"https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds={userId}&size=150x150&format=Png&isCircular=false"));
        return json.RootElement.GetProperty("data")[0].GetProperty("imageUrl").GetString();
    }

    static async Task<string> GetTicket(string cookie)
    {
        const string url = "https://auth.roblox.com/v1/authentication-ticket";
        // The first call is refused on purpose: its answer carries the CSRF token.
        using var refused = await Send(HttpMethod.Post, url, cookie);
        if (!refused.Headers.TryGetValues("x-csrf-token", out var csrf))
            throw new InvalidOperationException($"Roblox n'a pas donné de jeton CSRF (HTTP {(int)refused.StatusCode}).");
        using var response = await Send(HttpMethod.Post, url, cookie, csrf.First());
        if (!response.Headers.TryGetValues("rbx-authentication-ticket", out var ticket))
            throw new InvalidOperationException($"Roblox a refusé le ticket de connexion (HTTP {(int)response.StatusCode}).");
        return ticket.First();
    }

    public static string? ParsePlace(string text)
    {
        var match = Regex.Match(text.Trim(), @"^(?<id>[0-9]+)$|/games/(?<id>[0-9]+)|[?&]placeId=(?<id>[0-9]+)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["id"].Value : null;
    }

    public static string BuildUri(string ticket, string place, long trackerId, long time)
    {
        var launcher = $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGame&browserTrackerId={trackerId}&placeId={place}&isPlayTogetherGame=false";
        return $"roblox-player:1+launchmode:play+gameinfo:{ticket}+launchtime:{time}+placelauncherurl:{Uri.EscapeDataString(launcher)}" +
               $"+browsertrackerid:{trackerId}+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
    }

    /// <summary>
    /// Finds RobloxPlayerBeta.exe in the Versions folder that Roblox and the bootstrappers keep next to or above their launcher.
    /// It is started directly: bootstrappers ignore a second launch while a game is open and overwrite the account's settings.
    /// </summary>
    static async Task<(string Exe, bool UpToDate)> FindClient()
    {
        using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command");
        var launcher = Regex.Match(key?.GetValue(null) as string ?? "", "^\"([^\"]+)\"").Groups[1].Value;
        using var json = JsonDocument.Parse(await Http.GetStringAsync("https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer"));
        var latest = json.RootElement.GetProperty("clientVersionUpload").GetString();

        for (var folder = Path.GetDirectoryName(launcher); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            if (FindIn(Path.Combine(folder, "Versions"), latest) is { } found) return found;
        throw new FileNotFoundException("RobloxPlayerBeta.exe introuvable. Ouvre Roblox une fois normalement pour l'installer.");
    }

    /// <summary>The latest version if it is installed, otherwise the most recent one there.</summary>
    public static (string Exe, bool UpToDate)? FindIn(string versions, string? latest)
    {
        if (!Directory.Exists(versions)) return null;
        var clients = new DirectoryInfo(versions).GetDirectories()
            .Where(d => File.Exists(Path.Combine(d.FullName, "RobloxPlayerBeta.exe")))
            .OrderByDescending(d => d.Name == latest).ThenByDescending(d => d.LastWriteTimeUtc).ToList();
        return clients.Count == 0 ? null : (Path.Combine(clients[0].FullName, "RobloxPlayerBeta.exe"), clients[0].Name == latest);
    }

    /// <summary>Starts a client and returns its process id once its window is open.</summary>
    public static async Task<(int Id, bool UpToDate)> Launch(string cookie, string place, PlayerSettings? settings)
    {
        var (exe, upToDate) = await FindClient();
        var ticket = await GetTicket(cookie);
        var before = RunningIds();
        var uri = BuildUri(ticket, place, Random.Shared.NextInt64(10_000_000_000, 100_000_000_000), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        settings?.WriteCurrent();
        Process.Start(new ProcessStartInfo(exe, uri) { WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();

        for (var waited = Stopwatch.StartNew(); waited.Elapsed < TimeSpan.FromMinutes(2);)
        {
            await Task.Delay(200);
            settings?.RestoreIfChanged(); // clients already open save this file too, while the new one is about to read it
            foreach (var process in Process.GetProcessesByName("RobloxPlayerBeta"))
                using (process)
                    if (!before.Contains(process.Id) && process.MainWindowHandle != 0)
                        return (process.Id, upToDate);
        }
        throw new TimeoutException("Aucune nouvelle fenêtre Roblox après 2 minutes.");
    }

    public static HashSet<int> RunningIds()
    {
        var ids = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName("RobloxPlayerBeta"))
            using (process) ids.Add(process.Id);
        return ids;
    }

    public static void Close(int id)
    {
        foreach (var process in Process.GetProcessesByName("RobloxPlayerBeta"))
            using (process)
                if (process.Id == id) process.Kill();
    }
}
