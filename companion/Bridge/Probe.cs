// Diagnostic helper: runs each sensor reader step by step and writes progress to a log file.
using System.Globalization;
using System.Text.Json;

namespace HardwareMonitor.Bridge;

public static class Probe
{
    private static string B(bool v) => v ? "true" : "false";

    private static string Num(double v) => v.ToString(CultureInfo.InvariantCulture);

    public static void Run(string log)
    {
        StreamWriter f;
        try
        {
            f = new StreamWriter(log) { AutoFlush = true };
        }
        catch
        {
            return;
        }
        try
        {
            void Note(string s)
            {
                try
                {
                    f.WriteLine(s);
                    f.Flush();
                }
                catch
                {
                    // ignore write errors
                }
            }

            var low = new LowLevel();
            Note($"low available={B(low.Available)} amd={B(low.HasAmd)} smu={B(low.HasSmu)} lpc={B(low.HasLpc)} smbus={B(low.HasSmbus)} status={low.Status()}");
            var rtss = new RtssMonitor();
            RtssSample fps = rtss.Read();
            Note($"rtss running={B(fps.RtssRunning)} active={B(fps.Active)} app={JsonSerializer.Serialize(fps.App)} fps={Num(fps.Fps)}");

            Note("> system");
            var system = new SystemSensors();
            var sink = new Sink();
            system.Read(sink, fps);
            Note($"< system rows={sink.Entries.Count}");

            Note("> storage");
            var storage = new StorageSensors();
            sink = new Sink();
            storage.Read(sink);
            Note($"< storage rows={sink.Entries.Count}");

            Note("> gpu new");
            var gpu = GpuSensors.Create();
            Note($"< gpu new some={B(gpu != null)}");
            if (gpu != null)
            {
                Note("> gpu read");
                sink = new Sink();
                gpu.Read(sink, fps);
                Note($"< gpu read rows={sink.Entries.Count}");
            }

            Note("> raid new");
            var raid = AmdRaidSensors.Create();
            Note($"< raid new some={B(raid != null)}");
            if (raid != null)
            {
                Note("> raid read");
                sink = new Sink();
                raid.Read(sink);
                Note($"< raid read rows={sink.Entries.Count}");
            }

            if (low.Available)
            {
                double packageTemp = 0.0;
                double socVoltage = 0.0;
                if (low.HasAmd)
                {
                    Note("> cpu new");
                    var cpu = CpuSensors.Create(low);
                    Note($"< cpu new some={B(cpu != null)}");
                    if (cpu != null)
                    {
                        Note("> cpu read");
                        sink = new Sink();
                        cpu.Read(sink);
                        Note($"< cpu read rows={sink.Entries.Count}");
                        packageTemp = cpu.PackageTemp;
                        socVoltage = cpu.SocVoltage;
                    }
                    Note("> memory new");
                    var mem = MemorySensors.Create(low);
                    Note($"< memory new some={B(mem != null)}");
                    if (mem != null)
                    {
                        Note("> memory read");
                        sink = new Sink();
                        mem.Read(sink);
                        Note($"< memory read rows={sink.Entries.Count}");
                    }
                }
                if (low.HasLpc)
                {
                    Note("> nuvoton new");
                    var nuv = NuvotonSensors.Create(low);
                    Note($"< nuvoton new some={B(nuv != null)}");
                    if (nuv != null)
                    {
                        Note("> nuvoton read");
                        sink = new Sink();
                        nuv.Read(sink, packageTemp, socVoltage);
                        Note($"< nuvoton read rows={sink.Entries.Count}");
                    }
                }
                if (low.HasSmbus)
                {
                    Note("> dimm new");
                    var dimm = DimmSensors.Create(low);
                    Note($"< dimm new some={B(dimm != null)}");
                    if (dimm != null)
                    {
                        Note("> dimm read");
                        sink = new Sink();
                        dimm.Read(sink);
                        Note($"< dimm read rows={sink.Entries.Count}");
                    }
                }
            }
            Note("DONE");
        }
        finally
        {
            try { f.Dispose(); } catch { }
        }
    }
}
