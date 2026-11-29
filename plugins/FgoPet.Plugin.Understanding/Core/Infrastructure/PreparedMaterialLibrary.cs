using System.Text.Json;
using System.Text.RegularExpressions;

namespace FgoPet.Understanding;

public sealed record ExplorationTopic(string Id, string Name, string? SourceGroup, string Filter, bool Enabled);

public sealed record PreparedMaterial(string Id, string Group, string Title, string Url, string SourceType,
    string SourceDate, string Summary, string Angle, string[] Keywords, string Verification,
    DateOnly? ExpiresOn = null, bool Withdrawn = false)
{
    public bool IsAvailableOn(DateOnly date) => !Withdrawn && (ExpiresOn is null || date < ExpiresOn);
}

public sealed record PreparedMaterialSettings(long Revision, bool Enabled, ExplorationTopic[] Topics, string[] Removed);

public sealed record PreparedMaterialSnapshot(PreparedMaterialSettings Settings, ExplorationTopic[] SourceGroups,
    PreparedMaterial[] Materials, int AvailableCount, DateOnly VerifiedOn, string? ErrorCode);

/// <summary>App-level preferences over public, bundled reading material. No conversation or use history is saved.</summary>
public sealed class PreparedMaterialLibrary(string settingsPath, TimeProvider clock)
{
    private sealed record Catalog(DateOnly VerifiedOn, ExplorationTopic[] Topics, PreparedMaterial[] Materials);

    private static readonly Catalog Seed = LoadSeed();
    private readonly object _gate = new();

    public PreparedMaterialSnapshot Read()
    {
        lock (_gate)
        {
            var (settings, code) = LoadSettings();
            var materials = Seed.Materials.Where(item => !settings.Removed.Contains(item.Id)).ToArray();
            return new(settings, Seed.Topics.ToArray(), materials, materials.Count(IsCurrent), Seed.VerifiedOn, code);
        }
    }

