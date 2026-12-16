using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal static unsafe class MaskSelfTest
{
    public static void Run()
    {
        var image = new PixelImage(48, 32);
        for (int y = 0; y < image.Height; y++)
        for (int x = 0; x < image.Width; x++)
        {
            int i = y * image.Stride + x * 4;
            image.Bgra[i] = image.Bgra[i + 1] = image.Bgra[i + 2] = (byte)((x + y) % 2 * 255);
            image.Bgra[i + 3] = 255;
        }

        int Blue(PixelImage frame, int x, int y) => frame.Bgra[y * frame.Stride + x * 4];
        var local = new MosaicAnnotation { A = new(6, 6), B = new(24, 24), BlockSize = 6, Method = MaskMethod.Blur };
        var blurred = Composer.Compose(image, [local]);
        int blurredPixel = Blue(blurred, 12, 12);
        if (blurredPixel is <= 0 or >= 255 || Blue(blurred, 5, 10) != Blue(image, 5, 10) ||
            Blue(blurred, 24, 12) != Blue(image, 24, 12))
            throw new Exception("영역 블러가 선택 내부에만 적용되지 않음");

        var left = new MosaicAnnotation { A = new(7, 6), B = new(19, 25), Outside = true, Color = 0xFFFF0000, Width = 2, BlockSize = 6 };
        var right = (MosaicAnnotation)left.Clone();
        right.Offset(20, 0);
        MosaicAnnotation[] holes = [left, right];
        foreach (bool blur in new[] { false, true })
        {
            left.Method = right.Method = blur ? MaskMethod.Blur : MaskMethod.Mosaic;
            var output = Composer.Compose(image, holes);
            if (Blue(output, 12, 12) != Blue(image, 12, 12) || Blue(output, 30, 12) != Blue(image, 30, 12) ||
                Blue(output, 2, 2) == Blue(image, 2, 2) || Blue(output, 22, 12) == Blue(image, 22, 12))
                throw new Exception("바깥 가림이 두 예외 영역을 보존하지 않음");

            using var placement = new GdiSurface(image.Width, image.Height);
            fixed (byte* pixels = image.Bgra)
                Buffer.MemoryCopy(pixels, placement.Bits, image.Bgra.Length, image.Bgra.Length);
            Composer.DrawAll(placement, holes, applyOutsideMask: false);
            Gdi32.GdiFlush();
            var placementImage = placement.Crop(new RECT(0, 0, image.Width, image.Height));
            if (!placementImage.Bgra.SequenceEqual(image.Bgra) ||
                !Composer.Compose(image, holes).Bgra.SequenceEqual(output.Bgra))
                throw new Exception("영역 지정 화면이 가림을 표시하거나 실제 가림 결과에 영향을 줌");

            left.Highlight = right.Highlight = true;
            left.GlowStrength = right.GlowStrength = 0;
            var highlight = Composer.Compose(image, holes);
            int edge = 15 * image.Stride + 7 * 4;
            if (highlight.Bgra[edge + 2] <= highlight.Bgra[edge] || highlight.Bgra.SequenceEqual(output.Bgra))
                throw new Exception("선택 색상 강조선이 적용되지 않음");
            var restored = ObjectTransfer.Decode(ObjectTransfer.Encode(holes));
            if (!Composer.Compose(image, restored).Bgra.SequenceEqual(highlight.Bgra))
                throw new Exception("가림 효과 직렬화·복사 후 합성 결과 변경");
            left.Width = right.Width = 7;
            var thickHighlight = Composer.Compose(image, holes);
            if (thickHighlight.Bgra.SequenceEqual(highlight.Bgra) ||
                Blue(thickHighlight, 47, 15) != Blue(highlight, 47, 15))
                throw new Exception("강조선 두께 변경이 가림 결과에 영향을 줌");
            left.Highlight = right.Highlight = false;
            if (!Composer.Compose(image, holes).Bgra.SequenceEqual(output.Bgra))
                throw new Exception("강조선 두께와 가림 강도가 분리되지 않음");
            left.Width = right.Width = 2;
        }

        // 두 예외에 같은 바깥 딤드를 적용해도 픽셀을 한 번만 어둡게 한다.
        var dim = new MosaicAnnotation { A = local.A, B = local.B, Method = MaskMethod.Dim, DimStrength = 60 };
        var dark = Composer.Compose(image, [dim]);
        if (Blue(dark, 12, 13) != 102 || Blue(dark, 4, 5) != 255 ||
            !Composer.Compose(image, ObjectTransfer.Decode(ObjectTransfer.Encode([dim]))).Bgra.SequenceEqual(dark.Bgra))
            throw new Exception("딤드 안쪽·강도·복사 오류");
        left.Method = right.Method = MaskMethod.Dim;
        var outsideDim = Composer.Compose(image, holes);
        if (Blue(outsideDim, 12, 13) != 255 || Blue(outsideDim, 30, 13) != 255 || Blue(outsideDim, 22, 13) != 128)
            throw new Exception("딤드 바깥 예외 합성 오류");
        left.Method = right.Method = MaskMethod.Blur;

        // Reopen an on-disk record and reuse its rectangles with the opposite scope.
        left.Highlight = right.Highlight = true;
        left.GlowStrength = right.GlowStrength = 78;
        var expectedOutside = Composer.Compose(image, holes);
        string id = HistoryStore.AddImage(image, null) ?? throw new Exception("가림 테스트 기록 생성 실패");
        try
        {
            HistoryStore.UpdateImage(id, expectedOutside, holes, null);
            var entry = HistoryStore.LoadAll().Single(e => e.Id == id);
            var reopenedImage = HistoryStore.LoadOriginal(id)!;
            var reopenedMasks = HistoryStore.LoadItems(entry).OfType<MosaicAnnotation>().ToArray();
            if (reopenedMasks.Length != holes.Length ||
                !reopenedMasks.All(mask => mask.Outside && mask.Method == MaskMethod.Blur && mask.Highlight && mask.GlowStrength == 78) ||
                !Composer.Compose(reopenedImage, reopenedMasks).Bgra.SequenceEqual(expectedOutside.Bgra))
                throw new Exception("기록을 다시 열었을 때 바깥 블러가 복원되지 않음");

            EditorWindow.ApplyMaskScope(reopenedMasks, outside: false, method: MaskMethod.Blur, strength: 6, highlight: false);
            var inside = Composer.Compose(reopenedImage, reopenedMasks);
            if (Blue(inside, 12, 12) == Blue(image, 12, 12) || Blue(inside, 30, 12) == Blue(image, 30, 12) ||
                Blue(inside, 22, 12) != Blue(image, 22, 12))
                throw new Exception("안쪽으로 전환한 영역이 바깥을 흐리게 함");
        }
        finally { HistoryStore.Delete(id); }

        VerifyGlow();
    }

    static void VerifyGlow()
    {
        var image = new PixelImage(120, 80);
        for (int i = 0; i < image.Bgra.Length; i += 4)
        {
            image.Bgra[i] = image.Bgra[i + 1] = image.Bgra[i + 2] = 14;
            image.Bgra[i + 3] = 255;
        }
        var mask = new MosaicAnnotation
        {
            A = new(35, 20), B = new(85, 60), Outside = true, Highlight = true,
            Color = 0xFF00CCFF, Width = 3, GlowStrength = 0,
        };
        byte Channel(PixelImage frame, int x, int offset) => frame.Bgra[40 * frame.Stride + x * 4 + offset];
        var flat = Composer.Compose(image, [mask]);
        mask.GlowStrength = 20;
        var soft = Composer.Compose(image, [mask]);
        mask.GlowStrength = 100;
        var strong = Composer.Compose(image, [mask]);
        if (Channel(flat, 30, 0) != 14 ||
            Channel(strong, 30, 0) <= Channel(soft, 30, 0) ||
            Channel(strong, 18, 0) <= Channel(soft, 18, 0) ||
            Channel(strong, 18, 0) >= Channel(strong, 30, 0) ||
            Channel(strong, 35, 2) <= Channel(soft, 35, 2) ||
            Channel(strong, 42, 0) != 14)
            throw new Exception("발광 강도 변경 후 중심선 밝기·바깥 퍼짐·안쪽 보존 불일치");
    }
}
