using System.Diagnostics;
using LunaCapture.Services;
using LunaCapture.Interop;
using LunaCapture.Graphics;
using LunaCapture.Recording;
using LunaCapture.Gif;
namespace LunaCapture.Editor;

internal sealed unsafe partial class EditorWindow
{
    static void Main(string[] args)
    {
        string root = Directory.CreateTempSubdirectory("LunaCapture-bench-").FullName;
        Environment.SetEnvironmentVariable("LUNA_SETTINGS_DIR", Path.Combine(root, "settings"));
        Environment.SetEnvironmentVariable("LUNA_HISTORY_DIR", Path.Combine(root, "history"));
        Console.WriteLine(root);
        NativeWindow.DefaultIcon = NativeWindow.DefaultSmallIcon = 0;
        GdiPlus.Startup();
        try
        {
            UiFonts.LoadEmbedded();
            AppSettings.Load();
            if (args.Contains("--video")) Video(root);
            else RunEditor();
        }
        finally { GdiPlus.Shutdown(); }
    }

    // 숨긴 창에서 입력과 그리기를 분리해 잰다. 실제 디스플레이의 표시 시간은 포함하지 않는다.
    static void RunEditor()
    {
        foreach (bool alpha in new[] { false, true })
        {
            var image = new PixelImage(3840, 2160);
            for (int i = 0; i < image.Bgra.Length; i += 4)
            {
                image.Bgra[i] = (byte)(i >> 4); image.Bgra[i + 1] = (byte)(i >> 13); image.Bgra[i + 2] = 205;
                image.Bgra[i + 3] = alpha ? (byte)(i >> 6) : (byte)255;
            }
            List<Annotation> items = [];
            for (int i = 0; i < 120; i++)
            {
                float x = 50 + i % 12 * 300, y = 50 + i / 12 * 200;
                items.Add(new RectAnnotation
                {
                    A = new(x, y),
                    B = new(x + 244, y + 148),
                    Color = 0xFF4778CA,
                    FillColor = 0x4DBB3355,
                    Shape = ShapeKind.RoundedRect,
                    Width = 4,
                    FontSize = 26,
                    Text = "Luna " + i
                });
            }
            var e = new EditorWindow(new EditorDocument { Original = image, Items = items, Save = (_, _, _, _) => { } }, "", () => { }, output: new EditorOutput());
            e.ApplyScale(1); e.OnResize(1280, 800);
            e.SetTool(Tool.Objects);
            Console.WriteLine(alpha ? "alpha" : "opaque");
            void Run(string name, Action<int> act, int n = 20)
            {
                var times = new List<double>();
                for (int i = 0; i < n + 4; i++)
                {
                    var start = Stopwatch.GetTimestamp(); act(i); Gdi32.GdiFlush();
                    if (i >= 4) times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                times.Sort(); Console.WriteLine($"{name}: {times[n / 2]:f2} ms / p95 {times[(int)Math.Ceiling(n * .95) - 1]:f2} ms");
            }
            Run("paint", i => { e._toolbar.HoverIndex = i % 9; e.Paint(); });
            e.SetObjectSelection([items[^1]]);
            e._mode = DragMode.ObjectMove; e._dragging = true; e._dragLast = new(3400, 1900);
            Run("move", i => e.DragObjects(new(3410 + i, 1920 + i), true));
            Run("movePaint", i => { e.DragObjects(new(3480 - i, 1960 - i), true); e.Paint(); }, 12);
            e._dragging = false; e._mode = DragMode.None; e.FinishMove(false);
            if (!e.Composite().Bgra.SequenceEqual(Composer.Compose(image, e._items).Bgra)) throw new Exception("move mismatch");
            e.Paint(); Gdi32.GdiFlush();
            var warm = e._back!.Crop(new RECT(0, 0, 1280, 800));
            e.Paint(); Gdi32.GdiFlush();
            if (!warm.Bgra.SequenceEqual(e._back.Crop(new RECT(0, 0, 1280, 800)).Bgra)) throw new Exception("release frame mismatch");
            e.RebuildCommitted(); e.Paint(); Gdi32.GdiFlush();
            if (!warm.Bgra.SequenceEqual(e._back.Crop(new RECT(0, 0, 1280, 800)).Bgra)) throw new Exception("cold frame mismatch");
            Run("export", i => { _ = e.Composite(); }, 8);
            e.Destroy();
        }
        Memory();
    }
    static void Memory()
    {
        var src = new PixelImage(3840, 2160); Array.Fill(src.Bgra, (byte)255);
        var e = new EditorWindow(new EditorDocument { Original = src, Save = (_, _, _, _) => { } }, "", () => { }, output: new EditorOutput());
        e.OnResize(1280, 800);
        long start = GC.GetTotalMemory(true);
        for (int i = 0; i < 8; i++) e.ExpandCanvas(new(false, e._base.Width + 16, 2160, 8, 0, 0x7F123456));
        Console.WriteLine($"8 expansions retained: {(GC.GetTotalMemory(true) - start) / 1048576.0:f2} MiB");
        for (int i = 0; i < 8; i++) e.Undo();
        if (!ReferenceEquals(e._base, src)) throw new Exception("restore");
        for (int i = 0; i < 8; i++) e.Redo();
        if (e._base.Width != 3968) throw new Exception("redo");
        e.Destroy();
    }
    static void Video(string root)
    {
        // 캡처나 소리 장치를 열지 않고 30분 분량을 인코더에 공급한다.
        string path = Path.Combine(root, "synthetic.mp4"); Console.WriteLine(path);
        using var frame = new GdiSurface(256, 144);
        var opts = new RecordOptions { Fps = 10, BitrateBps = 150000, Microphone = false, Playback = PlaybackAudio.None };
        using var process = Process.GetCurrentProcess();
        using var sink = new Mp4Sink(path, 256, 144, opts, new AudioTimeline());
        for (int i = 0; i < 18000; i++)
        {
            new Span<uint>(frame.Bits, 256 * 144).Fill(0xFF0080FFu | ((uint)(i % 256) << 16));
            if (sink.AddFrame(frame, i * 100) != FrameResult.Added) throw new Exception("frame");
            if (i % 3000 == 2999) { process.Refresh(); Console.WriteLine($"{i + 1} frames, private={process.PrivateMemorySize64 / 1048576} MiB"); }
        }
        sink.Finish(1800000);
    }
}
