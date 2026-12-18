// Port of bridge/pawnio.rs: signed PawnIO driver client and low-level hardware helpers.
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public static class PawnIo
{
    internal const uint GENERIC_READ = 0x8000_0000;
    internal const uint GENERIC_WRITE = 0x4000_0000;
    internal const uint FILE_SHARE_READ = 1;
    internal const uint FILE_SHARE_WRITE = 2;
    internal const uint OPEN_EXISTING = 3;
    internal const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    internal const uint DEVICE_TYPE = 41394u << 16;
    internal const uint IOCTL_LOAD_BINARY = DEVICE_TYPE | (0x821u << 2);
    internal const uint IOCTL_EXECUTE_FN = DEVICE_TYPE | (0x841u << 2);
    internal const int FN_NAME_LENGTH = 32;
    internal static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, uint nInBufferSize,
        byte[] lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr OpenMutexW(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, string lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReleaseMutex(IntPtr hMutex);

    [DllImport("kernel32.dll")]
    internal static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern UIntPtr SetThreadAffinityMask(IntPtr hThread, UIntPtr dwThreadAffinityMask);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    internal static extern int RegGetValueW(UIntPtr hkey, string lpSubkey, string lpValue, uint dwFlags, out uint pdwType,
        byte[] pvData, ref uint pcbData);

    internal static readonly UIntPtr HKLM = unchecked((UIntPtr)0xFFFF_FFFF_8000_0002UL);

    /// Reads one registry string value under HKLM with RegGetValueW.
    public static string RegString(string subkey, string value)
    {
        uint flags = 0x0002 | 0x0100; // RRF_RT_REG_SZ | KEY_WOW64_64KEY
        uint size = 0;
        uint type;
        int rc = RegGetValueW(HKLM, subkey, value, flags, out type, null, ref size);
        if (rc != 0 || size == 0) return null;
        int cap = (int)(size / 2) + 2;
        byte[] buf = new byte[cap * 2];
        uint size2 = (uint)buf.Length;
        rc = RegGetValueW(HKLM, subkey, value, flags, out type, buf, ref size2);
        if (rc != 0) return null;
        int chars = (int)(size2 / 2);
        if (chars > cap) chars = cap;
        string s = Encoding.Unicode.GetString(buf, 0, chars * 2);
        int end = s.IndexOf('\0');
        if (end >= 0) s = s.Substring(0, end);
        return s;
    }

    public static string PawnIoVersion()
    {
        string v = RegString("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PawnIO", "DisplayVersion");
        if (v == null) return null;
        string t = v.Trim();
        return t.Length == 0 ? null : t;
    }

    public static bool PawnIoUsable()
    {
        string v = PawnIoVersion();
        if (v == null) return false;
        var nums = new List<uint>();
        foreach (string part in v.Split(new[] { '.', '-', '_', ' ', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var digits = new StringBuilder();
            foreach (char c in part)
            {
                if (c >= '0' && c <= '9') digits.Append(c);
                else break;
            }
            if (digits.Length > 0 && uint.TryParse(digits.ToString(), out uint n))
            {
                nums.Add(n);
                if (nums.Count >= 4) break;
            }
        }
        if (nums.Count == 0) return false;
        uint major = nums[0];
        uint minor = nums.Count > 1 ? nums[1] : 0;
        uint build = nums.Count > 2 ? nums[2] : 0;
        uint rev = nums.Count > 3 ? nums[3] : 0;
        if (major != 2) return major > 2;
        if (minor != 0) return minor > 0;
        if (build != 0) return build > 0;
        return rev > 0;
    }
}

/// Client for the installed, signed PawnIO driver.
public sealed class PawnIoDevice : IDisposable
{
    private IntPtr _handle;

    private PawnIoDevice(IntPtr handle)
    {
        _handle = handle;
    }

    public static string DescribeOpenError(uint err)
    {
        return err switch
        {
            5 => "PawnIO access denied (run as administrator)",
            2 or 3 => "PawnIO driver not found",
            _ => $"PawnIO device error {err}",
        };
    }

    public static PawnIoDevice Load(string modulePath, out string error)
    {
        error = "";
        IntPtr h = PawnIo.CreateFileW("\\\\?\\GLOBALROOT\\Device\\PawnIO",
            PawnIo.GENERIC_READ | PawnIo.GENERIC_WRITE,
            PawnIo.FILE_SHARE_READ | PawnIo.FILE_SHARE_WRITE,
            IntPtr.Zero, PawnIo.OPEN_EXISTING, PawnIo.FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
        if (h == PawnIo.INVALID_HANDLE_VALUE || h == IntPtr.Zero)
        {
            error = DescribeOpenError((uint)Marshal.GetLastWin32Error());
            return null;
        }
        byte[] blob;
        try
        {
            blob = File.ReadAllBytes(modulePath);
        }
        catch
        {
            PawnIo.CloseHandle(h);
            error = "missing module " + Path.GetFileName(modulePath);
            return null;
        }
        bool ok = PawnIo.DeviceIoControl(h, PawnIo.IOCTL_LOAD_BINARY, blob, (uint)blob.Length, null, 0, out _, IntPtr.Zero);
        if (!ok)
        {
            uint err = (uint)Marshal.GetLastWin32Error();
            PawnIo.CloseHandle(h);
            error = $"load {Path.GetFileName(modulePath)} failed ({err})";
            return null;
        }
        return new PawnIoDevice(h);
    }

    /// Calls one function of the loaded signed module. Output is returned in 64-bit cells.
    public long[] Execute(string name, long[] input, int outCells)
    {
        if (_handle == IntPtr.Zero || _handle == PawnIo.INVALID_HANDLE_VALUE) return null;
        int inLen = PawnIo.FN_NAME_LENGTH + (input?.Length ?? 0) * 8;
        byte[] inBuf = new byte[Math.Max(inLen, 1)];
        byte[] nb = Encoding.UTF8.GetBytes(name ?? "");
        int n = Math.Min(nb.Length, PawnIo.FN_NAME_LENGTH - 1);
        Array.Copy(nb, 0, inBuf, 0, n);
        if (input != null)
        {
            for (int i = 0; i < input.Length; i++)
            {
                byte[] b = BitConverter.GetBytes(input[i]);
                int off = PawnIo.FN_NAME_LENGTH + i * 8;
                if (off + 8 <= inBuf.Length) Array.Copy(b, 0, inBuf, off, 8);
            }
        }
        int outLen = outCells * 8;
        byte[] outBuf = new byte[Math.Max(outLen, 1)];
        bool ok = PawnIo.DeviceIoControl(_handle, PawnIo.IOCTL_EXECUTE_FN, inBuf, (uint)inLen,
            outLen > 0 ? outBuf : null, (uint)outLen, out uint ret, IntPtr.Zero);
        if (!ok) return null;
        if ((int)ret != outLen) return null;
        long[] output = new long[outCells];
        for (int i = 0; i < outCells; i++)
        {
            output[i] = BitConverter.ToInt64(outBuf, i * 8);
        }
        return output;
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero && _handle != PawnIo.INVALID_HANDLE_VALUE)
        {
            PawnIo.CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }
}

// Named mutexes that PawnIO modules ask callers to hold around shared buses.

internal sealed class HwMutex
{
    private const uint SYNCHRONIZE = 0x0010_0000;
    private const uint MUTEX_MODIFY_STATE = 0x0001;

    public readonly string Name;
    private readonly object _gate = new();
    private IntPtr _handle;
    private bool _opened;

    public HwMutex(string name)
    {
        Name = name;
    }

    public IntPtr Handle()
    {
        lock (_gate)
        {
            if (_opened) return _handle;
            IntPtr h = PawnIo.OpenMutexW(SYNCHRONIZE | MUTEX_MODIFY_STATE, false, Name);
            _handle = (h == IntPtr.Zero || h == PawnIo.INVALID_HANDLE_VALUE) ? IntPtr.Zero : h;
            _opened = true;
            return _handle;
        }
    }

    public bool Wait(uint ms)
    {
        IntPtr h = Handle();
        if (h == IntPtr.Zero) return true;
        uint r = PawnIo.WaitForSingleObject(h, ms);
        return r == 0 || r == 0x80;
    }

    public void Release()
    {
        IntPtr h = Handle();
        if (h != IntPtr.Zero) PawnIo.ReleaseMutex(h);
    }
}

/// Low-level hardware access through AMDFamily17 (SMN/MSR), RyzenSMU (power table),
/// LpcIO (Super I/O) and SmbusPIIX4 (DDR5 SPD hub temperatures).
public sealed class LowLevel : IDisposable
{
    private static readonly HwMutex PciMutex = new("Global\\Access_PCI");
    private static readonly HwMutex IsaMutex = new("Global\\Access_ISABUS.HTP.Method");
    private static readonly HwMutex SmbusMutex = new("Global\\Access_SMBUS.HTP.Method");

    private PawnIoDevice _amd;
    private PawnIoDevice _smu;
    private PawnIoDevice _lpc;
    private PawnIoDevice _smbus;
    private readonly bool _available;
    private readonly string _status;

    private static string FindModuleDir()
    {
        string exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return null;
        string dir = Path.GetDirectoryName(exe);
        if (string.IsNullOrEmpty(dir)) return null;
        string[] candidates =
        {
            Path.Combine(dir, "pawnio", "modules"),
            Path.Combine(dir, "pawnio"),
            dir,
        };
        foreach (string d in candidates)
        {
            if (File.Exists(Path.Combine(d, "AMDFamily17.bin"))
                || File.Exists(Path.Combine(d, "LpcIO.bin"))
                || File.Exists(Path.Combine(d, "SmbusPIIX4.bin")))
            {
                return d;
            }
        }
        return null;
    }

    private static void AppendNote(StringBuilder notes, string s)
    {
        if (string.IsNullOrEmpty(s)) return;
        if (notes.Length == 0)
        {
            notes.Append(s);
            return;
        }
        foreach (string part in notes.ToString().Split("; "))
        {
            if (part == s) return;
        }
        notes.Append("; ").Append(s);
    }

    private static PawnIoDevice LoadModule(string dir, string file, StringBuilder notes)
    {
        string path = Path.Combine(dir, file);
        if (!File.Exists(path))
        {
            AppendNote(notes, "missing module " + file);
            return null;
        }
        PawnIoDevice d = PawnIoDevice.Load(path, out string err);
        if (d == null)
        {
            AppendNote(notes, err);
            return null;
        }
        return d;
    }

    public LowLevel()
    {
        var notes = new StringBuilder();
        string dir = FindModuleDir();
        if (dir == null)
        {
            _available = false;
            _status = "PawnIO modules missing";
            return;
        }
        _amd = LoadModule(dir, "AMDFamily17.bin", notes);
        _smu = LoadModule(dir, "RyzenSMU.bin", notes);
        _lpc = LoadModule(dir, "LpcIO.bin", notes);
        _smbus = LoadModule(dir, "SmbusPIIX4.bin", notes);
        int count = (_amd != null ? 1 : 0) + (_smu != null ? 1 : 0) + (_lpc != null ? 1 : 0) + (_smbus != null ? 1 : 0);
        if (count == 0)
        {
            _status = notes.Length == 0 ? "PawnIO low-level unavailable" : notes.ToString();
        }
        else if (count == 4)
        {
            _status = "PawnIO low-level ready";
        }
        else if (notes.Length == 0)
        {
            _status = "PawnIO low-level partial";
        }
        else
        {
            _status = $"PawnIO low-level partial ({notes})";
        }
        _available = count > 0;
    }

    public bool Available => _available;
    public bool HasAmd => _amd != null;
    public bool HasSmu => _smu != null;
    public bool HasLpc => _lpc != null;
    public bool HasSmbus => _smbus != null;
    public string Status() => _status;

    private T WithMutex<T>(HwMutex m, Func<T> f) where T : class
    {
        if (!m.Wait(3000)) return null;
        try
        {
            return f();
        }
        finally
        {
            m.Release();
        }
    }

    public uint? ReadSmn(uint address)
    {
        if (_amd == null) return null;
        long[] r = WithMutex(PciMutex, () =>
        {
            long[] o = _amd.Execute("ioctl_read_smn", new long[] { address }, 1);
            return o;
        });
        if (r == null || r.Length < 1) return null;
        return unchecked((uint)r[0]);
    }

    public ulong? ReadMsr(uint cpu, uint msr)
    {
        if (_amd == null) return null;
        UIntPtr prev = UIntPtr.Zero;
        bool pinned = false;
        if (cpu < 64)
        {
            UIntPtr mask = new(1UL << (int)cpu);
            prev = PawnIo.SetThreadAffinityMask(PawnIo.GetCurrentThread(), mask);
            pinned = prev != UIntPtr.Zero;
        }
        try
        {
            long[] o = _amd.Execute("ioctl_read_msr", new long[] { msr }, 1);
            if (o == null || o.Length < 1) return null;
            return unchecked((ulong)o[0]);
        }
        finally
        {
            if (pinned) PawnIo.SetThreadAffinityMask(PawnIo.GetCurrentThread(), prev);
        }
    }

    public (uint, uint)? ResolvePmTable()
    {
        if (_smu == null) return null;
        long[] o = WithMutex(PciMutex, () => _smu.Execute("ioctl_resolve_pm_table", Array.Empty<long>(), 2));
        if (o == null || o.Length < 2) return null;
        uint version = unchecked((uint)o[0]);
        uint tableBase = unchecked((uint)o[1]);
        if (version == 0) return null;
        return (version, tableBase);
    }

    /// Asks the SMU to refresh its power table and reads the first 4096 bytes as floats.
    public float[] RefreshPmTable(int cells)
    {
        if (_smu == null || cells <= 0 || cells > 512) return null;
        return WithMutex(PciMutex, () =>
        {
            if (_smu.Execute("ioctl_update_pm_table", Array.Empty<long>(), 0) == null) return null;
            long[] o = _smu.Execute("ioctl_read_pm_table", Array.Empty<long>(), cells);
            if (o == null) return null;
            float[] output = new float[o.Length * 2];
            for (int i = 0; i < o.Length; i++)
            {
                byte[] b = BitConverter.GetBytes(o[i]);
                output[i * 2] = BitConverter.ToSingle(b, 0);
                output[i * 2 + 1] = BitConverter.ToSingle(b, 4);
            }
            return output;
        });
    }

    public long[] LpcCall(string name, long[] input, int outCells)
    {
        if (_lpc == null) return null;
        return WithMutex(IsaMutex, () => _lpc.Execute(name, input ?? Array.Empty<long>(), outCells));
    }

    public long[] SmbusCall(string name, long[] input, int outCells)
    {
        if (_smbus == null) return null;
        return WithMutex(SmbusMutex, () => _smbus.Execute(name, input ?? Array.Empty<long>(), outCells));
    }

    public (uint, uint)? SmbusIdentity()
    {
        long[] o = SmbusCall("ioctl_identity", Array.Empty<long>(), 3);
        if (o == null || o.Length < 3 || o[0] == 0) return null;
        return (unchecked((uint)o[1]), unchecked((uint)o[2]));
    }

    public ushort? SmbusReadWord(byte address, byte command)
    {
        long[] o = SmbusCall("ioctl_smbus_xfer", new long[] { address, 1, command, 3 }, 5);
        if (o == null || o.Length < 1) return null;
        return (ushort)(o[0] & 0xFFFF);
    }

    public byte? SmbusReadByte(byte address, byte command)
    {
        long[] o = SmbusCall("ioctl_smbus_xfer", new long[] { address, 1, command, 2 }, 5);
        if (o == null || o.Length < 1) return null;
        return (byte)(o[0] & 0xFF);
    }

    public bool SmbusWriteByte(byte address, byte command, byte value)
    {
        long[] o = SmbusCall("ioctl_smbus_xfer", new long[] { address, 0, command, 2, value }, 0);
        return o != null;
    }

    public void Dispose()
    {
        _amd?.Dispose();
        _smu?.Dispose();
        _lpc?.Dispose();
        _smbus?.Dispose();
    }
}
