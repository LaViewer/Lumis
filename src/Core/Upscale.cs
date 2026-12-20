using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Lumis.Core
{
    public class OptiRelease
    {
        public string Checked { get; set; }
        public string Version { get; set; }
        public string Asset { get; set; }
        public string Url { get; set; }
        public long Size { get; set; }
        public string Digest { get; set; }
    }

    public class WikiEntry
    {
        public string Name, Key, Page, Status, Inputs, Notes;   // Status: ok / partial / broken
    }

    public class WikiDetails
    {
        public string Page { get; set; }
        public List<string> FileNames { get; set; } = new List<string>();
        public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
        public string Issues { get; set; } = "";
        public string Notes { get; set; } = "";
    }

    /// <summary>What Lumis installed into a game (used to remove it again without leftovers).</summary>
    public class InstallManifest
    {
        public string Kind { get; set; }             // "upscale" or "hdr"
        public string Version { get; set; }
        public string Installed { get; set; }
        public string Name { get; set; }
        public string GameDir { get; set; }
        public string Exe { get; set; }
        public string Proxy { get; set; }
        public List<string> Files { get; set; } = new List<string>();      // added (deleted on removal)
        public List<string> Replaced { get; set; } = new List<string>();   // existed before (backup restored on removal)
        public List<string> Extra { get; set; } = new List<string>();      // logs etc. created by the mod at runtime
        public bool FrameGen { get; set; }
        public string ModName { get; set; }
        public string ModFile { get; set; }
        public Dictionary<string, string> IniBefore { get; set; } = new Dictionary<string, string>();  // "file|section|key" -> previous value ("" = absent)
        public Dictionary<string, string> Settings { get; set; } = new Dictionary<string, string>();
        public Dictionary<string, string> Renamed { get; set; } = new Dictionary<string, string>();    // game fixes: full path -> renamed full path (renamed back on removal)
    }

    public static class Manifests
    {
        public static string Dir(Game g) => Path.Combine(AppPaths.Games, g.Id);
        public static string PathOf(Game g, string kind) => Path.Combine(Dir(g), kind + ".json");
        public static InstallManifest Read(Game g, string kind)
        {
            var m = Json.Read<InstallManifest>(PathOf(g, kind));
            if (m != null && !string.Equals(m.GameDir, g.GameDir, StringComparison.OrdinalIgnoreCase)) return null;   // other game with the same id
            return m;
        }
        public static void Write(Game g, string kind, InstallManifest m) { Directory.CreateDirectory(Dir(g)); Json.Write(PathOf(g, kind), m); }
        public static void Delete(Game g, string kind) { try { File.Delete(PathOf(g, kind)); } catch { } }
        public static string BackupDir(Game g, string kind) => Path.Combine(Dir(g), kind + "-backup");

        /// <summary>All files Lumis put into any game folder (they do not count as the game's own files).</summary>
        public static HashSet<string> AllOurFiles()
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in Directory.GetFiles(AppPaths.Games, "*.json", SearchOption.AllDirectories))
                {
                    var m = Json.Read<InstallManifest>(f);
                    if (m?.GameDir == null) continue;
                    foreach (var r in m.Files.Concat(m.Replaced)) h.Add(Path.Combine(m.GameDir, r));
                }
            }
            catch { }
            return h;
        }
    }

    /// <summary>Simple INI editing that keeps comments and order (OptiScaler.ini, ReShade.ini).</summary>
    public static class Ini
    {
        public static string Get(string file, string section, string key)
        {
            if (!File.Exists(file)) return null;
            string sec = "";
            foreach (var line in File.ReadAllLines(file))
            {
                var t = line.Trim();
                var ms = Regex.Match(t, @"^\[(.+)\]$");
                if (ms.Success) { sec = ms.Groups[1].Value; continue; }
                var mk = Regex.Match(t, @"^([A-Za-z0-9_.]+)\s*=\s*(.*)$");
                if (mk.Success && string.Equals(sec, section, StringComparison.OrdinalIgnoreCase) && string.Equals(mk.Groups[1].Value, key, StringComparison.OrdinalIgnoreCase)) return mk.Groups[2].Value;
            }
            return null;
        }

        /// <summary>Sets values. Keys are "Section.Key"; "*.Key" means: first match in any section. Missing keys are appended to their section (or the section is created) when create=true.</summary>
        public static List<string> Set(string file, IDictionary<string, string> values, bool create, InstallManifest record = null)
        {
            var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string sec = "";
            for (int i = 0; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                var ms = Regex.Match(t, @"^\[(.+)\]$");
                if (ms.Success) { sec = ms.Groups[1].Value; continue; }
                var mk = Regex.Match(t, @"^([A-Za-z0-9_.]+)\s*=\s*(.*)$");
                if (!mk.Success) continue;
                var k = mk.Groups[1].Value;
                string hit = null;
                foreach (var want in values.Keys)
                {
                    if (done.Contains(want)) continue;
                    var dot = want.LastIndexOf('.');
                    var ws = want.Substring(0, dot); var wk = want.Substring(dot + 1);
                    if (!string.Equals(wk, k, StringComparison.OrdinalIgnoreCase)) continue;
                    if (ws == "*" || string.Equals(ws, sec, StringComparison.OrdinalIgnoreCase)) { hit = want; break; }
                }
                if (hit == null) continue;
                Remember(record, file, sec, k, mk.Groups[2].Value);
                lines[i] = k + "=" + values[hit];
                done.Add(hit);
            }
            var missing = values.Keys.Where(k => !done.Contains(k)).ToList();
            if (create)
            {
                foreach (var want in missing.ToList())
                {
                    var dot = want.LastIndexOf('.');
                    var ws = want.Substring(0, dot); var wk = want.Substring(dot + 1);
                    if (ws == "*") continue;
                    int idx = lines.FindIndex(l => string.Equals(l.Trim(), "[" + ws + "]", StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) { if (lines.Count > 0 && lines[lines.Count - 1].Trim().Length > 0) lines.Add(""); lines.Add("[" + ws + "]"); idx = lines.Count - 1; }
                    int end = idx + 1;
                    while (end < lines.Count && !Regex.IsMatch(lines[end].Trim(), @"^\[.+\]$")) end++;
                    while (end > idx + 1 && lines[end - 1].Trim().Length == 0) end--;
                    lines.Insert(end, wk + "=" + values[want]);
                    Remember(record, file, ws, wk, "");
                    missing.Remove(want);
                }
            }
            File.WriteAllLines(file, lines, new UTF8Encoding(false));
            return missing;
        }

        static void Remember(InstallManifest m, string file, string sec, string key, string before)
        {
            if (m == null) return;
            var id = Path.GetFileName(file) + "|" + sec + "|" + key;
            if (!m.IniBefore.ContainsKey(id)) m.IniBefore[id] = before;
        }

        /// <summary>Restores values recorded in a manifest ("" = remove the line).</summary>
        public static void Restore(InstallManifest m, string fileName)
        {
            var file = Path.Combine(m.GameDir, fileName);
            if (!File.Exists(file)) return;
            var mine = m.IniBefore.Where(kv => kv.Key.StartsWith(fileName + "|", StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0) return;
            var lines = File.ReadAllLines(file).ToList();
            string sec = "";
            for (int i = 0; i < lines.Count; i++)
            {
                var t = lines[i].Trim();
                var ms = Regex.Match(t, @"^\[(.+)\]$");
                if (ms.Success) { sec = ms.Groups[1].Value; continue; }
                var mk = Regex.Match(t, @"^([A-Za-z0-9_.]+)\s*=");
                if (!mk.Success) continue;
                foreach (var kv in mine)
                {
                    var p = kv.Key.Split('|');
                    if (string.Equals(p[1], sec, StringComparison.OrdinalIgnoreCase) && string.Equals(p[2], mk.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                    {
                        if (kv.Value.Length == 0) { lines.RemoveAt(i); i--; } else lines[i] = p[2] + "=" + kv.Value;
                        break;
                    }
                }
            }
            File.WriteAllLines(file, lines, new UTF8Encoding(false));
        }
    }

    /// <summary>FSR 4 / upscaling through OptiScaler (github.com/optiscaler/OptiScaler).</summary>
    public static class Upscaler
    {
        const string RepoApi = "https://api.github.com/repos/optiscaler/OptiScaler/releases/latest";
        const string WikiListUrl = "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md";
        public const string WikiBase = "https://github.com/optiscaler/OptiScaler/wiki/";
        static readonly string[] ProxyNames = { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll" };
        static string LatestFile => Path.Combine(AppPaths.Cache, "optiscaler-latest.json");
        static string WikiListFile => Path.Combine(AppPaths.Cache, "optiscaler-compatibility.md");

        // ---------- Library: one unpacked copy per OptiScaler version ----------
        public class LibVersion { public string Version; public string Path; public Version V; }

        public static Version ParseVersion(string v)
        {
            var m = Regex.Match(v ?? "", @"\d+(\.\d+)+");
            return m.Success && System.Version.TryParse(m.Value, out var r) ? r : new Version(0, 0);
        }

        public static List<LibVersion> LibVersions() =>
            Directory.GetDirectories(AppPaths.OptiLib).Where(d => !d.EndsWith(".tmp") && File.Exists(Path.Combine(d, "OptiScaler.dll")))
                .Select(d => new LibVersion { Version = Path.GetFileName(d), Path = d, V = ParseVersion(Path.GetFileName(d)) })
                .OrderByDescending(x => x.V).ToList();

        public static LibVersion Lib => LibVersions().FirstOrDefault();

        public static async Task<OptiRelease> LatestRelease(bool force = false)
        {
            var c = Json.Read<OptiRelease>(LatestFile);
            if (!force && c?.Checked != null && DateTime.TryParse(c.Checked, out var t) && (DateTime.Now - t).TotalHours < 6) return c;
            try
            {
                var j = Json.ParseAny(await Net.GetText(RepoApi).ConfigureAwait(false));
                var asset = Json.Arr(j, "assets").FirstOrDefault(a => Json.Str(a, "name").EndsWith(".7z") || Json.Str(a, "name").EndsWith(".zip"));
                if (asset == null) return c;
                var r = new OptiRelease
                {
                    Checked = DateTime.Now.ToString("s"), Version = Regex.Replace(Json.Str(j, "tag_name"), "^[vV]", ""),
                    Asset = Json.Str(asset, "name"), Url = Json.Str(asset, "browser_download_url"), Size = Json.Long(asset, "size"), Digest = Json.Str(asset, "digest")
                };
                Json.Write(LatestFile, r);
                return r;
            }
            catch (Exception ex) { Log.Warn("OptiScaler version check failed: " + ex.Message); return c; }
        }

        /// <summary>Downloads the newest OptiScaler from GitHub (checksum + antivirus) and unpacks it into the library.</summary>
        public static async Task<LibVersion> EnsureLatest(IProgress<string> status)
        {
            var rel = await LatestRelease(true).ConfigureAwait(false);
            var lib = Lib;
            if (rel?.Url == null) { if (lib != null) return lib; throw new UserException("err_no_optiscaler"); }
            if (lib != null && lib.V >= ParseVersion(rel.Version)) return lib;
            if (!rel.Url.StartsWith("https://github.com/optiscaler/OptiScaler/", StringComparison.OrdinalIgnoreCase)) throw new UserException("err_untrusted_source", rel.Url);
            var file = Path.Combine(AppPaths.Downloads, rel.Asset);
            Log.Info($"Downloading OptiScaler {rel.Version} ({rel.Size / 1048576} MB)");
            await Net.Download(rel.Url, file, new Progress<int>(p => status?.Report(Loc.F("st_downloading", "OptiScaler " + rel.Version, p))), rel.Size).ConfigureAwait(false);
            var m = Regex.Match(rel.Digest ?? "", "^sha256:([0-9a-fA-F]{64})$");
            if (m.Success)
            {
                if (FileUtil.Sha256(file) != m.Groups[1].Value.ToLowerInvariant()) { File.Delete(file); throw new UserException("err_checksum"); }
                Log.Info("Checksum matches GitHub.");
            }
            status?.Report(Loc.T("st_scanning_virus"));
            if (!FileUtil.VirusScan(file)) { File.Delete(file); throw new UserException("err_virus"); }
            status?.Report(Loc.T("st_extracting"));
            var target = Path.Combine(AppPaths.OptiLib, rel.Version); var tmp = target + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            await FileUtil.Extract(file, tmp, status).ConfigureAwait(false);
            var dll = Directory.GetFiles(tmp, "OptiScaler.dll", SearchOption.AllDirectories).FirstOrDefault() ?? throw new UserException("err_bad_package");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(Path.GetDirectoryName(dll), target);
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            File.Delete(file);
            Log.Info($"OptiScaler {rel.Version} ready.");
            foreach (var old in LibVersions().Skip(2)) try { Directory.Delete(old.Path, true); } catch { }
            return Lib;
        }

        // ---------- OptiScaler compatibility list (wiki) ----------
        static List<WikiEntry> _wiki;
        public static async Task<List<WikiEntry>> WikiList()
        {
            if (_wiki != null) return _wiki;
            var f = WikiListFile;
            if (!File.Exists(f) || (DateTime.Now - File.GetLastWriteTime(f)).TotalHours > 24)
            {
                try { var c = await Net.GetText(WikiListUrl).ConfigureAwait(false); if (c.Length > 10000) File.WriteAllText(f, c, new UTF8Encoding(false)); }
                catch (Exception ex) { Log.Warn("OptiScaler list not reachable: " + ex.Message); }
            }
            var rows = new List<WikiEntry>();
            if (File.Exists(f))
                foreach (var line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    if (!line.StartsWith("|")) continue;
                    var cells = line.Trim().Trim('|').Split('|');
                    if (cells.Length < 3) continue;
                    var status = cells[1];
                    var st = status.Contains("\u2705") ? "ok" : status.Contains("\u274C") ? "broken" : status.Contains("\u26A0") ? "partial" : "";
                    if (st == "") continue;
                    var nameCell = cells[0].Trim(); var name = nameCell; var page = "";
                    var m = Regex.Match(nameCell, @"^\[(.+?)\]\((.+)\)$");
                    if (m.Success) { name = m.Groups[1].Value; page = m.Groups[2].Value; }
                    rows.Add(new WikiEntry { Name = name, Key = GameScanner.NameKey(name), Page = page, Status = st, Inputs = cells[2].Trim(), Notes = cells.Length >= 5 ? Regex.Replace(cells[4], @"<br\s*/?>", " ").Trim() : "" });
                }
            _wiki = rows;
            return rows;
        }

        public static WikiEntry FindWiki(string name, List<WikiEntry> list)
        {
            var k = GameScanner.NameKey(name);
            if (k.Length < 3 || list == null) return null;
            var e = list.FirstOrDefault(x => x.Key == k);
            if (e != null) return e;
            return list.Where(x => x.Key.Length >= 6 && k.Length >= 6 && (x.Key.StartsWith(k) || k.StartsWith(x.Key))).OrderBy(x => Math.Abs(x.Key.Length - k.Length)).FirstOrDefault();
        }

        /// <summary>Game page in the OptiScaler wiki: recommended file name and settings (cached 7 days).</summary>
        public static async Task<WikiDetails> WikiDetailsFor(string page)
        {
            if (string.IsNullOrEmpty(page)) return null;
            var f = Path.Combine(AppPaths.WikiPages, Regex.Replace(page, "[^A-Za-z0-9_-]", "_") + ".json");
            if (File.Exists(f) && (DateTime.Now - File.GetLastWriteTime(f)).TotalDays < 7) return Json.Read<WikiDetails>(f);
            try
            {
                var url = page.StartsWith("http") ? page : WikiBase + Uri.EscapeDataString(Uri.UnescapeDataString(page));
                var html = await Net.GetText(url).ConfigureAwait(false);
                int i = html.IndexOf("markdown-body"); if (i < 0) return null;
                var body = html.Substring(i);
                var rows = new Dictionary<string, string>();
                foreach (Match m in Regex.Matches(body, @"(?s)<tr>\s*<td[^>]*>(.*?)</td>\s*<td[^>]*>(.*?)</td>"))
                {
                    var k = Regex.Replace(m.Groups[1].Value, "<[^>]+>", "").Trim();
                    var v = System.Net.WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(Regex.Replace(m.Groups[2].Value, @"<br\s*/?>", " | "), "<[^>]+>", ""), @"\s+", " ").Trim());
                    if (k.Length > 0 && !rows.ContainsKey(k)) rows[k] = v;
                }
                var d = new WikiDetails { Page = page };
                rows.TryGetValue("Filename", out var fn);
                foreach (Match m in Regex.Matches(fn ?? "", @"(?i)\b[a-z0-9_]+\.(dll|asi)\b")) d.FileNames.Add(m.Value.ToLowerInvariant());
                rows.TryGetValue("Settings", out var st);
                foreach (Match m in Regex.Matches(st ?? "", @"\b([A-Z][A-Za-z0-9]+)\s*=\s*(true|false|-?\d+(\.\d+)?|0x[0-9A-Fa-f]+|[a-z][a-z0-9_]*)\b"))
                    if (!d.Settings.ContainsKey(m.Groups[1].Value)) d.Settings[m.Groups[1].Value] = m.Groups[2].Value;
                rows.TryGetValue("Known Issues", out var iss); d.Issues = iss ?? "";
                rows.TryGetValue("Notes", out var notes); d.Notes = notes ?? "";
                Json.Write(f, d);
                return d;
            }
            catch (Exception ex) { Log.Warn("Wiki page " + page + ": " + ex.Message); return null; }
        }

        // ---------- State ----------
        public static string InstalledVersion(Game g, InstallManifest m)
        {
            if (m == null) return "";
            var p = Path.Combine(m.GameDir, m.Proxy ?? "");
            try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(p).ProductVersion; var mm = Regex.Match(v ?? "", @"^\s*(\d+(\.\d+)+)"); if (mm.Success) return mm.Groups[1].Value; } catch { }
            return m.Version ?? "";
        }

        /// <summary>An OptiScaler not installed by Lumis (e.g. by hand or another tool): its file name, else "".</summary>
        public static string FindForeign(Game g)
        {
            var ours = Manifests.AllOurFiles();
            foreach (var pn in ProxyNames.Concat(new[] { "OptiScaler.asi", "d3d11.dll", "nvngx.dll" }))
            {
                var p = Path.Combine(g.GameDir, pn);
                if (File.Exists(p) && !ours.Contains(p) && GameScanner.IsOptiScaler(p)) return pn;
            }
            // Installed under an unusual name (some guides use other DLL names): an OptiScaler.ini gives it away
            if (File.Exists(Path.Combine(g.GameDir, "OptiScaler.ini")))
                try
                {
                    foreach (var p in Directory.GetFiles(g.GameDir).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".asi", StringComparison.OrdinalIgnoreCase)))
                        if (!ours.Contains(p) && GameScanner.IsOptiScaler(p)) return Path.GetFileName(p);
                }
                catch { }
            return "";
        }

        /// <summary>The AMD driver notes per program whether FSR 4 really ran (HKCU\Software\AMD\HKIDs).</summary>
        public static string Fsr4ConfirmedByDriver(string exeName)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\AMD\HKIDs"))
                {
                    if (k == null) return "";
                    foreach (var n in k.GetValueNames())
                        if (n.EndsWith("*" + exeName, StringComparison.OrdinalIgnoreCase))
                        {
                            var m = Regex.Match(Convert.ToString(k.GetValue(n)), @"fsr4_upscale_ver\?([0-9.]+)");
                            if (m.Success) return m.Groups[1].Value;
                        }
                }
            }
            catch { }
            return "";
        }

        // ---------- Install / remove / update ----------
        static Dictionary<string, string> BuildSettings(Game g, bool frameGen, WikiDetails wiki)
        {
            var s = new Dictionary<string, string>
            {
                ["Upscalers.Dx12Upscaler"] = "fsr31",          // FSR 3.1 path = FSR 4 on supported AMD cards
                ["Upscalers.Dx11Upscaler"] = "fsr31_12",
                ["Upscalers.VulkanUpscaler"] = "fsr31_12",
                ["Log.LogToFile"] = "true", ["Log.LogLevel"] = "2", ["Hotfix.CheckForUpdate"] = "false",
            };
            // Games with FSR or XeSS need no NVIDIA disguise (avoids image errors/warnings per the wiki)
            if (g.Inputs.Any(i => i != "DLSS")) s["Spoofing.Dxgi"] = "false";
            if (AppSettings.Current.ForceInt8 && Hardware.Gpu.Fsr4Level == 0) s["FSR.Fsr4ForceEnableInt8"] = "1";
            if (Hardware.IsWindows10) s["FSR.FsrAgilitySDKUpgrade"] = "true";
            if (wiki?.Settings != null)
                foreach (var kv in wiki.Settings)
                    if (!Regex.IsMatch(kv.Key, "^(Dx11Upscaler|Dx12Upscaler|VulkanUpscaler|LogToFile|LogLevel|CheckForUpdate)$")) s["*." + kv.Key] = kv.Value;
            if (frameGen && g.Api == "DX12") { s["FrameGen.Enabled"] = "true"; s["FrameGen.FGInput"] = "upscaler"; s["FrameGen.FGOutput"] = "fsrfg"; }
            return s;
        }

        public static string BlockReason(Game g, WikiEntry wiki)
        {
            if (g.AntiCheat) return Loc.F("blk_anticheat", g.AntiCheatName);
            if (g.Online) return Loc.T("blk_online");
            if (g.LockedStoreApp) return Loc.T("blk_store_locked");
            if (wiki?.Status == "broken") return Loc.T("blk_wiki_broken");
            if (g.Inputs.Count == 0 && (!g.Manual || g.ExeWithoutUpscaler)) return Loc.T("blk_no_input");
            if (g.Api == "DX9" || g.Api == "OpenGL") return Loc.F("blk_api", g.Api);
            return "";
        }

        public static async Task Install(Game g, bool frameGen, IProgress<string> status)
        {
            var wikiList = await WikiList().ConfigureAwait(false);
            var we = FindWiki(g.Name, wikiList);
            var reason = BlockReason(g, we);
            if (reason.Length > 0) throw new UserException("err_plain", reason);
            if (GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            if (!FileUtil.CanWrite(g.GameDir)) throw new UserException("err_readonly", g.GameDir);
            if (Manifests.Read(g, "upscale") != null) { await Update(g, status).ConfigureAwait(false); return; }
            var foreign = FindForeign(g);
            if (foreign.Length > 0) throw new UserException("err_foreign", foreign);
            var lib = Lib ?? await EnsureLatest(status).ConfigureAwait(false);
            status?.Report(Loc.F("st_installing", g.Name));
            var wiki = await WikiDetailsFor(we?.Page).ConfigureAwait(false);

            // File name OptiScaler loads under: wiki recommendation, otherwise the first free standard name
            var names = new List<string>();
            if (wiki?.FileNames != null) names.AddRange(wiki.FileNames.Where(n => ProxyNames.Contains(n)));
            names.AddRange(g.Api == "Vulkan" ? new[] { "winmm.dll", "version.dll", "dbghelp.dll" } : ProxyNames);
            var proxy = names.FirstOrDefault(n => !File.Exists(Path.Combine(g.GameDir, n))) ?? throw new UserException("err_no_proxy");

            bool dlssOnly = g.Inputs.All(i => i == "DLSS");
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "setup_linux.sh", "setup_windows.bat", "dlssg_to_fsr3_amd_is_better.dll" };
            if (!dlssOnly) { skip.Add("fakenvapi.dll"); skip.Add("fakenvapi.ini"); }
            if (g.Api != "Vulkan") { skip.Add("amd_fidelityfx_vk.dll"); skip.Add("amd_fidelityfx_upscaler_vk.dll"); skip.Add("amd_fidelityfx_framegeneration_vk.dll"); }
            var plan = new List<(string src, string rel)>();
            foreach (var f in Directory.GetFiles(lib.Path, "*", SearchOption.AllDirectories))
            {
                var rel = FileUtil.Relative(lib.Path, f);
                var name = Path.GetFileName(f);
                if (skip.Contains(name) || name.IndexOf("README", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (rel.StartsWith(@"D3D12_Optiscaler\", StringComparison.OrdinalIgnoreCase) && !Hardware.IsWindows10) continue;
                if (rel.StartsWith(@"Licenses\", StringComparison.OrdinalIgnoreCase)) rel = @"OptiScaler-Licenses\" + rel.Substring(9);
                plan.Add((f, rel.Equals("OptiScaler.dll", StringComparison.OrdinalIgnoreCase) ? proxy : rel));
            }
            var m = new InstallManifest { Kind = "upscale", Version = lib.Version, Installed = DateTime.Now.ToString("s"), Name = g.Name, GameDir = g.GameDir, Exe = g.ExeName, Proxy = proxy, FrameGen = frameGen };
            foreach (var p in plan) (File.Exists(Path.Combine(g.GameDir, p.rel)) ? m.Replaced : m.Files).Add(p.rel);
            m.Extra.AddRange(new[] { "OptiScaler.log", "fakenvapi.log" });
            Manifests.Write(g, "upscale", m);    // written first: an interrupted install stays removable
            try
            {
                var bak = Manifests.BackupDir(g, "upscale");
                foreach (var r in m.Replaced) { var d = Path.Combine(bak, r); Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(Path.Combine(g.GameDir, r), d, true); }
                foreach (var p in plan) { var t = Path.Combine(g.GameDir, p.rel); Directory.CreateDirectory(Path.GetDirectoryName(t)); File.Copy(p.src, t, true); }
                var set = BuildSettings(g, frameGen, wiki);
                var missing = Ini.Set(Path.Combine(g.GameDir, "OptiScaler.ini"), set, false);
                m.Settings = set; Manifests.Write(g, "upscale", m);
                if (missing.Count > 0) Log.Warn("Not found in OptiScaler.ini: " + string.Join(", ", missing));
            }
            catch
            {
                Log.Error("Install failed - rolling back.");
                try { Remove(g, null, true); } catch { }
                throw;
            }
            Log.Info($"{g.Name}: OptiScaler {lib.Version} installed as {proxy} ({m.Files.Count} new, {m.Replaced.Count} replaced/backed up){(frameGen ? ", frame generation on" : "")}.");
        }

        public static void Remove(Game g, IProgress<string> status, bool force = false)
        {
            if (!force && GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            var m = Manifests.Read(g, "upscale");
            if (m == null) return;
            status?.Report(Loc.F("st_removing", g.Name));
            var hdr = Manifests.Read(g, "hdr");
            foreach (var rel in m.Files.Concat(m.Extra))
            {
                var t = Path.Combine(m.GameDir, rel);
                if (hdr != null && hdr.Files.Contains(rel, StringComparer.OrdinalIgnoreCase)) continue;
                try { if (File.Exists(t)) File.Delete(t); } catch (Exception ex) { Log.Warn("Delete " + t + ": " + ex.Message); }
            }
            var bak = Manifests.BackupDir(g, "upscale");
            foreach (var rel in m.Replaced) { var b = Path.Combine(bak, rel); if (File.Exists(b)) File.Copy(b, Path.Combine(m.GameDir, rel), true); }
            foreach (var d in m.Files.Select(Path.GetDirectoryName).Where(d => !string.IsNullOrEmpty(d)).Distinct().OrderByDescending(d => d.Length))
            {
                var dp = Path.Combine(m.GameDir, d);
                try { if (Directory.Exists(dp) && !Directory.EnumerateFileSystemEntries(dp).Any()) Directory.Delete(dp); } catch { }
            }
            try { if (Directory.Exists(bak)) Directory.Delete(bak, true); } catch { }
            Manifests.Delete(g, "upscale");
            Log.Info(g.Name + ": OptiScaler removed, original files restored.");
        }

        /// <summary>Replaces only the program files with the newest version; OptiScaler.ini (settings) stays.</summary>
        public static async Task<bool> Update(Game g, IProgress<string> status)
        {
            var lib = await EnsureLatest(status).ConfigureAwait(false);
            var m = Manifests.Read(g, "upscale");
            if (m == null) return false;
            if (GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            var cur = InstalledVersion(g, m);
            if (ParseVersion(cur) >= lib.V) return true;
            int n = CopyLibFiles(lib, g.GameDir, m.Proxy, m.Files.Concat(m.Replaced));
            m.Version = lib.Version; Manifests.Write(g, "upscale", m);
            Log.Info($"{g.Name}: OptiScaler {cur} -> {lib.Version} ({n} files, settings kept).");
            return true;
        }

        /// <summary>Updates an OptiScaler that another tool or the user installed (only files already present are replaced).</summary>
        public static async Task UpdateForeign(Game g, IProgress<string> status)
        {
            var proxy = FindForeign(g);
            if (proxy.Length == 0) return;
            if (GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            var lib = await EnsureLatest(status).ConfigureAwait(false);
            var present = Directory.GetFiles(lib.Path, "*", SearchOption.AllDirectories).Select(f => FileUtil.Relative(lib.Path, f))
                .Where(r => !r.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(g.GameDir, r))).ToList();
            present.Add(proxy);
            var bak = Path.Combine(Manifests.Dir(g), "foreign-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            foreach (var r in present) { var src = Path.Combine(g.GameDir, r); if (!File.Exists(src)) continue; var d = Path.Combine(bak, r); Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(src, d, true); }
            int n = CopyLibFiles(lib, g.GameDir, proxy, present);
            Log.Info($"{g.Name}: existing OptiScaler ({proxy}) updated to {lib.Version}, {n} files. Backup: {bak}");
        }

        static int CopyLibFiles(LibVersion lib, string gameDir, string proxy, IEnumerable<string> rels)
        {
            var libFiles = Directory.GetFiles(lib.Path, "*", SearchOption.AllDirectories).ToDictionary(f => FileUtil.Relative(lib.Path, f).ToLowerInvariant(), f => f);
            int n = 0;
            foreach (var rel in rels.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (rel.Equals("OptiScaler.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var key = rel.Equals(proxy, StringComparison.OrdinalIgnoreCase) ? "optiscaler.dll" : rel.StartsWith(@"OptiScaler-Licenses\", StringComparison.OrdinalIgnoreCase) ? @"licenses\" + rel.Substring(20).ToLowerInvariant() : rel.ToLowerInvariant();
                if (!libFiles.TryGetValue(key, out var src)) continue;
                File.Copy(src, Path.Combine(gameDir, rel), true); n++;
            }
            return n;
        }

        public static void SetFrameGen(Game g, bool on)
        {
            var m = Manifests.Read(g, "upscale");
            if (m == null) return;
            var ini = Path.Combine(m.GameDir, "OptiScaler.ini");
            var set = on && g.Api == "DX12"
                ? new Dictionary<string, string> { ["FrameGen.Enabled"] = "true", ["FrameGen.FGInput"] = "upscaler", ["FrameGen.FGOutput"] = "fsrfg" }
                : new Dictionary<string, string> { ["FrameGen.Enabled"] = "auto", ["FrameGen.FGInput"] = "auto", ["FrameGen.FGOutput"] = "auto" };
            Ini.Set(ini, set, false);
            m.FrameGen = on; Manifests.Write(g, "upscale", m);
            Log.Info($"{g.Name}: frame generation {(on ? "on" : "off")}.");
        }
    }
}
