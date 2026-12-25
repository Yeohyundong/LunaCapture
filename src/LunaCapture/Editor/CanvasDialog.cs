using LunaCapture.Graphics;
using LunaCapture.Interop;
using LunaCapture.Recording;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class CanvasDialog : PanelWindow
{
    internal static string MemoryError => T("캔버스를 만들 메모리가 부족해요. 크기를 줄여 주세요.", "Not enough memory for this canvas. Try a smaller size.");
    const int W = 676, H = 476;
    const int Wide = 0, High = 1, Left = 2, Right = 3, Top = 4, Bottom = 5, CustomColor = 6;
    readonly int _width, _height;
    readonly int[] _expand = new int[6], _blank = [1280, 720];
    const int Percent = 2;
    readonly int[] _resizeValues = [0,0,100];
    bool _resize, _locked = true, _hasMask;
    int _lastAxis = Wide;
    int[] Values => _resize ? _resizeValues : _new ? _blank : _expand;
    readonly uint[] _colors = [0xFFFFFFFF, 0xFFFFFFFF];
    uint Color { get => _colors[_new ? 1 : 0]; set => _colors[_new ? 1 : 0] = value; }
    bool _new;
    int _anchor = 4, _focus = -1;
    string? _draft;
    string? _notice;
    GdiSurface? _thumbnail;
    CanvasSpec? _result;
    DetailedColorWindow? _colorPicker;
    readonly RECT[] _handles = new RECT[4];
    float _ratio;
    (int Side, int Start, int Value, float Ratio, int Anchor)? _drag;

    bool _join;
    public static CanvasSpec? Show(nint owner, GdiSurface? source, bool create) => Show(owner,source,create,out _);

    public static CanvasSpec? Show(nint owner, GdiSurface? source, bool create, out bool join,
        bool resize = false, bool hasMask = false)
    {
        var dialog = new CanvasDialog(source, create) { _resize = resize, _hasMask = hasMask };
        try
        {
            bool ok = LunaPopup.RunModal(dialog, owner, dialog.Layout, dialog.HandlePickerKey);
            join = ok && dialog._join;
            return ok ? dialog._result : null;
        }
        finally { dialog._thumbnail?.Dispose(); }
    }

    CanvasDialog(GdiSurface? source, bool create)
    {
        _new = create || source == null;
        if (source == null) return;
        _width = source.Width;
        _height = source.Height;
        _resizeValues[Wide] = _width;
        _resizeValues[High] = _height;
        _expand[Wide] = _width;
        _expand[High] = _height;
        if (source.PreserveAlpha) _colors[0] = 0;
        // 원본 전체를 복제하지 않고, 마우스를 움직일 때마다 다시 축소하지 않는다.
        float k = Math.Min(1, Math.Min(640f / _width, 440f / _height));
        var small = new GdiSurface(Math.Max(1, (int)(_width*k)), Math.Max(1, (int)(_height*k)));
        Gdi32.GdiFlush();
        uint opaque = source.PreserveAlpha ? 0 : 0xFF000000;
        for (int y = 0; y < small.Height; y++)
        {
            var row = (uint*)(source.Bits + (y * _height / small.Height) * source.Stride);
            var dst = (uint*)(small.Bits + y * small.Stride);
            for (int x = 0; x < small.Width; x++) dst[x] = row[x * _width / small.Width] | opaque;
        }
        small.PreserveAlpha = source.PreserveAlpha;
        _thumbnail = small;
    }

    void Layout(nint owner)
    {
        PlacePanel(owner,T("캔버스", "Canvas"),W,H);
        Imm32.ImmAssociateContext(Handle,0);
    }

    void FocusField(int field = -1)
    {
        _focus = field;
        _draft = _notice = null;
    }

    int ActiveAnchor
    {
        get
        {
            int dx = Values[Wide] - _width, dy = Values[High] - _height;
            static int Axis(int start, int total, int current) => total <= 0 || start == total * current / 2 ? current :
                start == 0 ? 0 : start == total ? 2 : start == total/2 ? 1 : -1;
            int col = Axis(Values[Left], dx, _anchor%3);
            int row = Axis(Values[Top], dy, _anchor/3);
            return col < 0 || row < 0 ? -1 : row*3 + col;
        }
    }

    void SetSize(int w, int h)
    {
        Values[Wide] = w;
        Values[High] = h;
        if (_new) return;
        int dx = Math.Max(0, w - _width), dy = Math.Max(0, h - _height);
        Values[Left] = dx * (_anchor % 3) / 2;
        Values[Top] = dy * (_anchor / 3) / 2;
        Values[Right] = dx - Values[Left];
        Values[Bottom] = dy - Values[Top];
    }

    void Change(int field, int value)
    {
        var a = Values;
        a[field] = value;
        if (_resize) { ResizeValue(field,value); return; }
        if (_new) return;
        if (field is Wide or High)
        {
            int first = field == Wide ? Left : Top;
            int extra = Math.Max(0, value - (field == Wide ? _width : _height));
            a[first] = extra * (field == Wide ? _anchor % 3 : _anchor / 3) / 2;
            a[first+1] = extra - a[first];
        }
        else if (field is Left or Right) a[Wide] = _width + a[Left] + a[Right];
        else a[High] = _height + a[Top] + a[Bottom];
        int current = ActiveAnchor;
        if (field >= Left && current >= 0) _anchor = current;
    }

    string? Problem()
    {
        if (_draft == "") return T("숫자를 입력하세요.", "Enter a number.");
        if (_resize && CanvasSpec.Fits(Values[Wide],Values[High]))
            return Values[Wide] == _width && Values[High] == _height ? T("바꿀 크기를 입력해 주세요.", "Enter the new size.") : null;
        if (!_resize && !_new && (Values[Wide] < _width || Values[High] < _height)) return T("사진을 줄이려면 위에서 [크기 변경]을 선택하세요.", "To make the picture smaller, choose [Resize] above.");
        if (!CanvasSpec.Fits(Values[Wide], Values[High])) return T("한 변은 1~32,767픽셀, 전체는 3,355만 픽셀까지 가능해요.", "Up to 32,767 pixels per side and 33.55 million in total.");
        if (!_new && Values[Wide] == _width && Values[High] == _height) return T("늘릴 여백을 정해 주세요.", "Enter the margins to add.");
        return null;
    }

    void Apply()
    {
        if (Problem() != null) return;
        _result = _resize
            ? new(false,Values[Wide],Values[High],0,0,0) { Resize = true, Flatten = FlattenResize }
            : new(_new, Values[Wide], Values[High], _new ? 0 : Values[Left], _new ? 0 : Values[Top], Color);
        Destroy();
    }

    void FromClipboard()
    {
        FocusField();
        if (ClipboardService.GetImageSize(Handle) is { } image) SetSize(image.Width, image.Height);
        else _notice = T("클립보드에서 그림을 찾지 못했어요.", "There is no picture on the clipboard.");
    }

    void OpenColorPicker()
    {
        if (_colorPicker != null) return;
        FocusField(CustomColor);
        // 투명에서 시작해도 색을 고르면 바로 보이게 한다. 확인 전에는 기존 색을 유지한다.
        uint initial = Color >> 24 == 0 ? 0xFFFFFFFF : Color;
        _colorPicker = new DetailedColorWindow(Handle, initial,
            chosen => Color = chosen >> 24 == 0 ? 0 : chosen,
            () => { _colorPicker = null; FocusField(); Invalidate(); });
        Invalidate();
    }

    bool HandlePickerKey(MSG message) => _colorPicker?.HandleKey(message) == true;

    void Input(char c)
    {
        if (_focus < 0 || _focus == CustomColor) return;
        var text = _draft ?? "";
        if (c == '\b') text = text.Length == 0 ? "" : text[..^1];
        else if (char.IsAsciiDigit(c) && text.Length < 5) text += c;
        else return;
        _draft = text;
        Change(_focus, text.Length == 0 ? 0 : int.Parse(text));
    }

    void Key(int key)
    {
        if (key == Win.VK_ESCAPE) { Destroy(); return; }
        if (_focus == CustomColor && key is Win.VK_RETURN or 32) { OpenColorPicker(); return; }
        if (key == Win.VK_RETURN) { Apply(); return; }
        if (key == 9)
        {
            if (_resize)
            {
                int fields = _locked ? 3 : 2;
                int n = Win.IsKeyDown(Win.VK_SHIFT) ? (Math.Max(0,_focus)+fields-1)%fields : (_focus+1)%fields;
                FocusField(n);
                return;
            }
            int count = Values.Length + 1;
            int i = _focus == CustomColor ? count-1 : _focus;
            int next = Win.IsKeyDown(Win.VK_SHIFT) ? (Math.Max(0, i)+count-1)%count : (i+1)%count;
            FocusField(next == count-1 ? CustomColor : next);
        }
        if (_focus < 0 || _focus == CustomColor) return;
        if (key == 'A' && Win.IsKeyDown(Win.VK_CONTROL)) _draft = null;
        if (key == Win.VK_DELETE) { _draft = null; Input('\b'); }
        if (key is 0x26 or 0x28)
        {
            int step = Win.IsKeyDown(Win.VK_SHIFT) ? 10 : 1;
            int value = Math.Clamp(Values[_focus] + (key == 0x26 ? step : -step), 0, 32767);
            _draft = value.ToString();
            Change(_focus, value);
        }
    }

    int Edge(int x, int y)
    {
        if (!_new && !_resize)
            for (int i = 0; i < _handles.Length; i++)
            {
                var b = _handles[i];
                if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) return Left+i;
            }
        return -1;
    }

    void Drag(int x, int y)
    {
        if (_drag is not { } d) return;
        int delta = (d.Side is Left or Right ? x : y) - d.Start;
        int change = (int)Math.Round(delta / d.Ratio) * (d.Side is Left or Top ? -1 : 1);
        Change(d.Side, Math.Clamp(d.Value + change, 0, 32767));
        Invalidate();
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        int x = Win.LoWord(lParam), y = Win.HiWord(lParam);
        switch (msg)
        {
            case Win.WM_CLOSE: Destroy(); return 0;
            case Win.WM_KEYDOWN:
                if (_drag == null) Key((int)wParam);
                else if (wParam == Win.VK_ESCAPE) User32.ReleaseCapture();
                Invalidate();
                return 0;
            case Win.WM_CHAR:
                if (_drag == null) Input((char)wParam);
                Invalidate();
                return 0;
            case Win.WM_SETCURSOR:
                POINT pt;
                User32.GetCursorPos(&pt);
                User32.ScreenToClient(Handle, &pt);
                int side = _drag?.Side ?? Edge(pt.X, pt.Y);
                if (side < 0) break;
                User32.SetCursor(User32.LoadCursorW(0, side is Left or Right ? 32644 : 32645));
                return 1;
            case Win.WM_LBUTTONDOWN when Edge(x,y) is var edge && edge >= 0:
                FocusField();
                _drag = (edge, edge is Left or Right ? x : y, Values[edge], _ratio, _anchor);
                User32.SetCapture(Handle);
                return 0;
            case Win.WM_MOUSEMOVE when _drag != null: Drag(x,y); return 0;
            case Win.WM_LBUTTONUP when _drag != null:
                Drag(x,y);
                _drag = null;
                User32.ReleaseCapture();
                return 0;
            case 0x0215 when _drag is { } d: // WM_CAPTURECHANGED
                _drag = null;
                Change(d.Side, d.Value);
                _anchor = d.Anchor;
                Invalidate();
                return 0;
        }
        return base.WndProc(msg, wParam, lParam);
    }
}
