using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static partial class SelfTest
    {
        private const string TestShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string TestShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private static void TestUpdateScheduleAndParsing()
        {
            Version version;
            bool ok = UpdateService.TryParseTagVersion("v1.33.0", out version);
            Check("update version: parses v1.33.0", ok && version == new Version(1, 33, 0), version == null ? "null" : version.ToString());
            ok = UpdateService.TryParseTagVersion("1.2", out version);
            Check("update version: two-part tag fills build with zero", ok && version == new Version(1, 2, 0), version == null ? "null" : version.ToString());
            Check("update version: rejects suffix", !UpdateService.TryParseTagVersion("v1.33.0-beta", out version), "");
            Check("update version: rejects single part", !UpdateService.TryParseTagVersion("v1", out version), "");
            Check("update version: rejects non numeric", !UpdateService.TryParseTagVersion("latest", out version), "");
            Check("update version: rejects empty", !UpdateService.TryParseTagVersion("", out version), "");
            Check("update version: 1.33.0 is newer", UpdateService.IsNewer("v1.33.0", "1.32.0"), "");
            Check("update version: equal is not newer", !UpdateService.IsNewer("v1.32.0", "1.32.0"), "");
            Check("update version: older is not newer", !UpdateService.IsNewer("v1.31.0", "1.32.0"), "");

            long day = 24L * 60L * 60L;
            long now = 1900000000L;
            Check("update schedule: every always checks", UpdateService.ShouldCheckNow("every", now, now), "");
            Check("update schedule: never never checks", !UpdateService.ShouldCheckNow("never", 0, now), "");
            Check("update schedule: weekly checks when never checked", UpdateService.ShouldCheckNow("weekly", 0, now), "");
            Check("update schedule: weekly waits six days", !UpdateService.ShouldCheckNow("weekly", now - 6L * day, now), "");
            Check("update schedule: weekly is due at seven days", UpdateService.ShouldCheckNow("weekly", now - 7L * day, now), "");
            Check("update schedule: weekly is due after clock moved backwards", UpdateService.ShouldCheckNow("weekly", now + 1000, now), "");
            Check("update schedule: unknown frequency falls back to every", UpdateService.ShouldCheckNow("weird", 0, now), "");

            AppSettings defaults = new AppSettings();
            Check("update settings: default frequency is every", defaults.UpdateFrequency == UpdateFrequency.Every, defaults.UpdateFrequency);
            Check("update settings: default last check is zero", defaults.LastUpdateCheckUnix == 0, defaults.LastUpdateCheckUnix.ToString());
            AppSettings invalid = new AppSettings();
            invalid.UpdateFrequency = "bogus";
            invalid.LastUpdateCheckUnix = -12;
            ConfigStore.Normalize(invalid);
            Check("update settings: invalid frequency normalized to every", invalid.UpdateFrequency == UpdateFrequency.Every, invalid.UpdateFrequency);
            Check("update settings: negative timestamp normalized to zero", invalid.LastUpdateCheckUnix == 0, invalid.LastUpdateCheckUnix.ToString());
            invalid.UpdateFrequency = "weekly";
            invalid.LastUpdateCheckUnix = 1900000000L;
            ConfigStore.Normalize(invalid);
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest-update-settings.json");
            try
            {
                ConfigStore.Export(invalid, path);
                AppSettings restored = ConfigStore.Import(path);
                Check("update settings: frequency survives export/import", restored.UpdateFrequency == "weekly", restored.UpdateFrequency);
                Check("update settings: timestamp survives export/import", restored.LastUpdateCheckUnix == 1900000000L, restored.LastUpdateCheckUnix.ToString());
                Check("update settings: schema stays version 9", restored.ConfigVersion == 9, restored.ConfigVersion.ToString());
                Check("market settings: auto-update defaults off", defaults.AutoUpdateMarketPlugins == false, defaults.AutoUpdateMarketPlugins.ToString());
                invalid.AutoUpdateMarketPlugins = true;
                ConfigStore.Export(invalid, path);
                AppSettings marketRestored = ConfigStore.Import(path);
                Check("market settings: auto-update survives export/import", marketRestored.AutoUpdateMarketPlugins, marketRestored.AutoUpdateMarketPlugins.ToString());
            }
            finally { try { File.Delete(path); } catch { } }
        }

        private static void TestUpdateSumsAndUrls()
        {
            string text = "# comment\r\n"
                + TestShaA.ToUpperInvariant() + "  CapsLockLite-v1.32.0-win64.zip\r\n"
                + TestShaB + " *CapsLockLite-v1.32.0-source.zip\n"
                + "1234  broken-line.zip\n"
                + "not-a-hash  also-broken.zip\n"
                + "\n";
            Dictionary<string, string> sums = UpdateService.ParseSha256Sums(text);
            Check("update sums: parses two valid entries", sums.Count == 2, sums.Count.ToString());
            Check("update sums: hash is normalized to lowercase", sums.ContainsKey("CapsLockLite-v1.32.0-win64.zip") && sums["CapsLockLite-v1.32.0-win64.zip"] == TestShaA, "");
            Check("update sums: star prefix is stripped", sums.ContainsKey("CapsLockLite-v1.32.0-source.zip") && sums["CapsLockLite-v1.32.0-source.zip"] == TestShaB, "");
            Check("update sums: empty input is empty map", UpdateService.ParseSha256Sums(null).Count == 0, "");

            Check("update url: github release asset allowed", UpdateService.IsAllowedAssetUrl("https://github.com/jiekemt/CapsLockLite/releases/download/v1.31.0/SHA256SUMS.txt"), "");
            Check("update url: gitee release asset allowed", UpdateService.IsAllowedAssetUrl("https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.31.0/CapsLockLite-v1.31.0-win64.zip"), "");
            Check("update url: Gitee manifest is read from the repository raw file",
                UpdateService.GiteeUpdateManifestUrl == "https://gitee.com/jiekemt/CapsLockLite/raw/main/update.json", UpdateService.GiteeUpdateManifestUrl);
            Check("update url: GitHub manifest raw direct URL",
                UpdateService.GitHubUpdateManifestRawUrl == "https://raw.githubusercontent.com/jiekemt/CapsLockLite/main/update.json",
                UpdateService.GitHubUpdateManifestRawUrl);
            Check("update url: GitHub manifest is read through the Contents API",
                UpdateService.GitHubUpdateManifestUrl == "https://api.github.com/repos/jiekemt/CapsLockLite/contents/update.json?ref=main", UpdateService.GitHubUpdateManifestUrl);
            Check("update url: GitHub manifest has jsDelivr fallback mirrors",
                UpdateService.GitHubUpdateManifestJsDelivrUrl == "https://gcore.jsdelivr.net/gh/jiekemt/CapsLockLite@main/update.json"
                && UpdateService.GitHubUpdateManifestJsDelivrAltUrl == "https://testingcf.jsdelivr.net/gh/jiekemt/CapsLockLite@main/update.json",
                UpdateService.GitHubUpdateManifestJsDelivrUrl);
            Check("update url: GitHub manifest order is raw, API, jsDelivr",
                string.Join("|", UpdateService.GitHubUpdateManifestUrls) == string.Join("|", new string[]
                {
                    UpdateService.GitHubUpdateManifestRawUrl,
                    UpdateService.GitHubUpdateManifestUrl,
                    UpdateService.GitHubUpdateManifestJsDelivrUrl,
                    UpdateService.GitHubUpdateManifestJsDelivrAltUrl
                }), string.Join("|", UpdateService.GitHubUpdateManifestUrls));
            Check("update url: plain http rejected", !UpdateService.IsAllowedAssetUrl("http://github.com/jiekemt/CapsLockLite"), "");
            Check("update url: foreign host rejected", !UpdateService.IsAllowedAssetUrl("https://evil.example/CapsLockLite.exe"), "");
            Check("update url: relative url rejected", !UpdateService.IsAllowedAssetUrl("/releases/download/x.zip"), "");
        }

        private static void TestUpdateCheckOffline()
        {
            Func<string, string> previous = UpdateService.TestFetcher;
            try
            {
                string giteeUrl = UpdateService.GiteeUpdateManifestUrl;
                string githubRawUrl = UpdateService.GitHubUpdateManifestRawUrl;
                string githubUrl = UpdateService.GitHubUpdateManifestUrl;
                string githubCdnUrl = UpdateService.GitHubUpdateManifestJsDelivrUrl;
                string githubCdnAltUrl = UpdateService.GitHubUpdateManifestJsDelivrAltUrl;
                string giteeManifest = "{\"version\":\"1.35.0\",\"summary\":\"自动更新与新版关于页\"}";
                string githubManifest = "{\"version\":\"1.35.0\",\"summary\":\"GitHub summary\"}";

                // Both repositories describe the same newer release; Gitee is read first
                // and supplies the summary while both hosts are offered as download sources.
                List<string> basicCalls = new List<string>();
                UpdateService.TestFetcher = delegate(string url)
                {
                    basicCalls.Add(url);
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult result = UpdateService.CheckLatest();
                Check("update check: both repository manifests report a newer release",
                    result.Success && result.UpdateAvailable && result.Release != null
                    && result.Release.VersionText == "1.35.0" && result.Release.Tag == "v1.35.0",
                    result.Release == null ? result.Error : result.Release.VersionText);
                Check("update check: GitHub raw direct succeeds without calling API or CDN",
                    basicCalls.Count == 2 && basicCalls[0] == giteeUrl && basicCalls[1] == githubRawUrl,
                    string.Join(",", basicCalls.ToArray()));
                Check("update check: release sources list Gitee first then GitHub",
                    result.Release != null && result.Release.Sources.Count == 2
                    && result.Release.Sources[0].Id == UpdateSourceIds.Gitee
                    && result.Release.Sources[1].Id == UpdateSourceIds.GitHub,
                    result.Release == null ? "" : result.Release.Sources.Count.ToString());
                string expectedGiteeZip = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.35.0/CapsLockLite-v1.35.0-win64.zip";
                string expectedGiteeSums = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.35.0/SHA256SUMS.txt";
                string expectedGithubZip = "https://github.com/jiekemt/CapsLockLite/releases/download/v1.35.0/CapsLockLite-v1.35.0-win64.zip";
                Check("update check: package URLs are built from the manifest version",
                    result.Release != null && result.Release.Sources.Count == 2
                    && result.Release.Sources[0].ZipUrl == expectedGiteeZip
                    && result.Release.Sources[0].SumsUrl == expectedGiteeSums
                    && result.Release.Sources[1].ZipUrl == expectedGithubZip,
                    result.Release == null || result.Release.Sources.Count == 0 ? "" : result.Release.Sources[0].ZipUrl);
                Check("update check: summary comes from update.json",
                    result.Release != null && result.Release.Summary == "自动更新与新版关于页",
                    result.Release == null ? "" : result.Release.Summary);

                // The higher of the two manifests wins, even if only one repo has the new version.
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl) return "{\"version\":\"1.36.0\",\"summary\":\"GitHub 更新的版本\"}";
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult higher = UpdateService.CheckLatest();
                Check("update check: higher manifest version wins",
                    higher.Success && higher.UpdateAvailable && higher.Release != null
                    && higher.Release.VersionText == "1.36.0"
                    && higher.Release.Summary == "GitHub 更新的版本",
                    higher.Release == null ? higher.Error : higher.Release.VersionText);

                // Gitee's raw file unavailable: GitHub still provides both download sources.
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) throw new InvalidOperationException("Gitee unavailable");
                    if (url == githubRawUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult githubOnly = UpdateService.CheckLatest();
                Check("update check: GitHub manifest alone is enough",
                    githubOnly.Success && githubOnly.UpdateAvailable && githubOnly.Release != null
                    && githubOnly.Release.Sources.Count == 2
                    && githubOnly.Release.Sources[0].Id == UpdateSourceIds.Gitee
                    && githubOnly.Release.Summary == "GitHub summary",
                    githubOnly.Release == null ? githubOnly.Error : githubOnly.Release.Summary);
                Check("update check: partial manifest failure is reported separately",
                    !string.IsNullOrEmpty(githubOnly.PartialError) && githubOnly.PartialError.Contains("Gitee"),
                    githubOnly.PartialError ?? "");

                // GitHub raw, Contents API and both jsDelivr mirrors unavailable:
                // Gitee's manifest is enough.
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl || url == githubUrl || url == githubCdnUrl || url == githubCdnAltUrl)
                        throw new InvalidOperationException("GitHub unavailable");
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult giteeOnly = UpdateService.CheckLatest();
                Check("update check: Gitee manifest alone is enough",
                    giteeOnly.Success && giteeOnly.UpdateAvailable && giteeOnly.Release != null
                    && giteeOnly.Release.VersionText == "1.35.0",
                    giteeOnly.Release == null ? giteeOnly.Error : giteeOnly.Release.VersionText);
                Check("update check: GitHub failure is reported separately",
                    !string.IsNullOrEmpty(giteeOnly.PartialError) && giteeOnly.PartialError.Contains("GitHub"),
                    giteeOnly.PartialError ?? "");

                // GitHub raw fails: the Contents API is tried next and is still fresh.
                List<string> apiFallbackCalls = new List<string>();
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl || url == githubUrl || url == githubCdnUrl || url == githubCdnAltUrl)
                    {
                        apiFallbackCalls.Add(url);
                        if (url == githubRawUrl) throw new InvalidOperationException("raw unavailable");
                        if (url == githubUrl) return githubManifest;
                        throw new InvalidOperationException("unexpected fallback " + url);
                    }
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult apiFallback = UpdateService.CheckLatest();
                Check("update check: GitHub raw failure falls back to the Contents API",
                    apiFallback.Success && apiFallback.UpdateAvailable
                    && string.IsNullOrEmpty(apiFallback.PartialError)
                    && apiFallbackCalls.Count == 2
                    && apiFallbackCalls[0] == githubRawUrl && apiFallbackCalls[1] == githubUrl,
                    (apiFallback.PartialError ?? "") + " calls=" + string.Join(",", apiFallbackCalls.ToArray()));

                // Raw and API both fail: jsDelivr gcore is the next fallback.
                List<string> cdnFallbackCalls = new List<string>();
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl || url == githubUrl || url == githubCdnUrl || url == githubCdnAltUrl)
                    {
                        cdnFallbackCalls.Add(url);
                        if (url == githubRawUrl || url == githubUrl)
                            throw new InvalidOperationException("direct GitHub unavailable");
                        if (url == githubCdnUrl) return githubManifest;
                        throw new InvalidOperationException("unexpected fallback " + url);
                    }
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult cdnFallback = UpdateService.CheckLatest();
                Check("update check: GitHub raw and API failure falls back to gcore jsDelivr",
                    cdnFallback.Success && cdnFallback.UpdateAvailable
                    && string.IsNullOrEmpty(cdnFallback.PartialError)
                    && cdnFallbackCalls.Count == 3
                    && cdnFallbackCalls[0] == githubRawUrl && cdnFallbackCalls[1] == githubUrl
                    && cdnFallbackCalls[2] == githubCdnUrl,
                    (cdnFallback.PartialError ?? "") + " calls=" + string.Join(",", cdnFallbackCalls.ToArray()));

                // gcore mirror fails too: testingcf is the final manifest copy.
                List<string> cdnAltCalls = new List<string>();
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return giteeManifest;
                    if (url == githubRawUrl || url == githubUrl || url == githubCdnUrl || url == githubCdnAltUrl)
                    {
                        cdnAltCalls.Add(url);
                        if (url == githubRawUrl || url == githubUrl || url == githubCdnUrl)
                            throw new InvalidOperationException("manifest mirror unavailable");
                        if (url == githubCdnAltUrl) return githubManifest;
                    }
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult cdnAlt = UpdateService.CheckLatest();
                Check("update check: testingcf jsDelivr is the final GitHub manifest fallback",
                    cdnAlt.Success && cdnAlt.UpdateAvailable
                    && string.IsNullOrEmpty(cdnAlt.PartialError)
                    && cdnAltCalls.Count == 4
                    && cdnAltCalls[0] == githubRawUrl && cdnAltCalls[1] == githubUrl
                    && cdnAltCalls[2] == githubCdnUrl && cdnAltCalls[3] == githubCdnAltUrl,
                    (cdnAlt.PartialError ?? "") + " calls=" + string.Join(",", cdnAltCalls.ToArray()));

                // Current version: no update is offered.
                string currentManifest = "{\"version\":\"" + AppInfo.Version + "\",\"summary\":\"current\"}";
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl || url == githubRawUrl) return currentManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult current = UpdateService.CheckLatest();
                Check("update check: equal manifest version means no update",
                    current.Success && !current.UpdateAvailable,
                    current.Success + "/" + current.UpdateAvailable + " " + current.Error);

                // Invalid manifest on one side is skipped with a partial error; the other side wins.
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == giteeUrl) return "{\"version\":\"1.35.0\"}";
                    if (url == githubRawUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult invalidOne = UpdateService.CheckLatest();
                Check("update check: invalid manifest falls back to the other repository",
                    invalidOne.Success && invalidOne.UpdateAvailable && invalidOne.Release != null
                    && invalidOne.Release.Summary == "GitHub summary"
                    && !string.IsNullOrEmpty(invalidOne.PartialError) && invalidOne.PartialError.Contains("update.json"),
                    invalidOne.Release == null ? invalidOne.Error : invalidOne.Release.Summary);

                UpdateService.TestFetcher = delegate(string url) { throw new InvalidOperationException("offline"); };
                UpdateCheckResult failed = UpdateService.CheckLatest();
                Check("update check: both manifests failing is a failure",
                    !failed.Success && !string.IsNullOrEmpty(failed.Error), failed.Error ?? "");
            }
            finally { UpdateService.TestFetcher = previous; }
        }

        private static bool ContainsRelative(List<UpdateFileEntry> files, string relative)
        {
            if (files == null) return false;
            for (int i = 0; i < files.Count; i++)
                if (string.Equals(files[i].RelativePath, relative, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void TestUpdaterHelpers()
        {
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-updater-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
                string detail;
                Check("updater: writable install directory accepted", SelfUpdater.CanWriteInstallDirectory(root, out detail), detail ?? "");
                Check("updater: missing install directory rejected", !SelfUpdater.CanWriteInstallDirectory(Path.Combine(root, "missing"), out detail), "");

                string manifest = Path.Combine(root, SelfUpdater.ManifestFileName);
                File.WriteAllText(manifest, "pid=12345\r\ntargetExe=C:\\x\\CapsLockLite.exe\r\nsha256=" + TestShaA + "\r\nversion=1.32.1\r\n", new UTF8Encoding(false));
                Dictionary<string, string> parsed = SelfUpdater.ReadManifest(manifest);
                Check("updater: manifest round-trips values", parsed.Count == 4 && parsed["pid"] == "12345" && parsed["sha256"] == TestShaA && parsed["version"] == "1.32.1", parsed.Count.ToString());
                bool missingThrown = false;
                try { SelfUpdater.ReadManifest(Path.Combine(root, "nope.txt")); }
                catch (FileNotFoundException) { missingThrown = true; }
                Check("updater: missing manifest is reported", missingThrown, "");

                Check("updater: relative paths inside the package are accepted and traversal rejected",
                    SelfUpdater.IsSafeRelativePath("README.md") && SelfUpdater.IsSafeRelativePath("docs\\guide.txt")
                    && !SelfUpdater.IsSafeRelativePath("../evil.txt") && !SelfUpdater.IsSafeRelativePath("..\\evil.txt")
                    && !SelfUpdater.IsSafeRelativePath("C:\\evil.txt") && !SelfUpdater.IsSafeRelativePath("docs/../evil.txt")
                    && !SelfUpdater.IsSafeRelativePath("bad:name") && !SelfUpdater.IsSafeRelativePath(""), "");

                string package = Path.Combine(root, "package");
                Directory.CreateDirectory(Path.Combine(package, "docs"));
                File.WriteAllText(Path.Combine(package, "CapsLockLite.exe"), "new-exe", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(package, "README.md"), "new-readme", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(package, "PLUGIN.md"), "new-plugin", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(package, "CapsLockLiteImeTools.cs"), "new-sample", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(package, "docs\\guide.txt"), "new-guide", new UTF8Encoding(false));
                List<UpdateFileEntry> files = SelfUpdater.CollectPackageFiles(package);
                Check("updater: package collection includes every file recursively",
                    files.Count == 5 && ContainsRelative(files, "CapsLockLite.exe") && ContainsRelative(files, "README.md")
                    && ContainsRelative(files, "PLUGIN.md") && ContainsRelative(files, "CapsLockLiteImeTools.cs")
                    && ContainsRelative(files, "docs\\guide.txt"), files.Count.ToString());
                string exeHash = "";
                for (int i = 0; i < files.Count; i++)
                    if (files[i].RelativePath == "CapsLockLite.exe") exeHash = files[i].Sha256;
                Check("updater: collected package hashes match disk",
                    exeHash == DriverInstaller.Sha256OfFile(Path.Combine(package, "CapsLockLite.exe")).ToLowerInvariant(), exeHash);

                UpdateStageResult stage = new UpdateStageResult();
                stage.Success = true;
                stage.PackageDirectory = package;
                stage.Files = files;
                stage.ExePath = Path.Combine(package, "CapsLockLite.exe");
                stage.ExeSha256 = exeHash;
                string launchManifest = SelfUpdater.BuildLaunchManifest(12345, Path.Combine(root, "install", "CapsLockLite.exe"), stage, "1.33.0");
                string manifestPath = Path.Combine(root, "helper-manifest.txt");
                File.WriteAllText(manifestPath, launchManifest, new UTF8Encoding(false));
                Dictionary<string, string> manifestValues = SelfUpdater.ReadManifest(manifestPath);
                List<UpdateFileEntry> listed = SelfUpdater.ReadManifestFiles(manifestValues);
                Check("updater: helper manifest lists every package file",
                    manifestValues.ContainsKey("fileCount") && manifestValues["fileCount"] == "5" && listed != null && listed.Count == 5, listed == null ? "null" : listed.Count.ToString());
                Check("updater: helper manifest round-trips every file entry",
                    listed != null && ContainsRelative(listed, "CapsLockLite.exe") && ContainsRelative(listed, "README.md")
                    && ContainsRelative(listed, "PLUGIN.md") && ContainsRelative(listed, "CapsLockLiteImeTools.cs")
                    && ContainsRelative(listed, "docs\\guide.txt"), listed == null ? "null" : listed.Count.ToString());

                string install = Path.Combine(root, "install");
                Directory.CreateDirectory(install);
                File.WriteAllText(Path.Combine(install, "CapsLockLite.exe"), "old-exe", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(install, "README.md"), "old-readme", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(install, "PLUGIN.md"), "old-plugin", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(install, "user-config.txt"), "keep-user", new UTF8Encoding(false));
                string backup = Path.Combine(root, "backup");
                SelfUpdater.ApplyPackageFiles(install, files, backup);
                Check("updater: apply replaces every file from the package",
                    File.ReadAllText(Path.Combine(install, "CapsLockLite.exe")) == "new-exe"
                    && File.ReadAllText(Path.Combine(install, "README.md")) == "new-readme"
                    && File.ReadAllText(Path.Combine(install, "PLUGIN.md")) == "new-plugin"
                    && File.ReadAllText(Path.Combine(install, "CapsLockLiteImeTools.cs")) == "new-sample"
                    && File.ReadAllText(Path.Combine(install, "docs\\guide.txt")) == "new-guide", "");
                Check("updater: apply leaves files outside the package untouched",
                    File.ReadAllText(Path.Combine(install, "user-config.txt")) == "keep-user", "");

                SelfUpdater.RestorePackageBackup(install, files, backup);
                Check("updater: restore brings back every replaced file",
                    File.ReadAllText(Path.Combine(install, "CapsLockLite.exe")) == "old-exe"
                    && File.ReadAllText(Path.Combine(install, "README.md")) == "old-readme"
                    && File.ReadAllText(Path.Combine(install, "PLUGIN.md")) == "old-plugin", "");
                Check("updater: rollback removes newly added package files and empty folders",
                    !File.Exists(Path.Combine(install, "CapsLockLiteImeTools.cs"))
                    && !File.Exists(Path.Combine(install, "docs\\guide.txt"))
                    && !Directory.Exists(Path.Combine(install, "docs"))
                    && File.ReadAllText(Path.Combine(install, "user-config.txt")) == "keep-user", "");

                string failingInstall = Path.Combine(root, "install-failure");
                Directory.CreateDirectory(failingInstall);
                File.WriteAllText(Path.Combine(failingInstall, "CapsLockLite.exe"), "old-exe", new UTF8Encoding(false));
                Directory.CreateDirectory(Path.Combine(failingInstall, "README.md"));
                bool failedAsExpected = false;
                try { SelfUpdater.ApplyPackageFiles(failingInstall, files, Path.Combine(root, "backup-failure")); }
                catch (IOException) { failedAsExpected = true; }
                Check("updater: a mid-replacement failure rolls back earlier files",
                    failedAsExpected && File.ReadAllText(Path.Combine(failingInstall, "CapsLockLite.exe")) == "old-exe", "");

                File.WriteAllText(Path.Combine(package, "README.md"), "tampered", new UTF8Encoding(false));
                bool tamperRejected = false;
                try { SelfUpdater.ApplyPackageFiles(install, files, Path.Combine(root, "backup-tamper")); }
                catch (InvalidDataException) { tamperRejected = true; }
                Check("updater: a changed staged file is rejected before replacing anything",
                    tamperRejected && File.ReadAllText(Path.Combine(install, "CapsLockLite.exe")) == "old-exe"
                    && File.ReadAllText(Path.Combine(install, "README.md")) == "old-readme", "");
            }
            finally { try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { } }
        }

        private static GitHubHttpResponse MarketTestText(string body)
        {
            GitHubHttpResponse response = new GitHubHttpResponse();
            response.StatusCode = 200;
            response.Bytes = Encoding.UTF8.GetBytes(body ?? "");
            response.ETag = "\"market-test\"";
            return response;
        }

        private static GitHubHttpResponse MarketTestStatus(int status, long reset)
        {
            GitHubHttpResponse response = new GitHubHttpResponse();
            response.StatusCode = status;
            response.RateLimitRemaining = 0;
            response.RateLimitResetUnix = reset;
            response.RetryAfter = "60";
            return response;
        }

        private static void MarketTestRegister(Dictionary<string, GitHubHttpResponse> responses,
            string rawUrl, string text)
        {
            GitHubHttpResponse response = MarketTestText(text);
            responses[rawUrl] = response;
            string apiUrl = PluginMarketService.ContentsApiUrl(rawUrl);
            if (!string.IsNullOrEmpty(apiUrl)) responses[apiUrl] = response;
        }

        private static string MarketTestPluginSource(string id, string name, string version, bool throwOnCreate)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("using System;");
            text.AppendLine("using CapsLockLite;");
            text.AppendLine("namespace CapsLockLite.Plugins.SelfTestMarket");
            text.AppendLine("{");
            text.AppendLine("    public sealed class MarketPlugin : IPlugin");
            text.AppendLine("    {");
            text.AppendLine("        public string Id { get { return \"" + id + "\"; } }");
            text.AppendLine("        public string Name { get { return \"" + name + "\"; } }");
            text.AppendLine("        public string Version { get { return \"" + version + "\"; } }");
            text.AppendLine("        public string Author { get { return \"SelfTest\"; } }");
            text.AppendLine("        public string Description { get { return \"Market test plugin\"; } }");
            text.AppendLine("        public IPluginAction[] CreateActions()");
            text.AppendLine("        {");
            if (throwOnCreate)
                text.AppendLine("            throw new InvalidOperationException(\"selftest market failure\");");
            else
                text.AppendLine("            return new IPluginAction[] { new MarketAction() };");
            text.AppendLine("        }");
            text.AppendLine("    }");
            text.AppendLine("    internal sealed class MarketAction : IPluginAction");
            text.AppendLine("    {");
            text.AppendLine("        public string Id { get { return \"run\"; } }");
            text.AppendLine("        public string Category { get { return \"SelfTest\"; } }");
            text.AppendLine("        public string Name { get { return \"Run\"; } }");
            text.AppendLine("        public string Description { get { return \"Run\"; } }");
            text.AppendLine("        public ActionParamKind ParamKind { get { return ActionParamKind.None; } }");
            text.AppendLine("        public string DefaultParam { get { return \"\"; } }");
            text.AppendLine("        public bool Repeatable { get { return false; } }");
            text.AppendLine("        public void Execute(PluginContext context) { context.Report(\"ok\"); }");
            text.AppendLine("    }");
            text.AppendLine("}");
            return text.ToString();
        }

        private static string MarketTestWriteSource(string directory, string id, string name, string version, bool throwOnCreate)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "plugin.cs");
            File.WriteAllText(path, MarketTestPluginSource(id, name, version, throwOnCreate), new UTF8Encoding(false));
            return path;
        }

        private static MarketPluginInfo MarketTestInfo(MarketRegistryEntry entry, string id, string version,
            string sourceSha, string minHost, string iconSha)
        {
            MarketPluginInfo info = new MarketPluginInfo();
            info.Entry = entry;
            info.ReleaseTag = "v" + version;
            info.Manifest = new MarketPluginManifest();
            info.Manifest.SchemaVersion = 1;
            info.Manifest.Id = id;
            info.Manifest.Name = entry.Name;
            info.Manifest.Version = version;
            info.Manifest.Author = "Acme";
            info.Manifest.Description = "Demo plugin";
            info.Manifest.License = "MIT";
            info.Manifest.MinHostVersion = minHost;
            info.Manifest.SourceSha256 = sourceSha;
            info.Manifest.IconSha256 = iconSha ?? "";
            string baseUrl = "https://raw.githubusercontent.com/" + entry.Owner + "/" + entry.RepoName + "/v" + version + "/";
            info.ManifestUrl = baseUrl + "plugin.json";
            info.SourceUrl = baseUrl + "plugin.cs";
            return info;
        }

        private static PluginStatus MarketTestFindPlugin(string id)
        {
            PluginStatus[] snapshot = PluginRuntime.SnapshotPlugins();
            for (int i = 0; i < snapshot.Length; i++)
                if (snapshot[i] != null && string.Equals(snapshot[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return snapshot[i];
            return null;
        }

        private static string MarketTestRegistryEntry(string name, string slug, string id, string version,
            string sourceSha, string publishedAt, string starsJson, string iconJson)
        {
            return "{\"name\":\"" + name + "\",\"repo\":\"https://github.com/acme/capslocklite-plugin-" + slug
                + "\",\"added_at\":\"2026-12-29T12:00:00Z\",\"stars\":" + starsJson
                + ",\"id\":\"" + id + "\",\"version\":\"" + version
                + "\",\"author\":\"Acme\",\"description\":\"Demo plugin\",\"license\":\"MIT\","
                + "\"min_host_version\":\"1.0.0\",\"source_sha256\":\"" + sourceSha
                + "\",\"published_at\":\"" + publishedAt + "\",\"icon\":" + iconJson + "}";
        }

        private static void TestPluginMarketService()
        {
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-market-" + Guid.NewGuid().ToString("N"));
            Func<string, Dictionary<string, string>, GitHubHttpResponse> previous = GitHubHttp.TestFetcher;
            try
            {
                Directory.CreateDirectory(root);
                Check("market: raw registry URL maps to the Contents API",
                    PluginMarketService.ContentsApiUrl(PluginMarketService.RegistryUrl)
                    == "https://api.github.com/repos/jiekemt/CapsLockLite-Plugins/contents/plugins.json?ref=main",
                    PluginMarketService.ContentsApiUrl(PluginMarketService.RegistryUrl) ?? "null");
                Check("market: raw source URL maps to the Contents API",
                    PluginMarketService.ContentsApiUrl("https://raw.githubusercontent.com/acme/capslocklite-plugin-demo/v1.2.3/plugin.cs")
                    == "https://api.github.com/repos/acme/capslocklite-plugin-demo/contents/plugin.cs?ref=v1.2.3",
                    PluginMarketService.ContentsApiUrl("https://raw.githubusercontent.com/acme/capslocklite-plugin-demo/v1.2.3/plugin.cs") ?? "null");
                Check("market: raw URL maps to jsDelivr CDN fallback",
                    PluginMarketService.JsDelivrUrls(PluginMarketService.RegistryUrl).Length == 2
                    && PluginMarketService.JsDelivrUrls(PluginMarketService.RegistryUrl)[0]
                        == "https://gcore.jsdelivr.net/gh/jiekemt/CapsLockLite-Plugins@main/plugins.json",
                    PluginMarketService.JsDelivrUrls(PluginMarketService.RegistryUrl).Length == 0 ? "none" : PluginMarketService.JsDelivrUrls(PluginMarketService.RegistryUrl)[0]);
                const string id = "com.selftest.marketinfo";
                const string name = "Demo Plugin";
                string source = MarketTestPluginSource(id, name, "1.2.3", false);
                string sourceHash = PluginMarketService.HashBytes(Encoding.UTF8.GetBytes(source));
                string testIcon = "{\"viewBox\":64,\"stroke\":4.2,\"shapes\":["
                    + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"tint\"},"
                    + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"stroke\"},"
                    + "{\"type\":\"circle\",\"cx\":24,\"cy\":20,\"r\":2.4,\"paint\":\"solid\"},"
                    + "{\"type\":\"line\",\"points\":[[27,51],[37,51]],\"paint\":\"stroke\"}]}";
                string valid = MarketTestRegistryEntry(name, "demo", id, "1.2.3", sourceHash,
                    "2026-12-29T01:02:03Z", "42", testIcon);
                string badStars = MarketTestRegistryEntry("Bad Stars", "badstars", "com.selftest.badstars", "1.0.0",
                    TestShaA, "2026-12-29T01:02:03Z", "-1", testIcon);
                string badSha = MarketTestRegistryEntry("Bad Sha", "badsha", "com.selftest.badsha", "1.0.0",
                    "not-a-hash", "2026-12-29T01:02:03Z", "1", testIcon);
                string badVersion = MarketTestRegistryEntry("Bad Version", "badversion", "com.selftest.badversion", "1.0",
                    TestShaA, "2026-12-29T01:02:03Z", "1", testIcon);
                string duplicateId = MarketTestRegistryEntry("Duplicate Id", "dupid", id, "2.0.0",
                    TestShaA, "2026-12-29T01:02:03Z", "1", testIcon);
                string duplicateName = MarketTestRegistryEntry(name, "demo2", "com.selftest.duplicatename", "1.0.0",
                    TestShaA, "2026-12-29T01:02:03Z", "1", testIcon);
                string badIcon = MarketTestRegistryEntry("Bad Icon", "badicon", "com.selftest.badicon", "1.0.0",
                    TestShaA, "2026-12-29T01:02:03Z", "1", "{\"viewBox\":64,\"stroke\":4.2,\"shapes\":[]}");
                string registryJson = "{\"schema_version\":2,\"plugins\":[" + valid + "," + duplicateName + "," + badStars + "," + badSha
                    + "," + badVersion + "," + duplicateId + "," + badIcon + "," + valid + "]}";
                string sourceUrl = "https://raw.githubusercontent.com/acme/capslocklite-plugin-demo/v1.2.3/plugin.cs";
                Dictionary<string, GitHubHttpResponse> responses = new Dictionary<string, GitHubHttpResponse>(StringComparer.OrdinalIgnoreCase);
                MarketTestRegister(responses, PluginMarketService.RegistryUrl, registryJson);
                MarketTestRegister(responses, sourceUrl, source);
                int calls = 0;
                List<string> requestedUrls = new List<string>();
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    calls++;
                    requestedUrls.Add(url);
                    GitHubHttpResponse found;
                    if (!responses.TryGetValue(url, out found)) throw new GitHubHttpException(404, "unexpected request " + url);
                    return found;
                };

                PluginMarketService service = new PluginMarketService(Path.Combine(root, "svc1"));
                MarketCatalogResult first = service.LoadCatalog(false);
                Check("market: catalog loads complete embedded entries and skips invalid rows",
                    first.Success && first.Plugins.Count == 1 && !string.IsNullOrEmpty(first.Warning),
                    first.Error + " " + first.Warning + " count=" + first.Plugins.Count);
                Check("market: duplicate display names are skipped with the conflicting name in the warning",
                    first.Success && first.Warning != null && first.Warning.IndexOf("Demo Plugin", StringComparison.Ordinal) >= 0
                    && first.Warning.IndexOf("重名", StringComparison.Ordinal) >= 0, first.Warning);
                MarketPluginInfo info = first.Plugins.Count > 0 ? first.Plugins[0] : null;
                Check("market: version, stars and manifest are read from plugins.json alone",
                    info != null && info.Stars.HasValue && info.Stars.Value == 42 && info.ReleaseTag == "v1.2.3"
                    && info.ReleasePublishedUnix == DateTimeOffset.Parse("2026-12-29T01:02:03Z").ToUnixTimeSeconds()
                    && info.Manifest != null && info.Manifest.Id == id && info.Manifest.Version == "1.2.3"
                    && info.Manifest.Author == "Acme" && info.Manifest.Description == "Demo plugin"
                    && info.Manifest.License == "MIT" && info.Manifest.MinHostVersion == "1.0.0"
                    && info.Manifest.SourceSha256 == sourceHash && info.State == MarketInstallState.Available,
                    info == null ? "null" : (info.Error + " stars=" + info.Stars + " state=" + info.State));
                Check("market: added_at is parsed as UTC listing time",
                    info != null && info.Entry != null && info.Entry.AddedAtUnix == DateTimeOffset.Parse("2026-12-29T12:00:00Z").ToUnixTimeSeconds(),
                    info == null || info.Entry == null ? "null" : info.Entry.AddedAtUnix.ToString());
                Check("market: first load uses exactly one plugins.json request", calls == 1, calls.ToString());
                Check("market: registry is fetched from the raw direct URL first",
                    requestedUrls.Count == 1
                    && requestedUrls[0] == PluginMarketService.RegistryUrl,
                    requestedUrls.Count == 0 ? "no request" : requestedUrls[0]);
                Check("market: inline vector icon is available without another request",
                    info != null && info.Entry != null && info.Entry.Icon != null
                    && info.Entry.Icon.ViewBox == 64 && info.Entry.Icon.Shapes.Count == 4
                    && info.Entry.Icon.Shapes[0].Paint == "tint" && info.Entry.Icon.Shapes[1].Paint == "stroke"
                    && info.Entry.Icon.Shapes[2].Type == "circle" && info.Entry.Icon.Shapes[3].Points.Count == 2,
                    info == null || info.Entry == null || info.Entry.Icon == null ? "missing icon" : info.Entry.Icon.Shapes.Count.ToString());
                Check("market: install source URL is pinned to the approved version tag",
                    info != null && info.SourceUrl == sourceUrl, info == null ? "null" : info.SourceUrl);
                MarketCatalogResult second = service.LoadCatalog(false);
                Check("market: second load is served from cache without requests",
                    second.Success && second.FromCache && calls == 1 && second.Plugins.Count == 1,
                    "calls=" + calls + " fromCache=" + second.FromCache);
                MarketCatalogResult cachedOnly = new PluginMarketService(Path.Combine(root, "svc1")).LoadCatalogCached();
                Check("market: cached-only catalog also needs no request",
                    cachedOnly.Success && cachedOnly.FromCache && cachedOnly.Plugins.Count == 1 && calls == 1,
                    "calls=" + calls + " count=" + cachedOnly.Plugins.Count + " " + cachedOnly.Error);
                Check("market: network refresh is distinguished from cached catalog reads",
                    first.Refreshed && !second.Refreshed && !cachedOnly.Refreshed,
                    "first=" + first.Refreshed + " second=" + second.Refreshed + " cached=" + cachedOnly.Refreshed);

                string downloadError = null;
                string downloaded = info == null ? null : service.DownloadSource(info, out downloadError);
                Check("market: source download verifies the registry SHA-256",
                    downloaded != null && File.Exists(downloaded) && Path.GetFileName(downloaded) == "plugin.cs"
                    && PluginMarketService.HashBytes(File.ReadAllBytes(downloaded)) == sourceHash && calls == 2,
                    downloadError ?? ("calls=" + calls));
                Check("market: plugin source is fetched from the raw direct URL first",
                    requestedUrls.Count == 2
                    && requestedUrls[1] == sourceUrl,
                    requestedUrls.Count < 2 ? "no request" : requestedUrls[1]);
                if (downloaded != null)
                {
                    string downloadDir = Path.GetDirectoryName(downloaded);
                    service.DiscardDownload(downloaded);
                    Check("market: discarded download removes its temp directory", !File.Exists(downloaded) && !Directory.Exists(downloadDir), "");
                }

                Check("market: missing icon falls back to first Unicode character",
                    PluginMarketService.FallbackIconText("  中文插件", "") == "中"
                    && PluginMarketService.FallbackIconText("😀插件", "") == "😀"
                    && PluginMarketService.FallbackIconText("", "com.example.demo") == "c"
                    && PluginMarketService.FallbackIconText("   ", "  ") == "?", "");

                service.RecordInstalled(info);
                PluginMarketService reopened = new PluginMarketService(Path.Combine(root, "svc1"));
                MarketInstallRecord record = reopened.GetInstallRecord(id);
                Check("market: install record round-trips in the data directory",
                    record != null && record.Repo == info.Entry.FullName && record.Tag == "v1.2.3"
                    && record.Version == "1.2.3" && record.SourceSha256 == sourceHash,
                    record == null ? "null" : record.Repo + " " + record.Version);
                reopened.RemoveInstallRecord(id);
                Check("market: removing install record persists", new PluginMarketService(Path.Combine(root, "svc1")).GetInstallRecord(id) == null, "");

                MarketTestRegister(responses, sourceUrl, "tampered source");
                string tamperError = null;
                string tampered = service.DownloadSource(info, out tamperError);
                Check("market: tampered source is rejected before install",
                    tampered == null && !string.IsNullOrEmpty(tamperError) && tamperError.Contains("SHA-256"),
                    tamperError ?? "");
                MarketTestRegister(responses, sourceUrl, source);

                MarketTestRegister(responses, PluginMarketService.RegistryUrl, "{\"schema_version\":1,\"plugins\":[]}");
                MarketCatalogResult legacy = new PluginMarketService(Path.Combine(root, "svc-legacy")).LoadCatalog(false);
                Check("market: old schema v1 registry is rejected with an upgrade hint",
                    !legacy.Success && !string.IsNullOrEmpty(legacy.Error) && legacy.Error.Contains("升级"),
                    legacy.Error);
                MarketTestRegister(responses, PluginMarketService.RegistryUrl, registryJson);
                int beforeUpgrade = calls;
                MarketCatalogResult upgraded = new PluginMarketService(Path.Combine(root, "svc-legacy")).LoadCatalog(false);
                Check("market: stale cached v1 registry is bypassed once after client upgrade",
                    upgraded.Success && upgraded.Plugins.Count == 1 && !upgraded.FromCache && calls - beforeUpgrade == 1,
                    upgraded.Error + " calls=" + (calls - beforeUpgrade) + " fromCache=" + upgraded.FromCache);

                long reset = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    return MarketTestStatus(429, reset);
                };
                MarketCatalogResult limited = service.LoadCatalog(true);
                Check("market: rate limit falls back to cached data with a notice",
                    limited.Success && limited.Plugins.Count == 1 && !string.IsNullOrEmpty(limited.Warning)
                    && limited.Warning.Contains("速率"),
                    limited.Error + " | " + limited.Warning);
                MarketCatalogResult noCache = new PluginMarketService(Path.Combine(root, "svc-nocache")).LoadCatalog(false);
                Check("market: rate limit without cache reports failure",
                    !noCache.Success && !string.IsNullOrEmpty(noCache.Error) && noCache.Error.Contains("速率"),
                    noCache.Error);

                string stateData = Path.Combine(root, "svc-state");
                PluginMarketService stateService = new PluginMarketService(stateData);
                MarketRegistryEntry stateEntry = new MarketRegistryEntry();
                stateEntry.Name = "State Plugin";
                stateEntry.Repo = "https://github.com/acme/capslocklite-plugin-state";
                stateEntry.Owner = "acme";
                stateEntry.RepoName = "capslocklite-plugin-state";
                MarketPluginInfo stateInfo = MarketTestInfo(stateEntry, "com.selftest.state", "1.0.0", TestShaA, "1.0.0", "");
                stateService.RecordInstalled(stateInfo);
                string stateFile = Path.Combine(root, "installed-state.cs");
                File.WriteAllText(stateFile, "source", new UTF8Encoding(false));
                PluginStatus runtimeStatus = new PluginStatus();
                runtimeStatus.Id = "com.selftest.state";
                runtimeStatus.FilePath = stateFile;
                runtimeStatus.Hash = TestShaA;
                runtimeStatus.Version = "1.0.0";
                runtimeStatus.Trusted = false;
                runtimeStatus.Error = "";
                stateInfo.Manifest.Version = "2.0.0";
                stateInfo.Manifest.SourceSha256 = TestShaB;
                stateService.RefreshStates(new List<MarketPluginInfo> { stateInfo }, new PluginStatus[] { runtimeStatus });
                Check("market: untrusted plugin is reinstall, never auto-update",
                    stateInfo.State == MarketInstallState.Reinstall, stateInfo.State.ToString());
                runtimeStatus.Trusted = true;
                stateService.RefreshStates(new List<MarketPluginInfo> { stateInfo }, new PluginStatus[] { runtimeStatus });
                Check("market: trusted loaded older plugin offers update",
                    stateInfo.State == MarketInstallState.UpdateAvailable, stateInfo.State.ToString());
                stateInfo.Manifest.MinHostVersion = "99.0.0";
                stateService.RefreshStates(new List<MarketPluginInfo> { stateInfo }, new PluginStatus[] { runtimeStatus });
                Check("market: plugin requiring newer host is blocked",
                    stateInfo.State == MarketInstallState.HostTooOld, stateInfo.State.ToString());
                runtimeStatus.Trusted = false;
                stateInfo.Manifest.MinHostVersion = "1.0.0";
                stateService.RefreshStates(new List<MarketPluginInfo> { stateInfo }, new PluginStatus[] { runtimeStatus });
                Check("market: untrusted update is again downgraded to explicit reinstall",
                    stateInfo.State == MarketInstallState.Reinstall, stateInfo.State.ToString());

                // If the raw direct URL fails, the Contents API is the fresh fallback.
                string fallbackRoot = Path.Combine(root, "svc-raw-fallback");
                int fallbackCalls = 0;
                bool apiTried = false;
                string registryApiUrl = PluginMarketService.ContentsApiUrl(PluginMarketService.RegistryUrl);
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    fallbackCalls++;
                    if (url == PluginMarketService.RegistryUrl) throw new GitHubHttpException(500, "raw direct unavailable");
                    if (url == registryApiUrl)
                    {
                        apiTried = true;
                        return MarketTestText(registryJson);
                    }
                    throw new GitHubHttpException(404, "unexpected request " + url);
                };
                MarketCatalogResult rawFallback = new PluginMarketService(fallbackRoot).LoadCatalog(false);
                Check("market: Contents API takes over when the raw direct URL fails",
                    rawFallback.Success && rawFallback.Plugins.Count == 1 && apiTried && fallbackCalls == 2,
                    rawFallback.Error + " calls=" + fallbackCalls);

                // If both raw direct and the Contents API fail, use the jsDelivr mirror last.
                string registryCdnUrl = PluginMarketService.JsDelivrUrls(PluginMarketService.RegistryUrl)[0];
                long cdnReset = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600;
                int cdnCalls = 0;
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    cdnCalls++;
                    if (url == PluginMarketService.RegistryUrl) throw new GitHubHttpException(500, "raw direct unavailable");
                    if (url == registryApiUrl) return MarketTestStatus(403, cdnReset);
                    if (url == registryCdnUrl) return MarketTestText(registryJson);
                    throw new GitHubHttpException(404, "unexpected request " + url);
                };
                MarketCatalogResult cdnCatalog = new PluginMarketService(Path.Combine(root, "svc-cdn-fallback")).LoadCatalog(false);
                Check("market: jsDelivr is the final fallback after raw and rate-limited Contents API",
                    cdnCatalog.Success && cdnCatalog.Plugins.Count == 1 && cdnCalls == 3
                    && (cdnCatalog.Warning == null || !cdnCatalog.Warning.Contains("速率")),
                    cdnCatalog.Error + " calls=" + cdnCalls + " warning=" + (cdnCatalog.Warning ?? ""));

                string sourceApiUrl = PluginMarketService.ContentsApiUrl(sourceUrl);
                string sourceCdnUrl = PluginMarketService.JsDelivrUrls(sourceUrl)[0];
                int sourceCdnCalls = 0;
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    sourceCdnCalls++;
                    if (url == sourceUrl) throw new GitHubHttpException(500, "raw direct unavailable");
                    if (url == sourceApiUrl) return MarketTestStatus(403, cdnReset);
                    if (url == sourceCdnUrl) return MarketTestText(source);
                    throw new GitHubHttpException(404, "unexpected request " + url);
                };
                string sourceCdnError = null;
                string cdnSourceFile = info == null ? null : service.DownloadSource(info, out sourceCdnError);
                Check("market: plugin source uses jsDelivr after raw and rate-limited API fail",
                    cdnSourceFile != null && File.Exists(cdnSourceFile) && sourceCdnCalls == 3
                    && string.IsNullOrEmpty(sourceCdnError),
                    sourceCdnError ?? ("calls=" + sourceCdnCalls));
                if (cdnSourceFile != null) service.DiscardDownload(cdnSourceFile);
            }
            finally
            {
                GitHubHttp.TestFetcher = previous;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        private static MarketPluginInfo MarketTestSortInfo(string name, string slug, int? stars,
            long updatedUnix, long addedUnix, int registryIndex)
        {
            MarketRegistryEntry entry = new MarketRegistryEntry();
            entry.Name = name;
            entry.Owner = "acme";
            entry.RepoName = "capslocklite-plugin-" + slug;
            entry.Repo = "https://github.com/acme/" + entry.RepoName;
            entry.AddedAtUnix = addedUnix;
            entry.RegistryIndex = registryIndex;
            MarketPluginInfo info = new MarketPluginInfo();
            info.Entry = entry;
            info.Stars = stars;
            info.ReleasePublishedUnix = updatedUnix;
            return info;
        }

        private static string MarketTestSortOrder(List<MarketPluginInfo> list, MarketSortField field, bool descending)
        {
            List<MarketPluginInfo> sorted = new List<MarketPluginInfo>(list);
            sorted.Sort(delegate(MarketPluginInfo left, MarketPluginInfo right)
            {
                return PluginMarketService.CompareForSort(left, right, field, descending);
            });
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (i > 0) text.Append(",");
                text.Append(sorted[i].Entry.Name);
            }
            return text.ToString();
        }

        private static void TestMarketSingleRequestCatalog()
        {
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-market-catalog-" + Guid.NewGuid().ToString("N"));
            Func<string, Dictionary<string, string>, GitHubHttpResponse> previous = GitHubHttp.TestFetcher;
            try
            {
                Directory.CreateDirectory(root);
                const int pluginCount = 40;
                string testIcon = "{\"viewBox\":64,\"stroke\":4.2,\"shapes\":[{\"type\":\"line\",\"points\":[[12,12],[52,52]],\"paint\":\"stroke\"}]}";
                StringBuilder registry = new StringBuilder("{\"schema_version\":2,\"plugins\":[");
                for (int i = 0; i < pluginCount; i++)
                {
                    if (i > 0) registry.Append(",");
                    string n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    registry.Append(MarketTestRegistryEntry("Catalog " + n, "catalog-" + n, "com.selftest.catalog" + n,
                        "1.2." + n, TestShaA, "2026-12-29T00:00:00Z", n, testIcon));
                }
                registry.Append("]}");
                Dictionary<string, GitHubHttpResponse> responses = new Dictionary<string, GitHubHttpResponse>(StringComparer.OrdinalIgnoreCase);
                MarketTestRegister(responses, PluginMarketService.RegistryUrl, registry.ToString());
                int calls = 0;
                int active = 0;
                int maxActive = 0;
                object gate = new object();
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    lock (gate) { calls++; active++; if (active > maxActive) maxActive = active; }
                    try
                    {
                        GitHubHttpResponse found;
                        if (!responses.TryGetValue(url, out found)) throw new GitHubHttpException(404, "unexpected request " + url);
                        return found;
                    }
                    finally { lock (gate) active--; }
                };
                PluginMarketService service = new PluginMarketService(Path.Combine(root, "svc"));
                MarketCatalogResult result = service.LoadCatalog(false);
                bool ordered = result.Success && result.Plugins.Count == pluginCount;
                if (ordered)
                {
                    for (int i = 0; i < pluginCount; i++)
                    {
                        MarketPluginInfo item = result.Plugins[i];
                        string n = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        ordered = item.Entry.Name == "Catalog " + n
                            && item.Manifest != null && item.Manifest.Id == "com.selftest.catalog" + n
                            && item.Manifest.Version == "1.2." + n
                            && item.Stars.HasValue && item.Stars.Value == i
                            && item.State == MarketInstallState.Available;
                        if (!ordered) break;
                    }
                }
                Check("market: a 40-plugin catalog is rendered from a single plugins.json request",
                    result.Success && calls == 1 && maxActive == 1 && ordered,
                    "success=" + result.Success + " calls=" + calls + " maxActive=" + maxActive + " plugins=" + result.Plugins.Count + " error=" + result.Error);
                Check("market: cached snapshot round-trips all embedded entries",
                    new PluginMarketService(Path.Combine(root, "svc")).LoadCatalogCached().Plugins.Count == pluginCount && calls == 1,
                    "calls=" + calls);
                service.RecordInstalled(result.Plugins[0]);
                int before = calls;
                MarketCatalogResult updates = service.CheckInstalledUpdates(true);
                Check("market: installed-update check also reads only plugins.json",
                    updates.Success && calls - before == 1,
                    "success=" + updates.Success + " delta=" + (calls - before) + " error=" + updates.Error);
            }
            finally
            {
                GitHubHttp.TestFetcher = previous;
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
        }

        private static void TestMarketSorting()
        {
            List<MarketPluginInfo> list = new List<MarketPluginInfo>();
            list.Add(MarketTestSortInfo("A", "a", 10, 100, 300, 0));
            list.Add(MarketTestSortInfo("B", "b", 50, 300, 100, 1));
            list.Add(MarketTestSortInfo("C", "c", null, 200, 200, 2));
            list.Add(MarketTestSortInfo("D", "d", 5, 0, 0, 3));
            list.Add(MarketTestSortInfo("E", "e", 10, 0, 0, 4));
            list.Add(MarketTestSortInfo("F", "f", 10, 0, 0, 5));

            Check("market sort: listed time descending is the default",
                MarketTestSortOrder(list, MarketSortField.ListedAt, true) == "A,C,B,D,E,F",
                MarketTestSortOrder(list, MarketSortField.ListedAt, true));
            Check("market sort: listed time ascending keeps missing entries last",
                MarketTestSortOrder(list, MarketSortField.ListedAt, false) == "B,C,A,D,E,F",
                MarketTestSortOrder(list, MarketSortField.ListedAt, false));
            Check("market sort: stars descending",
                MarketTestSortOrder(list, MarketSortField.Stars, true) == "B,A,E,F,D,C",
                MarketTestSortOrder(list, MarketSortField.Stars, true));
            Check("market sort: stars ascending keeps missing entries last",
                MarketTestSortOrder(list, MarketSortField.Stars, false) == "D,A,E,F,B,C",
                MarketTestSortOrder(list, MarketSortField.Stars, false));
            Check("market sort: update time descending uses release time",
                MarketTestSortOrder(list, MarketSortField.UpdatedAt, true) == "B,C,A,D,E,F",
                MarketTestSortOrder(list, MarketSortField.UpdatedAt, true));
            Check("market sort: update time ascending keeps missing entries last",
                MarketTestSortOrder(list, MarketSortField.UpdatedAt, false) == "A,C,B,D,E,F",
                MarketTestSortOrder(list, MarketSortField.UpdatedAt, false));
        }

        private static void TestPluginIdentityOrdering()
        {
            string root = PluginRuntime.PluginDirectory;
            PluginStatus a = new PluginStatus();
            a.Id = "com.selftest.identity.a"; a.FileName = "plugin.cs"; a.Error = "";
            a.FilePath = Path.Combine(root, "com.selftest.identity.a", "plugin.cs");
            PluginStatus b = new PluginStatus();
            b.Id = "com.selftest.identity.b"; b.FileName = "plugin.cs"; b.Error = "";
            b.FilePath = Path.Combine(root, "com.selftest.identity.b", "plugin.cs");
            PluginStatus duplicate = new PluginStatus();
            duplicate.Id = a.Id; duplicate.FileName = "plugin.cs"; duplicate.Error = "插件 Id 与另一个插件重复。";
            duplicate.FilePath = Path.Combine(root, "com.selftest.identity.a-copy", "plugin.cs");
            PluginStatus untrusted = new PluginStatus();
            untrusted.Id = ""; untrusted.FileName = "plugin.cs"; untrusted.Error = "插件未信任。";
            untrusted.FilePath = Path.Combine(root, "staging", "plugin.cs");
            List<PluginStatus> source = new List<PluginStatus> { a, b, duplicate, untrusted };
            string keyA = MainForm.PluginOrderKey(a);
            string keyB = MainForm.PluginOrderKey(b);
            string keyDup = MainForm.PluginOrderKey(duplicate);
            string keyUntrusted = MainForm.PluginOrderKey(untrusted);
            Check("plugin identity: loaded plugins are keyed by unique Id despite identical plugin.cs names",
                keyA == a.Id && keyB == b.Id && keyA != keyB && keyDup != keyA && keyDup.StartsWith("file:")
                && keyUntrusted.StartsWith("file:") && keyDup != keyUntrusted,
                keyA + " | " + keyB + " | " + keyDup + " | " + keyUntrusted);
            List<PluginStatus> all = MainForm.OrderPluginsForDisplay(source, new List<string> { "plugin.cs" });
            Check("plugin identity: legacy filename order keeps every same-named plugin visible",
                all.Count == 4 && ReferenceEquals(all[0], a) && ReferenceEquals(all[1], b)
                && ReferenceEquals(all[2], duplicate) && ReferenceEquals(all[3], untrusted), "count=" + all.Count);
            List<PluginStatus> byId = MainForm.OrderPluginsForDisplay(source,
                new List<string> { "com.selftest.identity.b", "com.selftest.identity.a" });
            Check("plugin identity: saved order uses plugin Id and preserves requested sequence",
                byId.Count == 4 && ReferenceEquals(byId[0], b) && ReferenceEquals(byId[1], a), "count=" + byId.Count);
        }

        private static MarketPluginInfo MarketFilterTestInfo(string name, MarketInstallState state, bool installedLocally)
        {
            MarketRegistryEntry entry = new MarketRegistryEntry();
            entry.Name = name;
            entry.Owner = "acme";
            entry.RepoName = "capslocklite-plugin-" + name.ToLowerInvariant();
            entry.Repo = "https://github.com/acme/" + entry.RepoName;
            MarketPluginInfo info = new MarketPluginInfo();
            info.Entry = entry;
            info.State = state;
            info.InstalledLocally = installedLocally;
            return info;
        }

        private static void TestMarketInstalledFilter()
        {
            List<MarketPluginInfo> list = new List<MarketPluginInfo>();
            list.Add(MarketFilterTestInfo("Avail", MarketInstallState.Available, false));
            list.Add(MarketFilterTestInfo("Untrusted", MarketInstallState.HostTooOld, false));
            list.Add(MarketFilterTestInfo("Inst", MarketInstallState.Installed, false));
            list.Add(MarketFilterTestInfo("Upd", MarketInstallState.UpdateAvailable, false));
            list.Add(MarketFilterTestInfo("Re", MarketInstallState.Reinstall, false));
            list.Add(MarketFilterTestInfo("New", MarketInstallState.LocalNewer, false));
            list.Add(MarketFilterTestInfo("Loc", MarketInstallState.LocalConflict, false));
            list.Add(MarketFilterTestInfo("Dl", MarketInstallState.Downloading, false));
            list.Add(MarketFilterTestInfo("In", MarketInstallState.Installing, false));
            list.Add(MarketFilterTestInfo("OldLocal", MarketInstallState.HostTooOld, true));
            int all = 0, installed = 0, installedAndQuery = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (PluginMarketView.MatchesFilter(list[i], "", false)) all++;
                if (PluginMarketView.MatchesFilter(list[i], "", true)) installed++;
                if (PluginMarketView.MatchesFilter(list[i], "Old", true)) installedAndQuery++;
            }
            Check("market filter: show all keeps every valid row", all == 10, all.ToString());
            Check("market filter: show installed covers market, local, update and in-progress rows",
                installed == 8 && PluginMarketView.MatchesFilter(list[2], "", true)
                && PluginMarketView.MatchesFilter(list[6], "", true)
                && PluginMarketView.MatchesFilter(list[9], "", true)
                && !PluginMarketView.MatchesFilter(list[0], "", true)
                && !PluginMarketView.MatchesFilter(list[1], "", true), installed.ToString());
            Check("market filter: installed-only combines with the text query",
                installedAndQuery == 1 && PluginMarketView.MatchesFilter(list[9], "Old", true)
                && !PluginMarketView.MatchesFilter(list[0], "Avail", true)
                && PluginMarketView.MatchesFilter(list[0], "Avail", false)
                && !PluginMarketView.MatchesFilter(null, "", false), installedAndQuery.ToString());
        }

        private static string JoinPagination(IList<int> entries)
        {
            List<string> parts = new List<string>();
            for (int i = 0; i < entries.Count; i++)
                parts.Add(entries[i] < 0 ? "…" : entries[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
            return string.Join(",", parts.ToArray());
        }

        private static void TestMarketIconData()
        {
            string good = "{\"viewBox\":64,\"stroke\":4.2,\"shapes\":["
                + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"tint\"},"
                + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"stroke\"},"
                + "{\"type\":\"circle\",\"cx\":24,\"cy\":20,\"r\":2.4,\"paint\":\"solid\"},"
                + "{\"type\":\"line\",\"points\":[[27,51],[37,51]],\"paint\":\"stroke\"}]}";
            MarketIcon icon;
            string error;
            bool ok = MarketIcon.TryParseJson(good, out icon, out error);
            Check("market icon: parses geometry-only payload with viewBox and stroke",
                ok && icon != null && icon.ViewBox == 64 && Math.Abs(icon.Stroke - 4.2f) < 0.001f
                && icon.Shapes.Count == 4 && icon.Shapes[0].Paint == "tint"
                && icon.Shapes[2].Type == "circle" && icon.Shapes[3].Points.Count == 2,
                error + " shapes=" + (icon == null ? 0 : icon.Shapes.Count));
            ok = MarketIcon.TryParseJson("{\"viewBox\":64,\"stroke\":4.2,\"shapes\":[{\"type\":\"line\",\"points\":[[-1,4],[8,8]],\"paint\":\"stroke\"}]}", out icon, out error);
            Check("market icon: rejects points outside viewBox", !ok && !string.IsNullOrEmpty(error), error);
            ok = MarketIcon.TryParseJson("{\"viewBox\":64,\"stroke\":4.2,\"shapes\":[{\"type\":\"line\",\"points\":[[4,4],[20,20]],\"paint\":\"solid\"}]}", out icon, out error);
            Check("market icon: line only accepts stroke paint", !ok && !string.IsNullOrEmpty(error), error);
            ok = MarketIcon.TryParseJson("{\"viewBox\":64,\"stroke\":4.2,\"color\":\"#ff0000\",\"shapes\":[{\"type\":\"circle\",\"cx\":32,\"cy\":32,\"r\":8,\"paint\":\"solid\"}]}", out icon, out error);
            Check("market icon: rejects colours and unknown top-level fields", !ok && !string.IsNullOrEmpty(error), error);
            MarketIcon parsed;
            bool parsedOk = MarketIcon.TryParseJson(good, out parsed, out error);
            Bitmap rendered = parsedOk ? MarketIconRenderer.Render(parsed, 48,
                Color.FromArgb(231, 235, 216), Color.FromArgb(100, 114, 76), Color.FromArgb(100, 114, 76, 72), 10f, 1.5f) : null;
            bool hasInk = false;
            bool cornerTransparent = false;
            if (rendered != null)
            {
                cornerTransparent = rendered.GetPixel(0, 0).A == 0;
                for (int y = 0; y < rendered.Height && !hasInk; y++)
                {
                    for (int x = 0; x < rendered.Width; x++)
                    {
                        Color c = rendered.GetPixel(x, y);
                        if (c.A == 255 && Math.Abs(c.R - 100) + Math.Abs(c.G - 114) + Math.Abs(c.B - 76) <= 15)
                        {
                            hasInk = true;
                            break;
                        }
                    }
                }
            }
            Check("market icon: renderer draws a themed 48px tile with opaque ink and transparent corners",
                rendered != null && rendered.Width == 48 && rendered.Height == 48 && hasInk && cornerTransparent,
                rendered == null ? "null" : ("ink=" + hasInk + " corner=" + cornerTransparent));
            if (rendered != null) rendered.Dispose();
        }

        private static void TestMarketPagination()
        {
            Check("market paging: ten rows per page and page count rounds up",
                PluginMarketView.PageSize == 10
                && PluginMarketView.PageCount(0, PluginMarketView.PageSize) == 1
                && PluginMarketView.PageCount(10, PluginMarketView.PageSize) == 1
                && PluginMarketView.PageCount(11, PluginMarketView.PageSize) == 2
                && PluginMarketView.PageCount(100, PluginMarketView.PageSize) == 10,
                PluginMarketView.PageCount(100, PluginMarketView.PageSize).ToString());
            Check("market paging: page is clamped to the available range",
                PluginMarketView.ClampPage(0, 3) == 1
                && PluginMarketView.ClampPage(2, 3) == 2
                && PluginMarketView.ClampPage(9, 3) == 3
                && PluginMarketView.ClampPage(1, 0) == 1,
                PluginMarketView.ClampPage(9, 3).ToString());
            Check("market paging: short lists show every page",
                JoinPagination(PluginMarketView.PaginationEntries(1, 1)) == "1"
                && JoinPagination(PluginMarketView.PaginationEntries(2, 7)) == "1,2,3,4,5,6,7",
                JoinPagination(PluginMarketView.PaginationEntries(2, 7)));
            Check("market paging: long lists keep first, last and current neighbours with gaps",
                JoinPagination(PluginMarketView.PaginationEntries(1, 20)) == "1,2,3,…,20"
                && JoinPagination(PluginMarketView.PaginationEntries(10, 20)) == "1,…,9,10,11,…,20"
                && JoinPagination(PluginMarketView.PaginationEntries(20, 20)) == "1,…,18,19,20",
                JoinPagination(PluginMarketView.PaginationEntries(10, 20)));
        }

        private static void TestMarketTransactions()
        {
            const string id = "com.selftest.market";
            string work = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-market-tx-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(work);
                ConfigStore.EnsurePrivateDirectoryAcl(ConfigStore.ConfigDirectory);
                Directory.CreateDirectory(PluginRuntime.PluginDirectory);
                ConfigStore.EnsurePrivateDirectoryAcl(PluginRuntime.PluginDirectory);
                string folder = Path.Combine(PluginRuntime.PluginDirectory, id);
                Directory.CreateDirectory(folder);
                string dataFile = Path.Combine(folder, "keep.txt");
                File.WriteAllText(dataFile, "keep plugin data", new UTF8Encoding(false));

                string v1 = MarketTestWriteSource(Path.Combine(work, "v1"), id, "Market Test", "1.0.0", false);
                string hash1 = PluginRuntime.ComputeHash(v1);
                PluginImportResult prep1 = PluginRuntime.PrepareMarketImport(v1, hash1);
                Check("market tx: prepares a downloaded plugin for trust", prep1.Imported, prep1.Error);
                string error;
                bool applied1 = PluginRuntime.ApplyMarketImport(prep1, id, "1.0.0", out error);
                PluginStatus loaded = MarketTestFindPlugin(id);
                Check("market tx: fresh install loads expected id, version and hash",
                    applied1 && loaded != null && loaded.IsLoaded && loaded.Trusted && loaded.Version == "1.0.0"
                    && loaded.Hash == hash1,
                    error + " loaded=" + (loaded == null ? "null" : loaded.Error));
                Check("market tx: install preserves pre-existing plugin data",
                    File.Exists(dataFile) && File.ReadAllText(dataFile) == "keep plugin data", "");

                string v2 = MarketTestWriteSource(Path.Combine(work, "v2"), id, "Market Test", "2.0.0", false);
                string hash2 = PluginRuntime.ComputeHash(v2);
                PluginImportResult prep2 = PluginRuntime.PrepareMarketImport(v2, hash2);
                error = "";
                bool applied2 = PluginRuntime.ApplyMarketImport(prep2, id, "2.0.0", out error);
                loaded = MarketTestFindPlugin(id);
                Check("market tx: update replaces source and reloads new version",
                    applied2 && loaded != null && loaded.IsLoaded && loaded.Version == "2.0.0" && loaded.Hash == hash2
                    && File.ReadAllText(Path.Combine(folder, "plugin.cs")) == File.ReadAllText(v2),
                    error + " loaded=" + (loaded == null ? "null" : loaded.Version));
                Check("market tx: update keeps plugin data and leaves one source file",
                    File.ReadAllText(dataFile) == "keep plugin data" && Directory.GetFiles(folder, "*.cs").Length == 1,
                    "cs=" + Directory.GetFiles(folder, "*.cs").Length);

                string v3 = MarketTestWriteSource(Path.Combine(work, "v3"), id, "Market Test", "3.0.0", true);
                string hash3 = PluginRuntime.ComputeHash(v3);
                PluginImportResult mismatch = PluginRuntime.PrepareMarketImport(v3, TestShaA);
                Check("market tx: source hash mismatch is rejected before staging",
                    !mismatch.Imported && !string.IsNullOrEmpty(mismatch.Error), mismatch.Error);

                PluginImportResult prep3 = PluginRuntime.PrepareMarketImport(v3, hash3);
                Check("market tx: failing candidate still passes compile-only check", prep3.Imported, prep3.Error);
                error = "";
                bool applied3 = PluginRuntime.ApplyMarketImport(prep3, id, "3.0.0", out error);
                loaded = MarketTestFindPlugin(id);
                Check("market tx: failed reload rolls back to the previous version",
                    !applied3 && !string.IsNullOrEmpty(error) && loaded != null && loaded.IsLoaded
                    && loaded.Version == "2.0.0" && loaded.Hash == hash2,
                    error + " loaded=" + (loaded == null ? "null" : loaded.Version));
                Check("market tx: rollback restores source, trust and preserves data",
                    File.ReadAllText(Path.Combine(folder, "plugin.cs")) == File.ReadAllText(v2)
                    && PluginRuntime.IsHashTrusted(hash2) && !PluginRuntime.IsHashTrusted(hash3)
                    && File.ReadAllText(dataFile) == "keep plugin data",
                    "trusted2=" + PluginRuntime.IsHashTrusted(hash2) + " trusted3=" + PluginRuntime.IsHashTrusted(hash3));
            }
            finally
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch { }
            }
        }

        private static void TestMarketActionButtonsAndNameRules()
        {
            MarketRegistryEntry entry = new MarketRegistryEntry();
            entry.Name = "Demo";
            entry.Id = "com.selftest.buttons";
            entry.Repo = "https://github.com/acme/capslocklite-plugin-demo";
            entry.Owner = "acme";
            entry.RepoName = "capslocklite-plugin-demo";
            MarketPluginInfo info = MarketTestInfo(entry, entry.Id, "1.0.0", TestShaA, "1.0.0", null);
            using (MarketRowView row = new MarketRowView(info, delegate(string url) { }, delegate(MarketPluginInfo plugin) { }))
            {
                row.SetBounds(0, 0, Theme.S(600), Theme.S(86));
                FieldInfo actionField = typeof(MarketRowView).GetField("_actionButton", BindingFlags.Instance | BindingFlags.NonPublic);
                MButton action = actionField == null ? null : actionField.GetValue(row) as MButton;
                int firstWidth = -1;
                int firstHeight = -1;
                bool sameSize = action != null;
                if (action != null)
                {
                    foreach (MarketInstallState state in Enum.GetValues(typeof(MarketInstallState)))
                    {
                        info.State = state;
                        row.RefreshState();
                        if (firstWidth < 0) { firstWidth = action.Width; firstHeight = action.Height; }
                        else if (action.Width != firstWidth || action.Height != firstHeight) sameSize = false;
                    }
                }
                Check("market: action button keeps one size in every install state",
                    sameSize && firstWidth > 0 && firstHeight > 0,
                    "width=" + firstWidth + " height=" + firstHeight);
            }

            MarketPluginInfo available = MarketTestInfo(entry, "com.selftest.updateall.available", "1.0.0", TestShaA, "1.0.0", null);
            available.State = MarketInstallState.Available;
            MarketPluginInfo installed = MarketTestInfo(entry, "com.selftest.updateall.installed", "1.0.0", TestShaA, "1.0.0", null);
            installed.State = MarketInstallState.Installed;
            MarketPluginInfo pending = MarketTestInfo(entry, "com.selftest.updateall.pending", "2.0.0", TestShaA, "1.0.0", null);
            pending.State = MarketInstallState.UpdateAvailable;
            MarketPluginInfo reinstall = MarketTestInfo(entry, "com.selftest.updateall.reinstall", "1.0.0", TestShaA, "1.0.0", null);
            reinstall.State = MarketInstallState.Reinstall;
            List<MarketPluginInfo> states = new List<MarketPluginInfo> { available, installed, pending, reinstall };
            List<MarketPluginInfo> pendingUpdates = PluginMarketView.CollectPendingUpdates(states);
            Check("market: update-all selects only plugins with a pending update",
                pendingUpdates.Count == 1 && object.ReferenceEquals(pendingUpdates[0], pending)
                && !PluginMarketView.HasPendingUpdates(new List<MarketPluginInfo> { available, installed, reinstall }),
                "count=" + pendingUpdates.Count);

            using (PluginMarketView view = new PluginMarketView())
            {
                view.SetBounds(0, 0, Theme.S(760), Theme.S(520));
                FieldInfo buttonField = typeof(PluginMarketView).GetField("_updateAllButton",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                MButton updateAll = buttonField == null ? null : buttonField.GetValue(view) as MButton;
                MarketCatalogResult noUpdates = new MarketCatalogResult();
                noUpdates.Success = true;
                noUpdates.Plugins.Add(available);
                noUpdates.Plugins.Add(installed);
                view.SetCatalog(noUpdates);
                bool disabledWithoutUpdates = updateAll != null && !updateAll.Enabled;
                MarketCatalogResult withUpdate = new MarketCatalogResult();
                withUpdate.Success = true;
                withUpdate.Plugins.Add(available);
                withUpdate.Plugins.Add(pending);
                view.SetCatalog(withUpdate);
                bool enabledWithUpdate = updateAll != null && updateAll.Enabled
                    && updateAll.Kind == MButtonKind.Primary && updateAll.Text == "更新全部";
                view.SetBusy(true);
                bool disabledWhileBusy = updateAll != null && !updateAll.Enabled;
                view.SetBusy(false);
                bool enabledAfterBusy = updateAll != null && updateAll.Enabled;
                view.SetLoading(true);
                bool disabledWhileLoading = updateAll != null && !updateAll.Enabled;
                view.SetLoading(false);
                bool enabledAfterLoading = updateAll != null && updateAll.Enabled;
                Check("market: update-all button is primary blue and only lit while updates are pending",
                    disabledWithoutUpdates && enabledWithUpdate && disabledWhileBusy && enabledAfterBusy
                    && disabledWhileLoading && enabledAfterLoading && updateAll != null,
                    "button=" + (updateAll == null ? "null" : updateAll.Text + "/" + updateAll.Kind)
                    + " noUpdates=" + disabledWithoutUpdates + " withUpdate=" + enabledWithUpdate
                    + " busy=" + disabledWhileBusy + "/" + enabledAfterBusy
                    + " loading=" + disabledWhileLoading + "/" + enabledAfterLoading);
            }

            Check("plugin name: full-width and half-width names collide",
                PluginNameRules.SameName("ＡＢＣ", "ABC"), "");
            Check("plugin name: case and extra spaces collide",
                PluginNameRules.SameName("  Demo   Plugin ", "demo plugin"), "");
            Check("plugin name: different names do not collide",
                !PluginNameRules.SameName("屏幕准心", "屏幕放大镜"), "");

            PluginStatus first = new PluginStatus();
            first.Id = "com.selftest.samename.a"; first.Name = "屏幕准心";
            PluginStatus second = new PluginStatus();
            second.Id = "com.selftest.samename.b"; second.Name = "屏幕准心";
            PluginStatus other = new PluginStatus();
            other.Id = "com.selftest.samename.c"; other.Name = "屏幕放大镜";
            List<PluginStatus> sameName = PluginNameRules.FindSameNamePlugins(
                new List<PluginStatus> { first, second, other }, first);
            Check("plugin name: same-name local plugins are matched by id",
                sameName.Count == 1 && sameName[0].Id == second.Id, "count=" + sameName.Count);
        }

        private static void TestUpdateFeature()
        {
            TestUpdateScheduleAndParsing();
            TestUpdateSumsAndUrls();
            TestUpdateCheckOffline();
            TestUpdaterHelpers();
            TestUpdateManifest();
            TestPluginMarketService();
            TestMarketSingleRequestCatalog();
            TestMarketSorting();
            TestMarketTransactions();
            TestPluginIdentityOrdering();
            TestMarketInstalledFilter();
            TestMarketPagination();
            TestMarketIconData();
            TestMarketActionButtonsAndNameRules();
            TestTextRendering();
            TestCloseShortcutAndListKeyFallback();
        }

        private static void TestCloseShortcutAndListKeyFallback()
        {
            Check("shortcuts: Ctrl+W is the window close chord",
                CloseShortcutFilter.IsCloseChord(Keys.Control | Keys.W)
                && CloseShortcutFilter.IsCloseChord(Keys.Control | Keys.Shift | Keys.W)
                && !CloseShortcutFilter.IsCloseChord(Keys.W)
                && !CloseShortcutFilter.IsCloseChord(Keys.Control | Keys.Alt | Keys.W)
                && !CloseShortcutFilter.IsCloseChord(Keys.Alt | Keys.W),
                "");

            using (MListView list = new MListView())
            {
                list.AllowEmptyKeyCommands = true;
                int activated = 0, toggled = 0, deleted = 0;
                list.ItemActivated += delegate { activated++; };
                list.ItemToggleRequested += delegate { toggled++; };
                list.ItemDeleteRequested += delegate { deleted++; };
                list.SimulateKeyDown(Keys.Enter, false, false);
                list.SimulateKeyDown(Keys.Space, false, false);
                list.SimulateKeyDown(Keys.Delete, false, false);
                Check("shortcuts: neutral shortcut list still forwards Enter, Space and Delete",
                    activated == 1 && toggled == 1 && deleted == 1,
                    "activated=" + activated + " toggled=" + toggled + " deleted=" + deleted);
            }
        }

        private static int RightmostPaintedColumn(string text, Font font, int width, int height)
        {
            using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Black);
                Theme.DrawText(g, text, font, new Rectangle(0, 0, width, height),
                    Color.White, TextFormatFlags.Left);
                for (int x = width - 1; x >= 0; x--)
                {
                    for (int y = 0; y < height; y++)
                    {
                        Color c = bitmap.GetPixel(x, y);
                        if (c.R > 80 || c.G > 80 || c.B > 80) return x;
                    }
                }
            }
            return -1;
        }

        private static void TestTextRendering()
        {
            using (Font font = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Point))
            {
                int withAmp = Theme.Measure("A&B", font).Width;
                int withoutAmp = Theme.Measure("AB", font).Width;
                Check("text: ampersand contributes to measured width",
                    withAmp > withoutAmp, "A&B=" + withAmp + " AB=" + withoutAmp);

                int paintedWithAmp = RightmostPaintedColumn("A&B", font, 240, 60);
                int paintedWithoutAmp = RightmostPaintedColumn("AB", font, 240, 60);
                Check("text: Theme.DrawText paints the ampersand instead of treating it as a mnemonic",
                    paintedWithAmp >= paintedWithoutAmp + 2,
                    "A&B right=" + paintedWithAmp + " AB right=" + paintedWithoutAmp);
            }

            Label label = Theme.MakeLabel("A&B", Theme.Body, Theme.TextPrimary, 0, 0, 200, 40);
            try
            {
                Check("text: standard labels disable mnemonic parsing", !label.UseMnemonic, "");
            }
            finally { label.Dispose(); }
        }

        private static void TestUpdateManifest()
        {
            Version expected = new Version(1, 32, 0);
            string summary;
            bool ok = UpdateService.TryParseUpdateManifest("{\"version\":\"1.32.0\",\"summary\":\"  自动更新\\n与新版关于页  \"}", expected, out summary);
            Check("update manifest: parses version and collapses summary whitespace", ok && summary == "自动更新 与新版关于页", summary);
            ok = UpdateService.TryParseUpdateManifest("{\"version\":\"v1.32.0\",\"summary\":\"带 v 的版本号\"}", expected, out summary);
            Check("update manifest: version with leading v is accepted", ok && summary == "带 v 的版本号", summary);
            ok = UpdateService.TryParseUpdateManifest("{\"version\":\"1.31.0\",\"summary\":\"wrong\"}", expected, out summary);
            Check("update manifest: mismatched version is rejected", !ok, summary);
            ok = UpdateService.TryParseUpdateManifest("{\"version\":\"1.32.0\",\"summary\":\"   \"}", expected, out summary);
            Check("update manifest: blank summary is rejected", !ok, summary);
            ok = UpdateService.TryParseUpdateManifest("{\"version\":\"1.32.0\"}", expected, out summary);
            Check("update manifest: missing summary is rejected", !ok, summary);
            ok = UpdateService.TryParseUpdateManifest("{broken", expected, out summary);
            Check("update manifest: malformed JSON is rejected", !ok, summary);
            ok = UpdateService.TryParseUpdateManifest("\uFEFF{\"version\":\"1.32.0\",\"summary\":\"BOM summary\"}", expected, out summary);
            Check("update manifest: UTF-8 BOM is tolerated", ok && summary == "BOM summary", summary);
            ok = UpdateService.TryParseUpdateManifest("{\"version\":\"1.32.0\",\"summary\":\"正文\",\"body\":\"## 不应采用\"}", expected, out summary);
            Check("update manifest: body text is ignored", ok && summary == "正文", summary);
        }

    }
}
