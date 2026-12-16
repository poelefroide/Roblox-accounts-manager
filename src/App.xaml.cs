using System.Windows;

namespace RobloxManager;

public partial class App : Application
{
    static Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--test"))
        {
            Shutdown(SelfTest() ? 0 : 1);
            return;
        }
        // Two managers overwrite each other's accounts and settings. The name also finds older versions, the mutex a renamed exe.
        _single = new Mutex(true, "RobloxManager.SingleInstance", out var first);
        if (!first || System.Diagnostics.Process.GetProcessesByName("RobloxManager").Length > 1)
        {
            MessageBox.Show("Un autre Roblox Manager est déjà ouvert. Ferme-le avant d'ouvrir celui-ci.", "Roblox Manager");
            Shutdown(1);
            return;
        }
        try
        {
            new MainWindow(Store.Load()).Show();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or System.IO.IOException or System.Security.Cryptography.CryptographicException)
        {
            // Stop here: going on with an empty list would overwrite the accounts at the next save.
            MessageBox.Show("Le fichier des comptes est illisible. Il n'a pas été modifié.\n\n" + ex.Message, "Roblox Manager");
            Shutdown(1);
        }
    }

    static bool TestStore()
    {
        var store = new Store { Place = "1818", Accounts = [new Account { Id = 1, Name = "PseudoVisible", EncryptedCookie = Store.Encrypt("abc") }] };
        var file = store.Seal();
        var reopened = Store.Open(file);
        return !System.Text.Encoding.UTF8.GetString(file).Contains("Pseudo")
            && reopened.Place == "1818"
            && reopened.Accounts[0].Name == "PseudoVisible"
            && Store.Decrypt(reopened.Accounts[0].EncryptedCookie) == "abc";
    }

    static bool TestSettings()
    {
        const string xml = "<roblox>\n\t<Item class=\"UserGameSettings\">\n\t\t<Properties>\n\t\t\t<int name=\"FramerateCap\">-1</int>\n" +
            "\t\t\t<int name=\"GraphicsQualityLevel\">21</int>\n\t\t\t<float name=\"MasterVolume\">0.5</float>\n" +
            "\t\t\t<string name=\"Other\"></string>\n\t\t\t<token name=\"SavedQualityLevel\">10</token>\n\t\t</Properties>\n\t</Item>\n</roblox>";
        var current = PlayerSettings.Read(xml);
        var changed = new PlayerSettings(30, 1, 20);
        return current == new PlayerSettings(-1, 10, 50)
            && current.Apply(xml) == xml // nothing else in the file moves
            && PlayerSettings.Read(changed.Apply(xml)) == changed
            && changed.Apply(xml).Contains("GraphicsQualityLevel\">1<");
    }

    static bool TestFindClient()
    {
        var root = System.IO.Directory.CreateTempSubdirectory().FullName;
        try
        {
            if (Roblox.FindIn(root + @"\absent", "v1") != null || Roblox.FindIn(root, "v1") != null) return false;
            foreach (var version in new[] { "v1", "v2" })
            {
                System.IO.Directory.CreateDirectory($@"{root}\{version}");
                System.IO.File.WriteAllText($@"{root}\{version}\RobloxPlayerBeta.exe", "");
            }
            System.IO.Directory.CreateDirectory(root + @"\v3"); // unfinished install, no exe
            System.IO.Directory.SetLastWriteTimeUtc(root + @"\v1", DateTime.UtcNow.AddDays(-1));
            return Roblox.FindIn(root, "v1") == ($@"{root}\v1\RobloxPlayerBeta.exe", true)
                && Roblox.FindIn(root, "v3") == ($@"{root}\v2\RobloxPlayerBeta.exe", false);
        }
        finally { System.IO.Directory.Delete(root, true); }
    }

    static bool TestLoginAddress() =>
        LoginWindow.IsRoblox("https://www.roblox.com/login")
        && !LoginWindow.IsRoblox("http://www.roblox.com/login")
        && !LoginWindow.IsRoblox("https://roblox.com.pirate.example/login")
        && !LoginWindow.IsRoblox("https://fauxroblox.com/login")
        && !LoginWindow.IsRoblox("https://www.roblox.com@pirate.example/login");

    static bool SelfTest() =>
        TestLoginAddress() &&
        TestStore()
        && TestSettings()
        && TestFindClient()
        && Roblox.ParsePlace(" 1818 ") == "1818"
        && Roblox.ParsePlace("https://www.roblox.com/fr/games/1818/Crossroads?x=2") == "1818"
        && Roblox.ParsePlace("https://www.roblox.com/games/start?placeId=1818") == "1818"
        && Roblox.ParsePlace("bonjour 12") == null
        && Roblox.ParsePlace("") == null
        && Roblox.BuildUri("T", "1818", 5, 9).Contains("+gameinfo:T+launchtime:9+placelauncherurl:https%3A%2F%2Fassetgame.roblox.com")
        && Roblox.BuildUri("T", "1818", 5, 9).Contains("placeId%3D1818%26");
}
