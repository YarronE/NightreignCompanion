using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NightreignCompanion.Data;

namespace NightreignCompanion.App;

// Installation evidence is independent of capture. This reader only opens
// Steam library metadata and two fixed files. It never opens the game process.
internal enum ClientMatch { Checking, NoTables, Missing, Ambiguous, Unavailable, Changed, Matched }

internal sealed record ClientEvidence(ClientMatch Status, string Build = "", DateTimeOffset CheckedAt = default)
{
    internal bool Verified => Status == ClientMatch.Matched;
    internal string Summary => Status switch
    {
        ClientMatch.Checking => "核对本机资料中",
        ClientMatch.Matched => "本机资料已核对",
        ClientMatch.Changed => "版本不同，使用攻略",
        ClientMatch.Ambiguous => "多份安装，使用攻略",
        ClientMatch.Missing => "未找到游戏安装",
        ClientMatch.NoTables => "未加载本机资料",
        _ => "资料未核对，使用攻略"
    };
    internal string Detail => Verified ?
        $"已核对 Steam 版本 {Build}、游戏文件和参数文件。夜王对策与武器基础属性可查表，当前持有和附加效果仍以画面、手动确认为准。" :
        "当前按攻略和画面推荐。未用本机参数表判断武器基础属性或品质。";
}

internal static class InstalledClient
{
    private const string AppId = "2622380";
    private const string DirectoryName = "ELDEN RING NIGHTREIGN";
    private const string Manifest = "appmanifest_2622380.acf";

    // Re-evaluate when a new source is bound. A late worker cannot publish
    // evidence for an older request. The game capture never waits for a hash.
    private static readonly object Gate = new();
    private static Task<ClientEvidence>? _check;
    internal static ClientEvidence Current
    {
        get
        {
            var task = Volatile.Read(ref _check);
            return task is { IsCompletedSuccessfully: true } ? task.Result : new(ClientMatch.Checking);
        }
    }
    internal static Task<ClientEvidence> Begin(bool newSource = false)
    {
        lock (Gate)
        {
            if (_check is not null && (!newSource || !_check.IsCompleted)) return _check;
            return _check = Task.Run(Inspect);
        }
    }

    private static ClientEvidence Inspect()
    {
        ClientEvidence Stamp(ClientMatch state, string build = "") => new(state, build, DateTimeOffset.UtcNow);
        try
        {
            if (StaticArmory.ExpectedBuild is not { } expected) return Stamp(ClientMatch.NoTables);
            var libraries = Libraries().Where(d => File.Exists(Path.Combine(d, Manifest)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            if (libraries.Length != 1) return Stamp(libraries.Length == 0 ? ClientMatch.Missing : ClientMatch.Ambiguous);
            string steamApps = libraries[0];
            var manifest = Path.Combine(steamApps, Manifest);
            var acf = ReadSmallFile(manifest);
            var build = Value(acf, "buildid");
            if (Value(acf, "appid") != AppId || Value(acf, "installdir") != DirectoryName ||
                Value(acf, "StateFlags") != "4") return Stamp(ClientMatch.Unavailable);
            if (build != expected.SteamBuild) return Stamp(ClientMatch.Changed);
            var folder = Path.Combine(steamApps, "common", DirectoryName, "Game");
            var exe = Path.Combine(folder, "nightreign.exe");
            var regulation = Path.Combine(folder, "regulation.bin");
            var version = FileVersionInfo.GetVersionInfo(exe);
            var executableVersion = $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}.{version.FilePrivatePart}";
            if (expected.ExecutableVersion != executableVersion) return Stamp(ClientMatch.Changed);
            var actual = new BundleBuild(build, executableVersion, expected.RegulationVersion,
                Hash(regulation, 64_000_000), Hash(exe, 512_000_000));
            if (ReadSmallFile(manifest) != acf || !Matches(expected, actual)) return Stamp(ClientMatch.Changed);
            return Stamp(ClientMatch.Matched, build);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or
            System.Security.SecurityException or NotSupportedException or ArgumentException or System.ComponentModel.Win32Exception or
            InvalidDataException or RegexMatchTimeoutException or System.Text.Json.JsonException or CryptographicException)
        { return Stamp(ClientMatch.Unavailable); }
    }

    internal static bool Matches(BundleBuild expected, BundleBuild actual) =>
        actual.SteamBuild == expected.SteamBuild && actual.ExecutableVersion == expected.ExecutableVersion &&
        actual.RegulationVersion == expected.RegulationVersion &&
        actual.ExecutableSha256 is { Length: 64 } && actual.RegulationSha256 is { Length: 64 } &&
        string.Equals(actual.RegulationSha256, expected.RegulationSha256, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(actual.ExecutableSha256, expected.ExecutableSha256, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Libraries()
    {
        var home = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
        if (!Local(home)) yield break;
        var primary = Path.Combine(Path.GetFullPath(home), "steamapps");
        yield return primary;
        var vdf = Path.Combine(primary, "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (Match m in Regex.Matches(ReadSmallFile(vdf), "(?im)^[ \\t]*\"path\"[ \\t]+\"([^\"\\r\\n]{3,768})\"", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150)))
        {
            var path = m.Groups[1].Value.Replace(@"\\", @"\");
            if (Local(path)) yield return Path.Combine(Path.GetFullPath(path), "steamapps");
        }
    }

    private static bool Local(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
        Path.IsPathFullyQualified(path) && new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;

    private static string ReadSmallFile(string path)
    {
        if (new FileInfo(path).Length > 1_048_576) throw new InvalidDataException("Steam metadata too large.");
        return File.ReadAllText(path);
    }

    internal static string Value(string acf, string field)
    {
        var rows = Regex.Matches(acf, "(?im)^[ \\t]*\"" + Regex.Escape(field) + "\"[ \\t]+\"([^\"\\r\\n]{1,100})\"[ \\t]*\\r?$",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(150));
        return rows.Count == 1 ? rows[0].Groups[1].Value : "";
    }

    internal static string Hash(string filename, long limit)
    {
        using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            128 * 1024, FileOptions.SequentialScan);
        if (stream.Length <= 0 || stream.Length > limit) throw new InvalidDataException("Client file length outside bounds.");
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
