using LunaCapture.Interop;
using LunaCapture.Services;

namespace LunaCapture.Editor;

internal sealed unsafe partial class LunaPopup
{
    UninstallPlan? _removal;
    RemoveData _selection = RemoveData.Log;
    int _focusedOption = -1;
    static readonly (RemoveData Group, string Label)[] Options =
    [
        (RemoveData.Settings, "사용자 설정"),
        (RemoveData.History, "캡처 기록과 편집 정보"),
        (RemoveData.Log, "오류 및 실행 로그")
    ];

    public static RemoveData? ChooseRemoval(nint owner, UninstallPlan plan)
    {
        var popup = new LunaPopup("LunaCapture 제거", true, "제거", "취소", true) { _removal = plan };
        return popup.ShowModal(owner, "프로그램과 함께 지울 항목을 선택해 주세요.\n별도로 저장한 이미지·GIF·동영상은 유지돼요.")
            ? popup._selection : null;
    }

    void ToggleOption(int index)
    {
        _selection ^= Options[index].Group;
        _focusedOption = -1;
        _focusAction = false;
        Invalidate();
    }

    bool RemovalKey(int key)
    {
        if (key is 9 or 0x26 or 0x28 or 0x25 or 0x27)
        {
            bool reverse = key is 0x26 or 0x25 || key == 9 && User32.GetKeyState(Win.VK_SHIFT) < 0;
            int current = _focusedOption >= 0 ? _focusedOption : _focusAction ? 4 : 3;
            int next = (current + (reverse ? 4 : 1)) % 5;
            _focusedOption = next < 3 ? next : -1;
            _focusAction = next == 4;
            Invalidate();
            return true;
        }
        if (_focusedOption >= 0 && key is Win.VK_RETURN or 0x20)
        {
            _selection ^= Options[_focusedOption].Group;
            Invalidate();
            return true;
        }
        return false;
    }

    void RenderRemoval(Gfx g, UninstallPlan plan)
    {
        using var font = new GdiFont(UiFonts.Medium, Px(14), false);
        using var strong = ButtonFont();
        int left = Padding, right = Width - left, top = Height - Px(276);
        void Right(string value, GdiFont face, uint color, int y) =>
            g.Text(value, face, color, right - Px(12) - g.MeasureWidth(value, face), y - g.LineHeight(face) / 2);
        for (int i = -1; i < Options.Length; i++)
        {
            var (group, label) = i < 0 ? (RemoveData.None, "프로그램과 받은 모델") : Options[i];
            if (group == RemoveData.History) label += $"  {plan.Records}개";
            int index = i, y = top + Px((i + 1) * 39), cy = y + Px(18);
            var rect = new RECT(left, y, right, y + Px(36));
            string id = "option" + i;
            if (i >= 0) AddItem(id, rect, () => ToggleOption(index));
            bool active = (_selection & group) == group;
            g.FillRoundRect(IsHover(id) ? ItemHover : ItemBg, left, y, rect.Width, rect.Height, Px(6));
            if (i >= 0 && _focusedOption == i) g.RoundRect(AccentHover, S, left, y, rect.Width, rect.Height, Px(6));
            int x = left + Px(12), box = Px(16);
            if (active)
            {
                g.FillRoundRect(i < 0 ? 0xFF60606A : Accent, x, cy - box / 2, box, box, Px(4));
                Icons.Draw(g, IconKind.Check, x + box / 2, cy, Px(11), TextMain);
            }
            else g.RoundRect(TextSub, S, x, cy - box / 2, box, box, Px(4));
            g.Text(label, font, i < 0 ? TextSub : TextMain, x + Px(26), cy - g.LineHeight(font) / 2);
            Right(HistoryStore.SizeText(plan.Size(group)), font, TextSub, cy);
        }
        int total = top + Px(178);
        g.Text("예상 정리 용량", strong, TextMain, left + Px(12), total - g.LineHeight(strong) / 2);
        Right(HistoryStore.SizeText(plan.Total(_selection)), strong, 0xFFC5BCFF, total);
    }
}
