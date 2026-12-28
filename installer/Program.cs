using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HardwareMonitorCompanionSetup
{
    internal static class Program
    {
        public const string AppName = "Hardware Monitor Companion";
        public const string ExeName = "HardwareMonitorCompanion.exe";
        public const string TaskName = "HardwareMonitorCompanion";
        public const string OldTaskName = "HardwareMonitorBridge";
        public const string Version = "2.0.1-beta";
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HardwareMonitorCompanion";

        [STAThread]
        private static void Main(string[] args)
        {
            bool uninstall = false;
            bool rollback = false;
            bool silent = false;
            string dir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "-uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
                else if (string.Equals(a, "/rollback", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "-rollback", StringComparison.OrdinalIgnoreCase)) rollback = true;
                else if (string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "/silent", StringComparison.OrdinalIgnoreCase)) silent = true;
                else if (a.StartsWith("/dir:", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(5).Trim('"');
            }
            if (dir == null || dir.Length == 0)
            {
                dir = (uninstall || rollback) ? Setup.InstalledDir() : null;
            }
            if (dir == null || dir.Length == 0)
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hardware Monitor Companion");
            }

            if (silent)
            {
                try
                {
                    if (rollback) Setup.Rollback(dir);
                    else if (uninstall) Setup.Uninstall(dir);
                    else Setup.Install(dir, false, false, false, true);
                    Environment.Exit(0);
                }
                catch
                {
                    Environment.Exit(1);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(uninstall && !rollback, rollback, dir));
        }
    }

    internal static class Setup
    {
        public static string LastWarning = "";

        public static string PawnIoVersion()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                {
                    string v = k == null ? null : k.GetValue("DisplayVersion") as string;
                    if (!string.IsNullOrEmpty(v)) return v;
                }
                using (RegistryKey k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"))
                {
                    return k == null ? null : k.GetValue("DisplayVersion") as string;
                }
            }
            catch { return null; }
        }

        public static bool HasPawnIo()
        {
            string v = PawnIoVersion();
            if (string.IsNullOrEmpty(v)) return false;
            Version ver;
            return Version.TryParse(v, out ver) && ver >= new Version(2, 0, 0, 0);
        }

        private static void InstallPawnIo(string dir)
        {
            string setup = Path.Combine(dir, "PawnIO_setup.exe");
            if (!File.Exists(setup)) { LastWarning = "PawnIO setup file is missing."; return; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(setup, "-install -silent");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) { LastWarning = "PawnIO setup did not start."; return; }
                    if (!p.WaitForExit(180000)) { LastWarning = "PawnIO setup took too long."; return; }
                    if (p.ExitCode != 0 && p.ExitCode != 3010) LastWarning = "PawnIO setup ended with code " + p.ExitCode + ".";
                }
            }
            catch (Exception ex)
            {
                LastWarning = "PawnIO setup failed: " + ex.Message;
            }
        }

        public static string InstalledDir()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Program.UninstallKey))
                {
                    if (k == null) return null;
                    return k.GetValue("InstallLocation") as string;
                }
            }
            catch { return null; }
        }

        public static bool SameVersion(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a.Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static string InstalledVersionAt(string dir)
        {
            try
            {
                string exe = Path.Combine(dir ?? "", Program.ExeName);
                if (File.Exists(exe))
                {
                    string pv = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                    if (!string.IsNullOrEmpty(pv))
                    {
                        int i = 0;
                        while (i < pv.Length && (char.IsDigit(pv[i]) || pv[i] == '.')) i++;
                        string num = pv.Substring(0, i).TrimEnd('.');
                        if (num.Length > 0) return num;
                        return pv.Trim();
                    }
                }
            }
            catch { }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Program.UninstallKey))
                {
                    string v = k == null ? null : k.GetValue("DisplayVersion") as string;
                    if (!string.IsNullOrEmpty(v)) return v.Trim();
                }
            }
            catch { }
            return "";
        }

        public static string BackupRoot()
        {
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(Path.Combine(pd, "HardwareMonitorCompanion"), "Backup");
        }

        public static string RollbackShortcutPath()
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
            return Path.Combine(programs, "Restore Hardware Monitor previous version.lnk");
        }

        public static bool HasBackup()
        {
            return File.Exists(Path.Combine(Path.Combine(BackupRoot(), "app"), Program.ExeName));
        }

        public static string BackupVersion()
        {
            try
            {
                string info = Path.Combine(BackupRoot(), "info.txt");
                if (!File.Exists(info)) return "";
                foreach (string line in File.ReadAllLines(info))
                {
                    if (line.StartsWith("Version=", StringComparison.Ordinal)) return line.Substring(8).Trim();
                }
            }
            catch { }
            return "";
        }

        private static string RoamingDataDir()
        {
            string d = Environment.GetEnvironmentVariable("APPDATA");
            if (string.IsNullOrEmpty(d)) d = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(d, "HardwareMonitorEmulator");
        }

        private static string LocalDataDir()
        {
            string d = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(d)) d = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(d, "HardwareMonitorBridge");
        }

        private static void CopyDirectory(string source, string target, string skipFile = null)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source))
            {
                string name = Path.GetFileName(file);
                if (skipFile != null && string.Equals(name, skipFile, StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(file, Path.Combine(target, name), true);
            }
            foreach (string sub in Directory.GetDirectories(source))
            {
                CopyDirectory(sub, Path.Combine(target, Path.GetFileName(sub)), skipFile);
            }
        }

        private static void BackupCurrent(string dir, string oldVersion)
        {
            string root = BackupRoot();
            string temp = root + ".tmp";
            try
            {
                if (Directory.Exists(temp)) Directory.Delete(temp, true);
                Directory.CreateDirectory(temp);
                string version = string.IsNullOrEmpty(oldVersion) ? "previous version" : oldVersion;
                string roaming = RoamingDataDir();
                string local = LocalDataDir();
                bool hasRoaming = Directory.Exists(roaming);
                bool hasLocal = Directory.Exists(local);
                CopyDirectory(dir, Path.Combine(temp, "app"));
                if (hasRoaming) CopyDirectory(roaming, Path.Combine(temp, "data-roaming"));
                if (hasLocal) CopyDirectory(local, Path.Combine(temp, "data-local"));
                string info = "Version=" + version + "\r\n" +
                              "SourceDir=" + dir + "\r\n" +
                              "Created=" + DateTime.Now.ToString("o") + "\r\n" +
                              "HasRoaming=" + (hasRoaming ? "1" : "0") + "\r\n" +
                              "HasLocal=" + (hasLocal ? "1" : "0") + "\r\n";
                File.WriteAllText(Path.Combine(temp, "info.txt"), info);
                TryDelete(RollbackShortcutPath());
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.Move(temp, root);
            }
            catch (Exception ex)
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
                throw new InvalidOperationException("Could not save the backup of the old version. Installation stopped. " + ex.Message);
            }
        }

        private static void ReplaceDataDir(string backupDir, string targetDir)
        {
            if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
            if (Directory.Exists(backupDir)) CopyDirectory(backupDir, targetDir);
        }

        public static void Rollback(string dir)
        {
            LastWarning = "";
            if (!HasBackup()) throw new InvalidOperationException("No previous version backup was found.");
            string oldVersion = BackupVersion();
            KillApp();
            Directory.CreateDirectory(dir);
            ClearDir(dir);
            string running = Path.Combine(dir, "uninstall.exe");
            string parked = Path.Combine(dir, "uninstall.runner.exe");
            try { if (File.Exists(parked)) File.Delete(parked); } catch { }
            bool moved = false;
            try
            {
                if (File.Exists(running)) { File.Move(running, parked); moved = true; }
            }
            catch { }
            string appBackup = Path.Combine(BackupRoot(), "app");
            CopyDirectory(appBackup, dir, "uninstall.exe");
            try
            {
                string oldUninstaller = Path.Combine(appBackup, "uninstall.exe");
                if (File.Exists(oldUninstaller)) File.Copy(oldUninstaller, running, true);
            }
            catch { }
            if (moved)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 2 >nul & del /f /q \"" + parked + "\"");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                catch { }
            }
            ReplaceDataDir(Path.Combine(BackupRoot(), "data-roaming"), RoamingDataDir());
            ReplaceDataDir(Path.Combine(BackupRoot(), "data-local"), LocalDataDir());
            string version = string.IsNullOrEmpty(oldVersion) ? "previous version" : oldVersion;
            WriteUninstallKey(dir, version);
            TryDelete(RollbackShortcutPath());
            try { if (Directory.Exists(BackupRoot())) Directory.Delete(BackupRoot(), true); }
            catch { }
        }

        public static void Install(string dir, bool desktop, bool autostart, bool start, bool pawnio)
        {
            LastWarning = "";
            KillApp();
            string oldVersion = InstalledVersionAt(dir);
            bool oldExists = File.Exists(Path.Combine(dir, Program.ExeName));
            if (oldExists && !SameVersion(oldVersion, Program.Version))
            {
                BackupCurrent(dir, oldVersion);
            }
            // The old sensor app uses the same port (8765). Stop it and remove its logon task.
            DeleteTask(Program.OldTaskName);
            Directory.CreateDirectory(dir);
            ClearDir(dir);
            ExtractPayload(dir);
            string exe = Path.Combine(dir, Program.ExeName);
            if (!File.Exists(exe)) throw new FileNotFoundException("The app file was not found after unpacking.", exe);
            if (pawnio && !HasPawnIo()) InstallPawnIo(dir);

            string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Program.AppName + ".lnk");
            CreateShortcut(startMenu, exe, dir);
            if (desktop)
            {
                string pub = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                CreateShortcut(Path.Combine(pub, Program.AppName + ".lnk"), exe, dir);
            }
            if (autostart) CreateTask(exe);
            WriteUninstallKey(dir, Program.Version);
            try { File.Copy(Application.ExecutablePath, Path.Combine(dir, "uninstall.exe"), true); }
            catch { }
            if (HasBackup() && !SameVersion(BackupVersion(), Program.Version))
            {
                CreateRollbackShortcut(dir, BackupVersion());
            }
            if (start)
            {
                try { Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true }); }
                catch { }
            }
        }

        public static void Uninstall(string dir)
        {
            KillApp();
            DeleteTask(Program.TaskName);
            string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Program.AppName + ".lnk");
            string pub = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), Program.AppName + ".lnk");
            TryDelete(startMenu);
            TryDelete(pub);
            TryDelete(RollbackShortcutPath());
            try { if (Directory.Exists(BackupRoot())) Directory.Delete(BackupRoot(), true); }
            catch { }
            try { Registry.LocalMachine.DeleteSubKeyTree(Program.UninstallKey, false); }
            catch { }
            if (!Directory.Exists(dir)) return;
            ClearDir(dir);
            try { File.Delete(Path.Combine(dir, "uninstall.exe")); }
            catch { }
            try { Directory.Delete(dir, true); }
            catch
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"" + dir + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                try { Process.Start(psi); }
                catch { }
            }
        }

        private static void ExtractPayload(string dir)
        {
            string temp = Path.Combine(Path.GetTempPath(), "hmsetup_" + Guid.NewGuid().ToString("N") + ".zip");
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (s == null) throw new InvalidOperationException("The installer payload is missing.");
                using (FileStream f = File.Create(temp)) s.CopyTo(f);
            }
            try { ZipFile.ExtractToDirectory(temp, dir); }
            finally { TryDelete(temp); }
        }

        private static void ClearDir(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (string f in Directory.GetFiles(dir))
            {
                if (string.Equals(Path.GetFileName(f), "uninstall.exe", StringComparison.OrdinalIgnoreCase)) continue;
                try { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); }
                catch { }
            }
            foreach (string d in Directory.GetDirectories(dir))
            {
                try { Directory.Delete(d, true); }
                catch { }
            }
        }

        private static void KillApp()
        {
            string[] names = { "HardwareMonitorCompanion", "HardwareMonitorBridge" };
            foreach (string name in names)
            {
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(); p.WaitForExit(3000); }
                    catch { }
                }
            }
        }

        private static void CreateShortcut(string lnkPath, string target, string workDir)
        {
            CreateShortcut(lnkPath, target, workDir, "", Program.AppName);
        }

        private static void CreateRollbackShortcut(string dir, string version)
        {
            string target = Path.Combine(dir, "uninstall.exe");
            string desc = "Restore Hardware Monitor Companion" + (string.IsNullOrEmpty(version) ? "" : " v" + version) + " and its settings";
            CreateShortcut(RollbackShortcutPath(), target, dir, "/rollback", desc);
        }

        private static void CreateShortcut(string lnkPath, string target, string workDir, string arguments, string description)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type st = shortcut.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { target });
            st.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { arguments ?? "" });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description ?? Program.AppName });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { target + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            if (Marshal.IsComObject(shortcut)) Marshal.ReleaseComObject(shortcut);
            if (Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }

        private static void WriteUninstallKey(string dir, string version)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Program.UninstallKey))
            {
                k.SetValue("DisplayName", Program.AppName);
                k.SetValue("DisplayVersion", version);
                k.SetValue("Publisher", "sLimbutin");
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", Path.Combine(dir, Program.ExeName));
                k.SetValue("UninstallString", "\"" + Path.Combine(dir, "uninstall.exe") + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", EstimateSize(dir), RegistryValueKind.DWord);
            }
        }

        private static int EstimateSize(string dir)
        {
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; }
                    catch { }
                }
            }
            catch { }
            return (int)Math.Max(1, total / 1024);
        }

        private static void CreateTask(string exe)
        {
            // /TR needs an escaped, quoted path so the task can start the exe when its folder has spaces.
            string args = "/Create /F /SC ONLOGON /TN " + Program.TaskName + " /TR \"\\\"" + exe + "\\\" --tray\" /RL HIGHEST";
            string output;
            if (RunTask(args, out output)) return;
            string msg = "The Start with Windows task could not be created" + (string.IsNullOrEmpty(output) ? "." : ": " + output);
            LastWarning = string.IsNullOrEmpty(LastWarning) ? msg : LastWarning + " " + msg;
        }

        private static void DeleteTask(string name)
        {
            string output;
            RunTask("/Delete /TN " + name + " /F", out output);
        }

        private static bool RunTask(string args, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", args);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) { output = "schtasks did not start"; return false; }
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    bool exited = p.WaitForExit(10000);
                    output = (stdout + " " + stderr).Trim();
                    return exited && p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }
    }

    internal sealed class SetupForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(245, 247, 251);
        private static readonly Color Ink = Color.FromArgb(15, 23, 42);
        private static readonly Color Muted = Color.FromArgb(71, 85, 105);
        private static readonly Color Accent = Color.FromArgb(37, 99, 235);
        private static readonly Color Bad = Color.FromArgb(220, 38, 38);
        private static readonly Color Good = Color.FromArgb(22, 163, 74);

        private readonly bool uninstallMode;
        private readonly bool rollbackMode;
        private readonly TextBox dirBox = new TextBox();
        private readonly CheckBox desktopCheck = new CheckBox();
        private readonly CheckBox autostartCheck = new CheckBox();
        private readonly CheckBox startCheck = new CheckBox();
        private readonly CheckBox pawnioCheck = new CheckBox();
        private readonly Button actionBtn = new Button();
        private readonly Button browseBtn = new Button();
        private readonly Label status = new Label();
        private readonly Label backupNote = new Label();
        private bool installed;

        public SetupForm(bool uninstall, bool rollback, string dir)
        {
            uninstallMode = uninstall;
            rollbackMode = rollback;
            dirBox.Text = dir;
            string backupVersion = Setup.BackupVersion();
            string backupLabel = string.IsNullOrEmpty(backupVersion) ? "the previous version" : "v" + backupVersion;
            string restoreText = string.IsNullOrEmpty(backupVersion) ? "Restore previous version" : "Restore v" + backupVersion;
            Text = uninstall ? "Remove Hardware Monitor Companion" : (rollback ? "Restore Hardware Monitor Companion" : "Hardware Monitor Companion Setup");
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Bg;
            ForeColor = Ink;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = uninstall ? new Size(560, 250) : (rollback ? new Size(560, 280) : new Size(560, 492));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label
            {
                Text = uninstall ? "Remove Hardware Monitor Companion" : (rollback ? "Restore Hardware Monitor Companion" : "Install Hardware Monitor Companion"),
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Ink,
                AutoSize = true,
                Location = new Point(24, 20)
            };
            Controls.Add(title);

            Label sub = new Label
            {
                ForeColor = Muted,
                AutoSize = false,
                Location = new Point(26, 56)
            };
            if (uninstall)
            {
                sub.Text = "This removes the app, its shortcuts and the start with Windows task from this PC. PawnIO stays installed. Layouts and settings are kept.";
                sub.Size = new Size(508, 44);
            }
            else if (rollback)
            {
                sub.Text = Setup.HasBackup()
                    ? "This returns Hardware Monitor Companion to " + backupLabel + ".\r\nIt restores the app, layout and settings saved before the upgrade.\r\nChanges made since the upgrade will be lost."
                    : "No previous version backup was found. Install a newer version first, then use the Restore shortcut.";
                sub.Size = new Size(508, 76);
            }
            else
            {
                sub.Text = "The companion app reads the PC sensors, edits the dashboard and serves the tablet on your local network. It stops the old sensor app so the companion can use port 8765.";
                sub.Size = new Size(508, 44);
            }
            Controls.Add(sub);

            if (uninstall)
            {
                actionBtn.Text = "Remove";
                actionBtn.Location = new Point(26, 180);
                actionBtn.Size = new Size(150, 40);
                actionBtn.BackColor = Bad;
                actionBtn.Click += delegate { DoUninstall(); };
                Controls.Add(actionBtn);

                Button cancel = new Button
                {
                    Text = "Cancel",
                    Location = new Point(188, 180),
                    Size = new Size(110, 40),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = Ink
                };
                cancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                cancel.Click += delegate { Close(); };
                Controls.Add(cancel);
            }
            else if (rollback)
            {
                Label backupLbl = new Label
                {
                    Text = "Backup folder: " + Setup.BackupRoot(),
                    ForeColor = Muted,
                    AutoSize = false,
                    Location = new Point(26, 140),
                    Size = new Size(508, 36)
                };
                Controls.Add(backupLbl);
                if (!Setup.HasBackup())
                {
                    status.ForeColor = Bad;
                    status.Location = new Point(26, 178);
                    status.Size = new Size(508, 24);
                    status.Text = "No backup is available.";
                    Controls.Add(status);
                }
                actionBtn.Text = restoreText;
                actionBtn.Location = new Point(26, 216);
                actionBtn.Size = new Size(230, 42);
                actionBtn.Click += delegate { DoRollback(); };
                if (!Setup.HasBackup()) actionBtn.Enabled = false;
                Controls.Add(actionBtn);

                Button cancel = new Button
                {
                    Text = "Cancel",
                    Location = new Point(268, 216),
                    Size = new Size(110, 42),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = Ink
                };
                cancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                cancel.Click += delegate { Close(); };
                Controls.Add(cancel);
            }
            else
            {
                Label dirLbl = new Label { Text = "Install folder", ForeColor = Muted, AutoSize = true, Location = new Point(26, 112) };
                Controls.Add(dirLbl);

                dirBox.Location = new Point(26, 134);
                dirBox.Size = new Size(420, 26);
                dirBox.Text = dir;
                Controls.Add(dirBox);

                browseBtn.Text = "Browse...";
                browseBtn.Location = new Point(454, 132);
                browseBtn.Size = new Size(80, 28);
                browseBtn.FlatStyle = FlatStyle.Flat;
                browseBtn.BackColor = Color.White;
                browseBtn.ForeColor = Ink;
                browseBtn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                browseBtn.Click += delegate
                {
                    using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                    {
                        dlg.Description = "Select the install folder";
                        dlg.SelectedPath = dirBox.Text;
                        if (dlg.ShowDialog(this) == DialogResult.OK) dirBox.Text = dlg.SelectedPath;
                    }
                };
                Controls.Add(browseBtn);

                desktopCheck.Text = "Create a desktop shortcut";
                desktopCheck.Location = new Point(26, 180);
                desktopCheck.AutoSize = true;
                desktopCheck.Checked = true;
                Controls.Add(desktopCheck);

                autostartCheck.Text = "Start with Windows (asks for administrator rights at sign-in)";
                autostartCheck.Location = new Point(26, 206);
                autostartCheck.AutoSize = true;
                autostartCheck.Checked = true;
                Controls.Add(autostartCheck);

                startCheck.Text = "Start the app after install";
                startCheck.Location = new Point(26, 232);
                startCheck.AutoSize = true;
                startCheck.Checked = true;
                Controls.Add(startCheck);

                if (Setup.HasPawnIo())
                {
                    pawnioCheck.Text = "PawnIO driver is already installed (" + Setup.PawnIoVersion() + ")";
                    pawnioCheck.Enabled = false;
                }
                else
                {
                    string pv = Setup.PawnIoVersion();
                    pawnioCheck.Text = string.IsNullOrEmpty(pv)
                        ? "Install PawnIO driver for more sensors"
                        : "Update PawnIO driver for more sensors (found " + pv + ")";
                }
                pawnioCheck.Location = new Point(26, 258);
                pawnioCheck.AutoSize = true;
                pawnioCheck.Checked = true;
                Controls.Add(pawnioCheck);

                backupNote.Location = new Point(26, 290);
                backupNote.Size = new Size(508, 40);
                backupNote.ForeColor = Muted;
                backupNote.AutoSize = false;
                Controls.Add(backupNote);
                dirBox.TextChanged += delegate { UpdateBackupNote(); };
                UpdateBackupNote();

                status.Location = new Point(26, 334);
                status.Size = new Size(508, 50);
                status.ForeColor = Muted;
                Controls.Add(status);

                actionBtn.Text = "Install";
                actionBtn.Location = new Point(26, 394);
                actionBtn.Size = new Size(160, 42);
                actionBtn.BackColor = Accent;
                actionBtn.Click += delegate
                {
                    if (installed) { Close(); return; }
                    DoInstall();
                };
                Controls.Add(actionBtn);

                Button cancel = new Button
                {
                    Text = "Cancel",
                    Location = new Point(198, 394),
                    Size = new Size(110, 42),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.White,
                    ForeColor = Ink
                };
                cancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
                cancel.Click += delegate { Close(); };
                Controls.Add(cancel);
            }

            actionBtn.FlatStyle = FlatStyle.Flat;
            actionBtn.FlatAppearance.BorderSize = 0;
            actionBtn.ForeColor = Color.White;
            actionBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            actionBtn.Cursor = Cursors.Hand;
        }

        private void DoInstall()
        {
            string dir = dirBox.Text.Trim();
            if (dir.Length == 0)
            {
                status.ForeColor = Bad;
                status.Text = "Select an install folder.";
                return;
            }
            SetBusy(true);
            try
            {
                Setup.Install(dir, desktopCheck.Checked, autostartCheck.Checked, startCheck.Checked, pawnioCheck.Checked);
                installed = true;
                status.ForeColor = Good;
                string done = string.IsNullOrEmpty(Setup.LastWarning)
                    ? "Installed. You can close this window."
                    : "Installed, but: " + Setup.LastWarning;
                string bv = Setup.BackupVersion();
                if (Setup.HasBackup() && !Setup.SameVersion(bv, Program.Version))
                {
                    done += " To return to " + (string.IsNullOrEmpty(bv) ? "the previous version" : "v" + bv) + ", open the Start Menu shortcut Restore Hardware Monitor previous version.";
                }
                status.Text = done;
                actionBtn.Text = "Close";
                actionBtn.BackColor = Accent;
                actionBtn.Enabled = true;
                browseBtn.Enabled = false;
                dirBox.Enabled = false;
                desktopCheck.Enabled = false;
                autostartCheck.Enabled = false;
                startCheck.Enabled = false;
                pawnioCheck.Enabled = false;
            }
            catch (Exception ex)
            {
                status.ForeColor = Bad;
                status.Text = "Install failed: " + ex.Message;
                SetBusy(false);
            }
        }

        private void UpdateBackupNote()
        {
            string target = dirBox.Text.Trim();
            string oldVersion = Setup.InstalledVersionAt(target);
            bool hasOld = File.Exists(Path.Combine(target, Program.ExeName));
            if (hasOld && !Setup.SameVersion(oldVersion, Program.Version))
            {
                string ov = string.IsNullOrEmpty(oldVersion) ? "the previous version" : "v" + oldVersion;
                backupNote.Text = "Upgrade from " + ov + " to v" + Program.Version + ": setup backs up the old version, layout and settings first. A Start Menu shortcut will let you restore " + ov + ".";
            }
            else if (hasOld && Setup.HasBackup() && !Setup.SameVersion(Setup.BackupVersion(), Program.Version))
            {
                string bv = Setup.BackupVersion();
                backupNote.Text = "Setup keeps the backup of " + (string.IsNullOrEmpty(bv) ? "the previous version" : "v" + bv) + ". Use the Start Menu shortcut Restore Hardware Monitor previous version to go back.";
            }
            else if (hasOld)
            {
                backupNote.Text = "Setup replaces the existing version in this folder.";
            }
            else
            {
                backupNote.Text = "Setup installs version " + Program.Version + ".";
            }
        }

        private void DoRollback()
        {
            SetBusy(true);
            try
            {
                string version = Setup.BackupVersion();
                string target = Setup.InstalledDir();
                if (string.IsNullOrEmpty(target)) target = dirBox.Text.Trim();
                Setup.Rollback(target);
                string label = string.IsNullOrEmpty(version) ? "the previous version" : "v" + version;
                MessageBox.Show(this, "Hardware Monitor Companion was restored to " + label + ".", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Restore failed: " + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetBusy(false);
            }
        }

        private void DoUninstall()
        {
            SetBusy(true);
            try
            {
                Setup.Uninstall(Setup.InstalledDir() ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Hardware Monitor Companion"));
                MessageBox.Show(this, "Hardware Monitor Companion was removed.", Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Remove failed: " + ex.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            actionBtn.Enabled = !busy;
            browseBtn.Enabled = !busy;
            dirBox.Enabled = !busy;
            desktopCheck.Enabled = !busy;
            autostartCheck.Enabled = !busy;
            startCheck.Enabled = !busy;
            pawnioCheck.Enabled = !busy && !Setup.HasPawnIo();
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            if (busy)
            {
                status.ForeColor = Muted;
                status.Text = uninstallMode ? "Removing..." : "Installing...";
            }
        }
    }
}
