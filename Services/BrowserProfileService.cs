using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace Dock.Services;

/// <summary>Perfil de um navegador baseado em Chromium.</summary>
public sealed record BrowserProfile(
    string Browser,
    string UserDataDirectory,
    string Directory,
    string DisplayName,
    string Badge,
    Color BadgeColor,
    int AvatarIndex);

/// <summary>
/// Identifica perfis de navegadores Chromium pelo diretório de dados e pelo
/// argumento <c>--profile-directory</c>. Os nomes e avatares vêm do arquivo
/// <c>Local State</c> do próprio navegador.
/// </summary>
public static class BrowserProfileService
{
    private static readonly string[] Supported =
    {
        "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe", "opera_gx.exe"
    };

    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x4C, 0x8D, 0xFF),
        Color.FromRgb(0x8C, 0xE3, 0x6F),
        Color.FromRgb(0xFF, 0xB4, 0x54),
        Color.FromRgb(0xC7, 0x8B, 0xFF),
        Color.FromRgb(0xFF, 0x7A, 0x9C),
        Color.FromRgb(0x4D, 0xD0, 0xC8),
        Color.FromRgb(0xF2, 0x9D, 0x38),
        Color.FromRgb(0xA7, 0xB8, 0xFF)
    };

    private sealed record LocalStateCache(DateTime WriteTimeUtc, Dictionary<string, (string Name, int Avatar)> Profiles, string? LastUsed);

    private static readonly ConcurrentDictionary<string, LocalStateCache> StateCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, BrowserProfile> ProfileCache = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedBrowser(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        string file = Path.GetFileName(exePath);
        return Supported.Any(name => name.Equals(file, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolve o perfil a partir do caminho do executável e da linha de comando.
    /// Retorna <c>null</c> quando o aplicativo não é um navegador com perfis.
    /// </summary>
    public static BrowserProfile? Resolve(string? exePath, string? commandLine)
    {
        if (!IsSupportedBrowser(exePath)) return null;

        string browser = BrowserDisplayName(exePath!);
        string? userData = ArgumentValue(commandLine, "--user-data-dir");
        userData = NormalizeDirectory(userData) ?? DefaultUserDataDirectory(browser);
        if (string.IsNullOrWhiteSpace(userData)) return null;

        string? directory = ArgumentValue(commandLine, "--profile-directory");
        directory = NormalizeProfileDirectory(directory);

        // O processo principal do Chrome recebe --profile-directory, mas versões
        // antigas e alguns lançamentos por terceiros não repassam o argumento.
        string? lastUsed = null;
        var state = LoadLocalState(userData, out lastUsed);
        directory ??= lastUsed;
        directory ??= "Default";

        string name = directory;
        int avatar = 0;
        if (state != null && state.TryGetValue(directory, out var info))
        {
            if (!string.IsNullOrWhiteSpace(info.Name)) name = info.Name.Trim();
            avatar = info.Avatar;
        }

        if (string.IsNullOrWhiteSpace(name))
            name = directory.Equals("Default", StringComparison.OrdinalIgnoreCase) ? "Padrão" : directory;

        string cacheKey = userData.ToLowerInvariant() + "|" + directory.ToLowerInvariant() + "|" + name;
        return ProfileCache.GetOrAdd(cacheKey, _ => new BrowserProfile(
            browser,
            userData,
            directory,
            name,
            BuildBadge(name, directory),
            Palette[Math.Abs(avatar) % Palette.Length],
            avatar));
    }

    /// <summary>Resolve o perfil apenas pelos argumentos de um atalho.</summary>
    public static BrowserProfile? ResolveFromArguments(string? exePath, string? arguments)
    {
        if (!IsSupportedBrowser(exePath)) return null;
        return Resolve(exePath, arguments);
    }

    public static string? ProfileDirectoryFromArguments(string? arguments) =>
        NormalizeProfileDirectory(ArgumentValue(arguments, "--profile-directory"));

    public static string? UserDataDirectoryFromArguments(string? arguments) =>
        NormalizeDirectory(ArgumentValue(arguments, "--user-data-dir"));

    /// <summary>
    /// Garante que a linha de comando de lançamento contenha o perfil e o
    /// diretório de dados corretos, sem duplicar argumentos existentes.
    /// </summary>
    public static string? ComposeArguments(
        string? existing, string? profileDirectory, string? userDataDirectory)
    {
        var parts = new List<string>();

        if (!string.IsNullOrWhiteSpace(existing))
            parts.Add(existing.Trim());

        if (!string.IsNullOrWhiteSpace(profileDirectory) &&
            string.IsNullOrWhiteSpace(ArgumentValue(existing, "--profile-directory")))
        {
            parts.Add("--profile-directory=" + Quote(profileDirectory));
        }

        if (!string.IsNullOrWhiteSpace(userDataDirectory) &&
            string.IsNullOrWhiteSpace(ArgumentValue(existing, "--user-data-dir")))
        {
            parts.Add("--user-data-dir=" + Quote(userDataDirectory));
        }

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private static string Quote(string value) =>
        value.Any(char.IsWhiteSpace) ? "\"" + value.Replace("\"", "") + "\"" : value;

    /// <summary>Nome exibido para um perfil, mesmo sem uma instância aberta.</summary>
    public static string DisplayNameFor(string? userDataDirectory, string? profileDirectory, string fallback)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory)) return fallback;

        string? userData = NormalizeDirectory(userDataDirectory);
        if (string.IsNullOrWhiteSpace(userData))
            userData = DefaultUserDataDirectory(GuessBrowserFromName(fallback));

        var state = userData == null ? null : LoadLocalState(userData, out _);
        if (state != null && state.TryGetValue(profileDirectory, out var info) &&
            !string.IsNullOrWhiteSpace(info.Name))
            return info.Name.Trim();

        return profileDirectory.Equals("Default", StringComparison.OrdinalIgnoreCase)
            ? "Padrão"
            : profileDirectory;
    }

    /// <summary>
    /// Localiza um perfil pelo nome exibido. Útil quando o Chrome hospeda
    /// janelas de perfis diferentes no mesmo processo: o nome aparece na
    /// interface (botão de perfil) e é convertido de volta para o diretório.
    /// </summary>
    public static BrowserProfile? FindByName(
        string? exePath, string? userDataDirectory, string? displayName)
    {
        if (!IsSupportedBrowser(exePath) || string.IsNullOrWhiteSpace(displayName))
            return null;

        string browser = BrowserDisplayName(exePath);
        string? userData = NormalizeDirectory(userDataDirectory) ??
                           DefaultUserDataDirectory(browser);
        if (string.IsNullOrWhiteSpace(userData)) return null;

        var state = LoadLocalState(userData, out _);
        if (state == null) return null;

        string wanted = displayName.Trim();
        string? directory = null;
        int avatar = 0;
        int matches = 0;

        foreach (var entry in state)
        {
            if (!string.Equals(entry.Value.Name?.Trim(), wanted,
                    StringComparison.CurrentCultureIgnoreCase))
                continue;

            matches++;
            directory = entry.Key;
            avatar = entry.Value.Avatar;
        }

        if (directory == null || matches != 1) return null;

        string cacheKey = userData.ToLowerInvariant() + "|" + directory.ToLowerInvariant() +
                          "|" + wanted;
        return ProfileCache.GetOrAdd(cacheKey, _ => new BrowserProfile(
            browser,
            userData,
            directory,
            wanted,
            BuildBadge(wanted, directory),
            Palette[Math.Abs(avatar) % Palette.Length],
            avatar));
    }

    public static string BrowserDisplayName(string? exePath)
    {
        string file = Path.GetFileName(exePath ?? "").ToLowerInvariant();
        return file switch
        {
            "msedge.exe" => "Edge",
            "brave.exe" => "Brave",
            "vivaldi.exe" => "Vivaldi",
            "opera.exe" or "opera_gx.exe" => "Opera",
            _ => "Chrome"
        };
    }

    public static string BuildBadge(string displayName, string directory)
    {
        var letters = new List<char>();

        // Prefere as iniciais das palavras ("Pessoa 1" -> "P1").
        string[] words = (displayName ?? "")
            .Split(new[] { ' ', '-', '_', '.', '/', '\\', '(', ')' },
                StringSplitOptions.RemoveEmptyEntries);

        foreach (string word in words)
        {
            char letter = word.FirstOrDefault(char.IsLetterOrDigit);
            if (letter == '\0') continue;
            letters.Add(char.ToUpperInvariant(letter));
            if (letters.Count == 2) break;
        }

        if (letters.Count < 2)
        {
            foreach (char c in (displayName ?? "").Where(char.IsLetterOrDigit))
            {
                char upper = char.ToUpperInvariant(c);
                if (letters.Count > 0 && letters[0] == upper) continue;
                letters.Add(upper);
                if (letters.Count == 2) break;
            }
        }

        if (letters.Count == 0)
        {
            string clean = new(directory.Where(char.IsLetterOrDigit).ToArray());
            if (clean.Length > 0) letters.Add(char.ToUpperInvariant(clean[0]));
        }

        return letters.Count == 0 ? "•" : new string(letters.ToArray());
    }

    public static Color ColorForProfile(string? profileDirectory, int avatar = 0)
    {
        if (avatar != 0) return Palette[Math.Abs(avatar) % Palette.Length];
        int hash = 0;
        foreach (char c in profileDirectory ?? "") hash = (hash * 31 + c) & 0x7FFFFFFF;
        return Palette[hash % Palette.Length];
    }

    // -----------------------------------------------------------------
    // Local State
    // -----------------------------------------------------------------

    private static Dictionary<string, (string Name, int Avatar)>? LoadLocalState(string userDataDirectory, out string? lastUsed)
    {
        lastUsed = null;
        try
        {
            string path = Path.Combine(userDataDirectory, "Local State");
            if (!File.Exists(path)) return null;

            DateTime writeTime = File.GetLastWriteTimeUtc(path);
            if (StateCache.TryGetValue(path, out LocalStateCache? cached) && cached.WriteTimeUtc == writeTime)
            {
                lastUsed = cached.LastUsed;
                return cached.Profiles;
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            var profiles = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase);

            if (document.RootElement.TryGetProperty("profile", out JsonElement profile))
            {
                if (profile.TryGetProperty("last_used", out JsonElement used) && used.ValueKind == JsonValueKind.String)
                    lastUsed = used.GetString();

                if (profile.TryGetProperty("info_cache", out JsonElement infoCache) &&
                    infoCache.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty entry in infoCache.EnumerateObject())
                    {
                        string name = "";
                        int avatar = 0;

                        if (entry.Value.ValueKind == JsonValueKind.Object)
                        {
                            if (entry.Value.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String)
                                name = n.GetString() ?? "";
                            if (string.IsNullOrWhiteSpace(name) &&
                                entry.Value.TryGetProperty("gaia_name", out JsonElement g) && g.ValueKind == JsonValueKind.String)
                                name = g.GetString() ?? "";
                            if (entry.Value.TryGetProperty("avatar_index", out JsonElement a) && a.TryGetInt32(out int index))
                                avatar = index;
                        }

                        profiles[entry.Name] = (name.Trim(), avatar);
                    }
                }
            }

            var result = new LocalStateCache(writeTime, profiles, lastUsed);
            StateCache[path] = result;
            return profiles;
        }
        catch (Exception ex)
        {
            AppConfig.Log("Falha ao ler o Local State do navegador: " + ex.Message);
            return null;
        }
    }

    // -----------------------------------------------------------------
    // Argumentos
    // -----------------------------------------------------------------

    public static string? ArgumentValue(string? commandLine, string name)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;

        int index = 0;
        while ((index = commandLine.IndexOf(name, index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            int after = index + name.Length;
            if (after < commandLine.Length && commandLine[after] == '=')
            {
                int start = after + 1;
                while (start < commandLine.Length && char.IsWhiteSpace(commandLine[start])) start++;
                if (start >= commandLine.Length) return null;

                if (commandLine[start] == '"')
                {
                    int endQuote = commandLine.IndexOf('"', start + 1);
                    return endQuote > start ? commandLine[(start + 1)..endQuote] : null;
                }

                int end = start;
                while (end < commandLine.Length && !char.IsWhiteSpace(commandLine[end])) end++;
                return commandLine[start..end];
            }

            index = after;
        }

        return null;
    }

    private static string? NormalizeDirectory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
        try
        {
            return Path.GetFullPath(value).TrimEnd('\\');
        }
        catch
        {
            return value.TrimEnd('\\');
        }
    }

    private static string? NormalizeProfileDirectory(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim().Trim('"');
        if (value.EndsWith(".", StringComparison.Ordinal)) value = value[..^1];
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static string? DefaultUserDataDirectory(string browser)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        return browser switch
        {
            "Edge" => Path.Combine(local, @"Microsoft\Edge\User Data"),
            "Brave" => Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"),
            "Vivaldi" => Path.Combine(local, @"Vivaldi\User Data"),
            "Opera" => Path.Combine(roaming, @"Opera Software\Opera Stable"),
            _ => Path.Combine(local, @"Google\Chrome\User Data")
        };
    }

    private static string GuessBrowserFromName(string? name)
    {
        if (name?.Contains("Edge", StringComparison.OrdinalIgnoreCase) == true) return "Edge";
        if (name?.Contains("Brave", StringComparison.OrdinalIgnoreCase) == true) return "Brave";
        if (name?.Contains("Vivaldi", StringComparison.OrdinalIgnoreCase) == true) return "Vivaldi";
        if (name?.Contains("Opera", StringComparison.OrdinalIgnoreCase) == true) return "Opera";
        return "Chrome";
    }
}
