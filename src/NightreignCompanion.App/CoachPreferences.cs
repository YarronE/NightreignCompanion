using System.IO;
using System.Text.Json;

namespace NightreignCompanion.App;

internal enum CoachHelp { Direct, Clue, Independent }

// Only an explicit choice for this particular lesson can leave memory.
// No window identity, inventory, observations, friend, proposal or progress.
internal sealed class CoachPreferences(string? file)
{
    internal const string Topic = "ironeye.spend";
    internal static CoachPreferences Local() =>
        new(Path.Combine(Path.GetDirectoryName(LiveSettings.PathOnDisk)!, "coach.json"));

    internal CoachHelp? Read()
    {
        if (file is null) return null;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 512) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 2 ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var number) || number != 1 ||
                !root.TryGetProperty(Topic, out var level) || level.ValueKind != JsonValueKind.String) return null;
            return level.GetString() switch
            {
                nameof(CoachHelp.Direct) => CoachHelp.Direct,
                nameof(CoachHelp.Clue) => CoachHelp.Clue,
                nameof(CoachHelp.Independent) => CoachHelp.Independent,
                _ => null
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal bool Save(CoachHelp? help)
    {
        if (file is null || help.HasValue && !Enum.IsDefined(help.Value)) return false;
        try
        {
            if (help is null)
            {
                File.Delete(file);
                return !File.Exists(file);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var payload = new Dictionary<string, object> { ["version"] = 1, [Topic] = help.ToString()! };
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(payload));
                File.Move(temp, file, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return Read() == help;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
