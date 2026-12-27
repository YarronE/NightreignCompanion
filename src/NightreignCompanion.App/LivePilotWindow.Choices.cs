using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private readonly ComboBox _discard = new();
    private readonly TextBox _price = new() { MaxLength=10 }, _runes = new() { MaxLength=10 };
    private sealed record Quote(CaptureIdentity Target, string Occurrence, string Fingerprint, long Price, long Runes);
    private Quote? _quote;
    private LiveOwned? SelectedDiscard => (_discard.SelectedItem as ComboBoxItem)?.Tag as LiveOwned;
    private bool CanRecordWeapon(LiveOwned? discard) => (discard is null || _owned.Any(i => ReferenceEquals(i,discard))) && _owned.Count-(discard is null ? 0 : 1)<6;
    private string? CurrentOccurrence => _update.LootOccurrenceId is { } id ? _visionEpoch+":"+id : null;
    private bool Affordable(ObservedWeapon item) => _quote is { } quote && quote.Target==item.Target && quote.Fingerprint==item.Fingerprint
        && quote.Occurrence==CurrentOccurrence && quote.Runes>=quote.Price;
    private string ShopAdvice(ObservedWeapon item) => _quote is not { } quote || quote.Target!=item.Target || quote.Fingerprint!=item.Fingerprint || quote.Occurrence!=CurrentOccurrence
        ? "售价和当前卢恩待核对，暂缓购买。"
        : quote.Runes<quote.Price ? $"卢恩不足，还差 {quote.Price-quote.Runes}。先保留现装。"
        : _autoRunes && RuneBudget.ToNext(RunSettings().CurrentLevel) is { } cost && quote.Runes >= cost && quote.Runes - quote.Price < cost
            ? $"买完剩 {quote.Runes - quote.Price:N0} 卢恩，预计不够升一级。先预留 {cost:N0} 卢恩，到赐福核对。"
            : $"买得起，购买后剩余 {quote.Runes-quote.Price} 卢恩。先预留升级需要的卢恩再决定。";
    private UIElement BuildChoiceChecks()
    {
        var panel=new StackPanel();
        _price.TextChanged+=(_,_)=>_quote=null; _runes.TextChanged+=(_,_)=>_quote=null;
        panel.Children.Add(Text("若已实际丢弃一件武器，选择它后再确认领取。",12)); panel.Children.Add(_discard);
        _discard.DropDownOpened+=(_,_)=>
        {
            _discard.Items.Clear(); _discard.Items.Add(new ComboBoxItem {Content="没有丢弃，背包有空位"});
            foreach (var item in _owned) _discard.Items.Add(new ComboBoxItem {Content=item.Weapon.DisplayName+" · "+item.Position+" · "+item.SlotId,Tag=item});
            _discard.SelectedIndex=0;
        };
        panel.Children.Add(Text("商店当前候选售价",12)); panel.Children.Add(_price);
        panel.Children.Add(Text("购买前持有卢恩",12)); panel.Children.Add(_runes);
        panel.Children.Add(Button("核实这件候选的价格",()=>
        {
            if (_settings.CandidateContext!="shop" || _update.StableScene!=VisionScene.Loot || _update.RawScene!=VisionScene.Loot ||
                _update.SelectedWeapon is not {IsResolved:true} item || CurrentOccurrence is not {} occurrence || !_capture.IsRunning || item.Target!=_capture.CurrentTarget ||
                DateTimeOffset.UtcNow-item.CapturedAt>TimeSpan.FromSeconds(2.5)) { _status.Text="请选中商店武器并保持详情，选择商店来源。"; return; }
            if (!long.TryParse(_price.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var price) || price<0 ||
                !long.TryParse(_runes.Text,NumberStyles.None,CultureInfo.InvariantCulture,out var runes) || runes<0) { _status.Text="售价和卢恩需为非负整数。"; return; }
            _quote=new(item.Target,occurrence,item.Fingerprint,price,runes); RenderAdvice(); _status.Text=ShopAdvice(item);
        }));
        return new Expander { Header="领取核对 · 背包替换与商店价格",Content=panel,Foreground=Palette.Text };
    }
}
