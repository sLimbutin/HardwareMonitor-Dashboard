// Linux sensor backend: connects the Linux /proc and /sys reader to the shared bridge server.
namespace HardwareMonitor.Bridge;

public static class SensorProviderFactory
{
    public static ISensorProvider Create() => new LinuxSensorProvider();
}

public sealed class LinuxSensorProvider : ISensorProvider
{
    private readonly LinuxSensorReader _sensors;
    private readonly LinuxTopProcessReader _topProcesses;
    private string _engineError = "";

    public LinuxSensorProvider()
    {
        string root = Environment.GetEnvironmentVariable("HWM_LINUX_ROOT");
        if (string.IsNullOrWhiteSpace(root)) root = "/";
        _sensors = new LinuxSensorReader(root);
        _topProcesses = new LinuxTopProcessReader(root);
    }

    public string EngineError => _engineError;

    public bool Read(Sink sink)
    {
        try
        {
            _sensors.Read(sink);
            if (sink.Entries.Count > 0)
            {
                _engineError = "";
                return true;
            }
            _engineError = "No Linux sensors found. Check access to /proc and /sys.";
            return false;
        }
        catch (Exception ex)
        {
            _engineError = "Sensor read error: " + ex.Message;
            return false;
        }
    }

    public void ReadSlow(Sink sink) { }

    public RtssSample Rtss() => new();

    public string ActiveGame() => "";

    public string NativeStatus() => "Linux sensors: /proc and /sys";

    public string PawnioStatus() => "PawnIO: not needed on Linux";

    public string FpsStatus() => "FPS: not available on Linux";

    public TopProcessSnapshot ReadTopProcesses()
    {
        try { return _topProcesses.Read(); }
        catch { return new TopProcessSnapshot(); }
    }

    // Game detection is not available on Linux; do not report Linux processes or kernel threads as games.
    public List<string> RunningApps() => new();

    public void Dispose()
    {
    }
}
