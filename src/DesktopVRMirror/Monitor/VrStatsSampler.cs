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

    long _hitchMinute;
    int _hitchCount;

    // slow or dropped compositor frame
    void CheckHitch(Compositor_FrameTiming f)
    {
        if (f.m_flClientFrameIntervalMs < 50 && f.m_nNumDroppedFrames == 0 && f.m_flCompositorRenderGpuMs < 15 && f.m_nNumMisPresented == 0) return;
        var minute = Environment.TickCount64 / 60000;
        if (minute != _hitchMinute) { _hitchMinute = minute; _hitchCount = 0; }
        if (++_hitchCount > 30) return;
        Log.Info($"VR frame {f.m_nFrameIndex}: interval {f.m_flClientFrameIntervalMs:0.0} ms, presents {f.m_nNumFramePresents}, mispresented {f.m_nNumMisPresented}, dropped {f.m_nNumDroppedFrames}, game gpu {f.m_flTotalRenderGpuMs:0.0} (pre {f.m_flPreSubmitGpuMs:0.0} post {f.m_flPostSubmitGpuMs:0.0}), compositor gpu {f.m_flCompositorRenderGpuMs:0.0} cpu {f.m_flCompositorRenderCpuMs:0.0} idle {f.m_flCompositorIdleCpuMs:0.0}, submit {f.m_flSubmitFrameMs:0.0}, poses {f.m_flNewPosesReadyMs:0.0} ready {f.m_flNewFrameReadyMs:0.0}, reproj 0x{f.m_nReprojectionFlags:X}");
    }

    public void Tick(float displayHz)
    {
        var t = new Compositor_FrameTiming { m_nSize = TimingSize };
        if (OpenVR.Compositor.GetFrameTiming(ref t, 0) && t.m_nFrameIndex != _lastFrame)
        {
            // every frame since last tick
            var missed = _lastFrame == 0 ? 0 : (int)Math.Min(t.m_nFrameIndex - _lastFrame - 1, 30);
            for (var ago = (uint)missed; ago > 0; ago--)
            {
                var old = new Compositor_FrameTiming { m_nSize = TimingSize };
                if (OpenVR.Compositor.GetFrameTiming(ref old, ago)) CheckHitch(old);
            }
            CheckHitch(t);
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
