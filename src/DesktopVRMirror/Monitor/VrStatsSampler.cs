using System.Runtime.InteropServices;
using DesktopVRMirror.Contracts;
using Valve.VR;

namespace DesktopVRMirror.Monitor;

// compositor stats per second
sealed class VrStatsSampler
{
    static readonly uint TimingSize = (uint)Marshal.SizeOf<Compositor_FrameTiming>();
    static readonly uint StatsSize = (uint)Marshal.SizeOf<Compositor_CumulativeStats>();

    Compositor_CumulativeStats _prev;
    long _prevAt;
    float _gpuSum, _cpuSum;
    int _samples;
    uint _lastFrame;

    public VrStats Current { get; private set; } = VrStats.Empty;

    public void Tick(float displayHz)
    {
        var t = new Compositor_FrameTiming { m_nSize = TimingSize };
        if (OpenVR.Compositor.GetFrameTiming(ref t, 0) && t.m_nFrameIndex != _lastFrame)
        {
            _lastFrame = t.m_nFrameIndex;
            _gpuSum += t.m_flTotalRenderGpuMs;
            _cpuSum += Math.Max(0, t.m_flNewFrameReadyMs - t.m_flNewPosesReadyMs);
            _samples++;
        }

        var now = Environment.TickCount64;
        if (_prevAt == 0)
        {
            OpenVR.Compositor.GetCumulativeStats(ref _prev, StatsSize);
            _prevAt = now;
            return;
        }
        if (now - _prevAt < 1000) return;

        var cur = new Compositor_CumulativeStats();
        OpenVR.Compositor.GetCumulativeStats(ref cur, StatsSize);
        var sec = (now - _prevAt) / 1000f;
        // new app or restart: counters reset
        if (cur.m_nPid != _prev.m_nPid || cur.m_nNumFramePresents < _prev.m_nNumFramePresents)
        {
            _prev = cur;
            _prevAt = now;
            return;
        }
        var presents = cur.m_nNumFramePresents - _prev.m_nNumFramePresents;
        var submits = cur.m_nNumFrameSubmits - _prev.m_nNumFrameSubmits;
        var reproj = cur.m_nNumReprojectedFrames - _prev.m_nNumReprojectedFrames;
        var dropped = cur.m_nNumDroppedFrames - _prev.m_nNumDroppedFrames;
        Current = new VrStats(
            submits / sec,
            displayHz,
            _samples > 0 ? _gpuSum / _samples : 0,
            _samples > 0 ? _cpuSum / _samples : 0,
            presents > 0 ? 100f * reproj / presents : 0,
            (int)MathF.Round(dropped / sec));
        _prev = cur;
        _prevAt = now;
        _gpuSum = _cpuSum = 0;
        _samples = 0;
    }
}
