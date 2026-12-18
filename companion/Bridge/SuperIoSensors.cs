// Super I/O sensor readers for ITE IT87xx, Fintek F718xx and Winbond W836xx chips
// through the signed PawnIO LpcIO module. Nuvoton NCT677x/679x is handled by NuvotonSensors.
namespace HardwareMonitor.Bridge;

public sealed class SuperIoSensors
{
    private readonly NuvotonSensors _nuvoton;
    private readonly IteSensors _ite;
    private readonly FintekSensors _fintek;
    private readonly WinbondSensors _winbond;

    private SuperIoSensors(NuvotonSensors nuvoton, IteSensors ite, FintekSensors fintek, WinbondSensors winbond)
    {
        _nuvoton = nuvoton;
        _ite = ite;
        _fintek = fintek;
        _winbond = winbond;
    }

    public static SuperIoSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasLpc) return null;
            var nuvoton = NuvotonSensors.Create(low);
            if (nuvoton != null) return new SuperIoSensors(nuvoton, null, null, null);
            var ite = IteSensors.Create(low);
            if (ite != null) return new SuperIoSensors(null, ite, null, null);
            var fintek = FintekSensors.Create(low);
            if (fintek != null) return new SuperIoSensors(null, null, fintek, null);
            var winbond = WinbondSensors.Create(low);
            if (winbond != null) return new SuperIoSensors(null, null, null, winbond);
        }
        catch
        {
            // ignore probe failures
        }
        return null;
    }

    public void Read(Sink sink, double packageTemp, double socVoltage)
    {
        try
        {
            if (_nuvoton != null) _nuvoton.Read(sink, packageTemp, socVoltage);
            else if (_ite != null) _ite.Read(sink);
            else if (_fintek != null) _fintek.Read(sink);
            else if (_winbond != null) _winbond.Read(sink);
        }
        catch
        {
            // never throw out of Read
        }
    }
}

public abstract class SuperIoBase
{
    protected readonly LowLevel Low;
    protected readonly int Base;
    protected readonly string Group;

    protected SuperIoBase(LowLevel low, int hwmBase, string group)
    {
        Low = low;
        Base = hwmBase;
        Group = group;
    }

    protected bool PioOut(int port, int value)
    {
        return Low.LpcCall("ioctl_pio_outb", new long[] { port, value }, 0) != null;
    }

    protected int? PioIn(int port)
    {
        long[] o = Low.LpcCall("ioctl_pio_inb", new long[] { port }, 1);
        if (o == null) return null;
        return (int)((o.Length > 0 ? o[0] : 0) & 0xFF);
    }

    protected int HwmRead(int reg)
    {
        if (!PioOut(Base + 5, reg)) return -1;
        return PioIn(Base + 6) ?? -1;
    }

    protected bool HwmWrite(int reg, int value)
    {
        return PioOut(Base + 5, reg) && PioOut(Base + 6, value);
    }

    protected int ReadBanked(int bank, int reg)
    {
        if (!PioOut(Base + 5, 0x4E)) return -1;
        if (!PioOut(Base + 6, bank)) return -1;
        if (!PioOut(Base + 5, reg)) return -1;
        return PioIn(Base + 6) ?? -1;
    }

    protected static string BoardName()
    {
        string b = MiscSensorsHelpers.BoardFullName();
        return b.Length == 0 ? "Board" : b;
    }
}

// ── ITE IT87xx ───────────────────────────────────────────────────────────────

public sealed class IteSensors : SuperIoBase
{
    private static readonly byte[] VoltageRegs = { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2F, 0x2C, 0x2D, 0x2E };
    private static readonly byte[] FanRegs = { 0x0D, 0x0E, 0x0F, 0x80, 0x82, 0x4C };
    private static readonly byte[] FanExtRegs = { 0x18, 0x19, 0x1A, 0x81, 0x83, 0x4D };
    private static readonly byte[] FanAltRegs = { 0x0D, 0x0E, 0x0F, 0x80, 0x82, 0x93 };
    private static readonly byte[] FanAltExtRegs = { 0x18, 0x19, 0x1A, 0x81, 0x83, 0x94 };
    private static readonly byte[] PwmExtRegs = { 0x63, 0x6B, 0x73, 0x7B, 0xA3, 0xAB };

