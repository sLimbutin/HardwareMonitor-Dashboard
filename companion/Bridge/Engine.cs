// Sensor engine: combines the native readers and RTSS rows into one sensor list (port of bridge/engine.rs).

namespace HardwareMonitor.Bridge;

public sealed class NativeSensorEngine
{
    private readonly LowLevel _low;
    private readonly SystemSensors _system;
    private readonly StorageSensors _storage;
    private readonly GpuSensors _gpu;
    private readonly AmdRaidSensors _raid;
    private readonly CpuSensors _cpu;
    private readonly IntelCpuSensors _intelCpu;
    private readonly AmdLegacyCpuSensors _amdLegacyCpu;
    private readonly MemorySensors _memory;
    private readonly SuperIoSensors _superIo;
    private readonly DimmSensors _dimm;
    private readonly PchThermalSensors _pch;
    private readonly NvidiaSensors _nvidia;

    private static T Safe<T>(Func<T> f) where T : class
    {
        try { return f(); } catch { return null; }
    }

    public NativeSensorEngine()
    {
        _low = new LowLevel();
        _system = Safe(() => new SystemSensors());
        _storage = Safe(() => new StorageSensors());
        _gpu = Safe(() => GpuSensors.Create());
        _raid = Safe(() => AmdRaidSensors.Create());
        if (_low.Available)
        {
            if (_low.HasAmd)
            {
                _cpu = Safe(() => CpuSensors.Create(_low));
                _memory = Safe(() => MemorySensors.Create(_low));
            }
            if (_low.HasIntel) _intelCpu = Safe(() => IntelCpuSensors.Create(_low));
            if (_low.HasAmd10) _amdLegacyCpu = Safe(() => AmdLegacyCpuSensors.Create(_low));
            if (_low.HasLpc) _superIo = Safe(() => SuperIoSensors.Create(_low));
            if (_low.HasSmbus) _dimm = Safe(() => DimmSensors.Create(_low));
            if (_low.HasPchThermal) _pch = Safe(() => PchThermalSensors.Create(_low));
            if (_low.HasNvidia) _nvidia = Safe(() => NvidiaSensors.Create(_low));
        }
        // First drive/SMART scan here so the first snapshot already has the storage rows.
        if (_storage != null) { try { _storage.Scan(); } catch { } }
    }

    public bool LowLevelAvailable => _low.Available;
    public string LowLevelStatus => _low.Status();

    public (bool HasLuid, uint High, uint Low) GpuLuid()
    {
        try
        {
            if (_gpu != null && _gpu.HasLuid) return (true, _gpu.LuidHigh, _gpu.LuidLow);
        }
        catch { }
        return (false, 0, 0);
    }

    public void Read(Sink sink, RtssSample rtss)
    {
        if (_system != null) { try { _system.Read(sink, rtss); } catch { } }
        if (_storage != null) { try { _storage.Read(sink); } catch { } }
        if (_gpu != null) { try { _gpu.Read(sink, rtss); } catch { } }
        if (_low.Available)
        {
            if (_cpu != null) { try { _cpu.Read(sink); } catch { } }
            if (_intelCpu != null) { try { _intelCpu.Read(sink); } catch { } }
            if (_amdLegacyCpu != null) { try { _amdLegacyCpu.Read(sink); } catch { } }
            if (_memory != null) { try { _memory.Read(sink); } catch { } }
            double packageTemp = _cpu != null ? _cpu.PackageTemp : (_amdLegacyCpu != null ? _amdLegacyCpu.PackageTemp : (_intelCpu != null ? _intelCpu.PackageTemp : 0.0));
            double socVoltage = _cpu != null ? _cpu.SocVoltage : 0.0;
            if (_superIo != null) { try { _superIo.Read(sink, packageTemp, socVoltage); } catch { } }
            if (_pch != null) { try { _pch.Read(sink); } catch { } }
            if (_nvidia != null) { try { _nvidia.Read(sink); } catch { } }
        }
    }

    // Slow readers that block or sleep (drive/SMART scan, AMD RAID poll, DIMM PMIC). Called from SlowLoop.
    public void ReadSlow(Sink sink)
    {
        if (_storage != null) { try { _storage.Scan(); } catch { } }
        if (_raid != null) { try { _raid.Read(sink); } catch { } }
        if (_low.Available)
        {
            if (_dimm != null) { try { _dimm.Read(sink); } catch { } }
        }
    }
}

public sealed class SensorEngine
{
    private readonly RtssMonitor _rtss = new();
    private readonly NativeSensorEngine _native = new();
    private string _engineError = "";
    private RtssSample _lastRtss = new();

    public string EngineError => _engineError;

    public string NativeStatus()
    {
        try { return _native.LowLevelStatus; } catch { return "PawnIO low-level unavailable"; }
    }

    public bool NativeDriver => _native.LowLevelAvailable;

    public RtssSample Rtss()
    {
        try { return _rtss.Current(); } catch { return _lastRtss.Clone(); }
    }

    public (bool HasLuid, uint High, uint Low) GpuLuid()
    {
        try { return _native.GpuLuid(); } catch { return (false, 0, 0); }
    }

    public string ActiveGame()
    {
        RtssSample r = Rtss();
        if (r.RtssRunning && r.Active && !string.IsNullOrEmpty(r.App)) return r.App;
        return "";
    }

    public string PawnioStatus()
    {
        string v = null;
        try { v = PawnIo.PawnIoVersion(); } catch { }
        if (!string.IsNullOrEmpty(v))
        {
            bool usable = false;
            try { usable = PawnIo.PawnIoUsable(); } catch { }
            return usable ? "PawnIO " + v : "PawnIO " + v + " (update it)";
        }
        return "PawnIO: not installed";
    }

    public string FpsStatus()
    {
        RtssSample r = Rtss();
        if (!r.RtssRunning) return "FPS: RTSS not running";
        if (!r.Active) return "FPS: waiting for a game";
        return "FPS: " + (long)Math.Round(r.Fps) + " (" + r.App + ")";
    }

    // Slow readers (drive/SMART scan, DIMM PMIC, AMD RAID) run on the slow refresh thread.
    public void ReadSlow(Sink sink)
    {
        _native.ReadSlow(sink);
    }

    /// Reads all sensors. Returns true when the sensor list has entries.
    public bool Read(Sink sink)
    {
        try
        {
            _lastRtss = _rtss.Read() ?? new RtssSample();
            RtssSample fps = _lastRtss;
            try
            {
                _native.Read(sink, fps);
                _engineError = "";
            }
            catch
            {
                _engineError = "Sensor read error";
            }
            double fpsVal = fps.Active ? Math.Round(fps.Fps * 10.0, MidpointRounding.AwayFromZero) / 10.0 : 0.0;
            sink.AddId("rtss_fps", "RTSS", "FPS", "FPS", fpsVal);
            double ftVal = fps.Active ? Math.Round(fps.FrameTimeMs * 100.0, MidpointRounding.AwayFromZero) / 100.0 : 0.0;
            sink.AddId("rtss_frametime", "RTSS", "Frame time", "ms", ftVal);
            double lowVal = fps.Active ? Math.Round(fps.Low1Fps * 10.0, MidpointRounding.AwayFromZero) / 10.0 : 0.0;
            sink.AddId("rtss_fps_low1", "RTSS", "1% Low FPS", "FPS", lowVal);
            return sink.Entries.Count > 0;
        }
        catch
        {
            _engineError = "Sensor read error";
            return false;
        }
    }
}
