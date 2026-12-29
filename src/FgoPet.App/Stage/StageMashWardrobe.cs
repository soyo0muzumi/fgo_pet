using FgoPet.App.Runtime;
using FgoPet.Core.Portraits;

namespace FgoPet.App.Stage;

/// <summary>Compatibility policy for the two independently versioned, locally authored Mash V5 outfits.
/// A clothing selection is not a new identity or voice bank.</summary>
internal static class StageMashWardrobe
{
    internal const string PackageId = "official.mash.paladin";
    internal const string ServantId = "mash_kyrielight";
    internal const string VoyagerVersion = "1.0.27";

    internal static bool IsFamily(ActiveRoleState? role) =>
        role is { PackageId: PackageId, ServantId: ServantId };

    internal static bool IsVoyager(ActiveRoleState? role) =>
        IsFamily(role) && role is { AppearanceId: "voyager", PackageVersion: VoyagerVersion };

    internal static bool IsPaladin(ActiveRoleState? role) =>
        IsFamily(role) && role?.AppearanceId == "paladin";

    internal static bool HasVoice(ActiveRoleState? role) => IsVoyager(role) ||
        IsPaladin(role) && role?.PackageVersion is
        "1.0.17" or "1.0.18" or "1.0.19" or "1.0.20" or "1.0.21" or "1.0.22" or
        "1.0.23" or "1.0.24" or "1.0.25" or "1.0.26";

    internal static bool FullInteractions(ActiveRoleState? role) => IsVoyager(role) ||
        IsPaladin(role) && role?.PackageVersion is "1.0.25" or "1.0.26";

    internal static bool ContactSounds(ActiveRoleState? role) => IsVoyager(role) ||
        IsPaladin(role) && role?.PackageVersion == "1.0.26";

    internal static bool TouchVariations(ActiveRoleState? role) => IsVoyager(role) ||
        IsPaladin(role) && role?.PackageVersion is "1.0.22" or "1.0.23" or "1.0.24" or "1.0.25" or "1.0.26";

    internal static readonly StageOutfit[] Outfits =
    [
        new(PackageId, ServantId, "paladin", "1.0.26", "帕拉丁礼装", 250, 464,
            "4d89a7819e76a70fd0211103f4af275887c3ec6ce64021fd0dc98a6e9ccd781a"),
        new(PackageId, ServantId, "voyager", VoyagerVersion, "轻旅装", 254, 468,
            "970b018fecc53e1605269ec7de6158f3baaaa415703eff57dfa98a079eaeb546"),
    ];
}

// Only explicitly compatible appearances can share an identity during a live switch.
internal sealed record StageOutfit(string PackageId, string ServantId, string Id, string Version,
    string Name, int CenterX, int SoleY, string PreviewSha256);

internal static class StageWardrobe
{
    private static readonly StageOutfit[] Catalog = [.. StageMashWardrobe.Outfits];

    internal static StageOutfit? Find(string package, string servant, string id, string version) =>
        Catalog.FirstOrDefault(o => o.PackageId == package && o.ServantId == servant && o.Id == id && o.Version == version);

    internal static StageOutfit[] Installed(FgoPet.Core.Packs.InstalledServant entry) =>
        Catalog.Where(o => o.PackageId == entry.PackageId && o.ServantId == entry.ServantId &&
            entry.Appearances.Any(a => a.AppearanceId == o.Id && a.PackageVersion == o.Version)).ToArray();

    internal static bool IsWardrobeChange(ActiveRoleState? role, PortraitSelection next) =>
        role is not null && next.PackageId == role.PackageId &&
        next.AppearanceId != role.AppearanceId &&
        Find(role.PackageId, role.ServantId, next.AppearanceId, next.PackageVersion ?? "") is not null;
}