    private readonly int _chipId;
    private readonly byte _revision;
    private readonly string _chipName;
    private readonly int _voltages;
    private readonly int _temps;
    private readonly int _fans;
    private readonly int _controls;
    private readonly double _gain;
    private readonly bool _hasExtReg;
    private readonly bool _hasAlt6;
    private readonly bool _has16Bit;
    private readonly bool _requiresBank;
    private readonly bool _banked;
    private readonly byte[] _pwmRegs;

    private IteSensors(LowLevel low, int hwmBase, int chipId, byte revision, string chipName,
        int voltages, int temps, int fans, int controls, double gain, bool hasExtReg, bool hasAlt6,
        bool has16Bit, bool requiresBank, bool banked, byte[] pwmRegs)
        : base(low, hwmBase, $"{BoardName()} (ITE {chipName})")
    {
        _chipId = chipId;
        _revision = revision;
        _chipName = chipName;
        _voltages = voltages;
        _temps = temps;
        _fans = fans;
        _controls = controls;
        _gain = gain;
        _hasExtReg = hasExtReg;
        _hasAlt6 = hasAlt6;
        _has16Bit = has16Bit;
        _requiresBank = requiresBank;
        _banked = banked;
        _pwmRegs = pwmRegs;
    }

    private static string ChipName(int id)
    {
        return id switch
        {
            0x8613 => "IT8613E", 0x8620 => "IT8620E", 0x8625 => "IT8625E", 0x8628 => "IT8628E",
            0x8631 => "IT8631E", 0x8638 => "IT8638E", 0x8655 => "IT8655E", 0x8665 => "IT8665E",
            0x8686 => "IT8686E", 0x8688 => "IT8688E", 0x8689 => "IT8689E", 0x8696 => "IT8696E",
            0x8705 => "IT8705F", 0x8712 => "IT8712F", 0x8716 => "IT8716F", 0x8718 => "IT8718F",
            0x8720 => "IT8720F", 0x8721 => "IT8721F", 0x8726 => "IT8726F", 0x8728 => "IT8728F",
            0x8771 => "IT8771E", 0x8772 => "IT8772E", 0x8790 => "IT8790E", 0x8733 => "IT8792E",
            0x8695 => "IT87952E",
            _ => null,
        };
    }

