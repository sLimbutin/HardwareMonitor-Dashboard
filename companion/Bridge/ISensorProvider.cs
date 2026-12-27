// Platform sensor backend used by the shared bridge server.
namespace HardwareMonitor.Bridge;

public interface ISensorProvider : IDisposable
{
    bool Read(Sink sink);
    void ReadSlow(Sink sink);
    string EngineError { get; }
    RtssSample Rtss();
    string ActiveGame();
    string NativeStatus();
    string PawnioStatus();
    string FpsStatus();
    TopProcessSnapshot ReadTopProcesses();
    List<string> RunningApps();
}
