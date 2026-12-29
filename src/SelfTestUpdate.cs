using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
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
                Check("update settings: schema stays version 8", restored.ConfigVersion == 8, restored.ConfigVersion.ToString());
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
                string giteeLatest = "[" + GiteeFixture("v1.33.0", "Gitee notes", false, true) + "]";
                string githubLatest = GithubFixture("v1.33.0", "GitHub notes");
                string giteeManifestUrl = "https://gitee.com/jiekemt/CapsLockLite/releases/download/v1.33.0/update.json";
                string githubManifestUrl = "https://github.com/jiekemt/CapsLockLite/releases/download/v1.33.0/update.json";
                string giteeManifest = "{\"version\":\"1.33.0\",\"summary\":\"自动更新与新版关于页\"}";
                string githubManifest = "{\"version\":\"v1.33.0\",\"summary\":\"GitHub summary\"}";
                UpdateService.TestFetcher = delegate(string url)
                {
                    if (url == UpdateService.GiteeReleasesApi) return giteeLatest;
                    if (url == UpdateService.GitHubLatestApi) return githubLatest;
                    if (url == giteeManifestUrl) return giteeManifest;
                    if (url == githubManifestUrl) return githubManifest;
                    throw new InvalidOperationException("unexpected url " + url);
                };
                UpdateCheckResult result = UpdateService.CheckLatest();
                Check("update check: both sources report a newer release", result.Success && result.UpdateAvailable && result.Release != null && result.Release.VersionText == "1.33.0", result == null ? "" : result.Error);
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
                string giteeNoManifest = "[" + GiteeFixture("v1.33.0", "no manifest", false, true, false) + "]";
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
                    if (url == UpdateService.GiteeReleasesApi) return "[" + GiteeFixture("v1.32.0", "current", false, true) + "]";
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
                File.WriteAllText(manifest, "pid=12345\r\ntargetExe=C:\\x\\CapsLockLite.exe\r\nsha256=" + TestShaA + "\r\nversion=1.32.0\r\n", new UTF8Encoding(false));
                Dictionary<string, string> parsed = SelfUpdater.ReadManifest(manifest);
                Check("updater: manifest round-trips values", parsed.Count == 4 && parsed["pid"] == "12345" && parsed["sha256"] == TestShaA && parsed["version"] == "1.32.0", parsed.Count.ToString());
                bool missingThrown = false;
                try { SelfUpdater.ReadManifest(Path.Combine(root, "nope.txt")); }
                catch (FileNotFoundException) { missingThrown = true; }
                Check("updater: missing manifest is reported", missingThrown, "");
            }
            finally { try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { } }
        }

        private static void TestUpdateFeature()
        {
            TestUpdateScheduleAndParsing();
            TestUpdateSumsAndUrls();
            TestUpdateReleases();
            TestUpdateCheckOffline();
            TestUpdaterHelpers();
            TestUpdateManifest();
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
