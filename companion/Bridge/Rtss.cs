// Port of rtss.rs (windows-bridge/RtssReader.cs): reads FPS data that RivaTuner Statistics Server
// publishes in its shared memory.
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public sealed class RtssSample
{
    public bool RtssRunning;
    public bool Active;
    public string App = "";
    public double Fps;
    public double FrameTimeMs;
    public double Low1Fps;
    public List<string> Apps = new();

    public RtssSample Clone() => new()
    {
        RtssRunning = RtssRunning,
        Active = Active,
        App = App,
        Fps = Fps,
        FrameTimeMs = FrameTimeMs,
        Low1Fps = Low1Fps,
        Apps = new List<string>(Apps),
    };
}

public sealed class RtssMonitor
{
    private const uint FILE_MAP_READ = 0x0004;
    private const int RTSS_SIGNATURE = 0x52545353; // 'RTSS'
    private const int HDR_APP_ENTRY_SIZE = 8;
    private const int HDR_APP_ARR_OFFSET = 12;
    private const int HDR_APP_ARR_SIZE = 16;
    private const int APP_PID = 0;
    private const int APP_NAME = 4;
    private const int APP_NAME_LEN = 260;
    private const int APP_TIME0 = 268;
    private const int APP_TIME1 = 272;
    private const int APP_FRAMES = 276;
    private const int APP_FRAMETIME = 280;
    private const int MAX_HISTORY = 300;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr OpenFileMappingW(uint dwDesiredAccess, bool bInheritHandle, string lpName);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess, uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetTickCount();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly List<double> _history = new();
    private string _historyKey = "";
    private RtssSample _last = new();

    public RtssSample Current() => _last.Clone();

    public RtssSample Read()
    {
        RtssSample s;
        try
        {
            s = ReadNamed("RTSSSharedMemoryV2");
        }
        catch
        {
            s = new RtssSample();
        }
        _last = s.Clone();
        return s;
    }

    private void Reset()
    {
        _history.Clear();
        _historyKey = "";
    }

    private RtssSample ReadNamed(string mappingName)
    {
        var s = new RtssSample();
        IntPtr h = OpenFileMappingW(FILE_MAP_READ, false, mappingName);
        if (h == IntPtr.Zero)
        {
            Reset();
            return s;
        }
        IntPtr view = MapViewOfFile(h, FILE_MAP_READ, 0, 0, UIntPtr.Zero);
        if (view == IntPtr.Zero)
        {
            CloseHandle(h);
            Reset();
            return s;
        }
        RtssSample result;
        unsafe
        {
            result = ScanView(s, (byte*)view);
        }
        UnmapViewOfFile(view);
        CloseHandle(h);
        return result;
    }

    private static unsafe int ReadI32(byte* view, int offset) => *(int*)(view + offset);

    private static unsafe string ReadName(byte* view, int offset)
    {
        byte[] buf = new byte[APP_NAME_LEN];
        Marshal.Copy((IntPtr)(view + offset), buf, 0, APP_NAME_LEN);
        int len = 0;
        while (len < buf.Length && buf[len] != 0) len++;
        if (len == 0) return "";
        try
        {
            return StrictUtf8.GetString(buf, 0, len);
        }
        catch
        {
            // Fall back to a byte-to-char mapping like the ANSI code page for non-UTF-8 names.
            var sb = new StringBuilder(len);
            for (int i = 0; i < len; i++) sb.Append((char)buf[i]);
            return sb.ToString();
        }
    }

