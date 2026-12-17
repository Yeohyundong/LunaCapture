namespace LunaCapture.Graphics;

/// <summary>관리 메모리에 있는 BGRA 32bpp 이미지 (top-down).</summary>
internal sealed class PixelImage(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride => Width * 4;
    // BGRA는 직선 알파다. 화면 캡처는 알파가 모두 255이고, 파일은 0~255를 그대로 쓴다.
    public bool HasTransparency()
    {
        for (int i = 3; i < Bgra.Length; i += 4)
            if (Bgra[i] != 255) return true;
        return false;
    }

    public byte[] Bgra { get; } = new byte[width * height * 4];
}
