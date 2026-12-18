// Port of bridge/memory.rs: DRAM clock and timings from the AMD memory controller SMN
// registers through PawnIO.
namespace HardwareMonitor.Bridge;

public sealed class MemorySensors
{
    private readonly LowLevel _low;

    private MemorySensors(LowLevel low)
    {
        _low = low;
    }

    public static MemorySensors Create(LowLevel low)
    {
        return low == null ? null : new MemorySensors(low);
    }

    public void Read(Sink sink)
    {
        try
        {
            const string group = "Memory Timings";

            uint? val = _low.ReadSmn(0x50200);
            if (val.HasValue)
            {
                double memClock = val.Value & 0xFFFF;
                if (memClock >= 400.0 && memClock <= 12000.0)
                {
                    sink.Add(group, "Memory Clock", "MHz", memClock);
                    sink.Add(group, "Memory Clock Ratio", "x", memClock / 100.0);
                    // DDR5 register 0x50200 bit 10: 0 = 1T, 1 = 2T.
                    sink.Add(group, "Command Rate", "T", (val.Value & 0x400) != 0 ? 2.0 : 1.0);
                }
            }

            uint? r04 = _low.ReadSmn(0x50204);
            uint? r08 = _low.ReadSmn(0x50208);
            if (r04.HasValue)
            {
                AddTiming(sink, group, "Tcas", r04.Value & 0x3F);
                AddTiming(sink, group, "Tras", (r04.Value >> 8) & 0x7F);
                AddTiming(sink, group, "Trcd", (r04.Value >> 16) & 0x3F);
            }
            if (r08.HasValue)
            {
                AddTiming(sink, group, "Trc", r08.Value & 0xFF);
                AddTiming(sink, group, "Trp", (r08.Value >> 16) & 0x3F);
            }

            // DDR5 keeps the active tRFC value in one of four bank copies; the unused
            // copies read 0 or 0x00C00138.
            foreach (uint reg in new uint[] { 0x50260, 0x50264, 0x50268, 0x5026C })
            {
                uint? t = _low.ReadSmn(reg);
                if (!t.HasValue) continue;
                if (t.Value == 0 || t.Value == 0x00C0_0138) continue;
                uint lowBits = t.Value & 0xFFFF;
                if (lowBits >= 100 && lowBits <= 4000)
                {
                    sink.Add(group, "Trfc", "T", lowBits);
                    break;
                }
            }
        }
        catch
        {
            // never throw out of Read
        }
    }

    private static void AddTiming(Sink sink, string group, string label, uint v)
    {
        if (v >= 1 && v <= 500) sink.Add(group, label, "T", v);
    }
}
