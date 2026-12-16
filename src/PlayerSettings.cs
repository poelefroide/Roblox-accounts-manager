using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RobloxManager;

/// <summary>Roblox keeps one settings file for every client and reads it at startup, so it is rewritten before each launch.</summary>
record PlayerSettings(int Fps, int Quality, int Volume)
{
    static string? FindFile() => new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox"))
        .GetFiles("GlobalBasicSettings_*.xml")
        .Where(f => Regex.IsMatch(f.Name, @"^GlobalBasicSettings_\d+\.xml$")) // not the Studio one
        .MaxBy(f => f.LastWriteTimeUtc)?.FullName;

    public static PlayerSettings? ReadCurrent() => FindFile() is string path ? Read(File.ReadAllText(path)) : null;

    public void WriteCurrent()
    {
        var path = FindFile() ?? throw new FileNotFoundException("Fichier de réglages Roblox introuvable. Lance Roblox une fois normalement.");
        File.WriteAllText(path + ".tmp", Apply(File.ReadAllText(path)));
        File.Move(path + ".tmp", path, true);
    }

    /// <summary>Puts the values back if another client has just saved its own over them.</summary>
    public void RestoreIfChanged()
    {
        try
        {
            if (ReadCurrent() != this) WriteCurrent();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException) { } // being written right now: next check
    }

    public static PlayerSettings Read(string xml)
    {
        var properties = Properties(XDocument.Parse(xml));
        double Get(string name, double missing) =>
            double.TryParse(Find(properties, name)?.Value, CultureInfo.InvariantCulture, out var value) ? value : missing;
        return new((int)Get("FramerateCap", -1), (int)Get("SavedQualityLevel", 0), (int)Math.Round(Get("MasterVolume", 1) * 100));
    }

    public string Apply(string xml)
    {
        var document = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        var properties = Properties(document);
        void Set(string type, string name, object value)
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture)!;
            if (Find(properties, name) is XElement element) element.Value = text;
            else properties.Add(new XElement(type, new XAttribute("name", name), text));
        }
        Set("int", "FramerateCap", Fps);
        Set("token", "SavedQualityLevel", Quality);
        if (Quality > 0) Set("int", "GraphicsQualityLevel", 1 + (Quality - 1) * 20 / 9); // 1-10 in the menu, 1-21 in the engine; 0 is automatic
        Set("float", "MasterVolume", Volume / 100.0);
        var result = document.ToString(SaveOptions.DisableFormatting); // always comes out with Windows line endings
        return xml.Contains("\r\n") ? result : result.Replace("\r\n", "\n");
    }

    static XElement Properties(XDocument document) =>
        document.Descendants("Item").First(i => (string?)i.Attribute("class") == "UserGameSettings").Element("Properties")!;

    static XElement? Find(XElement properties, string name) =>
        properties.Elements().FirstOrDefault(e => (string?)e.Attribute("name") == name);
}
