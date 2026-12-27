using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed record OrbPassive(string Name, string[] Effects, CaptureIdentity Target);

internal sealed class OrbReview(CaptureIdentity target)
{
    public CaptureIdentity Target { get; } = target;
    private readonly List<ObservedWeapon> _choices = [];
    public IReadOnlyList<ObservedWeapon> Choices => _choices;
    public bool Closed { get; private set; }
    private readonly List<OrbPassive> _passives = [];
    public bool AddPassive(OrbPassive item)
    {
        if (Closed || item.Target != Target || _choices.Count + _passives.Count >= 8 || string.IsNullOrWhiteSpace(item.Name)
            || item.Name.Length > 100 || item.Effects.Length is < 1 or > 3 || item.Effects.Any(e => string.IsNullOrWhiteSpace(e) || e.Length > 300)
            || _passives.Any(p => p.Name == item.Name && p.Effects.SequenceEqual(item.Effects))) return false;
        _passives.Add(item); return true;
    }
    public bool FinishPassive(CaptureIdentity? current, OrbPassive chosen)
    {
        if (Closed || current != Target || !_passives.Any(p => ReferenceEquals(p, chosen))) return false;
        Closed = true; return true;
    }
    public bool Add(ObservedWeapon item)
    {
        if (Closed || item.Target != Target || !item.IsResolved || _choices.Count + _passives.Count >= 8) return false;
        if (_choices.Any(other => other.CatalogId == item.CatalogId && other.VisibleUpgradeSuffix == item.VisibleUpgradeSuffix
            && other.Fingerprint == item.Fingerprint)) return false;
        _choices.Add(item);
        return true;
    }

    public bool Finish(CaptureIdentity? current, ObservedWeapon? chosen)
    {
        if (Closed || current != Target || chosen is not null && !_choices.Any(item => ReferenceEquals(item, chosen))) return false;
        Closed = true;
        return true;
    }

    public static string Tactic(ObservedWeapon weapon, string role, string preferred, IReadOnlyList<LiveOwned> owned)
    {
        var captions = weapon.VisibleAffixes.Select(a => a.Name).Concat(weapon.UnknownAffixText.Select(a => a.Text)).Select(ItemCatalog.Normalize).ToHashSet();
        if (captions.Contains("强化翻滚攻击")) return "翻滚避开攻击后接一击；跳劈不计这项加成。";
        if (captions.Contains("强化跳跃攻击")) return "找收招空档接跳跃攻击，留精力撤离。";
        if (role == "追踪者" && weapon.WeaponFamily == "greatsword")
        {
            var hands = owned.Where(s => s.Weapon.Target == weapon.Target && s.Weapon.IsResolved && s.Weapon.WeaponFamily == "greatsword"
                && s.Position is "主手" or "副手" && s.SlotId is not null && !s.SlotId.StartsWith("detail:",StringComparison.Ordinal)).ToArray();
            return hands.Select(s=>s.Position).Distinct().Count()==2 && hands.Select(s=>s.SlotId).Distinct().Count()>=2
                ? "已确认双大剑，等敌人转火或收招后跳劈。" : "单把大剑先打收招；第二把实际装备后再考虑双剑跳劈。";
        }
        if (role == "铁眼" && weapon.WeaponFamily is "bow" or "light_bow") return "保持射线持续射击，目标转火时先拉开。";
        if (role == "隐士" && weapon.WeaponFamily is "staff" or "glintstone_staff" or "seal" or "sacred_seal") return "先展开法术栏，核对能稳定命中的法术和消耗。";
        return preferred.Length > 0 && preferred == weapon.WeaponFamily ? "符合本轮武器偏好，比较强化与现装后再换。" : "先保留现装，核对使用条件再决定。";
    }

    public string Compare(ObservedWeapon current, string role, string preferred, IReadOnlyList<LiveOwned>? owned = null)
    {
        bool Fits(ObservedWeapon w) => preferred.Length > 0 ? w.WeaponFamily == preferred : role switch
        {
            "追踪者" => w.WeaponFamily == "greatsword", "铁眼" => w.WeaponFamily is "bow" or "light_bow",
            "隐士" => w.WeaponFamily is "staff" or "glintstone_staff", _ => false
        };
        var other = Choices.FirstOrDefault(w => !Fits(current) && Fits(w));
        if (other is not null) return $"先看{other.DisplayName}，更符合当前武器方向";
        var main = owned?.FirstOrDefault(w => w.Weapon.Target == Target && w.Position == "主手" && w.Weapon.IsResolved);
        if (main is not null && role == "追踪者" && current.WeaponFamily == "greatsword" && main.Weapon.WeaponFamily == "greatsword"
            && !owned!.Any(w => w.Weapon.Target == Target && w.Position == "副手" && w.Weapon.IsResolved && w.Weapon.WeaponFamily == "greatsword"))
            return "可留作第二把大剑，领取后核对副手";
        if (main is not null && Fits(main.Weapon) && !Fits(current)) return $"保留主手{main.Weapon.DisplayName}";
        return Fits(current) ? "符合本局方向，可留作备选" : "先保留现装，等待更多依据";
    }
}
