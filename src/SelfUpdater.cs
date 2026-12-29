using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Replaces the installed executable after the running instance has exited.
    /// The replacement runs as a copy of the current executable in helper mode
    /// (--apply-update=), so no script, shell or elevation is needed. If anything
    /// fails, the previous executable is restored and restarted.
    /// </summary>
    internal static class SelfUpdater
    {
        internal const string HelperSwitch = "--apply-update=";
        internal const string ManifestFileName = "update-manifest.txt";

        internal static bool CanWriteInstallDirectory(string directory, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                error = "安装目录不存在。";
                return false;
            }
            string probe = null;
            try
            {
                probe = Path.Combine(directory, ".CapsLockLite-update-probe-" + Guid.NewGuid().ToString("N"));
                using (FileStream stream = File.Create(probe)) { }
                File.Delete(probe);
                probe = null;
                return true;
            }
            catch (Exception ex)
            {
                error = "安装目录不可写（" + ex.Message + "）";
                return false;
            }
            finally
            {
                if (probe != null) { try { if (File.Exists(probe)) File.Delete(probe); } catch { } }
            }
        }

        /// <summary>
        /// Copies the current executable into a private temporary helper folder,
        /// writes a manifest for the staged update and starts the helper process.
        /// The caller must exit this instance right after a successful return.
        /// </summary>
        internal static bool Launch(UpdateStageResult stage, string targetVersion, out string error)
        {
            error = null;
            if (stage == null || !stage.Success || string.IsNullOrEmpty(stage.ExePath) || !File.Exists(stage.ExePath))
            {
                error = "更新包尚未准备好。";
                return false;
            }
            string targetExe = Application.ExecutablePath;
            string targetDir = Path.GetDirectoryName(targetExe);
            string writeError;
            if (!CanWriteInstallDirectory(targetDir, out writeError))
            {
                error = writeError;
                return false;
            }
            string helperDir = Path.Combine(Path.GetTempPath(), "CapsLockLite-update-helper-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(helperDir);
                string updaterExe = Path.Combine(helperDir, "CapsLockLite.Updater.exe");
                File.Copy(targetExe, updaterExe, true);
                StringBuilder manifest = new StringBuilder();
                manifest.AppendLine("pid=" + Process.GetCurrentProcess().Id.ToString());
                manifest.AppendLine("targetExe=" + targetExe);
                manifest.AppendLine("stagedExe=" + stage.ExePath);
                manifest.AppendLine("sha256=" + (stage.ExeSha256 ?? ""));
                manifest.AppendLine("version=" + (targetVersion ?? ""));
                if (!string.IsNullOrEmpty(stage.InterceptionDllPath))
                    manifest.AppendLine("stagedDll=" + stage.InterceptionDllPath);
                string manifestPath = Path.Combine(helperDir, ManifestFileName);
                File.WriteAllText(manifestPath, manifest.ToString(), new UTF8Encoding(false));
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = updaterExe;
                info.Arguments = "\"" + HelperSwitch + manifestPath + "\"";
                info.WorkingDirectory = helperDir;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                Process process = Process.Start(info);
                if (process == null) throw new InvalidOperationException("无法启动更新辅助进程。");
                try { process.Dispose(); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                error = "无法准备自动更新：" + ex.Message;
                try { if (Directory.Exists(helperDir)) Directory.Delete(helperDir, true); } catch { }
                return false;
            }
        }

        /// <summary>Entry point of the temporary helper copy; returns the process exit code.</summary>
        internal static int RunHelper(string manifestPath)
        {
            string targetExe = null;
            string targetDll = null;
            string backupExe = null;
            string backupDll = null;
            bool replacedExe = false;
            bool replacedDll = false;
            try
            {
                Dictionary<string, string> manifest = ReadManifest(manifestPath);
                string pidText, stagedExe, expectedSha, version, stagedDll;
                manifest.TryGetValue("pid", out pidText);
                manifest.TryGetValue("targetExe", out targetExe);
                manifest.TryGetValue("stagedExe", out stagedExe);
                manifest.TryGetValue("sha256", out expectedSha);
                manifest.TryGetValue("version", out version);
                manifest.TryGetValue("stagedDll", out stagedDll);
                int pid;
                if (!int.TryParse(pidText, out pid) || pid <= 0) throw new InvalidDataException("更新清单里的进程号无效。");
                if (string.IsNullOrEmpty(targetExe) || string.IsNullOrEmpty(stagedExe) || !File.Exists(stagedExe))
                    throw new InvalidDataException("更新清单指向的文件不存在。");
                if (expectedSha == null || expectedSha.Length != 64)
                    throw new InvalidDataException("更新清单缺少有效的 SHA-256。");

                // Wait until the old instance has released its executable and mutex.
                Process old = null;
                try { old = Process.GetProcessById(pid); } catch { old = null; }
                if (old != null)
                {
                    using (old)
                    {
                        if (!old.HasExited && !old.WaitForExit(20000))
                        {
                            throw new TimeoutException("旧版本程序没有在 20 秒内退出，已取消更新。");
                        }
                    }
                }
                if (!string.Equals(DriverInstaller.Sha256OfFile(stagedExe), expectedSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("暂存的新版本程序校验失败。");

                string targetDir = Path.GetDirectoryName(targetExe);
                string writeError;
                if (!CanWriteInstallDirectory(targetDir, out writeError)) throw new IOException(writeError);

                string newTemp = Path.Combine(targetDir, Path.GetFileName(targetExe) + ".new-" + Guid.NewGuid().ToString("N"));
                File.Copy(stagedExe, newTemp, true);
                SetIntegrityMedium(newTemp);
                DeleteZoneIdentifier(newTemp);
                backupExe = targetExe + ".bak";
                if (File.Exists(targetExe))
                {
                    if (File.Exists(backupExe)) File.Delete(backupExe);
                    File.Replace(newTemp, targetExe, backupExe, true);
                }
                else
                {
                    File.Move(newTemp, targetExe);
                }
                replacedExe = true;
                SetIntegrityMedium(targetExe);
                DeleteZoneIdentifier(targetExe);

                if (!string.IsNullOrEmpty(stagedDll) && File.Exists(stagedDll))
                {
                    targetDll = Path.Combine(targetDir, Path.GetFileName(stagedDll));
                    bool same = false;
                    try { same = File.Exists(targetDll) && string.Equals(DriverInstaller.Sha256OfFile(targetDll), DriverInstaller.Sha256OfFile(stagedDll), StringComparison.OrdinalIgnoreCase); } catch { }
                    if (!same)
                    {
                        string newDllTemp = targetDll + ".new-" + Guid.NewGuid().ToString("N");
                        File.Copy(stagedDll, newDllTemp, true);
                        SetIntegrityMedium(newDllTemp);
                        DeleteZoneIdentifier(newDllTemp);
                        backupDll = targetDll + ".bak";
                        if (File.Exists(targetDll))
                        {
                            if (File.Exists(backupDll)) File.Delete(backupDll);
                            File.Replace(newDllTemp, targetDll, backupDll, true);
                        }
                        else
                        {
                            File.Move(newDllTemp, targetDll);
                        }
                        replacedDll = true;
                        SetIntegrityMedium(targetDll);
                        DeleteZoneIdentifier(targetDll);
                    }
                }

                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = targetExe;
                startInfo.WorkingDirectory = targetDir;
                startInfo.UseShellExecute = false;
                Process started = Process.Start(startInfo);
                if (started == null) throw new InvalidOperationException("无法启动新版本程序。");
                // A program that dies with an error right after launch counts as a failed update.
                bool exitedEarly = started.WaitForExit(1200);
                int exitCode = 0;
                if (exitedEarly)
                {
                    try { exitCode = started.ExitCode; } catch { exitCode = 0; }
                }
                try { started.Dispose(); } catch { }
                if (exitedEarly && exitCode != 0)
                    throw new InvalidOperationException("新版本程序启动后立即退出（退出码 " + exitCode + "）。");

                try { ConfigStore.Log("自动更新完成：已更新到 v" + (version ?? "") + "，来源 " + (stagedExe ?? "")); } catch { }
                CleanupAfterSuccess(manifestPath, stagedExe);
                return 0;
            }
            catch (Exception ex)
            {
                // Roll back any file that was already replaced, then restart the old version.
                try
                {
                    if (replacedExe && backupExe != null && File.Exists(backupExe) && targetExe != null)
                        File.Copy(backupExe, targetExe, true);
                }
                catch { }
                try
                {
                    if (replacedDll && backupDll != null && File.Exists(backupDll) && targetDll != null)
                        File.Copy(backupDll, targetDll, true);
                }
                catch { }
                try
                {
                    if (!string.IsNullOrEmpty(targetExe) && File.Exists(targetExe))
                    {
                        ProcessStartInfo rollbackInfo = new ProcessStartInfo();
                        rollbackInfo.FileName = targetExe;
                        rollbackInfo.WorkingDirectory = Path.GetDirectoryName(targetExe);
                        rollbackInfo.UseShellExecute = false;
                        Process rollback = Process.Start(rollbackInfo);
                        if (rollback != null) { try { rollback.Dispose(); } catch { } }
                    }
                }
                catch { }
                try { ConfigStore.Log("自动更新失败：" + ex.Message); } catch { }
                return 1;
            }
        }

        internal static Dictionary<string, string> ReadManifest(string path)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException("找不到更新清单。", path);
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                result[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            return result;
        }

        private static void CleanupAfterSuccess(string manifestPath, string stagedExe)
        {
            try
            {
                string fileDir = Path.GetDirectoryName(stagedExe);         // ...\try-N\files
                string attemptDir = Path.GetDirectoryName(fileDir);         // ...\try-N
                string root = Path.GetDirectoryName(attemptDir);            // ...\CapsLockLite-update-guid
                if (!string.IsNullOrEmpty(root) && Path.GetFileName(root).StartsWith("CapsLockLite-update-", StringComparison.OrdinalIgnoreCase))
                    Directory.Delete(root, true);
            }
            catch { }
            try
            {
                string helperDir = Path.GetDirectoryName(manifestPath);
                if (!string.IsNullOrEmpty(helperDir) && Directory.Exists(helperDir)
                    && Path.GetFileName(helperDir).StartsWith("CapsLockLite-update-helper-", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string file in Directory.GetFiles(helperDir))
                    {
                        try { File.Delete(file); } catch { }
                    }
                }
            }
            catch { }
        }

        /// <summary>Best-effort cleanup of old helper/staging folders left in %TEMP%.</summary>
        internal static void CleanupStaleTemporary()
        {
            try
            {
                foreach (string dir in Directory.GetDirectories(Path.GetTempPath(), "CapsLockLite-update-*"))
                {
                    try
                    {
                        if (Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(dir, true);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private static void SetIntegrityMedium(string path)
        {
            try
            {
                string icacls = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "icacls.exe");
                if (!File.Exists(icacls)) icacls = "icacls.exe";
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = icacls;
                info.Arguments = "\"" + path + "\" /setintegritylevel Medium";
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                using (Process process = Process.Start(info))
                {
                    if (process != null && !process.WaitForExit(10000))
                    {
                        try { process.Kill(); } catch { }
                    }
                }
            }
            catch { }
        }

        private static void DeleteZoneIdentifier(string path)
        {
            try
            {
                string zone = path + ":Zone.Identifier";
                if (File.Exists(zone)) File.Delete(zone);
            }
            catch { }
        }
    }
}
