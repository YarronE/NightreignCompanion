using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal enum Preparation { None, Title, Roundtable, Facilities, Departure, Quiet, SystemNotice }

// Additional hints for screens the play recognizer deliberately leaves unclassified.
// One hint never implies an item, boss, level or run boundary.
internal static class PreparationReader
{
    internal static Preparation Read(PixelFrame frame, OcrDocument document, VisionScene raw, VisionScene stable)
    {
        if (raw != VisionScene.Unknown || stable != raw || document.Target != frame.Target ||
            document.FrameRevision != frame.Revision || document.CapturedAt != frame.CapturedAt) return Preparation.None;
        var lines = document.Lines.Select(l => (Text: ItemCatalog.Normalize(l.Text), l.Bounds)).ToArray();
        bool Has(string word) => lines.Any(l => l.Text.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (Has("脱机模式") && Has("联机模式") && (Has("帧率") || Has("返回首页画面")) && Has("确定"))
            return Preparation.SystemNotice;
        var logo = Has("NIGHTREIGN") || Has("ELDENRING");
        var notice = Has("确认保存数据") || Has("取得资料") || Has("返回首页画面") || Has("EverdarkSovereigns");
        var credit = lines.Any(l => l.Bounds.Y > .89 && (l.Text.Contains("Bandai", StringComparison.OrdinalIgnoreCase) ||
            l.Text.Contains("2025", StringComparison.Ordinal)));
        if (logo && (credit || Has("继续游戏") || Has("加载游戏") || Has("应用版本") || Has("请按")) ||
            credit && notice || Has("加载游戏") && Has("开始新游戏")) return Preparation.Title;
        if (Has("遗物仪式") && (Has("圆桌") || Has("出击") || Has("出征") || Has("训练场") || Has("图鉴")))
            return Preparation.Facilities;
        if (ExpeditionParty.Departure(document)) return Preparation.Departure;
        if (RoundtableHud(frame)) return Preparation.Roundtable;
        return lines.All(l => l.Text.Length == 0 || l.Text.EndsWith("FPS", StringComparison.OrdinalIgnoreCase)) ||
            Has("读取中") || Has("正在加载") ? Preparation.Quiet : Preparation.None;
    }

    private static bool RoundtableHud(PixelFrame frame)
    {
        if (frame.Height < 720 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .025) return false;
        // The murk counter has a bright crescent on the left, a dark blue
        // strip in the middle and a right-aligned number. A number alone is ambiguous.
        double Fraction(int x0, int x1, int y0, int y1, bool blue = false)
        {
            int X(int x) => (int)Math.Round(x * frame.Width / 2560d);
            int Y(int y) => (int)Math.Round(y * frame.Height / 1440d);
            int left = X(x0), right = X(x1), top = Y(y0), bottom = Y(y1);
            var pixels = frame.Bgra.Span;
            var count = 0;
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    var i = y * frame.Stride + x * 4;
                    int b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                    if (blue ? b > r + 5 && b < 80 : b + g + r > 384 && b > r - 8) count++;
                }
            return (double)count / ((right - left) * (bottom - top));
        }
        var left = Fraction(2240, 2255, 1338, 1368);
        if (left is < .13 or > .55) return false;
        var right = Fraction(2256, 2272, 1338, 1368);
        return right is > .008 and < .18 && left > right * 1.6 &&
            Fraction(2280, 2368, 1340, 1360, blue: true) >= .72 &&
            Fraction(2458, 2483, 1335, 1370) is > .023 and < .55;
    }
}

// A single Roundtable guess must not erase a plan. Only a confirmed expedition
// map followed by several independently captured hub frames can close the run
// when the results screen was skipped. This says nothing about win or loss.
internal sealed class HubReturnGate
{
    private CaptureIdentity? _source;
    private DateTimeOffset _at, _first;
    private long _revision;
    private int _hits;

    internal bool Observe(PixelFrame frame, VisionUpdate update, Preparation preparation, bool registeredMap)
    {
        if (_source != frame.Target) Reset();
        if (!update.Accepted || update.FrameRevision != frame.Revision || update.StableScene != update.RawScene)
        {
            _hits = 0;
            return false;
        }
        if (frame.Revision <= _revision || frame.CapturedAt <= _at) return false;
        if (registeredMap && update is { MapIsOpen: true, StableScene: VisionScene.Map }) _source = frame.Target;
        if (_source == null) return false;
        if (frame.CapturedAt - _at > TimeSpan.FromSeconds(2)) _hits = 0;
        _revision = frame.Revision;
        _at = frame.CapturedAt;
        if (update.StableScene != VisionScene.Unknown || preparation != Preparation.Roundtable)
        {
            _hits = 0;
            return false;
        }
        if (++_hits == 1) _first = _at;
        if (_hits < 3 || _at - _first < TimeSpan.FromMilliseconds(650)) return false;
        Reset();
        return true;
    }

    internal void Reset()
    {
        _source = null;
        _revision = 0;
        _at = _first = default;
        _hits = 0;
    }
}
