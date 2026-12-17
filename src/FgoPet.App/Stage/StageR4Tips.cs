using System.Diagnostics.CodeAnalysis;

namespace FgoPet.App.Stage;

internal static class StageR4Tips
{
    internal static readonly string[] AllIds =
    [
        "drawer.first",
        "focus.shutter",
        "todo.quick",
        "todo.undo",
        "letter.compose",
        "letter.tear",
        "journal.reader",
        "journal.memo",
    ];

    private static readonly HashSet<string> Allowed = new(AllIds, StringComparer.Ordinal);

    internal static bool IsValidId([NotNullWhen(true)] string? id) => id is not null && Allowed.Contains(id);

    internal static bool IsValidSeenList(string[]? seen) =>
        seen is null || (seen.Length <= 32 && seen.All(IsValidId) &&
            seen.Distinct(StringComparer.Ordinal).Count() == seen.Length);

    internal static string[] NormalizeSeen(IEnumerable<string>? seen)
    {
        if (seen is null) return [];
        var result = new List<string>();
        var dedup = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in seen)
        {
            if (IsValidId(item) && dedup.Add(item))
                result.Add(item);
        }
        return [.. result];
    }

    internal static string[] AddSeen(string[]? seen, string id)
    {
        if (!IsValidId(id)) return NormalizeSeen(seen);
        var list = NormalizeSeen(seen).ToList();
        if (!list.Contains(id, StringComparer.Ordinal))
            list.Add(id);
        return [.. list];
    }
}

internal sealed class StageR4TipCoordinator
{
    private readonly object gate = new();
    private (string SurfaceKey, string TipId)? active;

    internal (string SurfaceKey, string TipId)? Active
    {
        get { lock (gate) return active; }
    }

    internal bool TryAcquire(string surfaceKey, string tipId, bool manual, bool alreadySeen, bool suppressed,
        out string? displacedSurface, out string? displacedTipId, out string reason)
    {
        displacedSurface = null;
        displacedTipId = null;
        if (string.IsNullOrWhiteSpace(surfaceKey) || !StageR4Tips.IsValidId(tipId))
        {
            reason = "invalid";
            return false;
        }

        lock (gate)
        {
            if (!manual)
            {
                if (alreadySeen)
                {
                    reason = "seen";
                    return false;
                }
                if (suppressed)
                {
                    reason = "suppressed";
                    return false;
                }
                if (active is { } current && current.SurfaceKey == surfaceKey)
                {
                    reason = "active";
                    return false;
                }
            }

            if (active is { } existing && existing.SurfaceKey != surfaceKey)
            {
                displacedSurface = existing.SurfaceKey;
                displacedTipId = existing.TipId;
            }

            active = (surfaceKey, tipId);
            reason = "shown";
            return true;
        }
    }

    internal bool Release(string surfaceKey, string? tipId = null)
    {
        if (string.IsNullOrWhiteSpace(surfaceKey)) return false;
        lock (gate)
        {
            if (active is not { } current || current.SurfaceKey != surfaceKey) return false;
            if (tipId is not null && current.TipId != tipId) return false;
            active = null;
            return true;
        }
    }

    internal (string SurfaceKey, string TipId)? Reset()
    {
        lock (gate)
        {
            var previous = active;
            active = null;
            return previous;
        }
    }
}
