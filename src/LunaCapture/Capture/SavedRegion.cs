using System.Text.Json.Serialization;
using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Capture;

/// <summary>좌표는 가상 화면의 물리 픽셀. 앱 창을 못 찾을 때도 최초 화면 위치를 쓸 수 있다.</summary>
internal sealed record SavedRegion(string Name, int X, int Y, int Width, int Height,
    string? App, int OffsetX, int OffsetY)
{
    [JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 40 &&
        !Name.Any(char.IsControl) && Width > 1 && Height > 1;

    public static SavedRegion Create(string name, RECT area, string? app, RECT window) =>
        new(name, area.Left, area.Top, area.Width, area.Height, app,
            app == null ? 0 : area.Left - window.Left, app == null ? 0 : area.Top - window.Top);

    // 위치만 보정한다. 모니터 구성이 바뀌어도 저장한 픽셀 크기는 자르지 않는다.
    public RECT? Place(RECT desktop, RECT? window = null)
    {
        if (Width > desktop.Width || Height > desktop.Height) return null;
        long x = window is { } w ? (long)w.Left + OffsetX : X;
        long y = window is { } h ? (long)h.Top + OffsetY : Y;
        int left = (int)Math.Clamp(x, desktop.Left, desktop.Right - Width);
        int top = (int)Math.Clamp(y, desktop.Top, desktop.Bottom - Height);
        return new RECT(left, top, left + Width, top + Height);
    }

    internal static bool Replace(SavedRegion? previous, SavedRegion? next)
    {
        var settings = AppSettings.Current;
        var original = settings.SavedRegions;
        var updated = new List<SavedRegion>(original);
        if (previous != null && !updated.Remove(previous)) return false;
        if (next != null) updated.Insert(0, next);
        settings.SavedRegions = updated;
        if (AppSettings.TrySave()) return true;
        settings.SavedRegions = original;
        return false;
    }
}
