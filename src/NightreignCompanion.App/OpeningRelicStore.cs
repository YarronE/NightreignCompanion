using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

// All callers run on the UI dispatcher. Updates reread the latest state, including manual edits.
internal sealed class OpeningRelicStore(string path)
{
    internal static OpeningRelicStore Shared { get; } = new(Path.Combine(RepositoryPaths.FindRoot(), "local", "settings", "opening-relics.json"));
    internal event Action? Changed;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented=true, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, Converters={new JsonStringEnumConverter(allowIntegerValues:false)}, MaxDepth=12 };
    internal OpeningRelics Read()
    {
        if (!File.Exists(path)) return new();
        if (new FileInfo(path).Length>524288) throw new ArgumentException("遗物文件过大。");
        return Parse(File.ReadAllText(path));
    }
    internal static OpeningRelics Parse(string text)
    {
        if(text.Length>131072) throw new ArgumentException("遗物文件过大。");
        using var doc=JsonDocument.Parse(text,new JsonDocumentOptions {MaxDepth=12});
        void Check(JsonElement e)
        {
            if(e.ValueKind==JsonValueKind.Object) {var keys=new HashSet<string>();foreach(var p in e.EnumerateObject()){if(!keys.Add(p.Name))throw new ArgumentException("遗物文件有重复字段。");Check(p.Value);}}
            else if(e.ValueKind==JsonValueKind.Array)foreach(var v in e.EnumerateArray())Check(v);
        }
        Check(doc.RootElement);
        var value=JsonSerializer.Deserialize<OpeningRelics>(text,Json)??throw new ArgumentException("遗物配置为空。");
        OpeningRelicAdvisor.Validate(value);return value;
    }
    internal OpeningRelics Update(Func<OpeningRelics,OpeningRelics> change)
    {
        var old=Read();var next=change(old);OpeningRelicAdvisor.Validate(next);
        var text=JsonSerializer.Serialize(next,Json);
        if(text==JsonSerializer.Serialize(old,Json))return old;
        if (text.Length > 131072) throw new ArgumentException("遗物文件过大，请减少记录。");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {File.WriteAllText(temporary,text);File.Move(temporary,path,true);}
        finally {if(File.Exists(temporary))File.Delete(temporary);}
        Changed?.Invoke();return next;
    }
    internal static bool SameItem(OwnedRelic existing, OwnedRelic other)
    {
        static string Key(string text) => OpeningRelicAdvisor.Normalize(text);
        if (Key(existing.Name) != Key(other.Name)) return false;
        if (CommunityLibrary.Fixed(existing.Name) != null) return true;
        return existing.Color == other.Color &&
            existing.Effects.Select(Key).Order().SequenceEqual(other.Effects.Select(Key).Order());
    }
    // Keep the last expired batch separate. No solver, game card or equipment
    // confirmation reads from this file. It has neither slots nor a vessel.
    internal string ReviewPath => Path.ChangeExtension(path, ".review.json");
    internal string ReviewWarning { get; private set; } = "";
    internal OwnedRelic[] PendingReview(OpeningRelics active)
    {
        var previous = new OpeningRelicStore(ReviewPath).Read();
        return [.. previous.Owned.Where(item => item.Id.StartsWith("screen:", StringComparison.Ordinal) &&
            !active.Owned.Any(current => current.Id == item.Id || current.Id == "manual:" + item.Id[7..] || SameItem(item, current)))];
    }

    internal void BeginScan(Func<OwnedRelic, bool>? retainObserved = null)
    {
        var explicitReset = retainObserved == null;
        ReviewWarning = "";
        bool clearedReview = false, updated = false;
        Update(state =>
        {
            var expired = state.Owned.Where(relic => relic.Id.StartsWith("screen:", StringComparison.Ordinal)
                && retainObserved?.Invoke(relic) != true).ToArray();
            if (explicitReset)
            {
                // The editor asks explicitly before clearing the two automatic lists.
                if (File.Exists(ReviewPath)) { File.Delete(ReviewPath); clearedReview = true; }
            }
            else if (expired.Length > 0)
            {
                try
                {
                    new OpeningRelicStore(ReviewPath).Update(_ => new() { Owned = [.. expired] });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    // A broken draft must never keep expired observations active.
                    ReviewWarning = "上次扫描未能保留。请重新查看遗物详情。";
                }
            }
            updated = expired.Length > 0 || state.VesselName.Length != 0 || state.Slots.Any(c => c != RelicColor.Unknown);
            return state with
            {
                Owned = [.. state.Owned.Where(item => !expired.Contains(item))],
                Slots = [RelicColor.Unknown, RelicColor.Unknown, RelicColor.Unknown],
                VesselName = ""
            };
        });
        if (clearedReview && !updated) Changed?.Invoke();
    }
}
