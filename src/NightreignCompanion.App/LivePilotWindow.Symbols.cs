using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private Choice? _labelPending;
    private UIElement SymbolControls()
    {
        var panel = new StackPanel();
        var choices = Enum.GetValues<PoiKind>().Where(k => k is not (PoiKind.FireSite or PoiKind.Grace or PoiKind.Destination))
            .Select(k => new Choice(k.ToString(), new JourneyPoi(k, default).Name))
            .Concat(BuildGuide.Lords.Values.Where(v => v.Length > 0).Distinct().Select(t => new Choice("Affinity", "属性小图标 · " + t))).ToArray();
        var picker = new ComboBox { ItemsSource = choices, DisplayMemberPath = "Display", SelectedIndex = 0 };
        panel.Children.Add(Text("在默认缩放下学习地图图标。特征只保存在本机。", 12));
        panel.Children.Add(picker);
        panel.Children.Add(Button("框选一个地点或属性图标", () =>
        {
            if (_frame is null || !_update.MapIsOpen || _update.RawScene != VisionScene.Map || _frame.Target != _capture.CurrentTarget ||
                _mapDirection is { Zoom: < .9 or > 1.1 } || picker.SelectedItem is not Choice choice)
            { _status.Text = "请先打开默认缩放的地图，等识别稳定。"; return; }
            BeginEditCheckpoint();
            _paused = true; _drawingRegion = true; _marking = false; _overlay.Hide();
            _labelPending = new(choice.Id, choice.Id == "Affinity" ? choice.Display.Split(" · ")[^1] : "");
            _status.Text = "紧贴" + choice.Display + "的外轮廓拖选，避免框进附近图标。按 Esc 取消。";
        }));
        panel.Children.Add(Button("记住本局已选夜王的头像", () =>
        {
            if (_frame is null || !_update.MapIsOpen || _update.RawScene != VisionScene.Map || _frame.Target != _capture.CurrentTarget ||
               !BuildGuide.Lords.ContainsKey(_settings.Nightlord) || _mapDirection is not { Zoom: >= .9 and <= 1.1 })
            { _status.Text = "先手选本局夜王，打开默认缩放的地图，确认左下角头像可见。"; return; }
            try
            {
                _mapIcons.Symbols = _mapIcons.Symbols.Learn(_frame, new(.5908, .7462, .0394, .0576), "Nightlord", _settings.Nightlord);
                _status.Text = "已在本机记住" + _settings.Nightlord + "，下局可选自动识别。";
            }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        }));
        return new Expander { Header = "补充地点和夜王图标", Content = panel, Foreground = Palette.Text };
    }
}
