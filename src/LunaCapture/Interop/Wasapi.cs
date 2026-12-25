using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace LunaCapture.Interop;

[GeneratedComInterface]
[Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
internal partial interface IAudioActivationHandler
{
    [PreserveSig] int ActivateCompleted(nint operation);
}

[GeneratedComInterface]
[Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90")]
internal partial interface IAgileAudioActivation { }

[GeneratedComClass]
internal sealed partial class AudioActivationHandler : IAudioActivationHandler, IAgileAudioActivation
{
    internal readonly TaskCompletionSource Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int ActivateCompleted(nint operation)
    {
        Completion.TrySetResult();
        return 0;
    }
}

internal static unsafe partial class Wasapi
{
    public const uint Loopback = 0x00020000, EventCallback = 0x00040000, AutoConvertPcm = 0x80000000;
    public const uint Silent = 2, TimestampError = 4;
    static readonly Guid AudioClient = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    static readonly Guid CaptureClient = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
    static readonly Guid ActivationHandler = new("41D949AB-9862-444A-80F6-C261334DA5EB");
    static readonly StrategyBasedComWrappers Wrappers = new();

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessActivation
    {
        public int ActivationType;
        public uint ProcessId;
        public int LoopbackMode;
    }

    // PROPVARIANT의 VT_BLOB이며 이 프로젝트는 Windows x64를 대상으로 한다.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct ActivationVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Size;
        [FieldOffset(16)] public nint Data;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);

    [LibraryImport("mmdevapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ActivateAudioInterfaceAsync(string path, Guid* iid, ActivationVariant* parameters, nint handler, nint* operation);

    static void* Slot(nint obj, int index) => (*(void***)obj)[index];

    public static nint OpenEndpoint(bool microphone)
    {
        nint enumerator = 0, endpoint = 0, client = 0;
        Guid clsid = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
        Guid iid = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
        string source = microphone ? T("기본 마이크", "Default microphone") : T("기본 출력 장치", "Default output device");
        try
        {
            MF.Check(CoCreateInstance(&clsid, 0, 1, &iid, &enumerator), T("오디오 장치 검색", "Finding audio devices"));
            MF.Check(((delegate* unmanaged<nint, int, int, nint*, int>)Slot(enumerator, 4))(
                enumerator, microphone ? 1 : 0, 0, &endpoint), T(source + " 찾기", source + ": finding"));
            iid = AudioClient;
            MF.Check(((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)Slot(endpoint, 3))(
                endpoint, &iid, 1, 0, &client), T(source + " 열기", source + ": opening"));
            return client;
        }
        finally
        {
            MF.Release(ref endpoint);
            MF.Release(ref enumerator);
        }
    }

    public static nint OpenProcess(uint pid)
    {
        var callback = new AudioActivationHandler();
        nint unknown = Wrappers.GetOrCreateComInterfaceForObject(callback, CreateComInterfaceFlags.None);
        nint handler = 0, operation = 0;
        try
        {
            Guid handlerId = ActivationHandler;
            MF.Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(unknown, 0))(
                unknown, &handlerId, &handler), T("앱 소리 콜백 연결", "Connecting app sound"));
            // ActivateAudioInterfaceAsync는 호출이 돌아오기 전에 활성화 매개변수를 복사한다.
            var activation = new ProcessActivation { ActivationType = 1, ProcessId = pid };
            var variant = new ActivationVariant { Type = 65, Size = (uint)sizeof(ProcessActivation), Data = (nint)(&activation) };
            var iid = AudioClient;
            MF.Check(ActivateAudioInterfaceAsync("VAD\\Process_Loopback", &iid, &variant, handler, &operation), T("앱 소리 열기", "Opening app sound"));
            if (!callback.Completion.Task.Wait(TimeSpan.FromSeconds(5)))
                throw new IOException(T("앱 소리 응답 시간이 초과됐어요.", "App sound didn't respond in time."));
            nint client = 0;
            int result;
            MF.Check(((delegate* unmanaged<nint, int*, nint*, int>)Slot(operation, 3))(
                operation, &result, &client), T("앱 소리 활성화 확인", "Checking app sound"));
            MF.Check(result, T("앱 소리 활성화", "Starting app sound"));
            return client;
        }
        finally
        {
            MF.Release(ref operation);
            MF.Release(ref handler);
            MF.Release(ref unknown);
        }
    }

    public static int Initialize(nint client, uint flags, int rate)
    {
        var format = new WaveFormat
        {
            Tag = 1, Channels = 2, SamplesPerSecond = (uint)rate,
            BlockAlign = 4, BitsPerSample = 16, BytesPerSecond = (uint)rate * 4
        };
        return ((delegate* unmanaged<nint, int, uint, long, long, WaveFormat*, nint, int>)Slot(client, 3))(
            client, 0, flags, (flags & EventCallback) != 0 ? 0 : 2_000_000, 0, &format, 0);
    }

    public static int Start(nint client) => ((delegate* unmanaged<nint, int>)Slot(client, 10))(client);
    public static int Stop(nint client) => ((delegate* unmanaged<nint, int>)Slot(client, 11))(client);
    public static int SetEvent(nint client, nint handle) =>
        ((delegate* unmanaged<nint, nint, int>)Slot(client, 13))(client, handle);
    public static int GetCapture(nint client, nint* capture)
    {
        var iid = CaptureClient;
        return ((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(client, 14))(client, &iid, capture);
    }
    public static int NextPacket(nint capture, uint* frames) =>
        ((delegate* unmanaged<nint, uint*, int>)Slot(capture, 5))(capture, frames);
    public static int GetPacket(nint capture, short** data, uint* frames, uint* flags, ulong* qpc) =>
        ((delegate* unmanaged<nint, short**, uint*, uint*, ulong*, ulong*, int>)Slot(capture, 3))(
            capture, data, frames, flags, null, qpc);
    public static int ReleasePacket(nint capture, uint frames) =>
        ((delegate* unmanaged<nint, uint, int>)Slot(capture, 4))(capture, frames);
}
