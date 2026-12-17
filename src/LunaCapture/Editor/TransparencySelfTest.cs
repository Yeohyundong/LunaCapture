using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static class TransparencySelfTest
{
    public static void Run(string directory)
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new Exception("PNG alpha: " + reason);
        }

        static uint Pixel(PixelImage image, int x, int y) => BitConverter.ToUInt32(image.Bgra, y * image.Stride + x * 4);
        var original = new PixelImage(96, 64);
        for (int i = 0; i < 256; i++)
        {
            int offset = (i + 58 * original.Width) * 4;
            original.Bgra[offset] = 197;
            original.Bgra[offset + 1] = 71;
            original.Bgra[offset + 2] = 129;
            original.Bgra[offset + 3] = (byte)i;
        }
        var rect = new RectAnnotation { A = new(4, 4), B = new(50, 40), Color = 0, FillColor = 0x80FF0000 };
        var blue = new PixelImage(20, 20);
        for (int i = 0; i < blue.Bgra.Length; i += 4)
        {
            blue.Bgra[i] = 255;
            blue.Bgra[i + 3] = 128;
        }
        var picture = new ImageAnnotation { A = new(40, 8), B = new(60, 28), Image = blue };
        var text = new TextAnnotation { Position = new(4, 43), Color = 0xFFFFFFFF, Text = "PNG", FontSize = 10 };
        List<Annotation> items = [rect, picture, text];
        var result = Composer.Compose(original, items);
        uint red = Pixel(result, 12, 12), overlap = Pixel(result, 44, 12);
        Check(Pixel(result, 0, 0) == 0 && red == 0x80FF0000, $"shape {red:X8}");
        Check(Pixel(result, 52, 12) == 0x800000FF && overlap == 0xC05500AA, $"source-over {overlap:X8}");
        Check(result.Bgra.AsSpan(58 * result.Stride).SequenceEqual(original.Bgra.AsSpan(58 * original.Stride)), "untouched gradient");
        Check(result.Bgra.AsSpan(43 * result.Stride, 14 * result.Stride).ContainsAnyExcept((byte)0), "text");
        foreach (var method in Enum.GetValues<MaskMethod>())
        {
            var mask = new MosaicAnnotation { Method = method, A = new(0, 0), B = new(96, 64), BlockSize = 7 };
            var masked = Composer.Compose(result, [mask]);
            for (int i = 3; i < result.Bgra.Length; i += 4)
                Check(masked.Bgra[i] == result.Bgra[i], "mask alpha " + method);
        }
        var glow = new MosaicAnnotation { A = new(16, 12), B = new(48, 40), Method = MaskMethod.Dim,
            Color = 0xFFFF0022, Outside = true, Highlight = true, GlowStrength = 80, Width = 2 };
        var lit = Composer.Compose(new PixelImage(96, 64), [glow]);
        uint light = Pixel(lit, 10, 24);
        Check(light >> 24 is > 0 and < 255 && (light >> 16 & 255) == 255 && Pixel(lit, 95, 63) == 0, "transparent glow");
        var region = new RECT(6, 6, 72, 38);
        var cut = Composer.Crop(result, region);
        var cleared = new PatchAnnotation { Color = 0, A = new(6, 6), B = new(72, 38) };
        var restored = new ImageAnnotation { A = cleared.A, B = cleared.B, Image = cut };
        Check(Pixel(Composer.Compose(result, [cleared]), 12, 12) == 0, "clear region");
        Check(Composer.Compose(result, [cleared, restored]).Bgra.SequenceEqual(result.Bgra), "cut and replace");
        Check(Composer.Compose(original, ObjectTransfer.Decode(ObjectTransfer.Encode(items))).Bgra.SequenceEqual(result.Bgra), "object transfer");

        string name = $"alpha-{Guid.NewGuid():N}.png";
        string copy = EditableImageFile.SaveCopy(result, directory, name);
        string path = Path.Combine(directory, name);
        try
        {
            Check(EditableImageFile.Load(copy)!.Bgra.SequenceEqual(result.Bgra), "autosave");
            PngEncoder.Save(cut, path);
            Check(EditableImageFile.Load(path)!.Bgra.SequenceEqual(cut.Bgra), "save selection");
            PngEncoder.Save(Composer.Thumbnail(result, 48), path);
            Check(File.ReadAllBytes(path)[25] == 2, "opaque RGB thumbnail");
            string id = HistoryStore.AddImage(original, copy)!;
            try
            {
                HistoryStore.UpdateImage(id, result, items, copy);
                var entry = HistoryStore.LoadAll().Single(e => e.Id == id);
                var reopened = Composer.Compose(HistoryStore.LoadOriginal(id)!, HistoryStore.LoadItems(entry));
                Check(reopened.Bgra.SequenceEqual(result.Bgra), "history");
                HistoryStore.UpdateImage(id, cut, [], copy, cut);
                Check(HistoryStore.LoadOriginal(id)!.Bgra.SequenceEqual(cut.Bgra), "cropped history");
            }
            finally { HistoryStore.Delete(id); }
        }
        finally { File.Delete(copy); File.Delete(path); }
    }
}
