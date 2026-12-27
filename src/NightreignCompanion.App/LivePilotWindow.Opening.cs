using System.IO;
using System.Text.Json;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private long _expeditionRevision;

    private sealed record OpeningOffers(OpeningRelicStore Store, string Role, string Boss, bool Team,
        int Count, int Observed, int Pending, OpeningFit[] Fits, string Error)
    {
        internal NightreignCompanion.Core.OpeningRelics? Items { get; init; }
        internal OpeningFit? First => Fits.FirstOrDefault(x => x.Supported);
    }
    private OpeningOffers? _offers;
    private long _offerRevision;
    private RelicCatalog? _planningCatalog;
    private bool _triedPlanningCatalog;
    private OpeningOffers Offers(LiveSettings settings)
    {
        if (_offers is { } cached && cached.Store == _openingRelics && cached.Role == settings.Character &&
            cached.Boss == settings.Nightlord && cached.Team == settings.TeamPlay) return cached;

        _offerRevision++;
        OpeningOffers Result(int count, int observed, int pending, OpeningFit[] fits, string error = "") =>
            new(_openingRelics, settings.Character, settings.Nightlord, settings.TeamPlay, count, observed, pending, fits, error);
        try
        {
            var items = _openingRelics.Read();
            var pending = 0;
            try { pending = _openingRelics.PendingReview(items).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
            if (items.Owned.IsEmpty) return _offers = Result(0, 0, pending, []) with { Items = items };
            if (!_triedPlanningCatalog && _relicCatalog == null)
            {
                _triedPlanningCatalog = true;
                try { _planningCatalog = RelicVessels.Load(_catalog.Build); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
            }
            var fits = OpeningFit.ForRole(items, settings.Character, settings.Nightlord, settings.TeamPlay,
                _relicCatalog ?? _planningCatalog);
            return _offers = Result(items.Owned.Length, items.Owned.Count(r => r.Id.StartsWith("screen:", StringComparison.Ordinal)), pending, fits) with { Items = items };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return _offers = Result(0, 0, 0, [], "未能读取收藏，先核对记录。"); }
    }
    // Returning to the hub permits planning immediately, but does not reopen the
    // preceding run for equipment edits. CanRecord stays false until a new outing.
    private bool PreparingNextOpening => !_runEndObserved ||
        _preparation is Preparation.Roundtable or Preparation.Facilities or Preparation.Departure ||
        _update.StableScene == VisionScene.Relics;
    private LiveSettings ConsiderCollection(LiveSettings settings)
    {
        if (_board == null || _closed || !PreparingNextOpening || settings.PreferredBuild.Length > 0 ||
            settings.Opening != null || settings.PreferredFamily.Length > 0) return settings;
        var name = Offers(settings).First?.Build.Name;
        return name == null ? settings : settings with { CollectionBuild = name };
    }
    // Quick choices share the preparation desk's compatible set. Changing a
    // preference cannot swap confirmed equipment or an alternative already picked.
    private void ChooseRunBuild(string name)
    {
        var next = _settings with { PreferredBuild = name, PreferredFamily = "", BuildLocked = false };
        if (_settings.Opening == null && (_settings.PreferredBuild != name || _settings.Checklist == null))
        {
            OpeningChecklist? checklist = null;
            if (name.Length > 0 && _board != null && PreparingNextOpening &&
                (!_connected || _preparation is Preparation.Title or Preparation.Roundtable or Preparation.Facilities or Preparation.Departure ||
                 _update.StableScene == VisionScene.Relics))
            {
                var context = RunSettings();
                var fit = Offers(context).Fits.FirstOrDefault(item => item.Build.Name == name);
                if (fit != null) checklist = OpeningChecklist.For(context.Character, fit.Plan.Sets.FirstOrDefault());
            }
            next = next with { Checklist = checklist };
        }
        if (name.Length > 0 && next.Opening == null && _settings.AutoRole && RunSettings().Character != _settings.Character)
        {
            var run = RunSettings();
            ApplyOpening(new(run.Character, _settings.Nightlord, name, run.TeamPlay, null, PartyChosen: false, Checklist: next.Checklist));
            return;
        }
        SetRun(next);
    }

    internal void OpenBuildDesk()
    {
        var seed = RunSettings();
        var original = _boundTarget;
        var revision = _expeditionRevision;
        void Apply(OpeningSelection plan)
        {
            if (original != _boundTarget || revision != _expeditionRevision || _closed)
            {
                _status.Text = "对局已切换，未套用上局的配置。请重新选择。";
                return;
            }
            ApplyOpening(plan);
        }
        var desk = new BuildDeskWindow(seed with { Nightlord = _settings.Nightlord },
            _owned.Where(o => o.Weapon.Target == original), _openingRelics, Apply, build: _catalog.Build,
            observedBoss: _readings.Boss)
        { Owner = this };
        desk.ShowDialog();
    }

    internal void ApplyOpening(OpeningSelection choice)
    {
        var next = _settings with
        {
            Character = choice.Role,
            Nightlord = choice.Nightlord,
            PreferredBuild = choice.Preference,
            BuildLocked = choice.Locked && choice.Preference.Length > 0,
            PreferredFamily = "",
            AutoRole = false,
            Checklist = choice.Checklist?.Role == choice.Role ? choice.Checklist : null,
            Opening = choice.Confirmed,
            TeamPlay = choice.PartyChosen ? choice.Team : _settings.TeamPlay
        };
        _editingBuild = true;
        try
        {
            _autoRole.IsChecked = false;
            _characters.SelectedItem = choice.Role;
            _preferredFamily.SelectedIndex = 0;
            _nightlord.SelectedIndex = choice.Nightlord switch
            {
                "" => 0,
                "unknown" => 1,
                _ => Array.IndexOf(BuildGuide.Lords.Keys.ToArray(), choice.Nightlord) + 2
            };
        }
        finally { _editingBuild = false; }
        if (!Equals(choice.Confirmed, _settings.Opening))
            ClearInitial();
        _inferredRole = "";
        _relicAdviceKey = "";
        if (choice.PartyChosen) _party.ManualTeam = choice.Team;
        SetRun(next);
        _status.Text = choice.Confirmed == null ? _settings.Checklist != null ?
            "已保留计划中的槽位和词条，装好后再确认加成。" : "打法已带入本局。未确认遗物加成。" :
            "已按手动确认的遗物重算。本局换装后请在「遗物与流派」更新。";
    }

    private bool MayConfirmChecklist(OpeningChecklist checklist) =>
        !_closed && PreparingNextOpening && ReferenceEquals(_settings.Checklist, checklist) &&
        _settings.Opening == null && _settings.Character == checklist.Role &&
        (!_connected || (_update.StableScene == VisionScene.Relics || _update.RawScene == VisionScene.Relics
            ? _relicStable && !_relicVesselPending && !_ritePreviewOnly && _relicObservation?.Character == checklist.Role &&
              _frame is { } frame && CurrentOverlayObservation(frame, DateTimeOffset.UtcNow) &&
              (!_relicObservation.IsComparisonCandidate || _currentRiteItem != null)
            : _preparation is Preparation.Roundtable or Preparation.Facilities or Preparation.Departure));

    private void ConfirmChecklist(OpeningChecklist? shown)
    {
        if (shown == null || !MayConfirmChecklist(shown)) return;
        // A click can arrive after another scan or manual edit. Re-check the exact
        // current rolls and bind the confirmed effects to their current record ids.
        try
        {
            var check = shown.Check(_openingRelics.Read());
            if (check.Ready)
            {
                ClearInitial();
                SetRun(_settings with { Opening = ConfirmedOpening.From(shown.Role, shown.Vessel.Name, check.Matched) });
                _status.Text = "已按你确认的遗物重算。初始武器的属性仍需单独核对。";
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        _offers = null;
        RefreshExpedition();
        _status.Text = "收藏或供具有变化，未计入遗物加成。请重新核对。";
    }

    private (int Index, string Tag) InitialCandidate(LiveSettings context)
    {
        var tag = context.OpeningTraits.Select(id => CommunityLibrary.Traits[id].StartingAffinity).FirstOrDefault(t => t.Length > 0);
        if (tag is null || _boundTarget == null) return (-1, "");
        var matching = _owned.Where(o => o.Weapon.Target == _boundTarget && BuildGuide.StarterRole(o.Weapon) == context.Character).ToArray();
        return matching.Length == 1 && matching[0].SlotId?.StartsWith("list-", StringComparison.Ordinal) == true
            ? (_owned.IndexOf(matching[0]), tag) : (-1, "");
    }
    private void ClearInitial()
    {
        for (int i = 0; i < _owned.Count; i++)
            if (_owned[i].ConfirmedInitial.Length > 0) _owned[i] = _owned[i] with { ConfirmedInitial = "" };
    }

    private void ConfirmStarter()
    {
        if (!CanRecord) return;
        var (index, tag) = InitialCandidate(RunSettings());
        if (index < 0 || tag.Length == 0) return;
        var item = _owned[index];
        _owned[index] = item with { ConfirmedInitial = item.ConfirmedInitial == tag ? "" : tag };
        SetRun(_settings);
    }

    private void RecheckOpening()
    {
        _visibleRite = null;
        _offers = null;
        if (_closed) return;
        if (_settings.Opening is not { } confirmed)
        {
            if (_board != null) Dispatcher.BeginInvoke(() => { if (!_closed) RefreshExpedition(); });
            return;
        }
        try { if (confirmed.StillPresent(_openingRelics.Read())) return; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        ClearInitial();
        _settings = _settings with { Opening = null };
        _status.Text = "收藏记录已变更，先取消原有遗物加成。";
        Dispatcher.BeginInvoke(() => { if (!_closed) SetRun(_settings); });
    }
}