    public static IteSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasLpc) return null;
            for (long slot = 0; slot < 2; slot++)
            {
                int idx = slot == 0 ? 0x2E : 0x4E;
                if (low.LpcCall("ioctl_select_slot", new long[] { slot }, 0) == null) continue;
                // ITE legacy configuration entry: 87 01 55 55 on 0x2E, 87 01 55 AA on 0x4E.
                if (!PioOutStatic(low, idx, 0x87) || !PioOutStatic(low, idx, 0x01) ||
                    !PioOutStatic(low, idx, 0x55) || !PioOutStatic(low, idx, slot == 0 ? 0x55 : 0xAA)) continue;
                int hi = SuperInb(low, 0x20);
                int lo = SuperInb(low, 0x21);
                int id = (hi << 8) | lo;
                string name = ChipName(id);
                if (name == null)
                {
                    PioOutStatic(low, idx, 0x02);
                    PioOutStatic(low, idx + 1, 0x02);
                    PioOutStatic(low, idx, 0xAA);
                    continue;
                }
                byte rev = (byte)SuperInb(low, 0x22);
                if (low.LpcCall("ioctl_find_bars", Array.Empty<long>(), 0) == null)
                {
                    PioOutStatic(low, idx, 0x02);
                    PioOutStatic(low, idx + 1, 0x02);
                    continue;
                }
                SuperOutb(low, 0x07, 0x04);
                int baseAddr = SuperInw(low, 0x60);
                PioOutStatic(low, idx, 0x02);
                PioOutStatic(low, idx + 1, 0x02);
                if (baseAddr < 0x100 || baseAddr > 0xFFF8 || (baseAddr & 0x7) != 0) continue;
                // Verify the ITE vendor ID (0x90 or 0x7F) and the configuration bit.
                PioOutStatic(low, baseAddr + 5, 0x58);
                long[] vidv = low.LpcCall("ioctl_pio_inb", new long[] { baseAddr + 6 }, 1);
                int vid = vidv != null ? (int)(vidv[0] & 0xFF) : 0;
                if (vid != 0x90 && vid != 0x7F) continue;
                PioOutStatic(low, baseAddr + 5, 0x00);
                long[] cfgv = low.LpcCall("ioctl_pio_inb", new long[] { baseAddr + 6 }, 1);
                int cfg = cfgv != null ? (int)(cfgv[0] & 0xFF) : 0;
                if ((cfg & 0x10) == 0 && id != 0x8655 && id != 0x8665) continue;

                int v, t, f, c;
                switch (id)
                {
                    case 0x8613: v = 10; t = 4; f = 5; c = 4; break;
                    case 0x8625: v = 7; t = 3; f = 6; c = 6; break;
                    case 0x8628: v = 10; t = 6; f = 6; c = 6; break;
                    case 0x8631: v = 9; t = 2; f = 2; c = 2; break;
                    case 0x8638: v = 9; t = 2; f = 2; c = 2; break;
                    case 0x8665: v = 9; t = 6; f = 6; c = 6; break;
                    case 0x8686: v = 10; t = 7; f = 6; c = 5; break;
                    case 0x8688: v = 11; t = 6; f = 6; c = 5; break;
                    case 0x8689: v = 10; t = 6; f = 6; c = 6; break;
                    case 0x8696: v = 10; t = 6; f = 6; c = 6; break;
                    case 0x8695: v = 9; t = 3; f = 3; c = 3; break;
                    case 0x8733: v = 9; t = 3; f = 3; c = 3; break;
                    case 0x8655: v = 9; t = 6; f = 3; c = 3; break;
                    case 0x8620: v = 9; t = 3; f = 5; c = 5; break;
                    default: v = 9; t = 3; f = 5; c = 3; break;
                }
                double gain = id switch
                {
                    0x8613 or 0x8620 or 0x8628 or 0x8631 or 0x8638 or 0x8721 or 0x8728 or 0x8771 or 0x8772 or 0x8686 or 0x8688 or 0x8689 or 0x8696 => 0.012,
                    0x8625 or 0x8733 or 0x8695 => 0.011,
                    0x8655 or 0x8665 => 0.0109,
                    _ => 0.016,
                };
                bool hasExt = id is 0x8721 or 0x8728 or 0x8665 or 0x8686 or 0x8688 or 0x8689 or 0x8695 or 0x8628 or 0x8625 or 0x8620 or 0x8613 or 0x8733 or 0x8655 or 0x8631 or 0x8638 or 0x8696 or 0x8772;
                bool alt6 = id is 0x8665 or 0x8625;
                bool has16 = (id != 0x8705 || rev >= 3) && (id != 0x8712 || rev >= 8);
                bool requiresBank = id is 0x8665 or 0x8655;
                bool banked = id == 0x8689;
                byte[] pwm = id switch
                {
                    0x8665 or 0x8625 => new byte[] { 0x15, 0x16, 0x17, 0x1E, 0x1F, 0x92 },
                    0x8733 => new byte[] { 0x15, 0x16, 0x17 },
                    _ => new byte[] { 0x15, 0x16, 0x17, 0x7F, 0xA7, 0xAF },
                };
                return new IteSensors(low, baseAddr, id, rev, name, v, t, f, c, gain, hasExt, alt6, has16, requiresBank, banked, pwm);
            }
        }
        catch
        {
            // ignore probe failures
        }
        return null;
    }

    private static bool PioOutStatic(LowLevel low, int port, int value)
    {
        return low.LpcCall("ioctl_pio_outb", new long[] { port, value }, 0) != null;
    }

    private static int SuperInb(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inb", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFF) : 0xFF;
    }

    private static int SuperInw(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inw", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFFFF) : 0xFFFF;
    }

    private static void SuperOutb(LowLevel low, int reg, int value)
    {
        low.LpcCall("ioctl_superio_outb", new long[] { reg, value }, 0);
    }

    private void SelectBank0()
    {
        if (!_requiresBank && !_banked) return;
        int v = HwmRead(0x06);
        if (v < 0) return;
        HwmWrite(0x06, v & 0x9F);
    }

    public void Read(Sink sink)
    {
        try
        {
            SelectBank0();
            for (int i = 0; i < _voltages && i < VoltageRegs.Length; i++)
            {
                int raw = HwmRead(VoltageRegs[i]);
                if (raw <= 0) continue;
                sink.Add(Group, FormattableString.Invariant($"VIN{i}"), "V", raw * _gain);
            }

            for (int i = 0; i < _temps; i++)
            {
                int raw = HwmRead(0x29 + i);
                if (raw <= 0 || raw >= 0x7F) continue;
                sink.Add(Group, FormattableString.Invariant($"Temperature #{i + 1}"), "\u00B0C", raw);
            }

            int modes = _has16Bit ? HwmRead(0x0C) : 0;
            for (int i = 0; i < _fans && i < FanRegs.Length; i++)
            {
                double rpm = 0.0;
                if (_has16Bit)
                {
                    if (i == 3 && (modes & (1 << 4)) == 0) continue;
                    if (i == 4 && (modes & (1 << 5)) == 0) continue;
                    if (i == 5)
                    {
                        int altModes = _hasAlt6 ? HwmRead(0x0B) : modes;
                        if ((altModes & (1 << (_hasAlt6 ? 3 : 2))) == 0) continue;
                    }
                    int lo = HwmRead((_hasAlt6 ? FanAltRegs : FanRegs)[i]);
                    int hi = HwmRead((_hasAlt6 ? FanAltExtRegs : FanExtRegs)[i]);
                    if (lo < 0 || hi < 0) continue;
                    int value = lo | (hi << 8);
                    if (value > 0x3F) rpm = value < 0xFFFF ? 1.35e6 / (value * 2.0) : 0.0;
                }
                else
                {
                    int value = HwmRead(FanRegs[i]);
                    if (value < 0) continue;
                    int divisor = 2;
                    if (i < 2)
                    {
                        int divs = HwmRead(0x0B);
                        if (divs >= 0) divisor = 1 << ((divs >> (3 * i)) & 0x7);
                    }
                    if (value > 0) rpm = value < 0xFF ? 1.35e6 / (value * (double)divisor) : 0.0;
                }
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1}"), "RPM", rpm);
            }

            for (int i = 0; i < _controls && i < _pwmRegs.Length; i++)
            {
                int value = HwmRead(_pwmRegs[i]);
                if (value < 0) continue;
                if ((value & 0x80) != 0) continue;
                double pct;
                if (_hasExtReg && i < PwmExtRegs.Length)
                {
                    int ext = HwmRead(PwmExtRegs[i]);
                    if (ext < 0) continue;
                    pct = ext * 100.0 / 255.0;
                }
                else
                {
                    pct = (value & 0x7F) * 100.0 / 127.0;
                }
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1} PWM"), "%", pct);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}

// ── Fintek F718xx ────────────────────────────────────────────────────────────

public sealed class FintekSensors : SuperIoBase
{
    private static readonly byte[] FanRegs = { 0xA0, 0xB0, 0xC0, 0xD0 };
    private static readonly byte[] PwmRegs = { 0xA3, 0xB3, 0xC3, 0xD3 };

    private readonly int _chipId;
    private readonly string _chipName;
    private readonly int _voltages;
    private readonly int _temps;
    private readonly int _fans;
    private readonly int _controls;

    private FintekSensors(LowLevel low, int hwmBase, int chipId, string chipName, int voltages, int temps, int fans, int controls)
        : base(low, hwmBase, $"{BoardName()} (Fintek {chipName})")
    {
        _chipId = chipId;
        _chipName = chipName;
        _voltages = voltages;
        _temps = temps;
        _fans = fans;
        _controls = controls;
    }

    private static string ChipName(int id, int rev)
    {
        return (id, rev) switch
        {
            (0x05, 0x07) => "F71858",
            (0x05, 0x41) => "F71882",
            (0x06, 0x01) => "F71862",
            (0x07, 0x23) => "F71889F",
            (0x08, 0x14) => "F71869",
            (0x09, 0x01) => "F71808E",
            (0x09, 0x09) => "F71889ED",
            (0x10, 0x05) => "F71889AD",
            (0x10, 0x07) => "F71869A",
            (0x11, 0x06) => "F71878AD",
            (0x11, 0x18) => "F71811",
            _ => null,
        };
    }

    public static FintekSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasLpc) return null;
            for (long slot = 0; slot < 2; slot++)
            {
                int idx = slot == 0 ? 0x2E : 0x4E;
                if (low.LpcCall("ioctl_select_slot", new long[] { slot }, 0) == null) continue;
                PioOutStatic(low, idx, 0x87);
                PioOutStatic(low, idx, 0x87);
                int id = SuperInb(low, 0x20);
                int rev = SuperInb(low, 0x21);
                string name = ChipName(id, rev);
                if (name == null || SuperInw(low, 0x23) != 0x1934)
                {
                    PioOutStatic(low, idx, 0xAA);
                    continue;
                }
                if (low.LpcCall("ioctl_find_bars", Array.Empty<long>(), 0) == null)
                {
                    PioOutStatic(low, idx, 0xAA);
                    continue;
                }
                SuperOutb(low, 0x07, id == 0x05 && rev == 0x07 ? 0x02 : 0x04);
                int baseAddr = SuperInw(low, 0x60);
                PioOutStatic(low, idx, 0xAA);
                if (baseAddr < 0x100 || baseAddr > 0xFFF8 || (baseAddr & 0x7) != 0) continue;
                int v = id == 0x05 && rev == 0x07 ? 3 : 9;
                int t = id == 0x09 && rev == 0x01 ? 2 : 3;
                int f = id == 0x05 && rev == 0x41 || id == 0x05 && rev == 0x07 ? 4 : 3;
                int c = id is 0x11 && rev == 0x06 || id == 0x10 && rev == 0x05 || id == 0x09 && rev == 0x09 ? 3
                    : id == 0x05 && rev == 0x41 ? 4 : 0;
                return new FintekSensors(low, baseAddr, (id << 8) | rev, name, v, t, f, c);
            }
        }
        catch
        {
            // ignore probe failures
        }
        return null;
    }

    private static bool PioOutStatic(LowLevel low, int port, int value)
    {
        return low.LpcCall("ioctl_pio_outb", new long[] { port, value }, 0) != null;
    }

    private static int SuperInb(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inb", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFF) : 0xFF;
    }

    private static int SuperInw(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inw", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFFFF) : 0xFFFF;
    }

    private static void SuperOutb(LowLevel low, int reg, int value)
    {
        low.LpcCall("ioctl_superio_outb", new long[] { reg, value }, 0);
    }

    public void Read(Sink sink)
    {
        try
        {
            for (int i = 0; i < _voltages; i++)
            {
                if (_chipId == 0x0901 && i == 6) continue;
                int raw = HwmRead(0x20 + i);
                if (raw <= 0) continue;
                sink.Add(Group, FormattableString.Invariant($"VIN{i}"), "V", raw * 0.008);
            }

            bool isF71858 = _chipId == 0x0507;
            for (int i = 0; i < _temps; i++)
            {
                double temp;
                if (isF71858)
                {
                    int tableMode = HwmRead(0x69) & 0x3;
                    int high = HwmRead(0x70 + 2 * i);
                    int low = HwmRead(0x70 + 2 * i + 1);
                    if (high < 0 || low < 0 || high == 0xBB || high == 0xCC) continue;
                    int bits = 0;
                    if (tableMode == 2) bits = (high & 0x80) << 8;
                    else if (tableMode == 3) bits = (low & 0x01) << 15;
                    bits |= high << 7;
                    bits |= (low & 0xE0) >> 1;
                    temp = (short)(bits & 0xFFF0) / 128.0;
                }
                else
                {
                    int raw = HwmRead(0x70 + 2 * (i + 1));
                    if (raw <= 0 || raw >= 0x7F) continue;
                    temp = raw;
                }
                if (temp > 0.0 && temp < 125.0) sink.Add(Group, FormattableString.Invariant($"Temperature #{i + 1}"), "\u00B0C", temp);
            }

            for (int i = 0; i < _fans && i < FanRegs.Length; i++)
            {
                int hi = HwmRead(FanRegs[i]);
                int lo = HwmRead(FanRegs[i] + 1);
                if (hi < 0 || lo < 0) continue;
                int value = (hi << 8) | lo;
                double rpm = value > 0 && value < 0x0FFF ? 1.5e6 / value : 0.0;
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1}"), "RPM", rpm);
            }

            for (int i = 0; i < _controls && i < PwmRegs.Length; i++)
            {
                int raw = HwmRead(PwmRegs[i]);
                if (raw < 0) continue;
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1} PWM"), "%", raw * 100.0 / 255.0);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}

// ── Winbond W836xx ───────────────────────────────────────────────────────────

public sealed class WinbondSensors : SuperIoBase
{
    private static readonly byte[] FanBitRegs = { 0x47, 0x4B, 0x4C, 0x59, 0x5D };
    private static readonly int[] FanDivBit0 = { 36, 38, 30, 8, 10 };
    private static readonly int[] FanDivBit1 = { 37, 39, 31, 9, 11 };
    private static readonly int[] FanDivBit2 = { 5, 6, 7, 23, 15 };
    private static readonly byte[] FanTachoBank = { 0, 0, 0, 0, 5 };
    private static readonly byte[] FanTachoReg = { 0x28, 0x29, 0x2A, 0x3F, 0x53 };
    private static readonly byte[] TempBank = { 1, 2, 0 };
    private static readonly byte[] TempReg = { 0x50, 0x50, 0x27 };

    private readonly int _chipId;
    private readonly byte _revision;
    private readonly string _chipName;
    private readonly byte[] _voltRegs;
    private readonly byte[] _voltBanks;
    private readonly double _voltGain;
    private readonly int _fans;
    private readonly byte[] _pwmRegs;
    private readonly bool _peci0;
    private readonly bool _peci1;

    private WinbondSensors(LowLevel low, int hwmBase, int chipId, byte revision, string chipName,
        byte[] voltRegs, byte[] voltBanks, double voltGain, int fans, byte[] pwmRegs, bool peci0, bool peci1)
        : base(low, hwmBase, $"{BoardName()} (Winbond {chipName})")
    {
        _chipId = chipId;
        _revision = revision;
        _chipName = chipName;
        _voltRegs = voltRegs;
        _voltBanks = voltBanks;
        _voltGain = voltGain;
        _fans = fans;
        _pwmRegs = pwmRegs;
        _peci0 = peci0;
        _peci1 = peci1;
    }

    private static string ChipName(int id, int rev)
    {
        return id switch
        {
            0x52 when rev is 0x17 or 0x3A or 0x41 => "W83627HF",
            0x82 when (rev & 0xF0) == 0x80 => "W83627THF",
            0x85 when rev == 0x41 => "W83687THF",
            0x88 when (rev & 0xF0) is 0x50 or 0x60 => "W83627EHF",
            0xA0 when (rev & 0xF0) == 0x20 => "W83627DHG",
            0xA5 when (rev & 0xF0) == 0x10 => "W83667HG",
            0xB0 when (rev & 0xF0) == 0x70 => "W83627DHGP",
            0xB3 when (rev & 0xF0) == 0x50 => "W83667HGB",
            _ => null,
        };
    }

    public static WinbondSensors Create(LowLevel low)
    {
        try
        {
            if (low == null || !low.HasLpc) return null;
            for (long slot = 0; slot < 2; slot++)
            {
                int idx = slot == 0 ? 0x2E : 0x4E;
                if (low.LpcCall("ioctl_select_slot", new long[] { slot }, 0) == null) continue;
                PioOutStatic(low, idx, 0x87);
                PioOutStatic(low, idx, 0x87);
                int id = SuperInb(low, 0x20);
                int rev = SuperInb(low, 0x21);
                string name = ChipName(id, rev);
                if (name == null)
                {
                    PioOutStatic(low, idx, 0xAA);
                    continue;
                }
                if (low.LpcCall("ioctl_find_bars", Array.Empty<long>(), 0) == null)
                {
                    PioOutStatic(low, idx, 0xAA);
                    continue;
                }
                SuperOutb(low, 0x07, 0x0B);
                int baseAddr = SuperInw(low, 0x60);
                PioOutStatic(low, idx, 0xAA);
                if (baseAddr < 0x100 || baseAddr > 0xFFF8 || (baseAddr & 0x7) != 0) continue;

                byte[] vregs, vbanks;
                double gain;
                int fans;
                byte[] pwm;
                bool peci0 = false, peci1 = false;
                switch (id)
                {
                    case 0x88: // W83627EHF
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x50, 0x51, 0x52 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 0, 0, 5, 5, 5 };
                        gain = 0.008; fans = 5; pwm = new byte[] { 0x01, 0x03, 0x11 };
                        break;
                    case 0xA0: // W83627DHG
                    case 0xB0: // W83627DHGP
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x50, 0x51 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 0, 0, 5, 5 };
                        gain = 0.008; fans = 5; pwm = new byte[] { 0x01, 0x03, 0x11 };
                        peci0 = true; peci1 = true;
                        break;
                    case 0xA5: // W83667HG
                    case 0xB3: // W83667HGB
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
                        gain = 0.016; fans = 5; pwm = new byte[] { 0x01, 0x03, 0x11 };
                        peci0 = true; peci1 = true;
                        break;
                    case 0x52: // W83627HF
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
                        gain = 0.016; fans = 3; pwm = new byte[] { 0x5A, 0x5B };
                        break;
                    case 0x82: // W83627THF
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
                        gain = 0.016; fans = 3; pwm = new byte[] { 0x01, 0x03, 0x11 };
                        break;
                    default: // W83687THF
                        vregs = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
                        vbanks = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
                        gain = 0.016; fans = 3; pwm = Array.Empty<byte>();
                        break;
                }
                return new WinbondSensors(low, baseAddr, (id << 8) | rev, (byte)rev, name, vregs, vbanks, gain, fans, pwm, peci0, peci1);
            }
        }
        catch
        {
            // ignore probe failures
        }
        return null;
    }

    private static bool PioOutStatic(LowLevel low, int port, int value)
    {
        return low.LpcCall("ioctl_pio_outb", new long[] { port, value }, 0) != null;
    }

    private static int SuperInb(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inb", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFF) : 0xFF;
    }

    private static int SuperInw(LowLevel low, int reg)
    {
        long[] o = low.LpcCall("ioctl_superio_inw", new long[] { reg }, 1);
        return o != null ? (int)(o[0] & 0xFFFF) : 0xFFFF;
    }

    private static void SuperOutb(LowLevel low, int reg, int value)
    {
        low.LpcCall("ioctl_superio_outb", new long[] { reg, value }, 0);
    }

    private bool IsWinbondVendor()
    {
        int hi = ReadBanked(0x80, 0x4F);
        int lo = ReadBanked(0, 0x4F);
        return hi >= 0 && lo >= 0 && ((hi << 8) | lo) == 0x5CA3;
    }

    public void Read(Sink sink)
    {
        try
        {
            if (!IsWinbondVendor()) return;
            int id = _chipId >> 8;
            bool vrm9 = false;
            if (id is 0x52 or 0x82 or 0x85)
            {
                int vrm = ReadBanked(0, 0x18);
                vrm9 = (vrm & 0x01) != 0;
            }
            int vbatControl = ReadBanked(0, 0x5D);
            for (int i = 0; i < _voltRegs.Length; i++)
            {
                if (_voltRegs[i] == 0x51)
                {
                    if ((vbatControl & 0x01) == 0) continue;
                }
                int raw = ReadBanked(_voltBanks[i], _voltRegs[i]);
                if (raw <= 0) continue;
                double v;
                if (i == 0 && id is 0x52 or 0x82 or 0x85)
                    v = vrm9 ? 0.00488 * raw + 0.69 : 0.016 * raw;
                else
                    v = _voltGain * raw;
                sink.Add(Group, FormattableString.Invariant($"VIN{i}"), "V", v);
            }

            int sel = ReadBanked(0, 0x49);
            for (int i = 0; i < 3; i++)
            {
                if (i == 0 && _peci0)
                {
                    if (id is 0xA5 or 0xB3)
                    {
                        if ((sel & 0x04) != 0) continue;
                    }
                    else if ((sel & 0x07) != 0) continue;
                }
                if (i == 1 && _peci1)
                {
                    if (id is 0xA5 or 0xB3)
                    {
                        if ((sel & 0x40) != 0) continue;
                    }
                    else if ((sel & 0x70) != 0) continue;
                }
                int hi = ReadBanked(TempBank[i], TempReg[i]);
                if (hi < 0) continue;
                int value = (sbyte)(byte)hi << 1;
                if (TempBank[i] > 0)
                {
                    int lo = ReadBanked(TempBank[i], TempReg[i] + 1);
                    if (lo >= 0) value |= (lo >> 7) & 1;
                }
                double temp = value / 2.0;
                if (temp >= -55.0 && temp <= 125.0) sink.Add(Group, FormattableString.Invariant($"Temperature #{i + 1}"), "\u00B0C", temp);
            }

            ulong bits = 0;
            foreach (byte r in FanBitRegs)
            {
                int b = ReadBanked(0, r);
                bits = (bits << 8) | (uint)(b < 0 ? 0 : b);
            }
            for (int i = 0; i < _fans; i++)
            {
                int count = ReadBanked(FanTachoBank[i], FanTachoReg[i]);
                if (count < 0) continue;
                int divBits = (int)((((bits >> FanDivBit2[i]) & 1) << 2) | (((bits >> FanDivBit1[i]) & 1) << 1) | ((bits >> FanDivBit0[i]) & 1));
                int divisor = 1 << divBits;
                double rpm = count > 0 && count < 0xFF ? 1.35e6 / (count * (double)divisor) : 0.0;
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1}"), "RPM", rpm);
            }

            for (int i = 0; i < _pwmRegs.Length; i++)
            {
                int raw = ReadBanked(0, _pwmRegs[i]);
                if (raw < 0) continue;
                sink.Add(Group, FormattableString.Invariant($"Fan #{i + 1} PWM"), "%", raw * 100.0 / 255.0);
            }
        }
        catch
        {
            // never throw out of Read
        }
    }
}
