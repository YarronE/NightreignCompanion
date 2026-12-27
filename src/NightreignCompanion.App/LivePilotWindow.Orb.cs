using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Vision;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private OrbReview? _orb;
    private bool _orbMenuSeen, _orbAutoCollect;
    private readonly CheckBox _orbFire = new() { Content="已核实所选武器能在本局打出火属性", Foreground=Palette.Text };
    private readonly ComboBox _orbChoices = new();
    private readonly TextBox _orbName = new(), _orbEffects = new();
    private readonly TextBlock _orbExplanation = new() { TextWrapping = TextWrapping.Wrap };
    private readonly List<OrbPassive> _passives = [];
    private string PassiveAdvice(OrbPassive item) => string.Join("\n", item.Effects.Select(e => e + " · " + OpeningRelicAdvisor.Read(e, RunSettings().Character,
        _settings.CombatStyle).Advice)) + "\n独立被动不占武器格。同类效果叠加待核对。";
    private string? OwnedPassiveTactic(CaptureIdentity target) => _passives.Where(p=>p.Target==target).SelectMany(p=>p.Effects)
        .Select(e=>OpeningRelicAdvisor.Read(e,RunSettings().Character,_settings.CombatStyle)).FirstOrDefault(e=>e.Category=="action" && e.Priority>0)?.Advice;
    private static bool OrbHeading(OcrDocument? doc) => doc is not null && SceneProfile.HasOrbTitle(doc.Lines);
    private bool HasOrbDetail => _document is { } doc && _settings.Profile(_profileRevision)
        .DetailRegions(VisionScene.Loot, doc.Lines).Name != NormalizedRect.FullFrame;
    private void ResetOrb()
    {
        _orb = null; _orbMenuSeen = _orbAutoCollect = false;
        _orbFire.IsChecked=false; _orbChoices.Items.Clear(); _orbExplanation.Text = ""; _orbName.Clear(); _orbEffects.Clear();
    }
    private void StartOrb()
    {
        if (!_connected || !_capture.IsRunning || _capture.CurrentTarget is not { } target || _update.StableScene == VisionScene.Results)
        { _status.Text = "先连接本局游戏，再开始核对。"; return; }
        ResetOrb(); _orb = new(target); _orbAutoCollect = true;
        _orbMenuSeen = OrbHeading(_document);
        _orbExplanation.Text = "只记录这一组实际看到的候选。关闭游戏面板后仍可确认领取或取消。";
    }
    private void ObserveOrb()
    {
        var heading = _update.Accepted && _update.RawScene == VisionScene.Loot && OrbHeading(_document);
        if (heading && !_orbMenuSeen && (_orb is null || !_orbAutoCollect)) StartOrb();
        if (heading) _orbMenuSeen = true;
        else if (_orbMenuSeen && _update.Accepted && _update.RawScene == _update.StableScene && _update.StableScene != VisionScene.Loot)
        { _orbAutoCollect = _orbMenuSeen = false; }
        if (heading && _orbAutoCollect && _update.RawScene == VisionScene.Loot && _update.LootOccurrenceId is not null
            && HasOrbDetail && _update.SelectedWeapon is { } weapon) AddOrbChoice(weapon);
    }
    private void AddOrbChoice(ObservedWeapon weapon)
    {
        if (_orb?.Add(weapon) != true) return;
        _orbChoices.Items.Add(new ComboBoxItem { Content = $"{weapon.DisplayName} {weapon.VisibleUpgradeSuffix} · 候选 {_orbChoices.Items.Count+1}", Tag = weapon });
        _orbChoices.SelectedIndex = _orbChoices.Items.Count-1;
    }
    private void ShowOrbChoice()
    {
        if (_orb is { Closed: true }) return;
        if (_orbChoices.SelectedItem is ComboBoxItem { Tag: OrbPassive passive }) { _orbExplanation.Text = PassiveAdvice(passive); return; }
        if (_orbChoices.SelectedItem is not ComboBoxItem { Tag: ObservedWeapon item } || _orb is null) return;
        var effects = item.VisibleAffixes.Select(x=>x.Name).Concat(item.UnknownAffixText.Select(x=>x.Text));
        var choice = ExpeditionBuild.Decide(item, RunSettings(), _owned, false, _orb.Choices);
        _orbExplanation.Text = choice.Action + "\n" + choice.Reason + "\n词条 · " + string.Join("、",effects.DefaultIfEmpty("未读到"));
    }
    private bool RecordOrbAcquisition(OrbReview review, CaptureIdentity? current, ObservedWeapon item, bool fire, LiveOwned? discard = null)
    {
        if (!CanRecordWeapon(discard) || !review.Finish(current,item)) return false;
        if (discard is not null) ForgetWeapon(discard);
        _owned.Add(new(item,"位置待确认","orb:"+Guid.NewGuid().ToString("N"), ConfirmedFire:fire));
        return true;
    }
    private bool RecordPassive(OrbReview review, CaptureIdentity? current, OrbPassive item)
    {
        if (!review.FinishPassive(current, item)) return false;
        _passives.Add(item); return true;
    }

    private UIElement BuildOrbReview()
    {
        var panel = new StackPanel();
        panel.Children.Add(Button("开始核对新光球", StartOrb));
        panel.Children.Add(Text("如未自动读到，在下方填写选中武器的游戏原名及可见词条（每行一条）。",12));
        _orbEffects.AcceptsReturn = true; _orbEffects.MaxLength = 512; _orbName.MaxLength = 100;
        panel.Children.Add(_orbName); panel.Children.Add(_orbEffects);
        panel.Children.Add(Button("作为独立被动加入本组", () =>
        {
            if (_orb is not { Closed:false } review || _capture.CurrentTarget != review.Target) { _status.Text="先开始本次光球，再录入实际候选。"; return; }
            var passive = new OrbPassive(_orbName.Text.Trim(), _orbEffects.Text.Split('\n', StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries), review.Target);
            if (!review.AddPassive(passive)) { _status.Text="请核对名称和一至三条实际词条，重复候选不会再次加入。"; return; }
            _orbChoices.Items.Add(new ComboBoxItem {Content="被动 · "+passive.Name, Tag=passive}); _orbChoices.SelectedIndex=_orbChoices.Items.Count-1;
        }));
        panel.Children.Add(Button("加入本组比较", () =>
        {
            if (_orb is not { Closed:false } review || _capture.CurrentTarget != review.Target) { _status.Text="请先开始本次光球。"; return; }
            var match = _catalog.ResolveWeapon(_orbName.Text);
            if (match is not { Kind:CatalogMatchKind.Verified, Entry:{} entry }) { _status.Text="武器名称不唯一或尚未核实，请核对原名。"; return; }
            var lines = _orbEffects.Text.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            var weapon = new ObservedWeapon { DisplayName=entry.Name, CatalogId=entry.Id, WeaponFamily=entry.Family, AliasVerified=true, NameHumanConfirmed=true,
                VisibleUpgradeSuffix=match.VisibleUpgradeSuffix, Target=review.Target, CapturedAt=DateTimeOffset.UtcNow, CatalogBuild=_catalog.Build,
                CatalogFingerprint=_catalog.SourceFingerprint, UnknownAffixText=[..lines.Select(x=>new TextEvidence(x,default,null))],
                Fingerprint="manual:"+entry.Id+":"+match.VisibleUpgradeSuffix+":"+string.Join("|",lines.Select(ItemCatalog.Normalize)), Gaps=["玩家录入；词条档位及生效位置待核对。"] };
            AddOrbChoice(weapon);
        }));
        _orbChoices.SelectionChanged += (_,_)=> { _orbFire.IsChecked=false; ShowOrbChoice(); }; panel.Children.Add(_orbChoices); panel.Children.Add(_orbExplanation);
        panel.Children.Add(_orbFire);
        panel.Children.Add(Button("已在游戏领取所选奖励", () =>
        {
            if (_orbChoices.SelectedItem is not ComboBoxItem choice || _orb is null || !_capture.IsRunning) return;
            if (choice.Tag is OrbPassive passive)
            { if (!RecordPassive(_orb,_capture.CurrentTarget,passive)) return; }
            else if (choice.Tag is ObservedWeapon item)
            { if (!RecordOrbAcquisition(_orb,_capture.CurrentTarget,item,_orbFire.IsChecked==true,SelectedDiscard)) { _status.Text="未记录。背包已满时，请在领取核对栏选择实际丢弃的武器；本组也可能已结束。"; return; } }
            else return;
            _discard.SelectedIndex=0;
            _orbExplanation.Text="已按你的确认记录领取。下次开图会重新检查武器需求。";
            _orbAutoCollect=false; RenderInventory(); RenderAdvice();
        }));
        panel.Children.Add(Button("取消本组，不记录获得", () =>
        {
            if (_orb?.Finish(_capture.CurrentTarget,null)==true) { _orbAutoCollect=false; _orbExplanation.Text="已取消，本局背包未增加物品。"; }
        }));
        return new Expander { Header="光球 · 比较候选与确认领取",Content=panel,Foreground=Palette.Text };
    }
}
