using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CapsLockLite
{
    /// <summary>A readback of the one root task we manage. No passwords are kept or transported.</summary>
    internal sealed class StartupTaskSnapshot
    {
        public bool Exists;
        public string Error = "";
        public bool Enabled;
        public bool Hidden;
        public string Author = "";
        public string Description = "";
        public string PrincipalUser = "";
        public int LogonType = -1;
        public int RunLevel = -1;
        public int TriggerCount;
        public int TriggerType;
        public bool TriggerEnabled;
        public string TriggerUser = "";
        public string TriggerDelay = "";
        public int ActionCount;
        public int ActionType = -1;
        public string Executable = "";
        public string Arguments = "";
        public string SchemaVersion = "";
        public string Xml = "";
        public bool DisallowStartOnBatteries = true;
        public bool StopOnBattery = true;
        public string ExecutionTimeLimit = "PT72H";
    }

    internal sealed class StartupTaskSpec
    {
        public string TaskName = "CapsLockLite";
        public string Executable = "";
        public string Arguments = "";
        public string Author = "";
        public string UserSid = "";
    }

    internal interface IStartupTaskBackend
    {
        StartupTaskSnapshot Read(string taskName);
        bool Register(StartupTaskSpec spec, out string error);
        bool Restore(string taskName, string xml, string userId, out string error);
        bool Delete(string taskName, out string error);
    }

    /// <summary>Pure task rules, shared by the COM backend and the self-test fake.</summary>
    internal static class StartupTaskRules
    {
        public const string ProgramFileName = "CapsLockLite.exe";

        public static StartupTaskSpec CreateSpec(string taskName, string executable, bool minimized, string author, string sid)
        {
            StartupTaskSpec s = new StartupTaskSpec();
            s.TaskName = taskName; s.Executable = executable ?? ""; s.Arguments = minimized ? "--minimized" : "";
            s.Author = author ?? ""; s.UserSid = sid ?? ""; return s;
        }

        public static string Xml(string text) { return SecurityElement.Escape(text ?? ""); }

        /// <summary>Task Scheduler 1.2 is shown as Windows Vista / Server 2008. The
        /// principal is the current user SID with an interactive, non-elevated token.
        /// The logon trigger is the only one and is bound to the same account.</summary>
        public static string BuildXml(StartupTaskSpec s)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n");
            b.Append("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n");
            b.Append("  <RegistrationInfo><Author>").Append(Xml(s.Author)).Append("</Author><URI>\\").Append(Xml(s.TaskName)).Append("</URI></RegistrationInfo>\r\n");
            b.Append("  <Principals><Principal id=\"Author\"><UserId>").Append(Xml(s.UserSid)).Append("</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\r\n");
            b.Append("  <Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><IdleSettings><StopOnIdleEnd>true</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>\r\n");
            b.Append("  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>").Append(Xml(s.Author)).Append("</UserId></LogonTrigger></Triggers>\r\n");
            b.Append("  <Actions Context=\"Author\"><Exec><Command>").Append(Xml(s.Executable)).Append("</Command>");
            if (!string.IsNullOrEmpty(s.Arguments)) b.Append("<Arguments>").Append(Xml(s.Arguments)).Append("</Arguments>");
            b.Append("</Exec></Actions>\r\n</Task>");
            return b.ToString();
        }

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string p = path.Trim().Trim('"');
            try { return Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return p; }
        }

        public static bool SamePath(string a, string b)
        {
            string x = NormalizePath(a), y = NormalizePath(b);
            return x.Length > 0 && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        public static bool SameAccount(string stored, string fullName)
        {
            if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(fullName)) return false;
            if (string.Equals(stored, fullName, StringComparison.OrdinalIgnoreCase)) return true;
            int slash = fullName.LastIndexOf('\\');
            string shortName = slash >= 0 ? fullName.Substring(slash + 1) : fullName;
            return string.Equals(stored, shortName, StringComparison.OrdinalIgnoreCase);
        }

        public static string Args(StartupTaskSnapshot s) { return s == null || s.Arguments == null ? "" : s.Arguments.Trim(); }

        /// <summary>Only the root task with our name and a single CapsLockLite executable
        /// action is touched. A same-named task for another program is never overwritten.
        /// An action pointing at an older installation path is still ours and can be
        /// updated in place when this version is explicitly enabled.</summary>
        public static bool LooksLikeOurs(StartupTaskSnapshot s)
        {
            if (s == null || !s.Exists || s.ActionCount != 1 || s.ActionType != 0) return false;
            string p = NormalizePath(s.Executable);
            string args = Args(s);
            bool knownArgs = args.Length == 0 || string.Equals(args, "--minimized", StringComparison.Ordinal);
            return knownArgs && p.Length > 0 && string.Equals(Path.GetFileName(p), ProgramFileName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool Matches(StartupTaskSnapshot s, StartupTaskSpec spec)
        {
            return LooksLikeOurs(s) && s.Enabled && !s.Hidden && s.TriggerCount == 1 && s.TriggerType == 9
                && !s.DisallowStartOnBatteries && !s.StopOnBattery
                && string.Equals((s.ExecutionTimeLimit ?? "").Trim(), "PT0S", StringComparison.OrdinalIgnoreCase)
                && s.TriggerEnabled && SameAccount(s.TriggerUser, spec.Author) && string.IsNullOrEmpty((s.TriggerDelay ?? "").Trim())
                && string.Equals(s.PrincipalUser, spec.UserSid, StringComparison.OrdinalIgnoreCase)
                && s.LogonType == 3 && s.RunLevel == 0 && SameAccount(s.Author, spec.Author)
                && string.IsNullOrEmpty((s.Description ?? "").Trim()) && s.SchemaVersion == "1.2"
                && SamePath(s.Executable, spec.Executable) && Args(s) == spec.Arguments;
        }

        /// <summary>An already working task for this exact executable is a real,
        /// user-visible registration even when it was created outside the app.
        /// Arguments may differ; Apply normalizes them to the saved preference.</summary>
        public static bool IsLiveForThisExecutable(StartupTaskSnapshot s, string exe, string sid, string author)
        {
            if (s == null || !LooksLikeOurs(s) || !s.Enabled || !SamePath(s.Executable, exe)) return false;
            StartupTaskSpec probe = CreateSpec("", exe, Args(s) == "--minimized", author, sid);
            return Matches(s, probe);
        }
    }

    internal static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CapsLockLite";
        private const string StartupFile = "CapsLock Lite.cmd";
        private const string DefaultTaskName = "CapsLockLite";
        private static IStartupTaskBackend _backend = new ScheduledTaskComBackend();
        private static string _taskName = DefaultTaskName;
        private static string _exeOverride;
        private static bool _skipLegacyForTest;

        public static string LastMethod { get; private set; }
        public static string LastError { get; private set; }

        internal static void UseTestBackend(IStartupTaskBackend backend, string taskName, string executable)
        {
            _backend = backend; _taskName = taskName; _exeOverride = executable; _skipLegacyForTest = true;
            LastMethod = ""; LastError = "";
        }

        internal static void UseProductionBackend()
        {
            _backend = new ScheduledTaskComBackend(); _taskName = DefaultTaskName; _exeOverride = null; _skipLegacyForTest = false;
            LastMethod = ""; LastError = "";
        }

        private static string Executable { get { return string.IsNullOrEmpty(_exeOverride) ? Application.ExecutablePath : _exeOverride; } }
        private static string CurrentAuthor { get { return WindowsIdentity.GetCurrent().Name; } }
        private static string CurrentSid
        {
            get
            {
                try { using (WindowsIdentity who = WindowsIdentity.GetCurrent()) return who.User == null ? "" : who.User.Value; }
                catch { return ""; }
            }
        }

        /// <summary>Enable/update the scheduled task, validate it, then remove old Run-key/cmd registrations.</summary>
        public static bool Apply(bool enabled, bool startMinimized)
        {
            LastMethod = ""; LastError = "";
            return enabled ? Enable(startMinimized) : Disable();
        }

        private static bool Enable(bool startMinimized)
        {
            string exe = Executable;
            StartupTaskSpec spec = StartupTaskRules.CreateSpec(_taskName, exe, startMinimized, CurrentAuthor, CurrentSid);
            if (string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(spec.Author) || string.IsNullOrEmpty(spec.UserSid))
            { LastError = "无法确定当前程序或当前登录用户的计划任务身份。"; return false; }
            StartupTaskSnapshot before = _backend.Read(_taskName);
            if (!string.IsNullOrEmpty(before.Error)) { LastError = before.Error; return false; }
            if (before.Exists && !StartupTaskRules.LooksLikeOurs(before))
            { LastError = "已存在同名计划任务「" + _taskName + "」，但它不属于本程序；未覆盖或删除它。"; return false; }
            bool changed = !before.Exists || !StartupTaskRules.Matches(before, spec);
            if (changed)
            {
                string error;
                if (!_backend.Register(spec, out error))
                {
                    // The root task folder needs an elevated caller on this host.
                    // A visible UAC prompt for the same executable is the only
                    // fallback; never start a shell/script or silently elevate.
                    if (_skipLegacyForTest || !IsAccessDenied(error) || !TryElevatedRegister(spec, out error))
                    { LastError = "无法创建或更新计划任务：" + error; return false; }
                }
                StartupTaskSnapshot check = _backend.Read(_taskName);
                if (!string.IsNullOrEmpty(check.Error) || !StartupTaskRules.Matches(check, spec))
                {
                    LastError = "计划任务写入后回读校验失败" + (string.IsNullOrEmpty(check.Error) ? "。" : "：" + check.Error);
                    RollbackTask(before, spec);
                    return false;
                }
            }
            if (!_skipLegacyForTest)
            {
                string legacyError;
                if (!RemoveLegacy(out legacyError))
                {
                    LastError = "计划任务已就绪，但旧的开机启动项无法移除：" + legacyError;
                    RollbackTask(before, spec);
                    return false;
                }
            }
            LastMethod = "scheduled-task"; return true;
        }

        private static void RollbackTask(StartupTaskSnapshot before, StartupTaskSpec spec)
        {
            try
            {
                string ignored = "";
                bool restored = false;
                if (before != null && before.Exists && !string.IsNullOrEmpty(before.Xml))
                {
                    restored = _backend.Restore(spec.TaskName, before.Xml, spec.Author, out ignored);
                    if (!restored && !_skipLegacyForTest && IsAccessDenied(ignored) && StartupTaskRules.SamePath(before.Executable, Application.ExecutablePath)
                        && (StartupTaskRules.Args(before) == "" || StartupTaskRules.Args(before) == "--minimized"))
                    {
                        string bAuthor = string.IsNullOrEmpty(before.Author) ? spec.Author : before.Author;
                        string bSid = string.IsNullOrEmpty(before.PrincipalUser) ? spec.UserSid : before.PrincipalUser;
                        restored = TryElevatedRegister(StartupTaskRules.CreateSpec(DefaultTaskName, Application.ExecutablePath, StartupTaskRules.Args(before) == "--minimized", bAuthor, bSid), out ignored);
                    }
                }
                else if (before == null || !before.Exists)
                {
                    restored = _backend.Delete(spec.TaskName, out ignored);
                    if (!restored && !_skipLegacyForTest && IsAccessDenied(ignored)) restored = TryElevatedRemove(out ignored);
                }
                if (!restored)
                    LastError = (string.IsNullOrEmpty(LastError) ? "" : LastError + " ") + "回滚原计划任务也未成功：" + ignored;
            }
            catch (Exception ex) { LastError = LastError + " 回滚原计划任务异常：" + ex.Message; }
        }

        private static bool Disable()
        {
            StartupTaskSnapshot before = _backend.Read(_taskName);
            if (!string.IsNullOrEmpty(before.Error)) { LastError = before.Error; return false; }
            if (before.Exists)
            {
                if (!StartupTaskRules.LooksLikeOurs(before))
                { LastError = "同名计划任务「" + _taskName + "」不属于本程序；没有删除它。"; return false; }
                string error;
                if (!_backend.Delete(_taskName, out error))
                {
                    if (_skipLegacyForTest || !IsAccessDenied(error) || !TryElevatedRemove(out error))
                    { LastError = "无法删除计划任务：" + error; return false; }
                }
                StartupTaskSnapshot check = _backend.Read(_taskName);
                if (!string.IsNullOrEmpty(check.Error) || check.Exists)
                { LastError = "计划任务删除后回读失败" + (string.IsNullOrEmpty(check.Error) ? "。" : "：" + check.Error); return false; }
            }
            if (!_skipLegacyForTest)
            {
                string legacyError;
                if (!RemoveLegacy(out legacyError))
                {
                    LastError = "无法移除旧的开机启动项：" + legacyError;
                    if (before.Exists)
                    {
                        string ignored;
                        if (!_backend.Restore(_taskName, before.Xml, CurrentAuthor, out ignored)
                            && IsAccessDenied(ignored) && !_skipLegacyForTest)
                            TryElevatedRegister(specForRestore(before), out ignored);
                    }
                    return false;
                }
            }
            LastMethod = "removed"; return true;
        }

        private static StartupTaskSpec specForRestore(StartupTaskSnapshot before)
        {
            string author = string.IsNullOrEmpty(before.Author) ? CurrentAuthor : before.Author;
            string sid = string.IsNullOrEmpty(before.PrincipalUser) ? CurrentSid : before.PrincipalUser;
            return StartupTaskRules.CreateSpec(DefaultTaskName, Application.ExecutablePath, StartupTaskRules.Args(before) == "--minimized", author, sid);
        }

        /// <summary>True only for a live compatible task for this exact executable.
        /// A manual task for the installed copy is not adopted by an unrelated copy.</summary>
        internal static bool IsLiveForThisExecutable()
        {
            StartupTaskSnapshot s = _backend.Read(_taskName);
            if (!string.IsNullOrEmpty(s.Error)) return false;
            return StartupTaskRules.IsLiveForThisExecutable(s, Executable, CurrentSid, CurrentAuthor);
        }

        public static bool IsRegistered()
        {
            StartupTaskSnapshot s = _backend.Read(_taskName);
            return !string.IsNullOrEmpty(s.Error) ? HasLegacy() : (s.Exists && StartupTaskRules.LooksLikeOurs(s) && s.Enabled) || HasLegacy();
        }

        public static string CurrentCommand()
        {
            StartupTaskSnapshot s = _backend.Read(_taskName);
            if (s.Exists && StartupTaskRules.LooksLikeOurs(s)) return s.Executable + (string.IsNullOrEmpty(StartupTaskRules.Args(s)) ? "" : " " + StartupTaskRules.Args(s));
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false)) { object v = k == null ? null : k.GetValue(ValueName); return IsOurLegacyCommand(v == null ? null : v.ToString()) ? v.ToString() : ""; } } catch { return ""; }
        }

        public static string StartupFilePath
        { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), StartupFile); } }

        private static bool HasLegacy()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    object v = k == null ? null : k.GetValue(ValueName);
                    if (v != null && IsOurLegacyCommand(v.ToString())) return true;
                }
            }
            catch { }
            try
            {
                return File.Exists(StartupFilePath)
                    && IsOurLegacyCommand(File.ReadAllText(StartupFilePath, Encoding.Default));
            }
            catch { return false; }
        }

        private static bool IsOurLegacyCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return false;
            string lower = command.ToLowerInvariant();
            // Match the executable token, not an unrelated program's note containing
            // the word "capslocklite" in a different folder's filename.
            string exeName = StartupTaskRules.ProgramFileName.ToLowerInvariant();
            int idx = lower.IndexOf(exeName, StringComparison.Ordinal);
            while (idx >= 0)
            {
                int end = idx + exeName.Length;
                bool rightOk = end == lower.Length || lower[end] == '"' || char.IsWhiteSpace(lower[end]);
                if (rightOk) return true;
                idx = lower.IndexOf(exeName, idx + 1, StringComparison.Ordinal);
            }
            return false;
        }

        private static bool IsAccessDenied(string error)
        {
            if (string.IsNullOrEmpty(error)) return false;
            return error.IndexOf("0x80070005", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("E_ACCESSDENIED", StringComparison.OrdinalIgnoreCase) >= 0
                || error.IndexOf("拒绝访问", StringComparison.Ordinal) >= 0
                || error.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Fixed-purpose elevated mode of our own WinExe. No request file,
        /// arbitrary executable path, command line shell or script is accepted:
        /// it only ensures/removes CapsLockLite.exe itself as the root user task.
        /// The user sees and must approve the normal Windows UAC consent dialog.</summary>
        internal static bool IsValidSidString(string sid)
        {
            return !string.IsNullOrEmpty(sid)
                && System.Text.RegularExpressions.Regex.IsMatch(sid, @"^S-\d+-\d+(-\d+)+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        internal static int RunElevatedHelper(string mode, bool minimized, string userSid = null)
        {
            try
            {
                ScheduledTaskComBackend backend = new ScheduledTaskComBackend();
                if (string.Equals(mode, "register", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(userSid) && !IsValidSidString(userSid)) return 4;
                    string author = CurrentAuthor, sid = CurrentSid;
                    if (!string.IsNullOrEmpty(userSid))
                    {
                        sid = userSid;
                        try { author = new SecurityIdentifier(userSid).Translate(typeof(NTAccount)).Value; }
                        catch { author = userSid; }
                    }
                    StartupTaskSpec spec = StartupTaskRules.CreateSpec(DefaultTaskName, Application.ExecutablePath, minimized, author, sid);
                    if (string.IsNullOrEmpty(spec.Author) || string.IsNullOrEmpty(spec.UserSid)) return 1;
                    StartupTaskSnapshot before = backend.Read(DefaultTaskName);
                    if (!string.IsNullOrEmpty(before.Error)) return 1;
                    if (before.Exists && !StartupTaskRules.LooksLikeOurs(before)) return 2;
                    string error; if (!backend.Register(spec, out error)) return 1;
                    StartupTaskSnapshot check = backend.Read(DefaultTaskName);
                    return string.IsNullOrEmpty(check.Error) && StartupTaskRules.Matches(check, spec) ? 0 : 1;
                }
                if (string.Equals(mode, "remove", StringComparison.OrdinalIgnoreCase))
                {
                    StartupTaskSnapshot before = backend.Read(DefaultTaskName);
                    if (!string.IsNullOrEmpty(before.Error)) return 1;
                    if (!before.Exists) return 0;
                    if (!StartupTaskRules.LooksLikeOurs(before)) return 2;
                    string error; if (!backend.Delete(DefaultTaskName, out error)) return 1;
                    StartupTaskSnapshot check = backend.Read(DefaultTaskName);
                    return string.IsNullOrEmpty(check.Error) && !check.Exists ? 0 : 1;
                }
                return 3;
            }
            catch { return 1; }
        }

        private static bool RunElevatedOperation(string mode, bool minimized, string userSid, out string error)
        {
            error = ""; Process process = null;
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(Application.ExecutablePath);
                info.Arguments = "--startup-task=" + mode + (minimized ? " --minimized" : "");
                if (!string.IsNullOrEmpty(userSid))
                {
                    if (!IsValidSidString(userSid)) { error = "用户 SID 格式无效，拒绝提权。"; return false; }
                    info.Arguments += " --user-sid=" + userSid;
                }
                info.UseShellExecute = true; info.Verb = "runas"; info.WindowStyle = ProcessWindowStyle.Hidden;
                process = Process.Start(info);
                if (process == null) { error = "Windows 未能启动授权操作。"; return false; }
                if (!process.WaitForExit(90000)) { try { process.Kill(); } catch { } error = "等待管理员授权操作超时。"; return false; }
                if (process.ExitCode == 0) return true;
                error = process.ExitCode == 2 ? "同名计划任务不属于 CapsLockLite，未修改。" : "管理员授权操作未完成或任务服务拒绝（码 " + process.ExitCode + "）。";
                return false;
            }
            catch (Win32Exception ex)
            {
                error = ex.NativeErrorCode == 1223 ? "已取消管理员授权，计划任务没有更改。" : "无法请求 Windows 管理员授权：" + ex.Message;
                return false;
            }
            catch (Exception ex) { error = "无法请求 Windows 管理员授权：" + ex.Message; return false; }
            finally { if (process != null) process.Dispose(); }
        }

        private static bool TryElevatedRegister(StartupTaskSpec spec, out string error)
        {
            error = "";
            if (_exeOverride != null || !StartupTaskRules.SamePath(spec.Executable, Application.ExecutablePath) || spec.TaskName != DefaultTaskName)
            { error = "拒绝为其他程序或其他任务请求授权。"; return false; }
            return RunElevatedOperation("register", spec.Arguments == "--minimized", spec.UserSid, out error);
        }

        private static bool TryElevatedRemove(out string error)
        {
            error = "";
            if (_exeOverride != null) { error = "测试后端不支持授权操作。"; return false; }
            return RunElevatedOperation("remove", false, null, out error);
        }

        /// <summary>Startup sync with RunAtStartup=false must not delete a task the
        /// user made by hand. It only removes leftovers from the old implementation.</summary>
        internal static bool RemoveLegacyOnly(out string error)
        {
            if (_skipLegacyForTest) { error = ""; return true; }
            return RemoveLegacy(out error);
        }

        private static bool RemoveLegacy(out string error)
        {
            error = "";
            string runVal = null;
            RegistryValueKind runKind = RegistryValueKind.String;
            bool runExisted = false;
            try
            {
                // Probe with read access first: opening Run for write when it has no
                // legacy value both needlessly asks for permission and can make an
                // ordinary medium-integrity launch show a spurious cleanup error.
                bool legacyValue = false;
                using (RegistryKey ro = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    object raw = ro == null ? null : ro.GetValue(ValueName);
                    if (raw != null && IsOurLegacyCommand(raw.ToString()))
                    {
                        legacyValue = true; runExisted = true; runVal = raw.ToString();
                        try { runKind = ro.GetValueKind(ValueName); } catch { }
                    }
                }
                if (legacyValue)
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                        if (k != null && k.GetValue(ValueName) != null) k.DeleteValue(ValueName, false);
            }
            catch (Exception ex) { error = "注册表启动项：" + ex.Message; return false; }

            string cmdSnapshot = null;
            try
            {
                if (File.Exists(StartupFilePath))
                {
                    cmdSnapshot = File.ReadAllText(StartupFilePath, Encoding.Default);
                    if (IsOurLegacyCommand(cmdSnapshot)) File.Delete(StartupFilePath);
                    else cmdSnapshot = null; // Not ours: never touch it.
                }
            }
            catch (Exception ex)
            {
                // Roll back whatever legacy entries we already removed before failing.
                try
                {
                    if (runExisted && runVal != null)
                        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                            if (k != null) k.SetValue(ValueName, runVal, runKind);
                }
                catch (Exception rbEx) { ConfigStore.Log("恢复旧 Run 启动项失败：" + rbEx.Message); }
                error = "启动文件夹脚本：" + ex.Message;
                return false;
            }
            return true;
        }
    }
}
