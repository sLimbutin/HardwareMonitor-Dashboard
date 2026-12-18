// Intel PCH temperature through the signed PawnIO IntelPCHThermal module.
namespace HardwareMonitor.Bridge;

public sealed class PchThermalSensors
{
    private readonly LowLevel _low;

    private PchThermalSensors(LowLevel low)
    {
        _low = low;
    }

    public static PchThermalSensors Create(LowLevel low)
    {
        return low != null && low.HasPchThermal ? new PchThermalSensors(low) : null;
    }

    public void Read(Sink sink)
    {
        try
        {
            var r = _low.ReadPchThermal();
            if (!r.HasValue) return;
            uint raw = r.Value.Raw;
            uint route = r.Value.Route;
            double temp;
            if (route == 1)
            {
                // PCI thermal BAR0: 0.5 C steps with a -50 C offset.
                temp = (raw & 0x1FF) * 0.5 - 50.0;
            }
            else if (route == 2)
            {
                // Fixed PWRM window: bit 9 is valid, bits 8:0 are signed whole C.
                if ((raw & (1u << 9)) == 0) return;
                int v = (int)(raw & 0x1FF);
                if ((v & 0x100) != 0) v -= 0x200;
                temp = v;
            }
            else
            {
                return;
            }
            if (temp >= 1.0 && temp <= 125.0)
            {
                sink.Add("PCH", "PCH Temperature", "\u00B0C", temp);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}
