// Windows sensor backend: wraps the native Windows sensor engine and PDH process reader.
namespace HardwareMonitor.Bridge;

public static class SensorProviderFactory
{
    public static ISensorProvider Create() => new WindowsSensorProvider();
}

public sealed class WindowsSensorProvider : ISensorProvider
{
    private readonly SensorEngine _engine;
    private readonly TopProcessReader _topProcesses;

    public WindowsSensorProvider()
    {
        try { _engine = new SensorEngine(); } catch { }
        try
        {
            var luid = _engine != null ? _engine.GpuLuid() : (false, 0u, 0u);
            _topProcesses = new TopProcessReader(luid.Item1, luid.Item2, luid.Item3);
        }
        catch { }
    }

    public string EngineError => _engine != null ? (_engine.EngineError ?? "") : "Sensor engine unavailable";

    public bool Read(Sink sink) => _engine != null && _engine.Read(sink);

    public void ReadSlow(Sink sink)
    {
        if (_engine != null) _engine.ReadSlow(sink);
    }

    public RtssSample Rtss() => _engine != null ? (_engine.Rtss() ?? new RtssSample()) : new RtssSample();

    public string ActiveGame() => _engine != null ? (_engine.ActiveGame() ?? "") : "";

    public string NativeStatus() => _engine != null ? (_engine.NativeStatus() ?? "") : "Sensor engine unavailable";

    public string PawnioStatus() => _engine != null ? (_engine.PawnioStatus() ?? "PawnIO: not installed") : "PawnIO: not installed";

    public string FpsStatus() => _engine != null ? (_engine.FpsStatus() ?? "FPS: not checked") : "FPS: not checked";

    public TopProcessSnapshot ReadTopProcesses()
    {
        try { return _topProcesses != null ? _topProcesses.Read() : new TopProcessSnapshot(); }
        catch { return new TopProcessSnapshot(); }
    }

    public List<string> RunningApps()
    {
        try { return Games.RunningApps(Rtss()); }
        catch { return new List<string>(); }
    }

    public void Dispose()
    {
    }
}
