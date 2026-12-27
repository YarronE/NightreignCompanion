using System.IO;
using System.Text.Json;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// One hypothetical change to the starting bag. Never pass these observations to
// the capture window. Both the preview buttons and the map use the same cells.
internal sealed record RehearsalPickup(string Weapon = "", string Second = "", string Supply = "", string Technique = "")
{
    internal string Display => Supply.Length > 0 ? Supply : Second.Length > 0 ? Weapon + " + " + Second :
        Technique.Length > 0 ? Weapon + "（" + Technique + "）" : Weapon;
    internal BuildAdvice Preview(LiveSettings seed, ItemCatalog catalog)
    {
        var current = Supply.Length == 0 ? seed : seed with { Kit = seed.Kit.Add(Supply) };
        return BuildGuide.Rank(current, Inventory(seed.Character, catalog));
    }

    internal static IEnumerable<RehearsalPickup> Options(BuildSpec branch, string counter)
    {
        var starter = BuildGuide.Starters[branch.Role];
        if (branch.Pair && branch.Examples is [var first, var second, ..])
        {
            yield return new(first, starter.Family == branch.Family ? "" : second);
            yield break;
        }
        if (branch.Keys.Length > 0)
            yield return new(branch.Keys[0], Technique: branch.Technique);
        if (branch.KeyItems is { Length: > 0 } supplies)
        {
            var match = counter.Length == 0 ? null : supplies.FirstOrDefault(s => BuildGuide.Supplies.GetValueOrDefault(s) == counter);
            yield return new(Supply: match ?? supplies[0]);
        }
    }

    internal LiveOwned[] Inventory(string role, ItemCatalog catalog, string initial = "")
    {
        var starter = BuildGuide.Starters[role];
        var result = new List<LiveOwned>();
        void Add(string name, string fallback)
        {
            var entry = catalog.ResolveWeapon(name).Entry;
            var id = entry?.Id ?? "rehearsal-" + name;
            var weapon = new ObservedWeapon
            {
                Target = new("rehearsal", "hypothetical", Environment.ProcessId, 1920, 1080),
                CatalogId = id,
                DisplayName = name,
                WeaponFamily = entry?.Family ?? fallback,
                AliasVerified = true,
                CatalogBuild = entry is null ? null : catalog.Build,
                CatalogFingerprint = catalog.SourceFingerprint,
                Fingerprint = id,
                PossibleCatalogIds = [id]
            };
            result.Add(new(weapon, "携带", "list-" + result.Count));
        }
        Add(starter.Name, starter.Family);
        if (initial.Length > 0)
            result[0] = result[0] with { ConfirmedInitial = initial };
        var shield = BuildGuide.StartingShield(role);
        if (shield.Length > 0) Add(shield, "shield");
        var available = BuildGuide.AvailableWeapons(role);
        if (Weapon.Length > 0 && available.TryGetValue(Weapon, out var family))
        {
            Add(Weapon, family);
            if (Technique.Length > 0 && BuildGuide.Builds.Any(b => b.Role == role && b.Technique == Technique && b.Fits(result[^1].Weapon)))
                result[^1] = result[^1].WithTechnique(Technique, true);
        }
        if (Second.Length > 0 && available.TryGetValue(Second, out var other)) Add(Second, other);
        return result.ToArray();
    }

    internal static ItemCatalog ReadCatalog()
    {
        try
        {
            var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "live-item-catalog.json");
            if (File.Exists(path) && new FileInfo(path).Length <= 16_000_000)
                return ItemCatalog.Load(File.ReadAllText(path)).Catalog ?? ItemCatalog.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException) { }
        return ItemCatalog.Empty;
    }
}
