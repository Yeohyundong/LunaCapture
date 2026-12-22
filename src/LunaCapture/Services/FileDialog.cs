using LunaCapture.Interop;

namespace LunaCapture.Services;

internal static unsafe class FileDialog
{
    const string ImageFilter = "이미지 파일 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)\0*.png;*.jpg;*.jpeg;*.bmp;*.gif\0\0";

    /// <summary>"다른 이름으로 저장" 대화상자. 취소하면 null.</summary>
    public static string? SavePng(nint owner, string defaultName) => Show(owner, defaultName, save: true);

    public static string? OpenImage(nint owner) => Show(owner, "", save: false);

    public static string[] PickImages(nint owner, bool join = false)
    {
        // 탐색기 형식에서 한 개는 전체 경로, 여러 개는 폴더와 파일명 목록이다.
        var buffer = new char[32768];
        fixed (char* file = buffer)
        fixed (char* filter = ImageFilter)
        fixed (char* title = join ? "이어 붙일 사진을 선택하세요" : "그림 삽입 — 현재 이미지 위에 추가")
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW), hwndOwner = owner,
                lpstrFilter = filter, nFilterIndex = 1, lpstrFile = file, nMaxFile = (uint)buffer.Length,
                lpstrTitle = title, Flags = Comdlg32.OFN_FILEMUSTEXIST | Comdlg32.OFN_PATHMUSTEXIST |
                    Comdlg32.OFN_NOCHANGEDIR | Comdlg32.OFN_EXPLORER | Comdlg32.OFN_ALLOWMULTISELECT
            };
            if (Comdlg32.GetOpenFileNameW(&ofn) == 0) return [];
        }
        return ParseImagePaths(buffer);
    }

    internal static string[] ParseImagePaths(ReadOnlySpan<char> buffer)
    {
        int end = buffer.IndexOf("\0\0".AsSpan());
        if (end <= 0) return [];
        var parts = buffer[..end].ToString().Split('\0');
        if (parts.Length == 1) return parts;
        return parts.Skip(1).Select(name => Path.Combine(parts[0], name)).ToArray();
    }

    static string? Show(nint owner, string defaultName, bool save)
    {
        const int MaxPath = 1024;
        char* file = stackalloc char[MaxPath];
        int n = Math.Min(defaultName.Length, MaxPath - 1);
        for (int i = 0; i < n; i++) file[i] = defaultName[i];
        file[n] = '\0';

        fixed (char* filter = save ? "PNG 이미지 (*.png)\0*.png\0\0" : ImageFilter)
        fixed (char* ext = save ? "png" : null)
        fixed (char* title = save ? "다른 이름으로 저장" : "파일 열기 — 새 편집 시작 (원본 유지)")
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = 1,
                lpstrFile = file,
                nMaxFile = MaxPath,
                lpstrDefExt = ext,
                lpstrTitle = title,
                Flags = (save ? Comdlg32.OFN_OVERWRITEPROMPT : Comdlg32.OFN_FILEMUSTEXIST) |
                    Comdlg32.OFN_PATHMUSTEXIST | Comdlg32.OFN_NOCHANGEDIR,
            };
            if ((save ? Comdlg32.GetSaveFileNameW(&ofn) : Comdlg32.GetOpenFileNameW(&ofn)) == 0) return null;
        }
        return new string(file);
    }
}
