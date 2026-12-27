using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// The game can consume an item outside the inventory. Carry each observation
// briefly, separately from the user's explicit run-long confirmations.
internal sealed class CarriedSupplies
{
    private sealed record Selection(string Slot, string Name, DateTimeOffset At, long Revision);
    private readonly Dictionary<string, Selection> _slots = new();
    private CaptureIdentity? _source;
    private Selection? _candidate;
    private string? _dismissed;
    private long _lastRevision;
    private string? _lastKeyCell;
    private DateTimeOffset _keyCellAt, _keyAt, _keyFirstSeen;
    private bool _keyDismissed;
    private DateTimeOffset _lastAt;
    private static readonly HashSet<string> Names = BuildGuide.Supplies.Keys.Append(StoneswordKey.Name)
        .Concat(BuildGuide.Builds.SelectMany(x => x.Support).Where(x => x.EndsWith("露滴") || x == "坚盾油脂"))
        .ToHashSet(StringComparer.Ordinal);

    internal static bool Known(string name) => Names.Contains(ItemCatalog.Normalize(name));
    private static bool Current(Selection s, DateTimeOffset now) => (now - s.At).TotalSeconds is >= 0 and <= 60;
    private bool KeyCurrent(DateTimeOffset now) =>
        !_keyDismissed && _keyAt != default && (now - _keyAt).TotalSeconds is >= 0 and <= 60;
    internal bool NewKey(CaptureIdentity? source, DateTimeOffset now) =>
        _source == source && KeyCurrent(now) && (now - _keyFirstSeen).TotalSeconds is >= 0 and <= 5;
    internal IEnumerable<string> Active(CaptureIdentity? source, DateTimeOffset now)
    {
        if (_source != source) return [];
        var values = _slots.Values.Where(s => Current(s, now)).Select(s => s.Name);
        return (KeyCurrent(now) ? values.Append(StoneswordKey.Name) : values).Distinct();
    }
    internal string? Selected(CaptureIdentity? source, long revision, DateTimeOffset now) =>
        _source == source ? _slots.Values.FirstOrDefault(s => s.Revision == revision && Current(s, now))?.Name : null;

    internal void Dismiss(string name)
    {
        foreach (var slot in _slots.Values.Where(s => s.Name == name).ToArray()) _slots.Remove(slot.Slot);
        if (_candidate?.Name == name) _dismissed = name;
        if (name == StoneswordKey.Name) { _keyDismissed = true; _keyAt = _keyFirstSeen = default; }
    }

    private void ObserveKey(string? cell, DateTimeOffset at)
    {
        // A newly opened menu, an occluded cell or one noisy read is insufficient.
        var agree = cell != null && cell == _lastKeyCell && (at - _keyCellAt).TotalSeconds is >= .1 and <= 2.5;
        var newPickup = cell == "pickup" && (_lastKeyCell != cell || (at - _keyCellAt).TotalSeconds > 2.5);
        _lastKeyCell = cell;
        _keyCellAt = at;
        if (newPickup) _keyDismissed = false;
        if (!agree) return;
        if (cell == "")
        {
            _keyAt = _keyFirstSeen = default;
            foreach (var s in _slots.Values.Where(s => s.Name == StoneswordKey.Name).ToArray()) _slots.Remove(s.Slot);
            _keyDismissed = false;
        }
        else if (!_keyDismissed)
        {
            if (!KeyCurrent(at)) _keyFirstSeen = at;
            _keyAt = at;
        }
    }

    internal void Observe(PixelFrame frame, VisionUpdate update, OcrDocument doc, NormalizedRect area)
    {
        if (!update.Accepted || update.FrameRevision != frame.Revision || doc.Target != frame.Target ||
           doc.FrameRevision != frame.Revision || doc.CapturedAt != frame.CapturedAt) return;
        if (_source != frame.Target)
        {
            _slots.Clear(); _source = frame.Target; _candidate = null; _dismissed = null; _lastRevision = 0; _lastAt = default;
            _lastKeyCell = null; _keyCellAt = _keyAt = _keyFirstSeen = default; _keyDismissed = false;
        }
        if (frame.Revision <= _lastRevision || frame.CapturedAt <= _lastAt) return;
        _lastRevision = frame.Revision; _lastAt = frame.CapturedAt;
        ObserveKey(StoneswordKey.Evidence(frame, update, doc), frame.CapturedAt);
        if (update is not { RawScene: VisionScene.Inventory, StableScene: VisionScene.Inventory } ||
           InventoryCursor.Locate(frame, consumable: true) is not { } slot)
        {
            _candidate = null; _dismissed = null;
            return;
        }
        var lines = doc.Lines.Where(l => area.Contains(l.Bounds.Center)).Select(l => ItemCatalog.Normalize(l.Text))
            .Where(n => n.Length > 0).Distinct().ToArray();
        var label = lines.Length == 1 ? lines[0] : "";
        if (_slots.TryGetValue(slot, out var previous) && previous.Name != label) _slots.Remove(slot);
        if (!Known(label)) { _candidate = null; return; }
        var next = new Selection(slot, label, frame.CapturedAt, frame.Revision);
        var agree = _candidate is { } old && old.Slot == slot && old.Name == label &&
            (next.At - old.At).TotalSeconds is >= .1 and <= 2.5;
        _candidate = next;
        if (_dismissed != label) _dismissed = null;
        if (agree && _dismissed is null && (label != StoneswordKey.Name || !_keyDismissed)) _slots[slot] = next;
    }
}
