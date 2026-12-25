using System.Diagnostics;
using System.Runtime.InteropServices;
using LunaCapture.Graphics;
using Microsoft.ML.OnnxRuntime;

namespace LunaCapture.Imaging;

// Load ONNX only in the short-lived worker. Pass straight BGRA through anonymous pipes.
internal static class PhotoWorker
{
    internal static async Task<PixelImage> Run(PixelImage source,int scale,Action<string> status,CancellationToken token,
        bool precise=false)
    {
        var model=PhotoModels.For(scale,precise);
        Pixels.Bytes(source.Width*scale,source.Height*scale);
        status(T("파일을 확인하고 있어요.", "Checking files."));
        using var engine=PhotoModels.Engine.OpenVerified();
        using var weights=model.OpenVerified();
        token.ThrowIfCancellationRequested();
        string exe=Environment.ProcessPath!;
        var start=new ProcessStartInfo(exe) {UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(Path.GetFileNameWithoutExtension(exe).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"LunaCapture.dll"));
        start.ArgumentList.Add("--photo-worker");
        using var child=Process.Start(start)??throw new InvalidOperationException();
        void Stop()
        {
            try {if(!child.HasExited) child.Kill();}
            catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception) {}
        }
        using var cancel=token.Register(Stop);
        var error=child.StandardError.ReadToEndAsync();
        try
        {
            using(var input=new BinaryWriter(child.StandardInput.BaseStream))
            {
                input.Write(source.Width);input.Write(source.Height);input.Write(scale);input.Write(precise);
                await input.BaseStream.WriteAsync(source.Bgra,token);
            }
            using var reader=new BinaryReader(child.StandardOutput.BaseStream);
            while(true)
            {
                int step=reader.ReadInt32();
                if(step==-1)break;
                if(step is <0 or >100)throw new InvalidOperationException("잘못된 처리 응답");
                status(scale==1?T("지우는 중", "Removing background"):precise?
                    T($"정밀 개선 중   {step}%", $"Enhancing in detail   {step}%"):T($"화질 개선 중   {step}%", $"Enhancing   {step}%"));
            }
            var image=new PixelImage(source.Width*scale,source.Height*scale);
            await reader.BaseStream.ReadExactlyAsync(image.Bgra,token);
            await child.WaitForExitAsync(token);
            if(child.ExitCode!=0)throw new InvalidOperationException("이미지 처리 실패");
            return image;
        }
        catch
        {
            Stop();
            token.ThrowIfCancellationRequested();
            string log=await error;
            if(log.Length>0) Log.Info(log[..Math.Min(log.Length,500)]);
            throw;
        }
    }

    internal static int Execute()
    {
        try
        {
            using var input=new BinaryReader(Console.OpenStandardInput());
            using var output=new BinaryWriter(Console.OpenStandardOutput());
            int w=input.ReadInt32(),h=input.ReadInt32(),scale=input.ReadInt32();
            bool precise=input.ReadBoolean();
            var asset=PhotoModels.For(scale,precise);
            var source=new Pixels(w,h,new byte[Pixels.Bytes(w,h)]);
            Pixels.Bytes(w*scale,h*scale);
            input.BaseStream.ReadExactly(source.Data);
            using var engine=PhotoModels.Engine.OpenVerified();
            using var model=asset.OpenVerified();
            var dll=NativeLibrary.Load(PhotoModels.Engine.FilePath);
            NativeLibrary.SetDllImportResolver(typeof(OrtEnv).Assembly,
                (name,_,_)=>name is "onnxruntime" or "onnxruntime.dll"?dll:0);
            var result=ModelInference.Run(asset.FilePath,source,scale,scale==1?1024:0,
                p=>{output.Write(p);output.Flush();},precise:precise);
            output.Write(-1);
            output.Write(result.Data);
            return 0;
        }
        catch(Exception ex){Log.Error(ex);return 1;}
    }
}
