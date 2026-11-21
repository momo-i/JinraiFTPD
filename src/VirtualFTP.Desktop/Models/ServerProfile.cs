using System.Text.Json;

namespace VirtualFTP.Desktop.Models;

public sealed record ServerProfile(
    Guid Id,
    string Name,
    string BaseUrl,
    string Username,
    string KeyIdentifier,
    bool IsLocalLoopback)
{
    public static bool IsValidHttpsUrl(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class ProfileStore
{
    private readonly string _filePath;

    public ProfileStore(string? filePath = null)
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _filePath = filePath ?? Path.Combine(appData, "VirtualFTP", "profiles.json");
    }

    public async Task<IReadOnlyList<ServerProfile>> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        await using FileStream fs = File.OpenRead(_filePath);
        List<ServerProfile>? list = await JsonSerializer.DeserializeAsync<List<ServerProfile>>(fs, cancellationToken: ct);
        return list ?? [];
    }

    public async Task SaveAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken ct = default)
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await using FileStream fs = File.Create(_filePath);
        await JsonSerializer.SerializeAsync(fs, profiles, cancellationToken: ct);
    }
}

