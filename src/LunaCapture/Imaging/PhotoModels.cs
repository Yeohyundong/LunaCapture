using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using LunaCapture.Services;

namespace LunaCapture.Imaging;

// Only the three approved models are available in LunaCapture. No image data enters the downloader.
internal static class PhotoModels
{
    internal sealed record Asset(string Name, long Size, string Hash, string Url)
    {
        // Store판은 실행 엔진을 패키지에 넣고 모델만 내려받는다.
        public string FilePath => StorePackage.Bundled(Name) ?? Path.Combine(Folder,Name);
        volatile bool _invalid;
        public bool Present => !_invalid && new FileInfo(FilePath) is { Exists:true } file && file.Length==Size;

        public void Install(string path)
        {
            File.Move(path,FilePath,true);
            _invalid=false;
        }

        public FileStream OpenVerified()
        {
            var file=File.OpenRead(FilePath);
            try
            {
                if(file.Length!=Size || !Matches(file,Hash))
                {
                    _invalid=true;
                    throw new InvalidDataException(Name);
                }
                file.Position=0;
                return file;
            }
            catch {file.Dispose();throw;}
        }
    }

    internal static string Folder => Path.Combine(Path.GetDirectoryName(Log.Path)!, "Models");
    internal static readonly Asset Cutout=new("birefnet-lite-1024.onnx",180666557,
        "a97176abb6fe55525b11113bf5bead5a9b5866b2c0d4ac058186cabb86cadfff",
        ReleaseChannel.ModelUrl+"birefnet-lite-1024.onnx");
    internal static readonly Asset Enhance=new("realesr-general-x4v3.onnx",4871181,
        "09b757accd747d7e423c1d352b3e8f23e77cc5742d04bae958d4eb8082b76fa4",
        ReleaseChannel.ModelUrl+"realesr-general-x4v3.onnx");
    // 사진 질감을 살리는 정밀 모델. 만든 사람의 Release에서 직접 받고 크기와 해시로 확인한다.
    internal static readonly Asset Precise=new("realplksr-nomos-webphoto-x4.onnx",29805849,
        "146669e66cd3b22a4b97b0cf83f9bb2bcf20cd4ffd51fe76f91b95a4a8002df6",
        "https://github.com/Phhofm/models/releases/download/4xNomosWebPhoto_RealPLKSR/4xNomosWebPhoto_RealPLKSR_fp32_opset17.onnx");
    internal static readonly Asset Engine=new("onnxruntime-1.31.1.dll",17253728,
        "cb2fa518b18356617f6f9f460c012501da2819ec7e5c1d80bd8f5de20492db0c",
        "https://github.com/microsoft/onnxruntime/releases/download/v1.31.1/onnxruntime-win-x64-1.31.1.zip");
    const long EngineZipSize=82929944;
    const string EngineZipHash="5869e26bb25314375f2d5ef1877e3ea06b1543d6c710e6e4a1ec2f7177ab4b2c";
    static readonly string[] Notices=["ONNXRuntime-LICENSE.txt","ONNXRuntime-Notices.txt",
        "BiRefNet-LICENSE.txt","Real-ESRGAN-LICENSE.txt","RealPLKSR-NOTICE.txt"];

    internal static Stream Notice(string name)=>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("Imaging."+name)
        ?? throw new InvalidDataException(name);

    // Uninstall only removes files matching the content the app installed.
    internal static IEnumerable<string> InstalledFiles(string directory)
    {
        bool Owned(string name,long size,string hash)
        {
            var file=new FileInfo(Path.Combine(directory,name));
            if(!file.Exists || file.Length!=size || (file.Attributes & FileAttributes.ReparsePoint)!=0)return false;
            using var stream=file.OpenRead();
            return Matches(stream,hash);
        }
        foreach(var asset in new[]{Engine,Cutout,Enhance,Precise})
            if(Owned(asset.Name,asset.Size,asset.Hash))yield return asset.Name;
        foreach(var name in Notices)
        {
            using var notice=Notice(name);
            if(Owned(name,notice.Length,Convert.ToHexString(SHA256.HashData(notice))))yield return name;
        }
    }

    internal static Asset For(int scale,bool precise=false)=>scale switch {
        1 when !precise=>Cutout, 2 or 4=>precise?Precise:Enhance, _=>throw new ArgumentOutOfRangeException(nameof(scale)) };
    internal static long DownloadBytes(int scale,bool precise=false)=>
        (Engine.Present?0:EngineZipSize)+(For(scale,precise).Present?0:For(scale,precise).Size);
    static bool Matches(Stream stream,string expected)=>
        Convert.ToHexString(SHA256.HashData(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase);

    internal static async Task Prepare(int scale,Action<string> status,CancellationToken token,bool precise=false)
    {
        var model=For(scale,precise);
        Directory.CreateDirectory(Folder);
        foreach(var name in Notices)
        {
            using var content=Notice(name);
            string notice=Path.Combine(Folder,name);
            if(!File.Exists(notice))
            {
                using var output=new FileStream(notice,FileMode.CreateNew,FileAccess.Write);
                content.CopyTo(output);
            }
        }
        using var client=new HttpClient {Timeout=TimeSpan.FromMinutes(10)};
        foreach(var asset in new[]{Engine,model})
        {
            token.ThrowIfCancellationRequested();
            if(asset.Present)continue;
            bool engine=asset==Engine;
            long bytes=engine?EngineZipSize:asset.Size;
            var stage=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".tmp");
            string title=engine?T("공통 실행 파일", "Shared engine"):scale==1?T("배경 제거 모델", "Background removal model"):
                precise?T("정밀 모델", "Detailed model"):T("화질 개선 모델", "Enhancement model");
            status(T(title+" 다운로드 준비 중", title+": preparing download"));
            try
            {
                using var response=await client.GetAsync(asset.Url,HttpCompletionOption.ResponseHeadersRead,token);
                response.EnsureSuccessStatusCode();
                using var stream=await response.Content.ReadAsStreamAsync(token);
                using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true))
                {
                    var buffer=new byte[131072];
                    int read;
                    while((read=await stream.ReadAsync(buffer,token))>0)
                    {
                        if(output.Position+read>bytes)throw new InvalidDataException(asset.Name);
                        await output.WriteAsync(buffer.AsMemory(0,read),token);
                        status(T($"{title} 받는 중   {output.Position*100/bytes}%", $"Downloading {title}   {output.Position*100/bytes}%"));
                    }
                    output.Position=0;
                    if(output.Length!=bytes || !Matches(output,engine?EngineZipHash:asset.Hash))
                        throw new InvalidDataException(asset.Name);
                }
                if(engine)
                {
                    using var archive=ZipFile.OpenRead(stage);
                    var dll=archive.GetEntry("onnxruntime-win-x64-1.31.1/lib/onnxruntime.dll");
                    if(dll?.Length!=asset.Size)throw new InvalidDataException(asset.Name);
                    dll.ExtractToFile(stage+".dll");
                    using var file=File.OpenRead(stage+".dll");
                    if(!Matches(file,asset.Hash))throw new InvalidDataException(asset.Name);
                }
                token.ThrowIfCancellationRequested();
                asset.Install(engine?stage+".dll":stage);
            }
            finally {File.Delete(stage);File.Delete(stage+".dll");}
        }
    }
}
