using LunaCapture.Capture;
using LunaCapture.Interop;

namespace LunaCapture.Recording;

internal sealed unsafe class Mp4Audio : IDisposable
{
    internal const int Rate = 44_100, Bitrate = 128_000;
    const int BlockFrames = 1024, BytesPerFrame = 4;
    const uint AacBytesPerSecond = Bitrate / 8;
    static readonly Guid AudioType = new("73647561-0000-0010-8000-00aa00389b71");
    static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");
    static readonly Guid Aac = new("00001610-0000-0010-8000-00aa00389b71");
    static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    static readonly Guid SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    static readonly Guid BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    static readonly Guid BlockAlignment = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    static readonly Guid BitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");

    readonly AudioTimeline _timeline;
    readonly AudioSource? _playback, _microphone;
    uint _stream;
    long _written;

    public Mp4Audio(RecordOptions options, AudioTimeline timeline)
    {
        _timeline = timeline;
        try
        {
            if (options.Playback != PlaybackAudio.None)
                _playback = new AudioSource(options.AudioApp, microphone: false);
            if (options.Microphone)
                _microphone = new AudioSource(null, microphone: true);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void AddStream(nint writer)
    {
        nint output = 0, input = 0;
        try
        {
            MF.Check(MF.MFCreateMediaType(&output), T("AAC 형식 생성", "Creating AAC format"));
            SetFormat(output, Aac, AacBytesPerSecond);
            uint stream;
            MF.Check(MF.AddStream(writer, output, &stream), T("오디오 스트림 추가", "Adding audio stream"));
            _stream = stream;
            MF.Check(MF.MFCreateMediaType(&input), T("PCM 형식 생성", "Creating PCM format"));
            SetFormat(input, Pcm, Rate * BytesPerFrame);
            MF.Check(MF.SetUInt32(input, BlockAlignment, BytesPerFrame), T("PCM 블록 크기 설정", "Setting PCM block size"));
            MF.Check(MF.SetInputMediaType(writer, stream, input, 0), T("오디오 입력 형식 설정", "Setting audio input format"));
        }
        finally
        {
            MF.Release(ref input);
            MF.Release(ref output);
        }
    }

    static void SetFormat(nint type, Guid subtype, uint bytesPerSecond)
    {
        MF.Check(MF.SetGuid(type, MF.MT_MAJOR_TYPE, AudioType), T("오디오 종류 설정", "Setting audio type"));
        MF.Check(MF.SetGuid(type, MF.MT_SUBTYPE, subtype), T("오디오 코덱 설정", "Setting audio codec"));
        MF.Check(MF.SetUInt32(type, Channels, 2), T("오디오 채널 설정", "Setting audio channels"));
        MF.Check(MF.SetUInt32(type, SampleRate, Rate), T("오디오 샘플 속도 설정", "Setting audio sample rate"));
        MF.Check(MF.SetUInt32(type, BitsPerSample, 16), T("오디오 샘플 크기 설정", "Setting audio sample size"));
        MF.Check(MF.SetUInt32(type, BytesPerSecond, bytesPerSecond), T("오디오 비트레이트 설정", "Setting audio bitrate"));
    }

    public void Start()
    {
        _playback?.Start();
        _microphone?.Start();
    }

    public void Poll()
    {
        _playback?.Poll(_timeline);
        _microphone?.Poll(_timeline);
    }

    public void WriteThrough(nint writer, long end100ns, bool finishing = false)
    {
        long end = end100ns * Rate / 10_000_000;
        while (end - _written >= BlockFrames || (finishing && end > _written))
        {
            int frames = (int)Math.Min(BlockFrames, end - _written);
            WriteBlock(writer, frames);
            _written += frames;
        }
    }

    void WriteBlock(nint writer, int frames)
    {
        nint buffer = 0, sample = 0;
        uint bytes = (uint)(frames * BytesPerFrame);
        try
        {
            MF.Check(MF.MFCreateMemoryBuffer(bytes, &buffer), T("오디오 버퍼 생성", "Creating audio buffer"));
            byte* data;
            MF.Check(MF.Lock(buffer, &data, null, null), T("오디오 버퍼 잠금", "Locking audio buffer"));
            try { Mix((short*)data, frames); }
            finally { MF.Unlock(buffer); }
            MF.Check(MF.SetCurrentLength(buffer, bytes), T("오디오 버퍼 길이 설정", "Setting audio buffer length"));
            MF.Check(MF.MFCreateSample(&sample), T("오디오 샘플 생성", "Creating audio sample"));
            MF.Check(MF.AddBuffer(sample, buffer), T("오디오 샘플 설정", "Setting audio sample"));
            long start = FrameTime(_written);
            MF.Check(MF.SetSampleTime(sample, start), T("오디오 시간 설정", "Setting audio time"));
            MF.Check(MF.SetSampleDuration(sample, FrameTime(_written + frames) - start), T("오디오 길이 설정", "Setting audio duration"));
            MF.Check(MF.WriteSample(writer, _stream, sample), T("오디오 저장", "Saving audio"));
        }
        finally
        {
            MF.Release(ref sample);
            MF.Release(ref buffer);
        }
    }

    void Mix(short* output, int frames)
    {
        int offset = 0;
        while (offset < frames)
        {
            int count = frames - offset;
            long source = _timeline.ReadPosition(_written + offset, ref count);
            for (int i = 0; i < count; i++)
            {
                for (int channel = 0; channel < 2; channel++)
                {
                    int value = (_playback?.Read(source + i, channel) ?? 0) + (_microphone?.Read(source + i, channel) ?? 0);
                    output[(offset + i) * 2 + channel] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
                }
            }
            offset += count;
        }
    }

    static long FrameTime(long frame) => frame * 10_000_000 / Rate;

    public void Dispose()
    {
        _microphone?.Dispose();
        _playback?.Dispose();
    }

    sealed class AudioSource : IDisposable
    {
        const int Capacity = Rate * 5;
        readonly short[] _samples = new short[Capacity * 2];
        readonly long[] _positions = new long[Capacity];
        nint _client, _capture;
        EventWaitHandle? _event;
        bool _started;
        long _packetEnd = -1;

        public AudioSource(AudioApp? app, bool microphone)
        {
            try
            {
                if (app != null && CaptureFileName.AppProcessId(app.Window) != app.ProcessId)
                    throw new IOException(T("선택한 앱 창을 다시 선택해 주세요.", "Please choose the app window again."));
                _client = app != null ? Wasapi.OpenProcess(app.ProcessId) : Wasapi.OpenEndpoint(microphone);
                uint flags = Wasapi.AutoConvertPcm | (microphone ? 0 : Wasapi.Loopback);
                if (app != null) flags |= Wasapi.EventCallback;
                string label = microphone ? T("마이크", "Microphone") : app?.Name ?? T("PC 소리", "PC sound");
                MF.Check(Wasapi.Initialize(_client, flags, Rate), T(label + " 형식 초기화", label + ": preparing format"));
                if (app != null)
                {
                    _event = new EventWaitHandle(false, EventResetMode.AutoReset);
                    MF.Check(Wasapi.SetEvent(_client, _event.SafeWaitHandle.DangerousGetHandle()), T("앱 소리 이벤트 연결", "Connecting app sound event"));
                }
                nint capture;
                MF.Check(Wasapi.GetCapture(_client, &capture), T(label + " 캡처 연결", label + ": connecting"));
                _capture = capture;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Start()
        {
            MF.Check(Wasapi.Start(_client), T("오디오 녹음 시작", "Starting audio recording"));
            _started = true;
        }

        public void Poll(AudioTimeline timeline)
        {
            while (true)
            {
                uint frames, flags;
                MF.Check(Wasapi.NextPacket(_capture, &frames), T("오디오 읽기", "Reading audio"));
                if (frames == 0) return;
                short* data;
                ulong qpc;
                int hr = Wasapi.GetPacket(_capture, &data, &frames, &flags, &qpc);
                MF.Check(hr, T("오디오 패킷 읽기", "Reading audio packet"));
                if (frames == 0) return;
                try
                {
                    long start = (flags & Wasapi.TimestampError) != 0 || qpc == 0
                        ? Math.Max(_packetEnd, timeline.SourceFrame(AudioTimeline.Now100ns) - frames)
                        : timeline.SourceFrame((long)qpc);
                    // 끝나는 위치가 비슷하면 패킷 경계의 반올림 오차를 제거한다.
                    if (_packetEnd >= 0 && Math.Abs(start - _packetEnd) <= 4) start = _packetEnd;
                    _packetEnd = start + frames;
                    if ((flags & Wasapi.Silent) != 0 || data == null) continue;
                    for (int i = 0; i < frames; i++)
                    {
                        long frame = start + i;
                        if (frame < 0) continue;
                        int index = (int)(frame % Capacity);
                        _positions[index] = frame + 1;
                        _samples[index * 2] = data[i * 2];
                        _samples[index * 2 + 1] = data[i * 2 + 1];
                    }
                }
                finally { Wasapi.ReleasePacket(_capture, frames); }
            }
        }

        public short Read(long frame, int channel)
        {
            int index = (int)(frame % Capacity);
            return _positions[index] == frame + 1 ? _samples[index * 2 + channel] : (short)0;
        }

        public void Dispose()
        {
            if (_started) Wasapi.Stop(_client);
            _started = false;
            MF.Release(ref _capture);
            MF.Release(ref _client);
            _event?.Dispose();
        }
    }
}
