using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobloxManager;

class Account : INotifyPropertyChanged
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string EncryptedCookie { get; set; } = "";
    public bool Selected { get; set; } = true;
    public PlayerSettings? Settings { get; set; }

    [JsonIgnore] public string Initial => DisplayName.Length > 0 ? DisplayName[..1].ToUpper() : "?";
    [JsonIgnore] public string? Avatar { get; set => Set(ref field, value); }
    [JsonIgnore] public string Status { get; set => Set(ref field, value); } = "Hors ligne";
    [JsonIgnore] public int? ProcessId { get; set { Set(ref field, value); Changed(nameof(IsRunning)); } }
    [JsonIgnore] public bool IsRunning => ProcessId != null;

    public event PropertyChangedEventHandler? PropertyChanged;
    void Changed(string? name) => PropertyChanged?.Invoke(this, new(name));
    void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        field = value;
        Changed(name);
    }
}

class Store
{
    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxManager", "data.bin");

    public string Place { get; set; } = "";
    public List<Account> Accounts { get; set; } = [];
    /// <summary>Roblox settings from before any account had its own: other accounts get them back.</summary>
    public PlayerSettings? DefaultSettings { get; set; }

    public static Store Load() => File.Exists(FilePath) ? Open(File.ReadAllBytes(FilePath)) : new();

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // Write aside then swap, so a crash never leaves a half-written account file.
        File.WriteAllBytes(FilePath + ".tmp", Seal());
        File.Move(FilePath + ".tmp", FilePath, true);
    }

    // The whole file is encrypted, names included. DPAPI: only this Windows user can decrypt it.
    public byte[] Seal() => ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this), null, DataProtectionScope.CurrentUser);

    public static Store Open(byte[] file) =>
        JsonSerializer.Deserialize<Store>(ProtectedData.Unprotect(file, null, DataProtectionScope.CurrentUser))!;

    // Cookies have their own layer, so they stay encrypted in memory until a launch needs them.
    public static string Encrypt(string text) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    public static string Decrypt(string text) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
}