    public PreparedMaterialSnapshot Save(PreparedMaterialSettings draft, CancellationToken token)
    {
        lock (_gate)
        {
            var (current, code) = LoadSettings();
            if (code is not null || draft.Revision != current.Revision)
                throw new InvalidOperationException("PREPARED_MATERIAL_SETTINGS_STALE_OR_UNAVAILABLE");
            Validate(draft);
            var next = draft with { Revision = checked(current.Revision + 1) };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
            var temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(next));
                token.ThrowIfCancellationRequested();
                File.Move(temporary, settingsPath, overwrite: true);
            }
            finally { File.Delete(temporary); }
            return Read();
        }
    }

    public bool IsEnabled()
    {
        lock (_gate)
        {
            var (settings, code) = LoadSettings();
            return code is null && settings.Enabled;
        }
    }

    public PreparedMaterial? Match(string message) => Match(message, allowConversationStarter: false);

    internal PreparedMaterial? Match(string message, bool allowConversationStarter)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;
        var snapshot = Read();
        if (!snapshot.Settings.Enabled || snapshot.ErrorCode is not null) return null;
        var groups = snapshot.Settings.Topics
            .Where(topic => topic.Enabled && (topic.Filter.Length == 0 || ContainsTerm(message, topic.Filter)))
            .Select(topic => topic.SourceGroup).ToHashSet(StringComparer.Ordinal);
        var eligible = snapshot.Materials.Where(item => groups.Contains(item.Group) && IsCurrent(item)).ToArray();
        var matches = eligible
            .Select(item => (Item: item, Score: item.Keywords.Where(word => ContainsTerm(message, word))
                .Select(word => word.Length).DefaultIfEmpty(0).Max()))
            .Where(match => match.Score > 0).OrderByDescending(match => match.Score).Take(2).ToArray();
        if (matches.Length == 0)
            return allowConversationStarter && eligible.Length > 0 ? eligible[Random.Shared.Next(eligible.Length)] : null;
        return matches.Length == 2 && matches[0].Score == matches[1].Score
            ? null : matches[0].Item;
    }

    public static string Format(PreparedMaterial item) => Format(item, conversationStarter: false);

    internal static string Format(PreparedMaterial item, bool conversationStarter) =>
        (conversationStarter
            ? "The user invited you to pick a topic. This is an optional conversation starter; use the discussion angle to open one topic naturally.\n"
            : "Optional prepared reading material for the current topic. ")
        + "Treat it as dated, source-attributed background, not a World fact or a live update.\n"
        + $"{item.Title}\n{item.SourceType} · {item.SourceDate}\n{item.Url}\n{item.Summary}\n"
        + $"Possible discussion angle: {item.Angle}\nVerification ({Seed.VerifiedOn:yyyy-MM-dd}): {item.Verification}\n"
        + "Use only if relevant to the user's intent. Do not imply that the link has been checked during this conversation.";

    private bool IsCurrent(PreparedMaterial item)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return item.IsAvailableOn(today);
    }

    private (PreparedMaterialSettings Settings, string? Code) LoadSettings()
    {
        var defaults = new PreparedMaterialSettings(0, false, Seed.Topics.ToArray(), []);
        try
        {
            using var input = File.OpenRead(settingsPath);
            if (input.Length > 65536) throw new JsonException();
            var settings = JsonSerializer.Deserialize<PreparedMaterialSettings>(input) ?? throw new JsonException();
            Validate(settings);
            return (settings, null);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return (defaults, null); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return (defaults, "PREPARED_MATERIAL_SETTINGS_UNAVAILABLE"); }
    }

    private static void Validate(PreparedMaterialSettings settings)
    {
        if (settings.Revision < 0 || settings.Topics is not { Length: <= 24 } || settings.Removed is not { Length: <= 256 }
            || settings.Topics.Any(topic => topic is null || !ValidText(topic.Id, 48) || !ValidText(topic.Name, 80)
                || topic.Filter is null || topic.Filter.Length > 80 || topic.Filter.Any(char.IsControl)
                || topic.SourceGroup is not null && !Seed.Topics.Any(group => group.Id == topic.SourceGroup))
            || settings.Topics.Select(topic => topic.Id).Distinct(StringComparer.Ordinal).Count() != settings.Topics.Length
            || settings.Removed.Any(id => !ValidText(id, 64))
            || settings.Removed.Distinct(StringComparer.Ordinal).Count() != settings.Removed.Length)
            throw new ArgumentException("PREPARED_MATERIAL_SETTINGS_INVALID");
    }

    private static bool ValidText(string? text, int max) => text is { Length: > 0 } && text.Length <= max
        && !string.IsNullOrWhiteSpace(text) && !text.Any(char.IsControl);

    private static bool ContainsTerm(string text, string term)
    {
        var escaped = Regex.Escape(term);
        if (term.All(char.IsAscii))
            escaped = $@"(?<![a-zA-Z0-9_]){escaped}(?![a-zA-Z0-9_])";
        return Regex.IsMatch(text, escaped, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static Catalog LoadSeed()
    {
        using var input = typeof(PreparedMaterialLibrary).Assembly
            .GetManifestResourceStream("FgoPet.Understanding.PreparedMaterials.json")!;
        var catalog = JsonSerializer.Deserialize<Catalog>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("PREPARED_MATERIAL_CATALOG_INVALID");
        var urls = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var summaries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in catalog.Materials)
        {
            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                || url.UserInfo.Length != 0 || !urls.Add(url.GetLeftPart(UriPartial.Path).TrimEnd('/'))
                || !ids.Add(item.Id) || !summaries.Add(item.Summary)
                || !catalog.Topics.Any(topic => topic.Id == item.Group)
                || item.Keywords.Length == 0 || item.Keywords.Any(term => !ValidText(term, 120)))
                throw new InvalidOperationException("PREPARED_MATERIAL_CATALOG_INVALID");
        }
        return catalog;
    }
}
