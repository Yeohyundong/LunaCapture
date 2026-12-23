using LunaCapture.Graphics;
using LunaCapture.Imaging;
using LunaCapture.Interop;
using LunaCapture.Recording;

namespace LunaCapture.Editor;

// 툴바와 우클릭 메뉴에서 같은 명령을 사용한다.
internal enum PhotoTool { Cutout = 43, Enhance = 44 }

internal sealed partial class PhotoDialog(PhotoTool tool,string target,int width,int height,bool region,bool layer,bool mask,
    Func<int,PixelImage> source) : PanelWindow
{
    int _scale=tool==PhotoTool.Enhance ? 2 : 1;
    bool Enhance => tool==PhotoTool.Enhance;
    string Title => Enhance ? "화질 개선" : "배경 제거";
    int PanelHeight => Enhance ? H : H-56;
    volatile string _status="";
    Task<PixelImage>? _job;
    CancellationTokenSource? _cancel;
    PixelImage? _result;
    bool _failed;
    const int W=462,H=304;
    bool Fits=>CanvasSpec.Fits(width*_scale,height*_scale);

    internal static PixelImage? Show(nint owner,PhotoTool tool,string target,int width,int height,bool region,bool layer,bool mask,
        Func<int,PixelImage> source)
    {
        var panel=new PhotoDialog(tool,target,width,height,region,layer,mask,source);
        try
        {
            bool ok=LunaPopup.RunModal(panel,owner,h=>panel.PlacePanel(h,panel.Title,W,panel.PanelHeight));
            return ok ? panel._result : null;
        }
        finally {panel.CancelJob();}
    }

    void CancelJob()
    {
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel=null;
    }

    void Start()
    {
        if(!Fits||_job!=null)return;
        _failed=false;
        _status="이미지를 준비하고 있어요.";
        try
        {
            var photo=source(_scale);
            _cancel=new();
            var token=_cancel.Token;
            int scale=_scale;
            if(User32.SetTimer(Handle,1,120,0)==0)throw new InvalidOperationException();
            _job=Task.Run(async ()=>{
                void Status(string text)=>_status=text;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMinutes(10));
                await PhotoModels.Prepare(scale,Status,timeout.Token);
                return await PhotoWorker.Run(photo,scale,Status,token);
            },token);
        }
        catch(Exception e){User32.KillTimer(Handle,1);Fail(e);}
        Invalidate();
    }

    void Fail(Exception e)
    {
        Log.Error(e);
        _failed=true;
        _status=e switch {
            HttpRequestException or OperationCanceledException=>"다운로드가 중단됐어요. 인터넷 연결을 확인해 주세요.",
            OutOfMemoryException=>"메모리가 부족해요. 더 작은 영역으로 시도해 주세요.",
            InvalidDataException=>"모델 파일을 확인할 수 없어요. 다시 시도해 주세요.",
            EndOfStreamException=>"이미지 처리가 중단됐어요. 더 작은 영역으로 시도해 주세요.",
            IOException or UnauthorizedAccessException=>"파일을 열 수 없어요. 저장 공간과 권한을 확인해 주세요.",
            _=>"처리하지 못했어요. 원본은 그대로예요."
        };
        CancelJob();
    }

    protected override nint WndProc(uint msg,nint wParam,nint lParam)
    {
        if(msg==Win.WM_CLOSE||msg==Win.WM_KEYDOWN&&wParam==Win.VK_ESCAPE){Destroy();return 0;}
        if(msg==Win.WM_KEYDOWN&&wParam==Win.VK_RETURN){Start();return 0;}
        if(msg==Win.WM_TIMER&&wParam==1)
        {
            if(_job is {IsCompleted:true} job)
            {
                User32.KillTimer(Handle,1);
                _job=null;
                try {_result=job.GetAwaiter().GetResult();Destroy();}
                catch(Exception e){Fail(e);}
            }
            Invalidate();
            return 0;
        }
        return base.WndProc(msg,wParam,lParam);
    }

    protected override void Render(Gfx g)
    {
        using var title=new GdiFont(UiFonts.BoldFamily,Px(18),false);
        using var label=new GdiFont(UiFonts.Medium,Px(14),false);
        using var hint=new GdiFont(UiFonts.Medium,Px(13),false);
        RECT Box(int x,int y,int w,int h)=>new(Px(x),Px(y),Px(x+w),Px(y+h));
        g.Text(Title,title,TextMain,Px(22),Px(20));
        string size=$"{target}    {width} × {height} px";
        g.Text(size,hint,TextSub,Width-Px(22)-g.MeasureWidth(size,hint),Px(24));
        if(Enhance)
        {
            g.Text("확대 배율",label,TextMain,Px(22),Px(70));
            if(_job==null)
                Segmented(g,"scale",Px(94),Px(60),Px(38),["2배","4배"],_scale==2?0:1,label,
                    i=>{_scale=i==0?2:4;_failed=false;Invalidate();},Px(70));
            else g.Text($"{_scale}배",label,TextMain,Px(100),Px(70));
            string result=$"{width*_scale} × {height*_scale} px";
            g.Text(result,label,TextMain,Width-Px(22)-g.MeasureWidth(result,label),Px(70));
        }
        int offset=PanelHeight-H;
        void Line(string s,int y,uint color=TextSub)=>g.Text(s,hint,color,Px(22),Px(y+offset));
        Line(_scale==1?"배경을 투명하게 만들어요. PNG로 저장하면 투명도가 유지돼요.":
            "작은 글자나 숫자가 달라질 수 있어요. 결과를 확인해 주세요.",118,TextMain);
        Line(region?"선택한 부분만 남기고 그 위에 그린 표시도 사진에 합쳐요.":
            layer?"선택한 그림만 바꿔요. 배치한 위치와 크기는 유지해요.":
            mask&&_scale>1?"가린 부분을 보호하기 위해 표시를 사진에 합쳐요.":
            "추가한 표시는 계속 편집할 수 있어요. Ctrl+Z로 되돌릴 수 있어요.",142);
        long bytes=_job==null && Fits ? PhotoModels.DownloadBytes(_scale) : 0;
        if(_job!=null)Line(_status,190,0xFFBEAEFF);
        else if(_failed)
        {
            Line(_status,182,0xFFFFBB92);
            if(bytes>0)Line($"다시 시도하면 약 {Math.Ceiling(bytes/1000000d)}MB를 받아요.",203);
        }
        else if(!Fits)Line(_scale==4 && CanvasSpec.Fits(width*2,height*2)
            ?"4배로 키우기에는 이미지가 너무 커요. 2배를 선택해 주세요."
            :"이미지가 너무 커요. 작은 영역을 선택해 다시 시도해 주세요.",190,0xFFFFBB92);
        else
        {
            Line(_scale==1?"BiRefNet Lite":"Real-ESR General",182,0xFFBEAEFF);
            Line(bytes>0?$"처음에 약 {Math.Ceiling(bytes/1000000d)}MB를 받아요. 사진은 이 PC에서만 처리해요.":
                "다운로드 없이 이 PC에서 처리해요.",203);
        }
        g.FillRect(PanelBorder,0,Px(PanelHeight-68),Width,1);
        int bottom=PanelHeight-54;
        if(_job==null)
        {
            Button(g,"cancel",Box(194,bottom,82,36),"취소",label,Destroy);
            Button(g,"start",Box(284,bottom,156,36),bytes>0?
                "다운로드 후 적용":_failed?"다시 시도":Enhance?$"{_scale}배로 확대":"배경 제거",label,Start,primary:Fits,enabled:Fits);
        }
        else Button(g,"cancel",Box(322,bottom,118,36),"처리 취소",label,Destroy);
    }
}
