using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using WinRT;
using System.Security.Cryptography;
using NightreignCompanion.Vision;
using Windows.AI.MachineLearning;

namespace NightreignCompanion.App;

/// <summary>Optional, local-only PP-OCRv4 line recognition. A crop never bypasses catalog or scene checks.</summary>
internal sealed class WeaponTextReader
{
    private const string Digest = "48FC40F24F6D2A207A2B1091D3437EB3CC3EB6B676DC3EF9C37384005483683B";
    private readonly LearningModelSession _session;
    private readonly string[] _characters;
    private const int Width = 480, Height = 48;
    private static readonly Lazy<WeaponTextReader?> Reader = new(Load);
    internal static string Status { get; private set; } = "尚未读取武器";
    internal static void Prepare() => _ = Reader.Value;
    private static WeaponTextReader? Load()
    {
        try
        {
            var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "text-reader", "ch_PP-OCRv4_rec_infer.onnx");
            if (!File.Exists(path) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) != Digest)
            { Status = "未安装本地中文模型，使用系统识别"; return null; }
            return new(path);
        }
        catch (Exception ex) { Status = "使用系统识别 · " + ex.Message; return null; }
    }
    // Windows.AI.MachineLearning.Native.h exposes this setting on the CPU
    // session options. A single short line should never wake every CPU core.
    [ComImport, Guid("C71E953F-37B4-4564-8658-D8396866DB0D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionThreads
    {
        void SetIntraOpNumThreadsOverride(uint count);
    }

    // The CPU session owns this WinML output tensor. Copy the probabilities
    // in one pass while it is alive, with the projected vector as a fallback.
    [ComImport, Guid("52F547EF-5B03-49B5-82D6-565F1EE0DD49"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITensorNative
    {
        void GetBuffer(out nint data, out uint capacity);
    }

    private WeaponTextReader(string path)
    {
        using var model = LearningModel.LoadFromFilePath(path);
        _characters = ["", .. model.Metadata["character"].Split('\n'), " "];
        var options = new LearningModelSessionOptions();
        options.As<ISessionThreads>().SetIntraOpNumThreadsOverride(1);
        _session = new(model, new LearningModelDevice(LearningModelDeviceKind.Cpu), options);
        Status = "本地中文模型已加载";
    }

    internal static OcrLine? TryRead(PixelFrame frame, NormalizedRect area, ItemCatalog catalog, bool digits = false, bool supplies = false, string? caption = null, bool wallet = false)
    {
        if (!area.IsValid || area.Width > .32 || area.Height is < .012 or > .08 || Reader.Value is not { } reader) return null;
        try
        {
            var width = (int)Math.Round(frame.Width * area.Width);
            var height = (int)Math.Round(frame.Height * area.Height);
            if (height < 12 || width < 12) return null;
            var left = Math.Clamp((int)Math.Round(frame.Width * area.X), 0, frame.Width - width);
            var top = Math.Clamp((int)Math.Round(frame.Height * area.Y), 0, frame.Height - height);
            var pixels = frame.Bgra.Span;
            int resized = Math.Min(Width, (int)Math.Round((double)width * Height / height));
            // Preserve every input pixel, but skip most right padding for
            // short numbers. The dynamic model accepts multiples of 32.
            var stride = digits || wallet ? Math.Clamp((resized + 47) / 32 * 32, 96, Width) : Width;
            var values = new float[Height * stride * 3];
            // Invert the bright caption and suppress the dark, translucent game background.
            for (var y = 0; y < Height; y++)
                for (var x = 0; x < resized; x++)
                {
                    var sx = Math.Clamp((x + .5) * width / resized - .5, 0, width - 1);
                    var sy = Math.Clamp((y + .5) * height / Height - .5, 0, height - 1);
                    var i = (top + (int)sy) * frame.Stride + (left + (int)sx) * 4;
                    var dx = (int)sx + 1 < width ? 4 : 0;
                    var dy = (int)sy + 1 < height ? frame.Stride : 0;
                    var fx = sx - (int)sx; var fy = sy - (int)sy;
                    var a = Tone(pixels, i) * (1 - fx) + Tone(pixels, i + dx) * fx;
                    var b = Tone(pixels, i + dy) * (1 - fx) + Tone(pixels, i + dx + dy) * fx;
                    var v = (float)((a * (1 - fy) + b * fy) / 127.5 - 1);
                    var dst = y * stride + x;
                    values[dst] = values[dst + Height * stride] = values[dst + Height * stride * 2] = v;
                }
            return reader.Decode(values, stride, area, catalog, digits, supplies, caption, wallet);
        }
        catch (Exception ex) { Status = "中文模型未完成识别 · " + ex.Message; return null; }
    }

    private static int Tone(ReadOnlySpan<byte> pixels, int i) =>
        255 - Math.Clamp((((pixels[i + 2] * 77 + pixels[i + 1] * 150 + pixels[i] * 29) >> 8) - 75) * 2, 0, 255);

    private OcrLine? Decode(float[] values, int stride, NormalizedRect area, ItemCatalog catalog, bool digits, bool supplies, string? caption, bool wallet)
    {
        var binding = new LearningModelBinding(_session);
        using var input = TensorFloat.CreateFromArray([1L, 3L, Height, stride], values);
        binding.Bind("x", input);
        var result = _session.Evaluate(binding, "name");
        using var output = (TensorFloat)result.Outputs["softmax_11.tmp_0"];
        if (output.Shape[2] != _characters.Length) { Status = "中文字符表不匹配"; return null; }
        var length = checked((int)(output.Shape[1] * output.Shape[2]));
        var probabilities = ArrayPool<float>.Shared.Rent(length);
        try
        {
            var copied = false;
            try
            {
                output.As<ITensorNative>().GetBuffer(out var data, out var capacity);
                if (data != 0 && capacity >= checked(length * sizeof(float)))
                {
                    Marshal.Copy(data, probabilities, 0, length);
                    copied = true;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or NotSupportedException) { }
            if (!copied) output.GetAsVectorView().ToArray().CopyTo(probabilities, 0);
            return Interpret(probabilities.AsSpan(0, length), area, catalog, digits, supplies, caption, wallet);
        }
        finally { ArrayPool<float>.Shared.Return(probabilities); }
    }

    private OcrLine? Interpret(ReadOnlySpan<float> probabilities, NormalizedRect area, ItemCatalog catalog, bool digits,
        bool supplies, string? caption, bool wallet)
    {
        var text = new System.Text.StringBuilder();
        int previous = 0, count = 0;
        double confidence = 0;
        for (int start = 0; start < probabilities.Length; start += _characters.Length)
        {
            var best = 0;
            for (var k = 1; k < _characters.Length; k++)
                if (probabilities[start + k] > probabilities[start + best]) best = k;
            if (best != 0 && best != previous)
            {
                text.Append(_characters[best]);
                count++;
                confidence += probabilities[start + best];
            }
            previous = best;
        }
        var name = text.ToString().Trim();
        if (caption is not null)
            return name == caption && count > 0 && confidence / count >= .92 ? new(name, area, confidence / count) : null;
        if (wallet)
            return count is >= 1 and <= 7 && count == name.Length &&
                confidence / count >= .92 && name.All(char.IsAsciiDigit) && (count == 1 || name[0] != '0')
                ? new(name, area, confidence / count) : null;
        if (digits)
            return count is 1 or 2 && confidence / count >= .87 && name.All(char.IsAsciiDigit)
                ? new(name, area, confidence / count) : null;
        if (count < 2 || confidence / count < .92 ||
            !(supplies ? CarriedSupplies.Known(name) : catalog.ResolveWeapon(name).Kind == CatalogMatchKind.Verified)) return null;
        return new(name, area, confidence / count);
    }
}
