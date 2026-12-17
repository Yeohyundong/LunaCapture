using LunaCapture.Graphics;

namespace LunaCapture.Editor;

internal static unsafe class MaskGlow
{
    public static void DrawOutside(GdiSurface target, MosaicAnnotation mask)
    {
        float amount = Math.Clamp(mask.GlowStrength, 0, 100) / 100f;
        float opacity = (mask.Color >> 24) / 255f;
        if (amount <= 0 || opacity <= 0) return;

        var box = mask.Box;
        if (box.Width <= 0 || box.Height <= 0) return;
        float right = box.X + box.Width, bottom = box.Y + box.Height;
        float spread = (5 + 25 * amount) * Math.Clamp(mask.DetailScale, 0.25f, 16);
        float edge = MathF.Max(0.75f, mask.Width) / 2;
        float range = edge + spread;
        int x0 = (int)Math.Clamp(MathF.Floor(box.X - range), 0, target.Width);
        int x1 = (int)Math.Clamp(MathF.Ceiling(right + range), 0, target.Width);
        int y0 = (int)Math.Clamp(MathF.Floor(box.Y - range), 0, target.Height);
        int y1 = (int)Math.Clamp(MathF.Ceiling(bottom + range), 0, target.Height);
        int innerLeft = (int)Math.Clamp(MathF.Ceiling(box.X - 0.5f), x0, x1);
        int innerRight = (int)Math.Clamp(MathF.Floor(right - 0.5f) + 1, innerLeft, x1);
        float peak = opacity * (0.16f + 0.80f * amount);
        uint tint = Stickers.Mix(mask.Color, 0xFFFFFFFF, 0.12f);
        int r = (int)(tint >> 16) & 255, g = (int)(tint >> 8) & 255, b = (int)tint & 255;

        for (int y = y0; y < y1; y++)
        {
            float py = y + 0.5f, dy = MathF.Max(0, MathF.Max(box.Y - py, py - bottom));
            byte* row = target.Bits + y * target.Stride;
            if (dy > 0) DrawSpan(row, x0, x1, dy);
            else
            {
                DrawSpan(row, x0, innerLeft, 0);
                DrawSpan(row, innerRight, x1, 0);
            }
        }

        // 화면 합성으로 배경을 밝히고, 테두리로부터의 거리에 따라 빛을 부드럽게 줄인다.
        void DrawSpan(byte* row, int start, int end, float dy)
        {
            for (int x = start; x < end; x++)
            {
                float px = x + 0.5f, dx = MathF.Max(0, MathF.Max(box.X - px, px - right));
                float distance = dx == 0 || dy == 0 ? dx + dy : MathF.Sqrt(dx * dx + dy * dy);
                float falloff = 1 - MathF.Max(0, distance - edge) / spread;
                if (falloff <= 0) continue;
                float light = peak * falloff * falloff;
                byte* pixel = row + x * 4;
                if (target.PreserveAlpha && pixel[3] != 255)
                {
                    // 투명 배경에서는 빛의 색과 알파를 분리해 저장한다.
                    float alpha = pixel[3] / 255f;
                    float output = alpha + light * (1 - alpha);
                    if (output <= 0) continue;
                    pixel[0] = ScreenAlpha(pixel[0], b, light, alpha, output);
                    pixel[1] = ScreenAlpha(pixel[1], g, light, alpha, output);
                    pixel[2] = ScreenAlpha(pixel[2], r, light, alpha, output);
                    pixel[3] = (byte)MathF.Round(255 * output);
                    continue;
                }
                pixel[0] = Screen(pixel[0], b, light);
                pixel[1] = Screen(pixel[1], g, light);
                pixel[2] = Screen(pixel[2], r, light);
                pixel[3] = Screen(pixel[3], 255, light);
            }
        }
    }

    static byte ScreenAlpha(byte background, int color, float light, float alpha, float output) =>
        (byte)MathF.Round((background * alpha + (1 - background * alpha / 255f) * color * light) / output);

    static byte Screen(byte background, int color, float light) =>
        (byte)(background + MathF.Round((255 - background) * color / 255f * light));
}
