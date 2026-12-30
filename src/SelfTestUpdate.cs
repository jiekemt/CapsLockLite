using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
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
            Check("update url: gitee listing asks newest releases first", UpdateService.GiteeReleasesApi.Contains("direction=desc") && UpdateService.GiteeReleasesApi.Contains("per_page=5"), UpdateService.GiteeReleasesApi);
            Check("update url: plain http rejected", !UpdateService.IsAllowedAssetUrl("http://github.com/jiekemt/CapsLockLite"), "");
            Check("update url: foreign host rejected", !UpdateService.IsAllowedAssetUrl("https://evil.example/CapsLockLite.exe"), "");
            Check("update url: relative url rejected", !UpdateService.IsAllowedAssetUrl("/releases/download/x.zip"), "");
        }

        private static string GithubFixture(string tag, string notes)
        {
            return "{\"tag_name\":\"" + tag + "\",\"name\":\"CapsLock Lite " + tag.TrimStart('v') + "\","
                + "\"body\":\"" + notes + "\",\"html_url\":\"https://github.com/jiekemt/CapsLockLite/releases/tag/" + tag + "\","
                + "\"draft\":false,\"prerelease\":false,\"assets\":["
                + "{\"name\":\"CapsLockLite-" + tag + "-win64.zip\",\"browser_download_url\":\"https://github.com/jiekemt/CapsLockLite/releases/download/" + tag + "/CapsLockLite-" + tag + "-win64.zip\"},"
                + "{\"name\":\"SHA256SUMS.txt\",\"browser_download_url\":\"https://github.com/jiekemt/CapsLockLite/releases/download/" + tag + "/SHA256SUMS.txt\"},"
                + "{\"name\":\"update.json\",\"browser_download_url\":\"https://github.com/jiekemt/CapsLockLite/releases/download/" + tag + "/update.json\"}"
                + "]}";
        }

        private static string GiteeAsset(string name, string tag)
        {
            return "{\"name\":\"" + name + "\",\"browser_download_url\":\"https://gitee.com/jiekemt/CapsLockLite/releases/download/" + tag + "/" + name + "\"}";
        }

        private static string GiteeFixture(string tag, string notes, bool prerelease, bool withSums, bool withManifest = true)
        {
            string zip = GiteeAsset("CapsLockLite-" + tag + "-win64.zip", tag);
            string sums = GiteeAsset("SHA256SUMS.txt", tag);
            string manifest = GiteeAsset("update.json", tag);
            return "{\"tag_name\":\"" + tag + "\",\"name\":\"CapsLock Lite " + tag + "\",\"prerelease\":"
                + (prerelease ? "true" : "false") + ",\"body\":\"" + notes + "\",\"assets\":[" + zip
                + (withSums ? "," + sums : "") + (withManifest ? "," + manifest : "") + "]}";
        }

        private static void TestUpdateReleases()
        {
            UpdateRelease gh;
            bool ok = UpdateService.TryParseGithubLatest(GithubFixture("v1.33.0", "GitHub notes"), "", out gh);
            Check("update release: parses GitHub latest", ok && gh.VersionText == "1.33.0" && gh.Tag == "v1.33.0", "");
            Check("update release: GitHub has win64 source", ok && gh.Sources.Count == 1 && gh.Sources[0].Id == UpdateSourceIds.GitHub && gh.Sources[0].ZipName == "CapsLockLite-v1.33.0-win64.zip", "");
            Check("update release: GitHub notes kept", ok && gh.Notes == "GitHub notes" && gh.HtmlUrl == "https://github.com/jiekemt/CapsLockLite/releases/tag/v1.33.0", gh.HtmlUrl);
            Check("update release: update.json asset URL is captured", ok && gh.Sources.Count == 1 && gh.Sources[0].ManifestUrl == "https://github.com/jiekemt/CapsLockLite/releases/download/v1.33.0/update.json", ok && gh.Sources.Count == 1 ? (gh.Sources[0].ManifestUrl ?? "") : "");

            string giteeJson = "[" + GiteeFixture("v1.33.0", "Gitee notes", false, true) + ","
                + GiteeFixture("v1.34.0", "pre", true, true) + ","
                + GiteeFixture("v9.9.9", "no sums", false, false) + ","
                + GiteeFixture("v1.32.1", "older", false, true) + "]";
            List<UpdateRelease> gitee = UpdateService.ParseGiteeReleases(giteeJson);
            Check("update release: Gitee list keeps non-prerelease releases with assets", gitee.Count == 2, gitee.Count.ToString());
            Check("update release: Gitee filters prerelease and missing sums", gitee.Count == 2 && gitee[0].VersionText == "1.33.0" && gitee[1].VersionText == "1.32.1", "");
            Check("update release: Gitee page url built", gitee.Count > 0 && gitee[0].HtmlUrl == "https://gitee.com/jiekemt/CapsLockLite/releases/tag/v1.33.0", gitee.Count > 0 ? gitee[0].HtmlUrl : "");

            List<UpdateRelease> candidates = new List<UpdateRelease>();
            if (ok) candidates.Add(gh);
            candidates.AddRange(gitee);
            UpdateRelease best = UpdateService.SelectBestRelease(candidates);
            Check("update release: highest version wins and equal sources merge", best != null && best.VersionText == "1.33.0" && best.Sources.Count == 2, best == null ? "null" : best.VersionText + "/" + best.Sources.Count);
            Check("update release: Gitee download is tried first", best != null && best.Sources.Count == 2 && best.Sources[0].Id == UpdateSourceIds.Gitee && best.Sources[1].Id == UpdateSourceIds.GitHub, best == null ? "" : best.Sources[0].Id);

            List<UpdateRelease> newerOnly = new List<UpdateRelease>();
            newerOnly.AddRange(gitee);
            List<UpdateRelease> gitee34 = UpdateService.ParseGiteeReleases("[" + GiteeFixture("v1.34.0", "new", false, true) + "]");
            newerOnly.AddRange(gitee34);
            UpdateRelease bestNew = UpdateService.SelectBestRelease(newerOnly);
            Check("update release: newer Gitee release beats GitHub", bestNew != null && bestNew.VersionText == "1.34.0" && bestNew.Sources.Count == 1 && bestNew.Sources[0].Id == UpdateSourceIds.Gitee, bestNew == null ? "" : bestNew.VersionText);

            UpdateRelease noAssets;
            bool draftOk = UpdateService.TryParseGithubLatest("{\"tag_name\":\"v1.33.0\",\"draft\":true,\"prerelease\":false,\"assets\":[]}", "", out noAssets);
            Check("update release: draft release ignored", !draftOk, "");
            List<UpdateRelease> none = UpdateService.ParseGiteeReleases("[]");
            Check("update release: empty Gitee list is empty", none.Count == 0, "");
            Check("update release: no candidates gives null", UpdateService.SelectBestRelease(new List<UpdateRelease>()) == null, "");
        }

        private static void TestUpdateCheckOffline()
        {
            Func<string, string> previous = UpdateService.TestFetcher;
            try
            {
                string giteeLatest = "[" + GiteeFixture("v1.34.0", "Gitee notes", false, true) + "]";
                string githubLatest = GithubFixture("v1.34.0", "GitHub notes");
                string giteeManifestUrl = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.34.0/update.json";
                string githubManifestUrl = "https://github.com/jiekemt/CapsLockLite/releases/download/v1.34.0/update.json";
                string giteeManifest = "{\"version\":\"1.34.0\",\"summary\":\"自动更新与新版关于页\"}";
                string githubManifest = "{\"version\":\"v1.34.0\",\"summary\":\"GitHub summary\"}";
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == UpdateService.GiteeReleasesApi) return giteeLatest;
                    if (url == UpdateService.GitHubLatestApi) return githubLatest;
                    if (url == giteeManifestUrl) return giteeManifest;
                    if (url == githubManifestUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult result = UpdateService.CheckLatest();
                Check("update check: both sources report a newer release", result.Success && result.UpdateAvailable && result.Release != null && result.Release.VersionText == "1.34.0", result == null ? "" : result.Error);
                Check("update check: Gitee is the preferred source", result.Release != null && result.Release.Sources.Count == 2 && result.Release.Sources[0].Id == UpdateSourceIds.Gitee, "");
                Check("update check: summary is read from update.json", result.Release != null && result.Release.Summary == "自动更新与新版关于页", result.Release == null ? "" : result.Release.Summary);
                Check("update check: Gitee manifest is preferred", result.Release != null && result.Release.Summary != "GitHub summary", result.Release == null ? "" : result.Release.Summary);

                // An invalid Gitee manifest is logged as a partial error and GitHub's copy is used instead.
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == UpdateService.GiteeReleasesApi) return giteeLatest;
                    if (url == UpdateService.GitHubLatestApi) return githubLatest;
                    if (url == giteeManifestUrl) return "{not valid json";
                    if (url == githubManifestUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult fallback = UpdateService.CheckLatest();
                Check("update check: invalid Gitee manifest falls back to GitHub", fallback.Success && fallback.UpdateAvailable && fallback.Release != null && fallback.Release.Summary == "GitHub summary", fallback.Release == null ? "" : fallback.Release.Summary);
                Check("update check: bad update.json is mentioned in partial error", fallback.PartialError != null && fallback.PartialError.Contains("Gitee") && fallback.PartialError.Contains("update.json"), fallback.PartialError ?? "");

                // A newer release without update.json still updates, with the neutral fallback text in the UI.
                string giteeNoManifest = "[" + GiteeFixture("v1.34.0", "no manifest", false, true, false) + "]";
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == UpdateService.GiteeReleasesApi) return giteeNoManifest;
                    throw new InvalidOperationException("GitHub unavailable");
                };
                UpdateCheckResult noManifest = UpdateService.CheckLatest();
                Check("update check: missing update.json does not block the update", noManifest.Success && noManifest.UpdateAvailable && noManifest.Release != null && noManifest.Release.Summary == "", noManifest.Error ?? "");
                Check("update check: missing update.json is logged", noManifest.PartialError != null && noManifest.PartialError.Contains("update.json"), noManifest.PartialError ?? "");

                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == UpdateService.GiteeReleasesApi) return "[" + GiteeFixture("v1.33.5", "current", false, true) + "]";
                    throw new InvalidOperationException("GitHub unavailable");
                };
                UpdateCheckResult current = UpdateService.CheckLatest();
                Check("update check: one working source is enough", current.Success && !current.UpdateAvailable, current.Success + "/" + current.UpdateAvailable + " " + current.Error);
                Check("update check: partial failure is reported separately", !string.IsNullOrEmpty(current.PartialError) && current.PartialError.Contains("GitHub"), current.PartialError ?? "");

                UpdateService.TestFetcher = delegate(string url) { throw new InvalidOperationException("offline"); };
                UpdateCheckResult failed = UpdateService.CheckLatest();
                Check("update check: both sources failing is a failure", !failed.Success && !string.IsNullOrEmpty(failed.Error), failed.Error ?? "");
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

        private static string MarketTestManifest(string id, string name, string version, string sourceSha,
            string iconSha, string minHost)
        {
            string json = "{\"schema_version\":1,\"id\":\"" + id + "\",\"name\":\"" + name + "\","
                + "\"version\":\"" + version + "\",\"author\":\"Acme\",\"description\":\"Demo plugin\","
                + "\"license\":\"MIT\",\"min_host_version\":\"" + minHost + "\","
                + "\"source_sha256\":\"" + sourceSha + "\"";
            if (!string.IsNullOrEmpty(iconSha)) json += ",\"icon_sha256\":\"" + iconSha + "\"";
            return json + "}";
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

        private static void TestPluginMarketService()
        {
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-market-" + Guid.NewGuid().ToString("N"));
            Func<string, Dictionary<string, string>, GitHubHttpResponse> previous = GitHubHttp.TestFetcher;
            try
            {
                Directory.CreateDirectory(root);
                const string id = "com.selftest.marketinfo";
                const string name = "Demo Plugin";
                string source = MarketTestPluginSource(id, name, "1.2.3", false);
                string sourceHash = PluginMarketService.HashBytes(Encoding.UTF8.GetBytes(source));
                string testIcon = "{\"viewBox\":64,\"stroke\":4.2,\"shapes\":["
                    + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"tint\"},"
                    + "{\"type\":\"rect\",\"x\":14,\"y\":8,\"w\":36,\"h\":48,\"r\":9,\"paint\":\"stroke\"},"
                    + "{\"type\":\"circle\",\"cx\":24,\"cy\":20,\"r\":2.4,\"paint\":\"solid\"},"
                    + "{\"type\":\"line\",\"points\":[[27,51],[37,51]],\"paint\":\"stroke\"}]}";

                string repoApi = "https://api.github.com/repos/acme/capslocklite-plugin-demo";
                string releaseApi = repoApi + "/releases/latest";
                string rawBase = "https://raw.githubusercontent.com/acme/capslocklite-plugin-demo/v1.2.3/";
                string manifestUrl = rawBase + "plugin.json";
                string sourceUrl = rawBase + "plugin.cs";

                string registryJson = "{\"schema_version\":1,\"plugins\":["
                    + "{\"name\":\"Demo Plugin\",\"repo\":\"https://github.com/acme/capslocklite-plugin-demo\",\"added_at\":\"2026-12-29T12:00:00Z\",\"icon\":" + testIcon + "},"
                    + "{\"name\":\"Extra\",\"repo\":\"https://github.com/acme/capslocklite-plugin-extra\",\"added_at\":\"2026-12-29T12:00:00Z\",\"version\":\"1.0.0\"},"
                    + "{\"name\":\"Bad Icon\",\"repo\":\"https://github.com/acme/capslocklite-plugin-badicon\",\"added_at\":\"2026-12-29T12:00:00Z\",\"icon\":{\"viewBox\":64,\"stroke\":4.2,\"shapes\":[]}},"
                    + "{\"name\":\"Bad Repo\",\"repo\":\"https://github.com/acme/not-a-market-plugin\",\"added_at\":\"2026-12-29T12:00:00Z\"},"
                    + "{\"name\":\"No Time\",\"repo\":\"https://github.com/acme/capslocklite-plugin-notime\"},"
                    + "{\"name\":\"Bad Time\",\"repo\":\"https://github.com/acme/capslocklite-plugin-badtime\",\"added_at\":\"2026-12-29 12:00\"},"
                    + "{\"name\":\"Demo Plugin\",\"repo\":\"https://github.com/acme/capslocklite-plugin-demo\",\"added_at\":\"2026-12-29T12:00:00Z\",\"icon\":" + testIcon + "}"
                    + "]}";
                string metaJson = "{\"full_name\":\"acme/capslocklite-plugin-demo\",\"stargazers_count\":42,"
                    + "\"description\":\"Demo repository\",\"private\":false,\"archived\":false,\"disabled\":false}";
                string releaseJson = "{\"tag_name\":\"v1.2.3\",\"draft\":false,\"prerelease\":false,"
                    + "\"html_url\":\"https://github.com/acme/capslocklite-plugin-demo/releases/tag/v1.2.3\","
                    + "\"published_at\":\"2026-12-29T00:00:00Z\"}";
                string manifestJson = MarketTestManifest(id, name, "1.2.3", sourceHash, "", "1.0.0");

                Dictionary<string, GitHubHttpResponse> responses = new Dictionary<string, GitHubHttpResponse>(StringComparer.OrdinalIgnoreCase);
                responses[PluginMarketService.RegistryUrl] = MarketTestText(registryJson);
                responses[repoApi] = MarketTestText(metaJson);
                responses[releaseApi] = MarketTestText(releaseJson);
                responses[manifestUrl] = MarketTestText(manifestJson);
                responses[sourceUrl] = MarketTestText(source);
                int calls = 0;
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    calls++;
                    GitHubHttpResponse found;
                    if (!responses.TryGetValue(url, out found)) throw new GitHubHttpException(404, "missing fixture " + url);
                    return found;
                };

                PluginMarketService service = new PluginMarketService(Path.Combine(root, "svc1"));
                MarketCatalogResult first = service.LoadCatalog(false);
                Check("market: catalog loads reviewed name+repo entry and skips invalid rows",
                    first.Success && first.Plugins.Count == 1 && !string.IsNullOrEmpty(first.Warning),
                    first.Error + " " + first.Warning + " count=" + first.Plugins.Count);
                MarketPluginInfo info = first.Plugins.Count > 0 ? first.Plugins[0] : null;
                Check("market: GitHub stars and release-pinned manifest are read",
                    info != null && info.Stars.HasValue && info.Stars.Value == 42 && info.ReleaseTag == "v1.2.3"
                    && info.Manifest != null && info.Manifest.Version == "1.2.3"
                    && info.State == MarketInstallState.Available,
                    info == null ? "null" : (info.Error + " stars=" + info.Stars + " state=" + info.State));
                Check("market: added_at is parsed as UTC listing time and missing/invalid entries are skipped",
                    info != null && info.Entry != null && info.Entry.AddedAtUnix == DateTimeOffset.Parse("2026-12-29T12:00:00Z").ToUnixTimeSeconds()
                    && first.Plugins.Count == 1, info == null ? "null" : info.Entry.AddedAtUnix.ToString());
                Check("market: first load uses four GitHub requests", calls == 4, calls.ToString());
                Check("market: inline vector icon arrives with the registry without an icon request",
                    info != null && info.Entry != null && info.Entry.Icon != null
                    && info.Entry.Icon.ViewBox == 64 && info.Entry.Icon.Shapes.Count == 4
                    && info.Entry.Icon.Shapes[0].Paint == "tint" && info.Entry.Icon.Shapes[1].Paint == "stroke"
                    && info.Entry.Icon.Shapes[2].Type == "circle" && info.Entry.Icon.Shapes[3].Points.Count == 2,
                    info == null || info.Entry == null || info.Entry.Icon == null ? "missing icon" : info.Entry.Icon.Shapes.Count.ToString());
                MarketCatalogResult second = service.LoadCatalog(false);
                Check("market: second load is served from cache without requests",
                    second.Success && second.FromCache && calls == 4 && second.Plugins.Count == 1,
                    "calls=" + calls + " fromCache=" + second.FromCache);

                string downloadError = null;
                string downloaded = info == null ? null : service.DownloadSource(info, out downloadError);
                Check("market: source download verifies manifest SHA-256",
                    downloaded != null && File.Exists(downloaded) && Path.GetFileName(downloaded) == "plugin.cs"
                    && PluginMarketService.HashBytes(File.ReadAllBytes(downloaded)) == sourceHash,
                    downloadError ?? "");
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

                responses[sourceUrl] = MarketTestText("tampered source");
                string tamperError = null;
                string tampered = service.DownloadSource(info, out tamperError);
                Check("market: tampered source is rejected before install",
                    tampered == null && !string.IsNullOrEmpty(tamperError) && tamperError.Contains("SHA-256"),
                    tamperError ?? "");
                responses[sourceUrl] = MarketTestText(source);

                string oldManifest = manifestJson;
                responses[manifestUrl] = MarketTestText(MarketTestManifest(id, name, "9.9.9", sourceHash, "", "1.0.0"));
                MarketCatalogResult badManifest = new PluginMarketService(Path.Combine(root, "svc-badmanifest")).LoadCatalog(false);
                Check("market: manifest version must match the release tag",
                    badManifest.Success && badManifest.Plugins.Count == 1 && badManifest.Plugins[0].Manifest == null
                    && badManifest.Plugins[0].Error.Contains("版本"),
                    badManifest.Plugins.Count == 0 ? badManifest.Error : badManifest.Plugins[0].Error);
                responses[manifestUrl] = MarketTestText(oldManifest);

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

        private static void TestMarketParallelFetch()
        {
            string root = Path.Combine(Path.GetTempPath(), "CapsLockLite-selftest-market-parallel-" + Guid.NewGuid().ToString("N"));
            Func<string, Dictionary<string, string>, GitHubHttpResponse> previous = GitHubHttp.TestFetcher;
            try
            {
                Directory.CreateDirectory(root);
                const int pluginCount = 6;
                Dictionary<string, GitHubHttpResponse> responses =
                    new Dictionary<string, GitHubHttpResponse>(StringComparer.OrdinalIgnoreCase);
                StringBuilder registry = new StringBuilder("{\"schema_version\":1,\"plugins\":[");
                for (int i = 0; i < pluginCount; i++)
                {
                    string slug = "capslocklite-plugin-parallel-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string name = "Parallel " + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string id = "com.selftest.parallel" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string repoApi = "https://api.github.com/repos/acme/" + slug;
                    string rawBase = "https://raw.githubusercontent.com/acme/" + slug + "/v1.0.0/";
                    if (i > 0) registry.Append(",");
                    registry.Append("{\"name\":\"" + name + "\",\"repo\":\"https://github.com/acme/" + slug
                        + "\",\"added_at\":\"2026-12-29T12:00:00Z\"}");
                    string meta = "{\"full_name\":\"acme/" + slug + "\",\"stargazers_count\":"
                        + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ",\"description\":\"Demo repository\",\"private\":false,\"archived\":false,\"disabled\":false}";
                    string release = "{\"tag_name\":\"v1.0.0\",\"draft\":false,\"prerelease\":false,"
                        + "\"html_url\":\"https://github.com/acme/" + slug + "/releases/tag/v1.0.0\","
                        + "\"published_at\":\"2026-12-29T00:00:00Z\"}";
                    responses[repoApi] = MarketTestText(meta);
                    responses[repoApi + "/releases/latest"] = MarketTestText(release);
                    responses[rawBase + "plugin.json"] = MarketTestText(MarketTestManifest(id, name, "1.0.0", TestShaA, "", "1.0.0"));
                }
                registry.Append("]}");
                responses[PluginMarketService.RegistryUrl] = MarketTestText(registry.ToString());
                int calls = 0;
                int active = 0;
                int maxActive = 0;
                string failOnceUrl = null;
                int failOnceHits = 0;
                object gate = new object();
                GitHubHttp.TestFetcher = delegate(string url, Dictionary<string, string> headers)
                {
                    lock (gate)
                    {
                        calls++;
                        active++;
                        if (active > maxActive) maxActive = active;
                    }
                    try
                    {
                        Thread.Sleep(60);
                        if (url == failOnceUrl && Interlocked.Exchange(ref failOnceHits, 1) == 0)
                            throw new GitHubHttpException(0, "模拟临时网络失败");
                        GitHubHttpResponse found;
                        if (!responses.TryGetValue(url, out found)) throw new GitHubHttpException(404, "missing fixture " + url);
                        return found;
                    }
                    finally
                    {
                        lock (gate) active--;
                    }
                };

                string dataDir = Path.Combine(root, "svc");
                Stopwatch watch = Stopwatch.StartNew();
                MarketCatalogResult result = new PluginMarketService(dataDir).LoadCatalog(false);
                watch.Stop();
                bool ordered = result.Success && result.Plugins.Count == pluginCount;
                if (ordered)
                {
                    for (int i = 0; i < pluginCount; i++)
                    {
                        MarketPluginInfo item = result.Plugins[i];
                        ordered = item.Entry.Name == "Parallel " + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            && item.Manifest != null && item.Manifest.Id == "com.selftest.parallel" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            && item.Stars.HasValue && item.Stars.Value == i && item.State == MarketInstallState.Available;
                        if (!ordered) break;
                    }
                }
                Check("market: six independent plugins are fetched concurrently in bounded lanes",
                    result.Success && calls == 19 && maxActive >= 3 && maxActive <= 6 && watch.ElapsedMilliseconds < 700,
                    "success=" + result.Success + " calls=" + calls + " maxActive=" + maxActive + " ms=" + watch.ElapsedMilliseconds + " error=" + result.Error);
                Check("market: parallel fetch preserves registry order and per-plugin metadata",
                    ordered, result.Plugins.Count == 0 ? result.Error : (result.Plugins[0].Error ?? ""));

                int callsAfterFirst = calls;
                MarketCatalogResult cached = new PluginMarketService(dataDir).LoadCatalog(false);
                Check("market: parallel fetch cache round-trips a complete snapshot",
                    cached.Success && cached.FromCache && cached.Plugins.Count == pluginCount && calls == callsAfterFirst,
                    "calls=" + calls + " cached=" + cached.Plugins.Count + " fromCache=" + cached.FromCache);

                int callsBeforeOffline = calls;
                MarketCatalogResult offline = new PluginMarketService(dataDir).LoadCatalogCached();
                Check("market: cached-only snapshot is shown without network requests",
                    offline.Success && offline.FromCache && offline.Plugins.Count == pluginCount && calls == callsBeforeOffline,
                    "offline=" + offline.Success + " plugins=" + offline.Plugins.Count + " calls=" + calls + " error=" + offline.Error);

                int callsBeforeForced = calls;
                MarketCatalogResult forced = new PluginMarketService(dataDir).LoadCatalog(true);
                int forcedDelta = calls - callsBeforeForced;
                bool allManifestsReused = forced.Success && forced.Plugins.Count == pluginCount;
                if (allManifestsReused)
                {
                    for (int i = 0; i < pluginCount; i++)
                    {
                        if (forced.Plugins[i].Manifest == null || !forced.Plugins[i].ManifestFromCache) { allManifestsReused = false; break; }
                    }
                }
                Check("market: forced refresh reuses cached manifest when release tag is unchanged",
                    allManifestsReused && forcedDelta == 13,
                    "reused=" + allManifestsReused + " delta=" + forcedDelta + " plugins=" + forced.Plugins.Count + " error=" + forced.Error);

                failOnceUrl = "https://api.github.com/repos/acme/capslocklite-plugin-parallel-0/releases/latest";
                failOnceHits = 0;
                calls = 0;
                maxActive = 0;
                MarketCatalogResult retried = new PluginMarketService(Path.Combine(root, "svc-retry")).LoadCatalog(false);
                Check("market: one transport failure is retried once and refresh succeeds",
                    retried.Success && retried.Plugins.Count == pluginCount && failOnceHits == 1 && calls == 20,
                    "success=" + retried.Success + " plugins=" + retried.Plugins.Count + " retries=" + failOnceHits + " calls=" + calls + " error=" + retried.Error);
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

        private static void TestUpdateFeature()
        {
            TestUpdateScheduleAndParsing();
            TestUpdateSumsAndUrls();
            TestUpdateReleases();
            TestUpdateCheckOffline();
            TestUpdaterHelpers();
            TestUpdateManifest();
            TestPluginMarketService();
            TestMarketParallelFetch();
            TestMarketSorting();
            TestMarketTransactions();
            TestPluginIdentityOrdering();
            TestMarketInstalledFilter();
            TestMarketPagination();
            TestMarketIconData();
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
