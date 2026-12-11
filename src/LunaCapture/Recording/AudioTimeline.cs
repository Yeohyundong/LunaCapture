using System.Diagnostics;

namespace LunaCapture.Recording;

/// <summary>녹화 시간에 대응하는 원본 오디오 위치. 일시정지 구간은 건너뛴다.</summary>
internal sealed class AudioTimeline
{
    readonly List<(long AtFrame, long SkippedFrames)> _resumes = [];
    long _origin100ns;

    public static long Now100ns => (long)((Int128)Stopwatch.GetTimestamp() * 10_000_000 / Stopwatch.Frequency);

    public void Start() => _origin100ns = Now100ns;

    public long SourceFrame(long qpc100ns) => (long)Math.Round(
        (qpc100ns - _origin100ns) * (Mp4Audio.Rate / 10_000_000.0));

    public static long FromMilliseconds(long milliseconds) => milliseconds * Mp4Audio.Rate / 1000;

    public void Resume(long atMs, long totalPausedMs)
    {
        lock (_resumes)
            _resumes.Add((FromMilliseconds(atMs), FromMilliseconds(atMs + totalPausedMs) - FromMilliseconds(atMs)));
    }

    // 인코딩 스레드만 호출하므로 이미 지난 일시정지 구간은 버릴 수 있다.
    long _skipped;
    public long ReadPosition(long frame, ref int count)
    {
        lock (_resumes)
        {
            int consumed = 0;
            foreach (var resume in _resumes)
            {
                if (resume.AtFrame > frame)
                {
                    count = (int)Math.Min(count, resume.AtFrame - frame);
                    break;
                }
                _skipped = resume.SkippedFrames;
                consumed++;
            }
            _resumes.RemoveRange(0, consumed);
        }
        return frame + _skipped;
    }
}
