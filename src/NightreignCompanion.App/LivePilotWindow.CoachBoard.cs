using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private sealed partial class ExpeditionBoard
    {
        private CoachControls _coachControls = null!;
        private Button _coachToggle = null!, _removeKey = null!, _detour = null!;
        private long? _keyWithdrawn;

        private void InstallCoaching(Panel panel)
        {
            _coachToggle = CoachControls.Command("只看下一站", () => _host.ChangeCoach(!_host._coach.Enabled));
            _coachToggle.ToolTip = "收起后面的站点。选路和武器建议保持不变。";
            panel.Children.Add(_coachToggle);
            _coachControls = new(_host._coach, _host.CoachChanged,
                shown => _host.CurrentCoach(shown, out var current) ? current : null);
            _coachControls.RequestChurch += shown => _host.MeetFriend(shown, null);
            panel.Children.Add(_coachControls);
            _detour = CoachControls.Command("这条路走不了，换一站", () => _host.AvoidLeg(_coachControls.Shown));
            panel.Children.Add(_detour);
            _removeKey = CoachControls.Command("我没拿到钥匙", () =>
            {
                if (!_host.CurrentCoach(_coachControls.Shown, out var d) || !_host.CanRecord) return;
                bool restore = _keyWithdrawn == _host._expeditionRevision;
                if (restore == d.Input.Needs.HasStoneswordKey) return;
                _keyWithdrawn = restore ? null : _host._expeditionRevision;
                SetKit(StoneswordKey.Name, restore);
            });
            panel.Children.Add(_removeKey);
        }

        private bool RenderCoach(LiveSettings opt, CoachDecision? decision, bool active, bool key)
        {
            var menu = _host._update.StableScene is VisionScene.Inventory or VisionScene.Loot or VisionScene.Relics;
            _coachToggle.Content = _host._coach.Enabled ? "展开整条路线" : "只看下一站";
            _coachToggle.Visibility = opt.Character == "铁眼" && !menu && _before.Visibility != Visibility.Visible &&
                !_host._runEndObserved ? Visibility.Visible : Visibility.Collapsed;
            _coachControls.Visibility = active && !menu && !_host._runEndObserved &&
                (decision != null || _host._coach.Paused) ? Visibility.Visible : Visibility.Collapsed;
            if (key || !active || _keyWithdrawn != _host._expeditionRevision) _keyWithdrawn = null;
            _removeKey.Content = key ? "我没拿到钥匙" : "撤销更正，我有钥匙";
            _detour.Visibility = active && _host._coach.Question == CoachQuestion.Landmark &&
                decision is { Leg.Index: >= 0, CanPlan: true, Input.Map: true } ? Visibility.Visible : Visibility.Collapsed;
            _removeKey.Visibility = active && (key || _keyWithdrawn != null) && _host.CanRecord && _host._coach.Owner == GuideOwner.Companion &&
                decision is { Urgent: false, Input.Map: true } && !_host._coach.Paused ? Visibility.Visible : Visibility.Collapsed;
            _next.Visibility = _why.Visibility = _stops.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
            if (!active) return false;
            _budget.Visibility = Visibility.Collapsed;
            _next.Text = _why.Text = _budget.Text = "";
            _stops.Children.Clear();
            _stopsKey = "";
            var preparing = _before.Visibility == Visibility.Visible;
            _coachControls.Display(decision, preparing, _host._runEndObserved);
            if (decision?.CanMarkSite != true)
            {
                _actions.Visibility = Visibility.Collapsed;
                if (decision is { Urgent: false, Input.Map: true } && _host._coach.Owner == GuideOwner.Companion && _shown?.Journey.Endpoint >= 0)
                {
                    _actions.Visibility = _autoEnd.Visibility = Visibility.Visible;
                    _confirmKey.Visibility = _finish.Visibility = _avoid.Visibility = Visibility.Collapsed;
                }
            }
            if (_shown != null) return true;
            // Keep equipment and relic inspection available on demand. A quiet
            // field must not reveal the previous route through the empty state.
            if (_host._update.StableScene is VisionScene.Inventory or VisionScene.Loot or VisionScene.Relics ||
                _host._preparation is Preparation.Title or Preparation.SystemNotice || preparing &&
                (opt.Checklist != null || opt.Opening != null) && !_host._runEndObserved) return true;
            _candidate.Visibility = Visibility.Collapsed;
            _lead.Text = _host._runEndObserved ? "这局到这里" : preparing ? "拿上初始弓就能出发" :
                decision?.Urgent == true ? decision.Action : "打开地图，看自己在哪儿";
            _message.Text = _host._runEndObserved ? "已清空本局路线和装备记录。" :
                preparing ? "有退路时，试一次标记再拉开射击。按键看游戏提示。" :
                decision?.Urgent == true ? decision.Detail : "在安全的地方再决定下一站。";
            _message.Visibility = Visibility.Visible;
            return true;
        }
    }
}
