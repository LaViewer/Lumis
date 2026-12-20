using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Lumis.Core
{
    public class AppRelease
    {
        public string Version = "", Notes = "", ExeUrl = "", Sha256 = "", PageUrl = "";
        public long Size;
        public bool Required;
    }

    /// <summary>
    /// Self-update from the project's GitHub releases. A release needs the asset "Lumis.exe";
    /// GitHub's SHA-256 digest of that asset is checked before the exe is swapped.
    /// Writing [required] into the release notes makes the update mandatory for every older version.
    /// </summary>
    public static class AppUpdate
    {
        /// <summary>"owner/repository" on GitHub. Empty = update check switched off (until the repository exists).</summary>
        public const string Repo = "LaViewer/Lumis";
#if DEBUG
        // Test builds only: a local feed that imitates GitHub (never compiled into release builds)
        static readonly string TestFeed = Environment.GetEnvironmentVariable("LUMIS_TEST_UPDATE_FEED") ?? "";
#else
        const string TestFeed = "";
#endif
        public static bool Enabled => Repo.Length > 0 || TestFeed.Length > 0;
        static string ApiUrl => TestFeed.Length > 0 ? TestFeed + "/releases" : $"https://api.github.com/repos/{Repo}/releases?per_page=30";
        static string DownloadPrefix => TestFeed.Length > 0 ? TestFeed + "/download/" : $"https://github.com/{Repo}/releases/download/";
        public static string ReleasesPage => "https://github.com/" + Repo + "/releases";
        static string OldExe => Path.Combine(Path.GetDirectoryName(AppInfo.ExePath), Path.GetFileNameWithoutExtension(AppInfo.ExePath) + ".old");

        public static async Task<AppRelease> Check()
        {
            if (!Enabled) return null;
            var current = Upscaler.ParseVersion(AppInfo.Version);
            var json = await Net.GetText(ApiUrl, 10).ConfigureAwait(false);
            if (!(Json.ParseAny(json) is object[] list)) return null;
            AppRelease newest = null; Version newestV = current; bool required = false;
            foreach (var o in list.OfType<Dictionary<string, object>>())
            {
                if (o.TryGetValue("draft", out var d) && d is bool db && db) continue;
                if (o.TryGetValue("prerelease", out var p) && p is bool pb && pb) continue;
                var v = Upscaler.ParseVersion(Json.Str(o, "tag_name"));
                if (v <= current) continue;
                var body = Json.Str(o, "body");
                if (body.IndexOf("[required]", StringComparison.OrdinalIgnoreCase) >= 0) required = true;
                if (v <= newestV) continue;
                var asset = Json.Arr(o, "assets").FirstOrDefault(a => string.Equals(Json.Str(a, "name"), "Lumis.exe", StringComparison.OrdinalIgnoreCase));
                if (asset == null) continue;
                var url = Json.Str(asset, "browser_download_url");
                var digest = Json.Str(asset, "digest");
                if (!url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase) || !digest.StartsWith("sha256:")) continue;
                newestV = v;
                newest = new AppRelease
                {
                    Version = v.ToString(3), ExeUrl = url, Sha256 = digest.Substring(7).ToLowerInvariant(), Size = Json.Long(asset, "size"),
                    PageUrl = Json.Str(o, "html_url"),
                    Notes = Regex.Replace(body.Replace("[required]", "").Replace("[REQUIRED]", ""), @"\r?\n{3,}", "\n\n").Trim()
                };
            }
            if (newest != null) newest.Required = required;
            if (newest != null) Log.Info($"App update available: {newest.Version}{(required ? " (required)" : "")}");
            return newest;
        }

        /// <summary>Version that is already downloaded and swapped in (becomes active with the next start), or null.</summary>
        public static string StagedVersion { get; private set; }

        /// <summary>
        /// Downloads the new exe next to the running one, verifies it and swaps the files.
        /// Windows lets a running exe be renamed, so the running copy becomes Lumis.old and the new one takes its place;
        /// the next start (or Restart()) runs the new version and deletes Lumis.old.
        /// </summary>
        public static async Task Stage(AppRelease r, IProgress<string> status)
        {
            if (StagedVersion != null) return;
            var dir = Path.GetDirectoryName(AppInfo.ExePath);
            if (!FileUtil.CanWrite(dir)) throw new UserException("err_update_readonly", dir);
            var tmp = AppInfo.ExePath + ".new";
            await Net.Download(r.ExeUrl, tmp, new Progress<int>(pc => status?.Report(Loc.F("st_downloading", "Lumis " + r.Version, pc))), r.Size).ConfigureAwait(false);
            if (FileUtil.Sha256(tmp) != r.Sha256) { File.Delete(tmp); throw new UserException("err_checksum"); }
            if (!FileUtil.IsPe(tmp)) { File.Delete(tmp); throw new UserException("err_bad_package"); }
            status?.Report(Loc.T("st_scanning_virus"));
            if (!FileUtil.VirusScan(tmp)) { File.Delete(tmp); throw new UserException("err_virus"); }
            if (File.Exists(OldExe)) File.Delete(OldExe);
            File.Move(AppInfo.ExePath, OldExe);
            try { File.Move(tmp, AppInfo.ExePath); }
            catch { File.Move(OldExe, AppInfo.ExePath); throw; }
            StagedVersion = r.Version;
            Log.Info("Update " + r.Version + " installed, active with the next start.");
        }

        /// <summary>Starts the (already swapped) new exe; the caller then shuts the app down.</summary>
        public static void Restart()
        {
            Log.Info("Restarting for update " + StagedVersion);
            Process.Start(new ProcessStartInfo(AppInfo.ExePath, "--updated") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(AppInfo.ExePath) });
        }
        /// <summary>Removes the previous exe after an update (it may still be locked for a moment).</summary>
        public static void CleanupOld()
        {
            Task.Run(async () =>
            {
                for (int i = 0; i < 10 && File.Exists(OldExe); i++)
                {
                    try { File.Delete(OldExe); } catch { await Task.Delay(1000).ConfigureAwait(false); }
                }
            });
        }
    }
}
