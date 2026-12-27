using System.Text.Json;
using NightreignCompanion.Vision;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace NightreignCompanion.FieldProbe;

/// <summary>Replays only a previously saved private field-test PNG with its original identity sidecar.</summary>
internal static class SavedFrameReplay
{
    internal static async Task<PixelFrame> ReadAsync(string path, string allowedFolder)
    {
        var absolute = Path.GetFullPath(path);
        var folder = Path.GetFullPath(allowedFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!absolute.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !Path.GetExtension(absolute).Equals(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Replay must name an existing PNG inside this checkout's private local/field-test folder.");
        using var metadata = JsonDocument.Parse(await File.ReadAllTextAsync(Path.ChangeExtension(absolute, ".json")));
        var original = metadata.RootElement.GetProperty("frame");
        var width = original.GetProperty("width").GetInt32();
        var height = original.GetProperty("height").GetInt32();
        var identity = new CaptureIdentity(original.GetProperty("targetId").GetString()!, original.GetProperty("title").GetString()!,
            original.GetProperty("processId").GetInt32(), width, height, original.GetProperty("generation").GetInt64());
        var file = await StorageFile.GetFileFromPathAsync(absolute);
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        if (decoder.PixelWidth != width || decoder.PixelHeight != height) throw new InvalidOperationException("Saved PNG dimensions differ from its original frame metadata.");
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return new PixelFrame(width, height, width * 4, pixels.DetachPixelData(), original.GetProperty("revision").GetInt64(),
            original.GetProperty("capturedAt").GetDateTimeOffset(), identity);
    }
}
