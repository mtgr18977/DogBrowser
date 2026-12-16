using System.Text.Json;
using System.Text.Json.Serialization;

namespace DogBrowser.Core.Profiles;

/// <summary>
/// A browser profile: its own farejadas, history, downloads, settings, cookies and sign-ins.
/// <see cref="ConfPath"/> optionally links it to a .conf file that it reads at start and keeps up to date.
/// </summary>
public sealed record ProfileInfo(string Id, string Name, string? Emoji = null, string? ConfPath = null)
{
    public string DisplayName => string.IsNullOrEmpty(Emoji) ? Name : $"{Emoji} {Name}";
    public bool IsDefault => Id == ProfileRegistry.DefaultId;
}

/// <summary>
/// The list of profiles, in %LOCALAPPDATA%\DogBrowser\profiles.json. The default profile keeps
/// the folder Dog always used ("Default"), so existing data is untouched; others live in Profiles\&lt;id&gt;.
/// </summary>
public sealed class ProfileRegistry
{
    public const string DefaultId = "Default";
    private const string FileName = "profiles.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly string _root;
    private readonly List<ProfileInfo> _profiles;

    private ProfileRegistry(string root, List<ProfileInfo> profiles)
    {
        _root = root;
        _profiles = profiles;
    }

    public string Root => _root;
    public IReadOnlyList<ProfileInfo> All => _profiles;

    public static ProfileRegistry Load(string root)
    {
        List<ProfileInfo>? list = null;
        var file = Path.Combine(root, FileName);
        try
        {
            if (File.Exists(file))
                list = JsonSerializer.Deserialize<List<ProfileInfo>>(File.ReadAllText(file), Json);
        }
        catch (JsonException)
        {
            // A broken file must not lock anyone out: start again with the default profile.
        }
        list ??= [];
        // The id becomes a folder name that "Apagar perfil" deletes: letters, digits, - and _ only
        // (an id like "." would point at the Profiles folder itself).
        list.RemoveAll(p => !IsValidId(p.Id));
        if (!list.Any(p => p.Id == DefaultId))
            list.Insert(0, new ProfileInfo(DefaultId, "Pessoal"));
        return new ProfileRegistry(root, list);
    }

    public static bool IsValidId(string? id) =>
        id is { Length: > 0 and <= 64 } && char.IsAsciiLetterOrDigit(id[0]) && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public ProfileInfo? Find(string? id) => _profiles.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public ProfileInfo Get(string? id) => Find(id) ?? Find(DefaultId)!;

    public string DirectoryOf(ProfileInfo profile) =>
        profile.IsDefault ? Path.Combine(_root, DefaultId) : Path.Combine(_root, "Profiles", profile.Id);

    public ProfileInfo Create(string name, string? emoji = null)
    {
        name = Clean(name);
        var slug = System.Text.RegularExpressions.Regex.Replace(Trails.TrailSearch.Fold(name), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length > 24)
            slug = slug[..24].TrimEnd('-');
        var id = $"{(slug.Length > 0 ? slug : "perfil")}-{Guid.NewGuid().ToString("N")[..6]}";
        var profile = new ProfileInfo(id, name, string.IsNullOrWhiteSpace(emoji) ? null : emoji.Trim());
        _profiles.Add(profile);
        Save();
        return profile;
    }

    public ProfileInfo Update(ProfileInfo profile)
    {
        var i = _profiles.FindIndex(p => p.Id == profile.Id);
        if (i < 0)
            throw new KeyNotFoundException(profile.Id);
        profile = profile with { Name = Clean(profile.Name) };
        _profiles[i] = profile;
        Save();
        return profile;
    }

    /// <summary>Removes a profile from the list. Its folder is deleted by the caller (after asking).</summary>
    public void Remove(string id)
    {
        if (id == DefaultId)
            throw new InvalidOperationException("O perfil padrão não pode ser apagado.");
        _profiles.RemoveAll(p => p.Id == id);
        Save();
    }

    public void Save()
    {
        Directory.CreateDirectory(_root);
        var file = Path.Combine(_root, FileName);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_profiles, Json));
        File.Move(temp, file, overwrite: true);
    }

    private static string Clean(string name)
    {
        name = name.Trim();
        return name.Length == 0 ? "Perfil" : name.Length > 40 ? name[..40] : name;
    }
}
