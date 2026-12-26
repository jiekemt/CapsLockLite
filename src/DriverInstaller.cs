using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace CapsLockLite
{
    internal enum DriverInstallState
    {
        /// <summary>No driver files on disk: the user can install from the settings page.</summary>
        Missing,
        /// <summary>Driver files are installed but the driver is not usable yet (reboot pending).</summary>
        FilesPresent,
        /// <summary>An Interception context can be created: the backend works right now.</summary>
        Ready
    }

    /// <summary>
    /// Installs the Interception filter driver on demand.
    ///
    /// The driver and its installer are deliberately not part of the distribution
    /// (PACKAGING.md): bundling a kernel driver in a normal app package trips
    /// antivirus software and is not the app's job. Instead the settings page
    /// downloads the exact upstream release this build was tested against, checks
    /// its pinned SHA-256 and only then runs the elevated installer.
    /// </summary>
    internal static class DriverInstaller
    {
        internal const string ReleaseUrl =
            "https://github.com/oblitum/Interception/releases/download/v1.0.1/Interception.zip";

        /// <summary>
        /// SHA-256 of the v1.0.1 Interception.zip above. The pin is the point of this
        /// class: a hijacked network or a re-uploaded asset must not end up as a
        /// kernel driver on the user's machine. Update it together with the URL.
        /// </summary>
        internal const string ReleaseSha256 =
            "ad038963d6413055765128b0b931f6e765147c9916dba79e65d872b261f9af10";

        internal const string InstallerFileName = "install-interception.exe";

        // The release is ~380 KB. The cap only guards against a wrong URL or a
        // server that answers with something large.
        private const long MaxDownloadBytes = 8L * 1024 * 1024;

        /// <summary>
        /// Current state plus one short line for the settings row. The installed files
        /// are checked first: after an uninstall the still-loaded driver keeps answering
        /// probes until the reboot, and reporting "Ready" then would hide the removal
        /// and keep offering an uninstall that already happened. A loaded driver is
        /// only "Ready" when its files are still on disk.
        /// </summary>
        internal static DriverInstallState GetState(out string detail)
        {
            if (!DriverFilesPresent())
            {
                detail = "驱动注入需要 Interception 驱动，可从右侧按钮下载安装。";
                return DriverInstallState.Missing;
            }
            string probe;
            if (InterceptionSink.Acquire(true, out probe) != null)
            {
                detail = "驱动已加载，注入方式选「自动」即可使用；可在这里卸载。";
                return DriverInstallState.Ready;
            }
            detail = "驱动已安装，重启电脑后生效；可在这里卸载。";
            return DriverInstallState.FilesPresent;
        }

        /// <summary>True once the installer has dropped both filter drivers (reboot may still be pending).</summary>
        internal static bool DriverFilesPresent()
        {
            string drivers = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers");
            // Neither keyboard.sys nor mouse.sys ships with Windows (kbdclass.sys and
            // mouclass.sys are the stock drivers), so their presence means Interception.
            return File.Exists(Path.Combine(drivers, "keyboard.sys"))
                && File.Exists(Path.Combine(drivers, "mouse.sys"));
        }

        /// <summary>
        /// Downloads, verifies and installs the driver. Must run on a worker thread:
        /// it blocks until the elevated installer exits. Returns "" on success or the
        /// user-facing error text; progress lines go to <paramref name="progress"/>.
        /// </summary>
        internal static string Install(Action<string> progress)
        {
            return RunInstaller(false, progress);
        }

        /// <summary>
        /// Downloads, verifies and runs install-interception.exe /uninstall. Same
        /// contract as <see cref="Install"/>; the removal itself takes effect fully
        /// after the reboot.
        /// </summary>
        internal static string Uninstall(Action<string> progress)
        {
            return RunInstaller(true, progress);
        }

        internal static string Uninstall(Action<string> progress, Action beforeElevated)
        {
            return RunInstaller(true, progress, beforeElevated);
        }

        private static void ApplyPrivateDirectoryAcl(string dir)
        {
            try
            {
                DirectorySecurity sec = new DirectorySecurity();
                sec.SetAccessRuleProtection(true, false);
                SecurityIdentifier user = WindowsIdentity.GetCurrent().User;
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                PropagationFlags prop = PropagationFlags.None;
                if (user != null)
                    sec.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, inh, prop, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl, inh, prop, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl, inh, prop, AccessControlType.Allow));
                new DirectoryInfo(dir).SetAccessControl(sec);
            }
            catch (Exception ex)
            {
                ConfigStore.Log("驱动临时目录 ACL 收紧失败：" + ex.Message);
                throw new InvalidOperationException("无法保护驱动临时目录，已中止提权执行：" + ex.Message);
            }
        }

        private static string RunInstaller(bool uninstall, Action<string> progress)
        {
            return RunInstaller(uninstall, progress, null);
        }

        private static string RunInstaller(bool uninstall, Action<string> progress, Action beforeElevated)
        {
            string workDir = Path.Combine(Path.GetTempPath(),
                "CapsLockLite-driver-" + Guid.NewGuid().ToString("N"));
            bool keepWorkDir = false;
            try
            {
                Directory.CreateDirectory(workDir);
                ApplyPrivateDirectoryAcl(workDir);
                string zipPath = Path.Combine(workDir, "Interception.zip");
                Report(progress, "正在从 GitHub 下载 Interception 驱动安装包…");
                Download(zipPath);

                Report(progress, "正在校验安装包…");
                string actual = Sha256OfFile(zipPath);
                if (!string.Equals(actual, ReleaseSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return "下载的安装包校验失败（SHA-256 不匹配），已中止"
                        + (uninstall ? "卸载" : "安装")
                        + "；下载的文件没有被执行。请检查网络后再试。";
                }

                string extractDir = Path.Combine(workDir, "files");
                Directory.CreateDirectory(extractDir);
                ApplyPrivateDirectoryAcl(extractDir);
                ZipFile.ExtractToDirectory(zipPath, extractDir);
                string installer = FindInstaller(extractDir);
                ApplyPrivateDirectoryAcl(extractDir);

                Report(progress, uninstall
                    ? "正在以管理员权限卸载驱动（请在 UAC 提示里确认）…"
                    : "正在以管理员权限安装驱动（请在 UAC 提示里确认）…");
                if (beforeElevated != null) beforeElevated();
                keepWorkDir = RunInstallerProcess(installer, uninstall);
                return "";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                // An elevated installer may still be running after a failed kill.
                // Never delete its working directory in that case.
                if (!keepWorkDir) TryDelete(workDir);
            }
        }

        /// <summary>Locates install-interception.exe anywhere in the extracted release.</summary>
        internal static string FindInstaller(string root)
        {
            string[] hits = Directory.GetFiles(root, InstallerFileName, SearchOption.AllDirectories);
            if (hits.Length == 0)
                throw new FileNotFoundException("下载的安装包里没有找到 " + InstallerFileName + "，已中止安装。");
            return hits[0];
        }

        /// <summary>Lowercase hex SHA-256 of a file.</summary>
        internal static string Sha256OfFile(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder text = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) text.Append(b.ToString("x2"));
                return text.ToString();
            }
        }

        private static void Download(string path)
        {
            // Older .NET Framework installs negotiate TLS 1.0 by default and GitHub
            // refuses it. Setting the flag is additive, so a newer default is kept.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(ReleaseUrl);
            request.Timeout = 30000;
            request.ReadWriteTimeout = 60000;
            request.AllowAutoRedirect = true;
            request.UserAgent = "CapsLockLite/" + AppInfo.Version;

            long startMs = Native.NowMs();
            using (WebResponse response = request.GetResponse())
            {
                long length = response.ContentLength;
                if (length > MaxDownloadBytes)
                    throw new InvalidDataException("安装包大小异常（" + length + " 字节），已中止下载。");

                using (Stream input = response.GetResponseStream())
                using (FileStream output = File.Create(path))
                {
                    byte[] buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (Native.NowMs() - startMs > 180000)
                            throw new InvalidDataException("驱动下载超过 3 分钟仍未完成（网络速度过慢），已中止。");
                        total += read;
                        if (total > MaxDownloadBytes)
                            throw new InvalidDataException("安装包超过大小上限，已中止下载。");
                        output.Write(buffer, 0, read);
                    }
                }
            }
        }

        private static bool RunInstallerProcess(string installer, bool uninstall)
        {
            bool keepWorkDir = false;
            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = installer;
            info.Arguments = uninstall ? "/uninstall" : "/install";
            info.WorkingDirectory = Path.GetDirectoryName(installer);
            // The installer writes filter drivers below system32, so it must run
            // elevated. runas raises the UAC prompt; a cancelled prompt surfaces as
            // Win32 error 1223 instead of a silent no-op.
            info.UseShellExecute = true;
            info.Verb = "runas";
            info.WindowStyle = ProcessWindowStyle.Hidden;

            Process process;
            try
            {
                process = Process.Start(info);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                    throw new InvalidOperationException(uninstall
                        ? "已取消卸载：卸载驱动需要管理员权限。"
                        : "已取消安装：安装驱动需要管理员权限。");
                throw new InvalidOperationException("无法启动驱动安装程序：" + ex.Message);
            }
            if (process == null)
                throw new InvalidOperationException("无法启动驱动安装程序。");

            using (process)
            {
                if (!process.WaitForExit(120000))
                {
                    bool killed = false;
                    string killNote = "";
                    try { process.Kill(); killed = process.WaitForExit(5000); }
                    catch (Exception killEx) { killNote = killEx.Message; }
                    if (!killed) keepWorkDir = true;
                    throw new InvalidOperationException(killed
                        ? "驱动安装程序在 2 分钟内没有结束，已终止。"
                        : "驱动安装程序超时未结束，且无法终止提权进程（可能仍在后台运行）；临时文件已保留以免破坏运行中的程序，请重启电脑后再试。"
                            + (killNote.Length > 0 ? "（" + killNote + "）" : ""));
                }
                int exitCode;
                try { exitCode = process.ExitCode; }
                catch
                {
                    // Without a trustworthy exit code neither install nor uninstall
                    // can be reported as successful. Presence alone proves nothing.
                    throw new InvalidOperationException("无法确认驱动安装程序是否已成功完成，请重启电脑后检查驱动状态。");
                }
                if (exitCode != 0)
                {
                    throw new InvalidOperationException((uninstall ? "驱动卸载程序" : "驱动安装程序")
                        + "返回退出码 " + exitCode
                        + (uninstall
                            ? "。可重启电脑后再试；若仍失败，请手动运行 install-interception.exe /uninstall。"
                            : "。常见原因：内存完整性（内核隔离）或杀毒软件拦截了未签名驱动。"));
                }
            }
            return keepWorkDir;
        }

        private static void Report(Action<string> progress, string stage)
        {
            Action<string> handler = progress;
            if (handler != null) handler(stage);
        }

        private static void TryDelete(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch
            {
                // The installer or antivirus may still hold a file; a leftover temp
                // directory is harmless and cleaned up by Windows later.
            }
        }
    }
}
