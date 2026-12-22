using LunaCapture.Graphics;
using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    // _work는 동시에 한 가지 용도로만 쓴다. 미리보기나 이동용 바탕을 새로 만들 때
    // 이전 내용을 무효화한다. 복사와 저장은 항상 원본 크기의 _committed를 사용한다.
    (int X, int Y, int W, int H, float Scale)? _scaledView;
    int _movePrefix;

    void ResetWork()
    {
        _scaledView = null;
        _movePrefix = 0;
        _maskPlacementReady = false;
    }

    void DrawCanvas(GdiSurface src, GdiSurface back)
    {
        bool scaled = _dispW != src.Width || _dispH != src.Height;
        bool cache = src == _committed && _active == null && !_dragging &&
            (scaled || src.PreserveAlpha) && _dispW <= src.Width && _dispH <= src.Height &&
            _imgX >= 0 && _imgY >= 0 && _imgX + _dispW <= back.Width && _imgY + _dispH <= back.Height;
        var key = (_imgX, _imgY, _dispW, _dispH, _scale);
        if (cache && _scaledView == key &&
            Gdi32.BitBlt(back.Dc, _imgX, _imgY, _dispW, _dispH, _work!.Dc, 0, 0, Win.SRCCOPY) != 0)
            return;

        Gdi32.GdiFlush();
        if (src.PreserveAlpha)
        {
            // 대형 투명 이미지의 드래그 도중만 빠른 축소를 사용한다. 놓거나 취소하면
            // 일반 품질로 다시 그린다. 이 임시 화면은 보관하거나 내보내지 않는다.
            bool interactive = _dragging && (_dragChanged || _active != null) &&
                _dispW < src.Width && (long)src.Width * src.Height >= 4_000_000;
            Composer.DrawPreview(src, back, _imgX, _imgY, _dispW, _dispH,
                Math.Max(1, (int)MathF.Round(10 * _scale)), interactive);
        }
        else if (!scaled)
            Gdi32.BitBlt(back.Dc, _imgX, _imgY, _dispW, _dispH, src.Dc, 0, 0, Win.SRCCOPY);
        else
        {
            Gdi32.SetStretchBltMode(back.Dc, Win.HALFTONE);
            Gdi32.SetBrushOrgEx(back.Dc, 0, 0, null);
            if (Gdi32.StretchBlt(back.Dc, _imgX, _imgY, _dispW, _dispH, src.Dc, 0, 0, src.Width, src.Height, Win.SRCCOPY) == 0)
                return;
        }
        // 선택 테두리와 안내선을 그리기 전에 보관한다. 새 메모리 DC는 필요 없다.
        if (cache)
        {
            ResetWork();
            if (Gdi32.BitBlt(_work!.Dc, 0, 0, _dispW, _dispH, back.Dc, _imgX, _imgY, Win.SRCCOPY) != 0)
                _scaledView = key;
        }
    }

    // 이동 대상보다 아래에 있는 고정 레이어를 한 번만 합성한다.
    // 연결선이 도형보다 아래에 있으면 그 선부터 다시 그린다.
    int MovePrefixLength(ObjectDrag move)
    {
        if (_items.Exists(a => a is SpotlightAnnotation or MosaicAnnotation { Outside: true } or PatchAnnotation { Color: 0 }))
            return 0;
        if (_copyDrag) return move.Before.Count;
        if (move.Indices.Length == 0) return 0;
        int first = move.Indices[0];
        if (first == 0) return 0;
        var ids = move.Source.OfType<RectAnnotation>().Select(a => a.ShapeId).ToHashSet();
        for (int i = 0; i < first; i++)
            if (_items[i] is ArrowAnnotation line &&
                (ids.Contains(line.StartLink?.Shape ?? default) || ids.Contains(line.EndLink?.Shape ?? default)))
                return i;
        return first;
    }

    void RenderMove(ObjectDrag move)
    {
        if (_movePrefix == 0)
        {
            int first = MovePrefixLength(move);
            if (first == 0) { RebuildCommitted(); return; }
            Gdi32.GdiFlush();
            CopyBaseInto(_work!);
            Composer.DrawAll(_work!, _items.GetRange(0, first));
            _movePrefix = first;
        }
        Attachment.Refresh(_items);
        CopyWorkSurface(_work!, _committed!);
        for (int i = _movePrefix; i < _items.Count; i++) DrawOnto(_committed!, _items[i]);
        Invalidate();
    }

    static void CopyWorkSurface(GdiSurface source, GdiSurface target)
    {
        Gdi32.GdiFlush();
        target.PreserveAlpha = source.PreserveAlpha;
        Buffer.MemoryCopy(source.Bits, target.Bits, (long)target.Stride * target.Height, (long)source.Stride * source.Height);
    }
}
