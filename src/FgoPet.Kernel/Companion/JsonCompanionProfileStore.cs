using System.Globalization;
using System.Text.Json;

namespace FgoPet.Kernel.Companion;

/// <summary>Stores stage-owned profile revisions under the application's exclusive state root.</summary>
public sealed class JsonCompanionProfileStore : ICompanionProfileStore
{
    private const long MaxProfileBytes = 8 * 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 16 };
    private readonly string profileRoot;
    private readonly TimeProvider clock;

    public JsonCompanionProfileStore(string stageRoot, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(stageRoot))
            throw new ArgumentException("The stage root must be absolute.", nameof(stageRoot));
        profileRoot = Path.Combine(stageRoot, "profile");
        this.clock = clock ?? TimeProvider.System;
    }

    public CompanionRelationshipProfileV1 Read(string roleId)
    {
        lock (Gate) return ReadCurrent(roleId, GetPath(roleId));
    }

    public bool TrySave(CompanionRelationshipProfileV1 profile, long expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (expectedRevision is < 0 or long.MaxValue || profile.Revision != expectedRevision)
            throw new ArgumentOutOfRangeException(nameof(expectedRevision));
        lock (Gate)
        {
            var path = GetPath(profile.RoleId);
            if (ReadCurrent(profile.RoleId, path).Revision != expectedRevision) return false;
            Write(path, profile with { Revision = expectedRevision + 1, UpdatedAtUtc = clock.GetUtcNow() });
            return true;
        }
    }

    public bool AcknowledgeCorrection(string roleId, string correctionId)
    {
        lock (Gate)
        {
            var path = GetPath(roleId);
            var profile = ReadCurrent(roleId, path);
            var correction = profile.MemoryCorrections.FirstOrDefault(item => item.CorrectionId == correctionId);
            if (correction is null) return false;
            if (correction.SyncState == "synced") return true;
            var corrections = profile.MemoryCorrections.Select(item => item == correction
                ? item with { SyncState = "synced" }
                : item).ToArray();
            Write(path, profile with
            {
                Revision = checked(profile.Revision + 1),
                UpdatedAtUtc = clock.GetUtcNow(),
                MemoryCorrections = corrections,
            });
            return true;
        }
    }

    private CompanionRelationshipProfileV1 ReadCurrent(string roleId, string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxProfileBytes) throw new InvalidDataException("PROFILE_TOO_LARGE");
            var profile = JsonSerializer.Deserialize<CompanionRelationshipProfileV1>(stream, Json);
            if (profile is null || profile.RoleId != roleId || !IsValid(profile))
                throw new InvalidDataException("PROFILE_INVALID");
            return profile;
        }
        catch (FileNotFoundException) { return CompanionRelationshipProfileV1.Create(roleId, clock.GetUtcNow()); }
        catch (DirectoryNotFoundException) { return CompanionRelationshipProfileV1.Create(roleId, clock.GetUtcNow()); }
        catch (JsonException) { throw new InvalidDataException("PROFILE_INVALID"); }
    }

    private string GetPath(string roleId)
    {
        if (!ValidId(roleId) || roleId[0] == '.' || roleId[^1] == '.' || IsReservedWindowsName(roleId))
            throw new ArgumentException("Invalid profile role identifier.", nameof(roleId));
        var directory = Path.Combine(profileRoot, roleId);
        var path = Path.Combine(directory, "relationship-profile.v1.json");
        RejectLink(profileRoot);
        RejectLink(directory);
        RejectLink(path);
        return path;
    }

    private static void Write(string path, CompanionRelationshipProfileV1 profile)
    {
        if (!IsValid(profile)) throw new ArgumentException("Invalid companion relationship profile.", nameof(profile));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(profile, Json);
        if (bytes.Length > MaxProfileBytes) throw new InvalidDataException("PROFILE_TOO_LARGE");
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        RejectLink(directory);
        var temporary = Path.Combine(directory, $".profile-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static bool IsValid(CompanionRelationshipProfileV1 profile) =>
        profile.SchemaVersion == CompanionRelationshipProfileV1.Version && profile.Revision >= 0 &&
        profile.IdentityOverlay is { } identity && identity.UserNickname?.Length is null or <= 120 &&
        identity.SpeechStyleNotes?.Length is null or <= 2000 &&
        profile.RelationshipState is { CompanionDays: >= 0, SharedFocusMinutes: >= 0, Milestones.Count: <= 500 } facts &&
        facts.Milestones.All(text => NonEmpty(text, 500)) &&
        profile.ConfirmedPreferences is { Count: <= 500 } preferences &&
        preferences.All(item => item is not null && ValidId(item.Id) && NonEmpty(item.Text, 500)) &&
        preferences.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() == preferences.Count &&
        profile.MemoryCorrections is { Count: <= 4000 } corrections &&
        corrections.All(ValidCorrection) &&
        corrections.Select(item => item.CorrectionId).Distinct(StringComparer.Ordinal).Count() == corrections.Count &&
        profile.ProactivePreferences is { Mode: "off" or "gentle" or "active", QuietHoursLocal.Count: <= 24 } proactive &&
        proactive.QuietHoursLocal.All(ValidQuietHours);

    private static bool ValidCorrection(CompanionMemoryCorrection item) =>
        item is not null && ValidId(item.CorrectionId) && ValidId(item.EntryId) &&
        item.SyncState is "pending_sync" or "synced" && NonEmpty(item.WrongClaim, 4000) &&
        (item.Action == "correct" && NonEmpty(item.CorrectedFact, 500) ||
         item.Action == "delete" && item.CorrectedFact is null);

    private static bool ValidQuietHours(string window) =>
        window is { Length: 11 } && window[5] == '-' &&
        TimeOnly.TryParseExact(window.AsSpan(0, 5), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) &&
        TimeOnly.TryParseExact(window.AsSpan(6, 5), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static bool NonEmpty(string? text, int maxLength) =>
        text is { Length: > 0 } && text.Length <= maxLength && !string.IsNullOrWhiteSpace(text);

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 128 } &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static bool IsReservedWindowsName(string name)
    {
        string prefix = name.Split('.', 2)[0].ToUpperInvariant();
        return prefix is "CON" or "PRN" or "AUX" or "NUL" ||
            prefix.Length == 4 && (prefix.StartsWith("COM", StringComparison.Ordinal) ||
                                    prefix.StartsWith("LPT", StringComparison.Ordinal)) &&
            char.IsAsciiDigit(prefix[3]);
    }

    private static void RejectLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("PROFILE_REPARSE_POINT");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
