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

            void Dump(string tag, Sink s)
            {
                int n = Math.Min(s.Entries.Count, 12);
                for (int i = 0; i < n; i++)
                {
                    var e = s.Entries[i];
                    Note($"  {tag} {e.Group} | {e.Name} = {Num(s.Values[i])} {e.Unit}");
                }
            }

            var low = new LowLevel();
            Note($"low available={B(low.Available)} amd={B(low.HasAmd)} amd10={B(low.HasAmd10)} intel={B(low.HasIntel)} smu={B(low.HasSmu)} lpc={B(low.HasLpc)} smbus={B(low.HasSmbus)} pch={B(low.HasPchThermal)} nvidia={B(low.HasNvidia)} status={low.Status()}");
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
                        Dump("cpu", sink);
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
                if (low.HasIntel)
                {
                    Note("> intel cpu new");
                    var icpu = IntelCpuSensors.Create(low);
                    Note($"< intel cpu new some={B(icpu != null)}");
                    if (icpu != null)
                    {
                        Note("> intel cpu read");
                        sink = new Sink();
                        icpu.Read(sink);
                        Note($"< intel cpu read rows={sink.Entries.Count}");
                        Dump("intel", sink);
                    }
                }
                if (low.HasAmd10)
                {
                    Note("> amd legacy cpu new");
                    var lcpu = AmdLegacyCpuSensors.Create(low);
                    Note($"< amd legacy cpu new some={B(lcpu != null)}");
                    if (lcpu != null)
                    {
                        Note("> amd legacy cpu read");
                        sink = new Sink();
                        lcpu.Read(sink);
                        Note($"< amd legacy cpu read rows={sink.Entries.Count}");
                        Dump("amd10", sink);
                        if (packageTemp <= 0.0) packageTemp = lcpu.PackageTemp;
                    }
                }
                if (low.HasLpc)
                {
                    Note("> superio new");
                    var sio = SuperIoSensors.Create(low);
                    Note($"< superio new some={B(sio != null)}");
                    if (sio != null)
                    {
                        Note("> superio read");
                        sink = new Sink();
                        sio.Read(sink, packageTemp, socVoltage);
                        Note($"< superio read rows={sink.Entries.Count}");
                        Dump("superio", sink);
                    }
                }
                if (low.HasPchThermal)
                {
                    Note("> pch new");
                    var pch = PchThermalSensors.Create(low);
                    Note($"< pch new some={B(pch != null)}");
                    if (pch != null)
                    {
                        Note("> pch read");
                        sink = new Sink();
                        pch.Read(sink);
                        Note($"< pch read rows={sink.Entries.Count}");
                        Dump("pch", sink);
                    }
                }
                if (low.HasNvidia)
                {
                    Note("> nvidia new");
                    var nv = NvidiaSensors.Create(low);
                    Note($"< nvidia new some={B(nv != null)}");
                    if (nv != null)
                    {
                        Note("> nvidia read");
                        sink = new Sink();
                        nv.Read(sink);
                        Note($"< nvidia read rows={sink.Entries.Count}");
                        Dump("nvidia", sink);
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
