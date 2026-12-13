using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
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

        private static string RunInstaller(bool uninstall, Action<string> progress)
        {
            string workDir = Path.Combine(Path.GetTempPath(),
                "CapsLockLite-driver-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(workDir);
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
                ZipFile.ExtractToDirectory(zipPath, extractDir);
                string installer = FindInstaller(extractDir);

                Report(progress, uninstall
                    ? "正在以管理员权限卸载驱动（请在 UAC 提示里确认）…"
                    : "正在以管理员权限安装驱动（请在 UAC 提示里确认）…");
                RunInstallerProcess(installer, uninstall);
                return "";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
            finally
            {
                TryDelete(workDir);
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
                        total += read;
                        if (total > MaxDownloadBytes)
                            throw new InvalidDataException("安装包超过大小上限，已中止下载。");
                        output.Write(buffer, 0, read);
                    }
                }
            }
        }

        private static void RunInstallerProcess(string installer, bool uninstall)
        {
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
                    try { process.Kill(); } catch { }
                    throw new InvalidOperationException("驱动安装程序在 2 分钟内没有结束，已终止。");
                }
                int exitCode = 0;
                try { exitCode = process.ExitCode; }
                catch { /* shell-launched process: verify the files instead */ }
                if (exitCode != 0)
                {
                    throw new InvalidOperationException((uninstall ? "驱动卸载程序" : "驱动安装程序")
                        + "返回退出码 " + exitCode
                        + (uninstall
                            ? "。可重启电脑后再试；若仍失败，请手动运行 install-interception.exe /uninstall。"
                            : "。常见原因：内存完整性（内核隔离）或杀毒软件拦截了未签名驱动。"));
                }
            }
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
