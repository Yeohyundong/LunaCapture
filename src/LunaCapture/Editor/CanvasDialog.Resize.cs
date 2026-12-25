using LunaCapture.Interop;

namespace LunaCapture.Editor;

internal sealed unsafe partial class CanvasDialog
{
    // 비율을 바꾸면 글자와 선도 같은 모양으로 늘어나야 한다. 가림 효과는 원본을 보간하기 전에 적용한다.
    bool FlattenResize => _hasMask || !_locked;

    void ResizeValue(int field,int value)
    {
        var a = _resizeValues;
        static int Scale(int value,int target,int basis) => value == 0 ? 0 :
            (int)Math.Clamp(((long)value*target+basis/2)/basis,1L,99999L);
        if (field == Percent)
        {
            a[Wide] = Scale(value,_width,100);
            a[High] = Scale(value,_height,100);
            _lastAxis = _width >= _height ? Wide : High;
        }
        else
        {
            _lastAxis = field;
            if (!_locked) return;
            int basis = field == Wide ? _width : _height;
            a[1-field] = Scale(value,field == Wide ? _height : _width,basis);
            a[Percent] = Scale(value,100,basis);
        }
    }

    void RenderResize(Gfx g,GdiFont label,GdiFont hint)
    {
        Button(g,"ratio",Box(352,152,300,34),_locked ? T("가로세로 비율 유지", "Keep proportions") : T("너비와 높이 따로 입력", "Set width and height separately"),label,() =>
        {
            FocusField();
            _locked = !_locked;
            if (_locked) ResizeValue(_lastAxis,Values[_lastAxis]);
        },primary:_locked,icon:_locked ? IconKind.Check : IconKind.None);
        if (_locked)
        {
            bool rounded = (long)Values[_lastAxis] * 100 != (long)Values[Percent] * (_lastAxis == Wide ? _width : _height);
            g.Text(rounded ? T("배율 (약 %)", "Scale (about %)") : T("배율 (%)", "Scale (%)"),hint,TextSub,Px(352),Px(212));
            Field(g,Percent,Box(434,202,218,35),label);
            int[] percents = [25,50,75,100,150,200];
            for (int i=0;i<percents.Length;i++)
            {
                int p = percents[i];
                Button(g,"percent"+p,Box(352+i%3*102,249+i/3*38,96,32),p+"%",label,() =>
                {
                    FocusField();
                    Change(Percent,p);
                });
            }
        }
        else
        {
            g.Text(T("사진이 입력한 너비와 높이에 맞게 늘어나요.", "The picture stretches to the width and height you enter."),hint,TextSub,Px(352),Px(214));
            Button(g,"resetSize",Box(352,253,300,35),T("원래 크기로", "Reset to original size"),label,() =>
            {
                FocusField();
                Change(Percent,100);
            });
        }
        g.FillRect(PanelBorder,Px(24),Px(329),Px(628),1);
        g.Text(T("적용하면 복사하거나 저장할 이미지의 크기가 바뀌어요.", "This changes the size of the image you copy or save."),label,TextMain,Px(24),Px(343));
        string message = _hasMask ? T("가려진 부분을 보호하기 위해 기존 표시를 사진에 합쳐요.", "Existing markup is merged into the picture to keep hidden parts safe.") :
            !_locked ? T("비율을 유지하지 않으면 기존 표시가 사진에 합쳐져요.", "Without fixed proportions, existing markup is merged into the picture.") :
            T("도형과 글자도 함께 조절되며 적용 후에도 수정할 수 있어요.", "Shapes and text scale too and stay editable afterwards.");
        g.Text(message,hint,FlattenResize ? 0xFFFFC56A : TextSub,Px(24),Px(370));
        g.FillRect(PanelBorder,0,Px(401),Width,1);
        var problem = Problem();
        g.Text(problem ?? T("Ctrl+Z로 이전 크기와 표시를 되돌릴 수 있어요.", "Press Ctrl+Z to bring back the previous size and markup."),hint,
            problem == null ? TextSub : 0xFFFFC56A,Px(24),Px(430));
        Button(g,"cancel",Box(456,419,86,38),T("취소", "Cancel"),label,Destroy);
        Button(g,"apply",Box(552,419,100,38),T("적용", "Apply"),label,Apply,primary:problem == null,enabled:problem == null);
    }
}
