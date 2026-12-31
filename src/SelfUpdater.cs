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
                string manifestText = BuildLaunchManifest(Process.GetCurrentProcess().Id, targetExe, stage, targetVersion);
                string manifestPath = Path.Combine(helperDir, ManifestFileName);
                File.WriteAllText(manifestPath, manifestText, new UTF8Encoding(false));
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

        private static string TargetPathInside(string targetRoot, string relative)
        {
            string target = Path.GetFullPath(Path.Combine(targetRoot, relative));
            string prefix = targetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新文件路径超出安装目录：" + relative);
            return target;
        }

        private static bool NeedsIntegrityMedium(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Replaces every file in the manifest inside the install directory. All existing
        /// targets are copied into backupDir first; any failure restores the previous set
        /// (including deleting files that did not exist before). The backup directory is
        /// kept on success so the caller can restore everything if the new program fails
        /// to start, and is deleted by the caller after the launch is confirmed.
        /// </summary>
        internal static void ApplyPackageFiles(string targetDir, List<UpdateFileEntry> files, string backupDir)
        {
            if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
                throw new IOException("安装目录不存在。");
            if (files == null || files.Count == 0) throw new InvalidDataException("更新清单没有可替换的文件。");
            string targetRoot = Path.GetFullPath(targetDir);
            string backupRoot = Path.GetFullPath(backupDir);
            List<string> targets = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                UpdateFileEntry file = files[i];
                if (file == null || !IsSafeRelativePath(file.RelativePath) || !IsSha256Hex(file.Sha256))
                    throw new InvalidDataException("更新清单包含无效的文件项。");
                if (string.IsNullOrEmpty(file.StagedPath) || !File.Exists(file.StagedPath))
                    throw new FileNotFoundException("暂存文件不存在：" + file.RelativePath, file.StagedPath);
                string target = TargetPathInside(targetRoot, file.RelativePath);
                if (string.Equals(Path.GetFullPath(file.StagedPath), target, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("暂存文件与目标文件不能相同：" + file.RelativePath);
                string actual = DriverInstaller.Sha256OfFile(file.StagedPath).ToLowerInvariant();
                if (!string.Equals(actual, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("暂存文件校验失败：" + file.RelativePath);
                targets.Add(target);
            }
            if (Directory.Exists(backupRoot)) Directory.Delete(backupRoot, true);
            Directory.CreateDirectory(backupRoot);
            // Snapshot every target before changing any file, so rollback is always complete.
            for (int i = 0; i < files.Count; i++)
            {
                if (!File.Exists(targets[i])) continue;
                string backupPath = Path.Combine(backupRoot, files[i].RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(backupPath));
                File.Copy(targets[i], backupPath, true);
            }
            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    UpdateFileEntry file = files[i];
                    string target = targets[i];
                    string targetDirectory = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(targetDirectory)) Directory.CreateDirectory(targetDirectory);
                    string newTemp = target + ".new-" + Guid.NewGuid().ToString("N");
                    string replaceBackup = target + ".old-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.Copy(file.StagedPath, newTemp, true);
                        DeleteZoneIdentifier(newTemp);
                        if (NeedsIntegrityMedium(target)) SetIntegrityMedium(newTemp);
                        if (File.Exists(target))
                        {
                            File.Replace(newTemp, target, replaceBackup, true);
                            if (File.Exists(replaceBackup)) File.Delete(replaceBackup);
                        }
                        else
                        {
                            File.Move(newTemp, target);
                        }
                        DeleteZoneIdentifier(target);
                        if (NeedsIntegrityMedium(target)) SetIntegrityMedium(target);
                    }
                    finally
                    {
                        try { if (File.Exists(newTemp)) File.Delete(newTemp); } catch { }
                        try { if (File.Exists(replaceBackup)) File.Delete(replaceBackup); } catch { }
                    }
                }
            }
            catch
            {
                RestorePackageBackup(targetDir, files, backupDir);
                throw;
            }
        }

        /// <summary>Restores the pre-update snapshot for every manifest entry; safe to call repeatedly.</summary>
        internal static void RestorePackageBackup(string targetDir, List<UpdateFileEntry> files, string backupDir)
        {
            if (string.IsNullOrEmpty(targetDir) || files == null || files.Count == 0) return;
            string targetRoot = Path.GetFullPath(targetDir);
            string backupRoot = Path.GetFullPath(backupDir);
            for (int i = 0; i < files.Count; i++)
            {
                UpdateFileEntry file = files[i];
                if (file == null || !IsSafeRelativePath(file.RelativePath)) continue;
                try
                {
                    string target = TargetPathInside(targetRoot, file.RelativePath);
                    string backup = Path.Combine(backupRoot, file.RelativePath);
                    if (File.Exists(backup))
                    {
                        string directory = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                        File.Copy(backup, target, true);
                    }
                    else if (File.Exists(target))
                    {
                        File.Delete(target);
                    }
                }
                catch { }
            }
            // Remove only empty directories that the package might have introduced.
            for (int i = 0; i < files.Count; i++)
            {
                UpdateFileEntry file = files[i];
                if (file == null || !IsSafeRelativePath(file.RelativePath)) continue;
                try
                {
                    string target = TargetPathInside(targetRoot, file.RelativePath);
                    string directory = Path.GetDirectoryName(target);
                    while (!string.IsNullOrEmpty(directory)
                        && !string.Equals(directory, targetRoot, StringComparison.OrdinalIgnoreCase)
                        && directory.StartsWith(targetRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!Directory.Exists(directory) || Directory.GetFileSystemEntries(directory).Length > 0) break;
                        Directory.Delete(directory);
                        directory = Path.GetDirectoryName(directory);
                    }
                }
                catch { break; }
            }
        }

        /// <summary>Entry point of the temporary helper copy; returns the process exit code.</summary>
        internal static int RunHelper(string manifestPath)
        {
            string targetExe = null;
            string backupDir = null;
            string stagedExe = null;
            List<UpdateFileEntry> files = null;
            bool applied = false;
            try
            {
                Dictionary<string, string> manifest = ReadManifest(manifestPath);
                string pidText, expectedSha, version, stagedDll;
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
                if (!IsSha256Hex(expectedSha)) throw new InvalidDataException("更新清单缺少有效的 SHA-256。");

                files = ReadManifestFiles(manifest);
                if (files == null || files.Count == 0)
                {
                    // Backward compatibility: older manifests only named the exe and optional DLL.
                    files = new List<UpdateFileEntry>();
                    UpdateFileEntry exeOnly = new UpdateFileEntry();
                    exeOnly.RelativePath = Path.GetFileName(stagedExe);
                    exeOnly.StagedPath = stagedExe;
                    exeOnly.Sha256 = expectedSha.ToLowerInvariant();
                    files.Add(exeOnly);
                    if (!string.IsNullOrEmpty(stagedDll) && File.Exists(stagedDll))
                    {
                        UpdateFileEntry dllOnly = new UpdateFileEntry();
                        dllOnly.RelativePath = Path.GetFileName(stagedDll);
                        dllOnly.StagedPath = stagedDll;
                        dllOnly.Sha256 = DriverInstaller.Sha256OfFile(stagedDll).ToLowerInvariant();
                        files.Add(dllOnly);
                    }
                }
                string targetExeName = Path.GetFileName(targetExe);
                UpdateFileEntry exeEntry = null;
                for (int i = 0; i < files.Count; i++)
                {
                    if (string.Equals(files[i].RelativePath, targetExeName, StringComparison.OrdinalIgnoreCase))
                    {
                        exeEntry = files[i];
                        break;
                    }
                }
                if (exeEntry == null) throw new InvalidDataException("更新清单中没有当前主程序 " + targetExeName + "。");
                if (!string.Equals(exeEntry.Sha256, expectedSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新清单中的主程序校验值不一致。");

                // Wait until the old instance has released its executable and mutex.
                Process old = null;
                try { old = Process.GetProcessById(pid); } catch { old = null; }
                if (old != null)
                {
                    using (old)
                    {
                        if (!old.HasExited && !old.WaitForExit(20000))
                            throw new TimeoutException("旧版本程序没有在 20 秒内退出，已取消更新。");
                    }
                }

                string targetDir = Path.GetDirectoryName(targetExe);
                string writeError;
                if (!CanWriteInstallDirectory(targetDir, out writeError)) throw new IOException(writeError);
                string helperDir = Path.GetDirectoryName(manifestPath);
                if (string.IsNullOrEmpty(helperDir) || !Directory.Exists(helperDir))
                    throw new IOException("更新辅助目录不存在。");
                backupDir = Path.Combine(helperDir, "backup");
                ApplyPackageFiles(targetDir, files, backupDir);
                applied = true;

                ProcessStartInfo startInfo = new ProcessStartInfo();
                startInfo.FileName = targetExe;
                startInfo.WorkingDirectory = targetDir;
                startInfo.UseShellExecute = false;
                // The user just updated the app: always show the window, even when
                // "start minimized" is enabled, so the restart is visible.
                startInfo.Arguments = "--show";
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

                applied = false;
                try { if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true); } catch { }
                try { ConfigStore.Log("自动更新完成：已更新到 v" + (version ?? "") + "，替换 " + files.Count.ToString() + " 个随包文件"); } catch { }
                CleanupAfterSuccess(manifestPath, stagedExe);
                return 0;
            }
            catch (Exception ex)
            {
                if (applied && files != null && targetExe != null)
                {
                    try { RestorePackageBackup(Path.GetDirectoryName(targetExe), files, backupDir); } catch { }
                }
                try
                {
                    if (!string.IsNullOrEmpty(targetExe) && File.Exists(targetExe))
                    {
                        ProcessStartInfo rollbackInfo = new ProcessStartInfo();
                        rollbackInfo.FileName = targetExe;
                        rollbackInfo.WorkingDirectory = Path.GetDirectoryName(targetExe);
                        rollbackInfo.UseShellExecute = false;
                        rollbackInfo.Arguments = "--show";
                        Process rollback = Process.Start(rollbackInfo);
                        if (rollback != null) { try { rollback.Dispose(); } catch { } }
                    }
                }
                catch { }
                try { ConfigStore.Log("自动更新失败：" + ex.Message); } catch { }
                return 1;
            }
        }

        /// <summary>Builds the helper manifest with one hashed entry for every extracted package file.</summary>
        internal static string BuildLaunchManifest(int pid, string targetExe, UpdateStageResult stage, string targetVersion)
        {
            List<UpdateFileEntry> files = stage.Files;
            if (files == null || files.Count == 0)
            {
                string packageDir = !string.IsNullOrEmpty(stage.PackageDirectory)
                    ? stage.PackageDirectory : Path.GetDirectoryName(stage.ExePath);
                files = CollectPackageFiles(packageDir);
            }
            if (files.Count == 0) throw new InvalidDataException("更新包里没有可替换的文件。");
            string targetName = Path.GetFileName(targetExe);
            bool hasExe = false;
            StringBuilder manifest = new StringBuilder();
            manifest.AppendLine("pid=" + pid.ToString());
            manifest.AppendLine("targetExe=" + targetExe);
            manifest.AppendLine("stagedExe=" + stage.ExePath);
            manifest.AppendLine("sha256=" + (stage.ExeSha256 ?? ""));
            manifest.AppendLine("version=" + (targetVersion ?? ""));
            if (!string.IsNullOrEmpty(stage.InterceptionDllPath))
                manifest.AppendLine("stagedDll=" + stage.InterceptionDllPath);
            manifest.AppendLine("fileCount=" + files.Count.ToString());
            for (int i = 0; i < files.Count; i++)
            {
                UpdateFileEntry file = files[i];
                if (file == null || !IsSafeRelativePath(file.RelativePath) || !IsSha256Hex(file.Sha256)
                    || string.IsNullOrEmpty(file.StagedPath) || !File.Exists(file.StagedPath))
                    throw new InvalidDataException("更新包文件清单无效：" + (file == null ? "" : file.RelativePath));
                if (string.Equals(file.RelativePath, targetName, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(file.Sha256, stage.ExeSha256 ?? "", StringComparison.OrdinalIgnoreCase))
                    hasExe = true;
                manifest.AppendLine("file" + i.ToString() + "=" + file.RelativePath + "|" + file.Sha256 + "|" + file.StagedPath);
            }
            if (!hasExe) throw new InvalidDataException("更新包里没有当前主程序 " + targetName + "。");
            return manifest.ToString();
        }

        /// <summary>Collects every regular file under an extracted distribution package in stable order.</summary>
        internal static List<UpdateFileEntry> CollectPackageFiles(string packageDirectory)
        {
            List<UpdateFileEntry> files = new List<UpdateFileEntry>();
            if (string.IsNullOrEmpty(packageDirectory) || !Directory.Exists(packageDirectory)) return files;
            string root = Path.GetFullPath(packageDirectory);
            string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string[] paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            for (int i = 0; i < paths.Length; i++)
            {
                string full = Path.GetFullPath(paths[i]);
                if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新包中的文件不在解压目录内：" + paths[i]);
                string relative = full.Substring(rootPrefix.Length);
                if (!IsSafeRelativePath(relative))
                    throw new InvalidDataException("更新包包含不安全的文件路径：" + relative);
                UpdateFileEntry entry = new UpdateFileEntry();
                entry.RelativePath = relative;
                entry.StagedPath = full;
                entry.Sha256 = DriverInstaller.Sha256OfFile(full).ToLowerInvariant();
                files.Add(entry);
            }
            files.Sort(delegate(UpdateFileEntry a, UpdateFileEntry b)
            {
                return string.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase);
            });
            return files;
        }

        internal static bool IsSafeRelativePath(string relative)
        {
            if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)) return false;
            if (relative.IndexOf(':') >= 0) return false;
            char[] separators = new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
            string[] parts = relative.Split(separators);
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == "." || part == "..") return false;
                if (part.IndexOfAny(invalid) >= 0) return false;
                if (part.EndsWith(" ", StringComparison.Ordinal) || part.EndsWith(".", StringComparison.Ordinal)) return false;
            }
            return true;
        }

        internal static bool IsSha256Hex(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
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

        internal static List<UpdateFileEntry> ReadManifestFiles(Dictionary<string, string> manifest)
        {
            if (manifest == null) return null;
            string countText;
            if (!manifest.TryGetValue("fileCount", out countText)) return null;
            int count;
            if (!int.TryParse(countText, out count) || count <= 0 || count > 4096)
                throw new InvalidDataException("更新清单中的文件数量无效。");
            List<UpdateFileEntry> files = new List<UpdateFileEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                string raw;
                if (!manifest.TryGetValue("file" + i.ToString(), out raw))
                    throw new InvalidDataException("更新清单缺少文件项 " + i.ToString() + "。");
                string[] parts = raw.Split(new char[] { '|' }, 3);
                if (parts.Length != 3) throw new InvalidDataException("更新清单文件项格式无效：" + i.ToString() + "。");
                string relative = parts[0];
                string hash = parts[1];
                string staged = parts[2];
                if (!IsSafeRelativePath(relative))
                    throw new InvalidDataException("更新清单包含无效的文件路径：" + relative + "。");
                if (!IsSha256Hex(hash))
                    throw new InvalidDataException("更新清单包含无效的文件校验值：" + relative + "。");
                if (string.IsNullOrEmpty(staged) || !File.Exists(staged))
                    throw new FileNotFoundException("更新清单引用的暂存文件不存在：" + relative, staged);
                if (!seen.Add(relative)) throw new InvalidDataException("更新清单包含重复的文件：" + relative + "。");
                UpdateFileEntry entry = new UpdateFileEntry();
                entry.RelativePath = relative;
                entry.StagedPath = staged;
                entry.Sha256 = hash.ToLowerInvariant();
                files.Add(entry);
            }
            return files;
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
                    foreach (string sub in Directory.GetDirectories(helperDir))
                    {
                        try { Directory.Delete(sub, true); } catch { }
                    }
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
