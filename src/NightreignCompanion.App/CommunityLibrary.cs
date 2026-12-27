using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed record GuideReference(string Id, string Role, string Title, string Note, string Site, string Kind, string Url,
    string? Scope = null, string? Author = null, string? Published = null, int? Start = null,
    Dictionary<string, int>? Chapters = null, string? Color = null, string? Obtain = null,
    string[]? Focus = null, string? Caution = null, string? Boss = null, int? Duration = null,
    Dictionary<string, int>? Segments = null, Dictionary<string, GuideEpisode>? Episodes = null, string? Topic = null)
{
    internal bool HasSections => Start > 0 || Chapters?.Count > 0 || Segments?.Count > 0 || Episodes?.Count > 0;
    internal bool About(string boss) => boss.Length > 0 && (Boss == boss || Episodes?.ContainsKey(boss) == true);
    internal GuideReference ForBoss(string boss)
    {
        if (Episodes == null || !Episodes.TryGetValue(boss, out var episode)) return this;
        return this with
        {
            Url = Url + "?p=" + episode.Part,
            Duration = episode.Seconds,
            Boss = boss,
            Episodes = null,
            Title = boss + " · 征战全程",
            Note = $"第 {episode.Part} 集，从两天的发育路线看到终战。"
        };
    }
    internal IEnumerable<(string Label, GuideReference Reference)> Sections()
    {
        foreach (var pair in Segments ?? [])
            yield return (pair.Key, this with { Start = pair.Value, Chapters = null });
        foreach (var pair in Chapters ?? [])
            yield return (pair.Key, this with { Start = pair.Value, Chapters = null });
        foreach (var key in Episodes?.Keys ?? Enumerable.Empty<string>())
            yield return (key, ForBoss(key));
    }
    internal int Seconds(string role) => Chapters?.GetValueOrDefault(role, Start ?? 0) ?? Start ?? 0;
    internal string TimeCode(string role) => Seconds(role) is > 0 and var t ? $"{t / 60:00}:{t % 60:00}" : "";
    internal string Link(string role) => Seconds(role) is > 0 and var t
        ? Url + (Url.Contains('?') ? "&" : "?") + "t=" + t + (Url.StartsWith("https://www.youtube.com/") ? "s" : "")
        : Url;

    internal static bool Allowed(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Host is "www.bilibili.com" or "www.youtube.com" or "eip.gg" or "mobalytics.gg"
        or "www.gamersky.com" or "www.3dmgame.com" or "www.reddit.com" or "wiki.biligame.com" or "eldenring.wiki.gg"
        or "en.bandainamcoent.eu";
    internal void Open(string role)
    {
        var link = Link(role);
        if (!Allowed(link)) throw new InvalidOperationException("链接未通过检查。");
        Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
    }
    internal string Byline(string role) => string.Join(" · ", new[] { Kind, Site, Author, Published, Scope, Topic, Duration is > 0 and var d ? $"时长 {d / 60:00}:{d % 60:00}" : null }
        .Where(s => !string.IsNullOrEmpty(s)));
    internal bool Matches(string role, string kind, string query) =>
        (role.Length == 0 || Role.Length == 0 || Role == role) &&
        (kind.Length == 0 || kind == Kind || kind == "固定遗物" && Color != null || kind == "夜王" && (Boss != null || Episodes != null)
            || kind == "有章节" && HasSections || kind == "B 站视频" && Site == "哔哩哔哩" || kind == "YouTube" && Site == kind
            || kind == "B 站短片" && Site == "哔哩哔哩" && Duration is > 0 and <= 600
            || kind == Topic || kind is "深夜" or "永夜" && Scope == kind) &&
        (query.Length == 0 || CommunityLibrary.MatchesText(Id, query));
}

internal sealed record GuideEpisode(int Part, int Seconds);
internal sealed record Trait(string Id, string Title, string[] Labels, string Note, string? Role = null,
    string? Family = null, string? Category = null, string? SoloNote = null)
{
    internal string Tip(bool team) => team ? Note : TeamOnly ? "单人不计入这条协作效果。" : SoloNote ?? Note;
    internal string Group => Category ?? Id;
    internal bool TeamOnly => Id is "share" or "study" or "teamGuard" or "rescue" or "contact" or "aggro" or "flaskTeam";
    internal bool ReplacesSkill => Id is "arrow" or "stomp" or "mist" or "endure" or "prayerStrike";
    internal string StartingAffinity => Id switch
    {
        "startHoly" => "圣",
        "startFire" => "火",
        "startLight" => "雷",
        "startMagic" => "魔力",
        "poison" => "中毒",
        "bleed" => "出血",
        "frost" => "冻伤",
        _ => ""
    };
}

internal static class CommunityLibrary
{
    internal static T[] Load<T>(string name) => Read<T[]>(name);
    internal static T Read<T>(string name) where T : class
    {
        var type = typeof(CommunityLibrary);
        using var data = type.Assembly.GetManifestResourceStream($"{type.Namespace}.Guides.{name}.json")
            ?? throw new InvalidDataException($"Missing embedded guide {name}.");
        return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException($"Invalid guide {name}.");
    }
    internal static readonly Dictionary<string, GuideReference> Reading = Load<GuideReference>("Reading").ToDictionary(r => r.Id);
    internal static readonly Dictionary<string, Trait> Traits = Load<Trait>("Traits").ToDictionary(r => r.Id);
    private static readonly ILookup<string, Trait> ByLabel = Traits.Values.SelectMany(t => t.Labels,
        (trait, caption) => (trait, caption)).ToLookup(x => OpeningRelicAdvisor.Normalize(x.caption), x => x.trait);
    // BuildGuide loads its entries through this class. Delay the reverse lookup until a search is made.
    private static readonly Lazy<Dictionary<string, string>> Search = new(() =>
    {
        var refs = BuildGuide.Builds.SelectMany(b => (b.Sources ?? []).Select(id => (id, b))).ToLookup(x => x.id, x => x.b);
        string Terms(GuideReference r)
        {
            var fields = new List<string?> { r.Role, r.Title, r.Note, r.Author, r.Site, r.Color, r.Scope, r.Kind,
                r.Published, r.Obtain, r.Caution, r.Boss, r.Topic };
            if (r.Episodes != null) fields.AddRange(r.Episodes.Keys);
            if (r.Segments != null) fields.AddRange(r.Segments.Keys);
            if (r.Chapters != null) fields.AddRange(r.Chapters.Keys);
            var builds = r.Color == null ? refs[r.Id] : Enumerable.Empty<BuildSpec>();
            foreach (var b in builds)
            {
                fields.AddRange([b.Role, b.Name, b.Equipment]);
                fields.AddRange(b.Candidates.Concat(b.KeyItems ?? []));
            }
            var traits = (r.Focus ?? []).Concat(builds.SelectMany(b => b.Goals ?? [])).Distinct();
            foreach (var id in traits) { fields.Add(Traits[id].Title); fields.AddRange(Traits[id].Labels); }
            return OpeningRelicAdvisor.Normalize(string.Join(" ", fields));
        }
        return Reading.Values.ToDictionary(r => r.Id, Terms);
    });
    internal static bool MatchesText(string id, string query) =>
        query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(part =>
            Search.Value[id].Contains(OpeningRelicAdvisor.Normalize(part), StringComparison.OrdinalIgnoreCase));
    internal static int Tier(string caption)
    {
        var text = OpeningRelicAdvisor.Normalize(caption);
        return !text.StartsWith('【') && text.Length > 2 && text[^2] == '+' && text[^1] is >= '1' and <= '4' ? text[^1] - '0' : 0;
    }
    internal static IEnumerable<Trait> Identify(string caption)
    {
        var label = OpeningRelicAdvisor.Normalize(caption).Replace("【铁眼】", "【铁之眼】");
        if (!label.StartsWith('【') && label.Length > 2 && label[^2] == '+' && label[^1] is >= '1' and <= '4')
            label = label[..^2];
        return ByLabel[label];
    }
    internal static readonly GuideReference[] FixedItems = [.. Reading.Values.Where(r => r.Color != null)];
    internal static GuideReference? Fixed(string title) => FixedItems.FirstOrDefault(r => r.Title == title.Trim());
    internal static IEnumerable<GuideReference> Matchup(string boss) => Reading.Values.Where(r => r.About(boss)).Select(r => r.ForBoss(boss));
    internal static IEnumerable<GuideReference> References(BuildSpec spec) => (spec.Sources ?? []).Select(id => Reading[id]);
    internal static IEnumerable<Trait> Goals(BuildSpec spec) => (spec.Goals ?? []).Select(id => Traits[id]);
}
