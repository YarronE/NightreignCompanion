using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private sealed partial class ExpeditionBoard
    {
        private void SetPhase(bool preparing, BuildAdvice advice)
        {
            _levelField.Visibility = _duringRun.Visibility = preparing ? Visibility.Collapsed : Visibility.Visible;
            _before.Visibility = preparing ? Visibility.Visible : Visibility.Collapsed;
            if (!preparing) return;
            var spec = advice.Active.Spec;
            _build.Text = (advice.FromCollection ? "推荐  " : "") + spec.Name;
            _matchup.Text = advice.Nightlord.Length > 0 && advice.Counter.Length > 0
                ? advice.Nightlord + (BuildGuide.Lords.GetValueOrDefault(advice.Nightlord) == advice.Counter &&
                    advice.Counter is "圣" or "火" or "雷" or "魔力" ? "怕" + advice.Counter + "伤" :
                    "  ·  " + advice.Counter) + "    " + advice.Active.Status
                : advice.Active.Status;
            _tactic.Text = spec.Early.Length > 0 ? spec.Early : spec.Tactic;
            _notes.Visibility = Visibility.Collapsed;
        }

        private bool Seen(OpeningChecklist list)
        {
            if (_host._update.StableScene != VisionScene.Relics || !_host._relicStable ||
                _host._relicVesselPending || _host._relicObservation?.Character != list.Role ||
                _host._relicObservation.IsComparisonCandidate && _host._currentRiteItem == null) return false;
            for (int i = 0; i < list.Slots.Length; i++)
                if (list.Slots[i] is { } wanted && (_host._riteVisit.Slots[i] is not { } seen ||
                    !OpeningChecklist.SameRoll(wanted, seen))) return false;
            return true;
        }

        // OCR can change the build, the button's meaning or its rolls while the
        // mouse button or space bar is held. Never accept the replacement action.
        private sealed record OpeningPress(Button Button, OpeningFit? Fit, OpeningChecklist? List, bool Inspected,
            long OfferRevision, long ExpeditionRevision, CaptureIdentity? Source, ConfirmedOpening? Opening);
        private OpeningPress? _openingPress;
        internal void RememberOpeningPress(Button button) => _openingPress = new(button, _suggestion, _shownChecklist,
            _suggestionInspected, _host._offerRevision, _host._expeditionRevision, _host._boundTarget, _host._settings.Opening);

        private Button OpeningButton(string title, Action commit, bool primary = true)
        {
            var button = primary ? Primary(title, null) : new Button { Content = title };
            button.PreviewMouseLeftButtonDown += (_, _) => RememberOpeningPress(button);
            button.PreviewKeyDown += (_, e) =>
            {
                if (!e.IsRepeat && e.Key is Key.Space or Key.Return) RememberOpeningPress(button);
            };
            button.Click += (_, _) =>
            {
                var press = _openingPress;
                _openingPress = null;
                if (!button.IsEnabled || button.Visibility != Visibility.Visible) return;
                if (press != null && press.Button == button &&
                    (!ReferenceEquals(press.Fit, _suggestion) || !ReferenceEquals(press.List, _shownChecklist) ||
                    press.Inspected != _suggestionInspected || press.OfferRevision != _host._offerRevision ||
                    press.ExpeditionRevision != _host._expeditionRevision || press.Source != _host._boundTarget ||
                    !ReferenceEquals(press.Opening, _host._settings.Opening)))
                {
                    _host._status.Text = "配装刚刚更新，请核对后再确认。";
                    return;
                }
                commit();
            };
            return button;
        }

        private ConfirmedOpening? _shownOpening;
        private void ReopenLoadout()
        {
            if (_shownOpening == null || !ReferenceEquals(_shownOpening, _host._settings.Opening) ||
                !_host.PreparingNextOpening || _host._closed) return;
            _host.ClearInitial();
            _host._riteVisit.Reset();
            _host.SetRun(_host._settings with { Opening = null, Checklist = null });
            _host._status.Text = "已撤回遗物加成，保留原来的打法。";
        }

        private void AdoptSuggestion()
        {
            // Recheck the current source and exact rolls even for an accessibility invocation.
            var context = _host.RunSettings();
            if (_suggestion is not { } fit || _suggestedFrom == null || _host._closed ||
                !_host.PreparingNextOpening || context.Opening != null || context.Checklist != null ||
                !ReferenceEquals(_suggestedFrom, _host.Offers(context)) ||
                context.Character != fit.Build.Role || _host._update.StableScene == VisionScene.Relics &&
                (_host._relicObservation?.Character != context.Character || !_host._relicStable || _host._relicVesselPending))
                return;
            var list = OpeningChecklist.For(context.Character, fit.Plan.Sets.FirstOrDefault());
            if (list == null || !list.Vessel.Recorded) return;
            if (_suggestionInspected && (!Seen(list) || _host._connected && (_host._frame is not { } frame ||
                !_host.CurrentOverlayObservation(frame, DateTimeOffset.UtcNow)))) return;
            var confirm = _suggestionInspected;
            _host.ApplyOpening(new(context.Character, _host._settings.Nightlord, fit.Build.Name, context.TeamPlay,
                null, PartyChosen: false, Checklist: list));
            if (confirm) _host.ConfirmChecklist(list);
        }

        private static Brush StoneInk(RelicColor color) => color switch
        {
            RelicColor.Red => Palette.Brush("#F6AFA4"),
            RelicColor.Blue => Palette.Blue,
            RelicColor.Yellow => Palette.Gold,
            RelicColor.Green => Palette.Brush("#93E0BE"),
            _ => Palette.Text
        };

        private void ShowSlots(OpeningChecklist? list, OpeningRelics? available, bool confirmed, RiteHint? hint)
        {
            _slotRows.Visibility = list == null ? Visibility.Collapsed : Visibility.Visible;
            if (list == null) return;
            int focus = hint?.Cells.FirstOrDefault(cell => cell.Focus)?.Number ?? 0;
            var key = list.Role + "/" + list.Vessel.Name + "/" + _host._offerRevision + "/" + focus + "/" + confirmed + "/" +
                string.Join("/", list.Slots.Select(x => x?.Id));
            if (_rowsKey == key) return;
            _rowsKey = key;
            _slotRows.Children.Clear();
            for (int i = 0; i < list.Slots.Length; i++)
            {
                var item = list.Slots[i];
                var known = item == null || confirmed || available?.Owned.Any(r => OpeningChecklist.SameRoll(item, r)) == true;
                var color = item?.Color ?? list.Vessel.Slots[i];
                var stack = new StackPanel();
                var name = item?.Name ?? (confirmed ? "未确认" : "还没找到合适的遗物");
                stack.Children.Add(Label(name, 16, item == null ? Palette.Muted : Palette.Text));
                if (item != null)
                    stack.Children.Add(Label(string.Join("、", item.Effects) + (known ? "" : "  ·  待核对"), 14, known ? Palette.Muted : Palette.Gold));
                var row = Pair(Label((i+1) + "   " + RelicVessels.Label(color), 16, StoneInk(color)), stack, 69);
                _slotRows.Children.Add(new Border
                {
                    Child = row, Padding = new(12, 8, 12, 8),
                    Background = focus == i+1 ? Palette.Button : Brushes.Transparent,
                    BorderThickness = new(0, 1, 0, 0), BorderBrush = Palette.Line
                });
            }
        }

        private void ShowOpening(BuildAdvice advice, LiveSettings opt, RiteHint? hint, bool menu)
        {
            var offers = _host.Offers(opt);
            bool inRites = _host._update.StableScene == VisionScene.Relics;
            bool otherHero = inRites && _host._relicStable && _host._relicObservation is { Character.Length: > 0 } observed &&
                observed.Character != opt.Character;
            bool preparing = _host.PreparingNextOpening && _host._preparation is not (Preparation.Title or Preparation.SystemNotice);
            bool equipped = opt.Opening?.Role == opt.Character;
            var fit = offers.Fits.FirstOrDefault(f => f.Build.Name == advice.Active.Spec.Name);
            var chosen = opt.Checklist?.Role == opt.Character ? opt.Checklist : null;
            var draft = fit?.Plan.Vessel.Recorded == true && !otherHero && !equipped && chosen == null &&
                (!inRites || !_host._relicVesselPending && _host._relicObservation is { IsDepthSlot: false } detail &&
                    detail.Character == opt.Character && _host._relicSource == _host._boundTarget) ?
                OpeningChecklist.For(opt.Character, fit.Plan.Sets.FirstOrDefault()) : null;
            var visible = otherHero ? null : chosen ?? draft;
            bool previewOnly = inRites && _host._ritePreviewOnly;
            _shownChecklist = preparing && !equipped && !otherHero && !previewOnly ? chosen : null;
            _shownOpening = preparing && equipped ? opt.Opening : null;
            ReopenStones.Visibility = _shownOpening != null ? Visibility.Visible : Visibility.Collapsed;
            _suggestion = draft != null && preparing && !previewOnly ? fit : null;
            _suggestedFrom = _suggestion != null ? offers : null;
            _suggestionInspected = _suggestion != null && Seen(draft!) && draft!.Check(offers.Items).Ready;
            UseSuggestion.Visibility = _suggestion != null ? Visibility.Visible : Visibility.Collapsed;
            UseSuggestion.IsEnabled = !inRites || _host._relicStable && !_host._relicVesselPending;
            if (_suggestion != null)
                UseSuggestion.Content = _suggestionInspected ? $"我已装备这 {draft!.Count} 件" : "采用" + _suggestion.Build.Name + "配装";
            _reviewRelics.Content = previewOnly ? "整理收藏" : offers.Count == 0 ? "查看我的遗物" : "调整配装";
            _checklistTitle.Visibility = visible != null || equipped && !otherHero ? Visibility.Visible : Visibility.Collapsed;
            _checklistTitle.Text = equipped ? "已确认  ·  " + opt.Opening!.Vessel :
                visible != null ? (chosen == null ? "推荐" : "计划") + "  ·  " + visible.Vessel.Name : "";
            ShowSlots(visible, offers.Items, equipped, hint);
            if (hint != null)
            {
                _lead.Text = hint.Action;
                _message.Text = hint.Reason;
                _candidate.Text = hint.Next.Contains(_host._editRite, StringComparison.Ordinal) ? "" : hint.Next;
            }
            else if (!menu && _host._preparation is not (Preparation.SystemNotice or Preparation.Departure))
            {
                _lead.Text = equipped ? "可以出击了" : chosen != null ? "核对这组遗物" :
                    offers.Count == 0 ? "用初始装备就能出发" :
                    draft != null ? "试试" + advice.Active.Spec.Name : "先核对供具";
                _message.Text = equipped ? "落地后打开地图，先找沿途能拿武器的据点。" :
                    offers.Error.Length > 0 ? offers.Error : chosen != null ? "按槽位对照完整词条，装好再确认。" :
                    offers.Count == 0 ? "选好角色直接出发。落地后开地图，看到武器时展开详情。" :
                    draft == null ? "在「变更供具」里停一下，看看手里的遗物能装进哪一槽。" :
                    fit!.Supported ? fit.Why : "先用这组遗物过渡，拿到关键武器再调整。";
                if (IroneyeAdvice.Applies(advice) && chosen == null && !equipped && !inRites && offers.Count == 0 && offers.Error.Length == 0)
                {
                    _lead.Text = "拿上初始弓就能出发";
                    _message.Text = "落地开图看下一站。看到武器就展开详情。" + IroneyeAdvice.Opening(advice);
                }
                _candidate.Text = !equipped && offers.Pending > 0 ? $"上次还有 {offers.Pending} 件待核对" : "";
                if (equipped && visible == null) _candidate.Text = string.Join("、", opt.Opening!.Items.Select(i => i.Name));
            }
            if (otherHero)
            {
                _lead.Text = "先核对角色";
                _message.Text = $"遗物仪式是{_host._relicObservation!.Character}，本局计划是{opt.Character}。";
                _candidate.Text = "在右侧切换角色";
            }
            var canConfirm = false;
            if (_shownChecklist != null)
            {
                var check = _shownChecklist.Check(offers.Items);
                if (check.Ready && _host.MayConfirmChecklist(_shownChecklist))
                {
                    ConfirmStones.Content = $"我已装备这 {_shownChecklist.Count} 件";
                    canConfirm = true;
                }
                else if (!check.Ready) _candidate.Text = check.Hint;
            }
            ConfirmStones.Visibility = canConfirm ? Visibility.Visible : Visibility.Collapsed;
            var key = opt.Character + "|" + opt.TeamPlay + "|" + opt.PreferredBuild + "|" + advice.Active.Spec.Name + "|" +
                opt.Nightlord + "|" + _host._offerRevision;
            if (key == _rankKey) return;
            _rankKey = key;
            _ranks.Children.Clear();
            var ranked = offers.First != null
                ? offers.Fits.Select(f => advice.Ranked.First(o => f.Build.Name == o.Spec.Name))
                : advice.Ranked.AsEnumerable();
            foreach (var option in ranked.Where(o => o.Spec.Name != advice.Active.Spec.Name &&
                (opt.TeamPlay || !BuildGuide.TeamSpecialist(o.Spec))).Take(2))
            {
                var candidate = offers.Fits.FirstOrDefault(f => f.Build.Name == option.Spec.Name);
                var pick = Button("", () => _host.ChooseRunBuild(option.Spec.Name));
                var focus = option.Spec.Keys.Length == 0 && option.Spec.Affinity.Length > 0 && !option.HasKey &&
                    option.Spec.Support.FirstOrDefault(s => s.Contains(option.Spec.Affinity)) is { } supply
                    ? "留意" + supply : option.Status;
                pick.Content = Pair(Label(option.Spec.Name, 16, Palette.Text), Label(focus, 14), 130);
                System.Windows.Automation.AutomationProperties.SetName(pick, option.Spec.Name + "，" + focus);
                pick.Background = Palette.Input;
                pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                pick.BorderThickness = new(0);
                pick.Margin = new(0, 6, 0, 2);
                pick.ToolTip = (option.Spec.Early.Length > 0 ? option.Spec.Early : option.Spec.Tactic) + "\n" +
                    (candidate != null ? candidate.Detail + "\n" : "") + "选择后仍会根据本局武器调整";
                _ranks.Children.Add(pick);
            }
            _switchLabel.Visibility = _ranks.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
