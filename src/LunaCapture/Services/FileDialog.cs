using LunaCapture.Interop;

namespace LunaCapture.Services;

internal static unsafe class FileDialog
{
    static string ImageFilter => T("이미지 파일 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)\0*.png;*.jpg;*.jpeg;*.bmp;*.gif\0\0", "Image files (*.png;*.jpg;*.jpeg;*.bmp;*.gif)\0*.png;*.jpg;*.jpeg;*.bmp;*.gif\0\0");

    static string SaveFilter => T("PNG 이미지 (*.png)\0*.png\0JPG 이미지 (*.jpg)\0*.jpg;*.jpeg\0\0", "PNG image (*.png)\0*.png\0JPG image (*.jpg)\0*.jpg;*.jpeg\0\0");

    /// <summary>"다른 이름으로 저장" 대화상자. 파일 형식에서 PNG와 JPG를 고르고 마지막 선택을 기억한다. 취소하면 null.</summary>
    public static string? SaveImage(nint owner, string defaultName)
    {
        var settings = AppSettings.Current;
        string name = Path.ChangeExtension(defaultName, settings.SaveAsJpg ? ".jpg" : ".png");
        while (true)
        {
            uint format = settings.SaveAsJpg ? 2u : 1u;
            if (Show(owner, name, save: true, ref format) is not { } picked) return null;
            string path = ImageSaveFormat.Resolve(picked, format == 2);
            // 저장 창은 자신이 돌려준 이름만 덮어쓸지 확인한다. 확장자를 바꿨다면 여기서 다시 확인한다.
            if (path != picked && File.Exists(path) &&
                !Editor.LunaPopup.Confirm(owner, T($"{Path.GetFileName(path)} 파일이 이미 있어요. 바꿀까요?", $"{Path.GetFileName(path)} already exists. Replace it?"), T("다른 이름으로 저장", "Save as"), T("바꾸기", "Replace"), danger: true))
            {
                name = path;
                continue;
            }
            bool jpg = ImageSaveFormat.IsJpg(path);
            if (jpg != settings.SaveAsJpg)
            {
                settings.SaveAsJpg = jpg;
                AppSettings.Save();
            }
            return path;
        }
    }

    public static string? OpenImage(nint owner)
    {
        uint format = 1;
        return Show(owner, "", save: false, ref format);
    }

    public static string[] PickImages(nint owner, bool join = false)
    {
        // 탐색기 형식에서 한 개는 전체 경로, 여러 개는 폴더와 파일명 목록이다.
        var buffer = new char[32768];
        fixed (char* file = buffer)
        fixed (char* filter = ImageFilter)
        fixed (char* title = join ? T("이어 붙일 사진을 선택하세요", "Choose pictures to join") : T("그림 삽입 — 현재 이미지 위에 추가", "Insert picture — add on top of this image"))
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

    static string? Show(nint owner, string defaultName, bool save, ref uint format)
    {
        const int MaxPath = 1024;
        char* file = stackalloc char[MaxPath];
        int n = Math.Min(defaultName.Length, MaxPath - 1);
        for (int i = 0; i < n; i++) file[i] = defaultName[i];
        file[n] = '\0';

        fixed (char* filter = save ? SaveFilter : ImageFilter)
        fixed (char* ext = save ? (format == 2 ? "jpg" : "png") : null)
        fixed (char* title = save ? T("다른 이름으로 저장", "Save as") : T("파일 열기 — 새 편집 시작 (원본 유지)", "Open file — start a new edit (original kept)"))
        {
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = format,
                lpstrFile = file,
                nMaxFile = MaxPath,
                lpstrDefExt = ext,
                lpstrTitle = title,
                Flags = (save ? Comdlg32.OFN_OVERWRITEPROMPT : Comdlg32.OFN_FILEMUSTEXIST) |
                    Comdlg32.OFN_PATHMUSTEXIST | Comdlg32.OFN_NOCHANGEDIR,
            };
            if ((save ? Comdlg32.GetSaveFileNameW(&ofn) : Comdlg32.GetOpenFileNameW(&ofn)) == 0) return null;
            format = ofn.nFilterIndex;
        }
        return new string(file);
    }
}