    private static string ShortName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        string trimmed = name.TrimEnd('\\', '/');
        string file = FileNamePart(trimmed);
        return !string.IsNullOrEmpty(file) ? file : name;
    }

    private static string FileNamePart(string path)
    {
        int idx = path.LastIndexOfAny(new[] { '\\', '/' });
        return idx >= 0 ? path[(idx + 1)..] : path;
    }

    private unsafe RtssSample ScanView(RtssSample s, byte* view)
    {
        s.RtssRunning = true;
        if (ReadI32(view, 0) != RTSS_SIGNATURE) return s.Clone();

        int entrySize = ReadI32(view, HDR_APP_ENTRY_SIZE);
        int arrOffset = ReadI32(view, HDR_APP_ARR_OFFSET);
        int arrCount = ReadI32(view, HDR_APP_ARR_SIZE);
        if (entrySize < APP_FRAMETIME + 4 || arrOffset < 32 || arrCount <= 0 || arrCount > 4096) return s.Clone();
        if ((long)arrOffset + (long)arrCount * (long)entrySize > 64L * 1024 * 1024) return s.Clone();

        uint fgPid = 0;
        IntPtr fg = GetForegroundWindow();
        if (fg != IntPtr.Zero) GetWindowThreadProcessId(fg, out fgPid);

        int now = unchecked((int)GetTickCount());
        int pickPid = 0;
        int pickT1 = 0;
        double pickFps = 0.0;
        double pickFt = 0.0;
        string pickName = "";
        int fgHitPid = 0;
        double fgHitFps = 0.0;
        double fgHitFt = 0.0;
        string fgHitName = "";
        var runningApps = new List<string>();

        for (int i = 0; i < arrCount; i++)
        {
            int b = arrOffset + i * entrySize;
            int pid = ReadI32(view, b + APP_PID);
            if (pid == 0) continue;
            int t0 = ReadI32(view, b + APP_TIME0);
            int t1 = ReadI32(view, b + APP_TIME1);
            int frames = ReadI32(view, b + APP_FRAMES);
            int ftUs = ReadI32(view, b + APP_FRAMETIME);
            if (t0 == 0 || frames <= 0 || t1 == t0) continue;
            int age = unchecked(now - t1);
            if (age < 0 || age > 2000) continue;
            double fps = 1000.0 * frames / (t1 - t0);
            if (fps <= 0.0 || fps > 2000.0) continue;
            double ftMs = ftUs > 0 ? ftUs / 1000.0 : 1000.0 / fps;
            if (ftMs <= 0.0 || ftMs > 10000.0) continue;
            string name = ReadName(view, b + APP_NAME);
            string shortN = ShortName(name);
            if (!string.IsNullOrEmpty(shortN) && !runningApps.Contains(shortN)) runningApps.Add(shortN);
            if (fgPid != 0 && (uint)pid == fgPid)
            {
                if (fgHitPid == 0 || fps > fgHitFps)
                {
                    fgHitPid = pid;
                    fgHitFps = fps;
                    fgHitFt = ftMs;
                    fgHitName = name;
                }
            }
            if (pickPid == 0 || unchecked(t1 - pickT1) > 0 || (t1 == pickT1 && fps > pickFps))
            {
                pickPid = pid;
                pickT1 = t1;
                pickFps = fps;
                pickFt = ftMs;
                pickName = name;
            }
        }

        int usePid = 0;
        double useFps = 0.0;
        double useFt = 0.0;
        string useName = "";
        if (fgHitPid != 0)
        {
            usePid = fgHitPid;
            useFps = fgHitFps;
            useFt = fgHitFt;
            useName = fgHitName;
        }
        else if (pickPid != 0)
        {
            usePid = pickPid;
            useFps = pickFps;
            useFt = pickFt;
            useName = pickName;
        }
        s.Apps = runningApps;
        if (usePid == 0) return s.Clone();

        string key = usePid + "|" + useName;
        if (key != _historyKey)
        {
            _history.Clear();
            _historyKey = key;
        }
        _history.Add(useFt);
        if (_history.Count > MAX_HISTORY) _history.RemoveAt(0);

        s.Active = true;
        s.App = ShortName(useName);
        s.Fps = useFps;
        s.FrameTimeMs = useFt;
        s.Low1Fps = Low1();
        return s.Clone();
    }

    private double Low1()
    {
        int n = _history.Count;
        if (n == 0) return 0.0;
        var copy = new List<double>(_history);
        copy.Sort((a, b) => a.CompareTo(b));
        int worst = Math.Max(n / 100, 1);
        double sum = 0.0;
        for (int i = n - worst; i < n; i++) sum += copy[i];
        double avg = sum / worst;
        return avg > 0.0 ? 1000.0 / avg : 0.0;
    }
}
