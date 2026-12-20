using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Lumis.Core
{
    /// <summary>One row of the RenoDX mod list (github.com/clshortfuse/renodx/wiki/Mods).</summary>
    public class HdrMod
    {
        public string Name { get; set; } = "";
        public string Key { get; set; } = "";
        public List<string> Keys { get; set; } = new List<string>();
        public string Maintainer { get; set; } = "";
        public bool Working { get; set; }                 // ✅ = working, 🚧 = in progress
        public string Note { get; set; } = "";
        public string Addon64 { get; set; } = "";
        public string Addon32 { get; set; } = "";
        public string Nexus { get; set; } = "";
        public string Page { get; set; } = "";             // other link (GitHub page, Discord ...)
        public string Generic { get; set; } = "";          // "" or Unreal / Unity / Source
        public bool Direct => Addon64.Length > 0 || Addon32.Length > 0;
    }

    /// <summary>HDR through RenoDX (an add-on for ReShade). ReShade comes from reshade.me, the mods from their authors' GitHub pages.</summary>
    public static class HdrInstaller
    {
        const string ModsUrl = "https://raw.githubusercontent.com/wiki/clshortfuse/renodx/Mods.md";
        public const string ModsPage = "https://github.com/clshortfuse/renodx/wiki/Mods";
        const string ReShadeUrl = "https://reshade.me/downloads/ReShade_Setup_Addon.exe";
        static string ModsFile => Path.Combine(AppPaths.Cache, "renodx-mods.md");
        static string ReShadeChecked => Path.Combine(AppPaths.Cache, "reshade-checked.txt");

        // ---------- Mod list ----------
        static List<HdrMod> _mods;
        public static HdrMod UnrealGeneric, UnityGeneric;

        public static async Task<List<HdrMod>> Mods(bool refresh = false)
        {
            if (_mods != null && !refresh) return _mods;
            var f = ModsFile;
            if (refresh || !File.Exists(f) || (DateTime.Now - File.GetLastWriteTime(f)).TotalHours > 12)
            {
                try { var c = await Net.GetText(ModsUrl).ConfigureAwait(false); if (c.Length > 20000) File.WriteAllText(f, c, new UTF8Encoding(false)); }
                catch (Exception ex) { Log.Warn("RenoDX list not reachable: " + ex.Message); }
            }
            _mods = File.Exists(f) ? Parse(File.ReadAllText(f, Encoding.UTF8)) : new List<HdrMod>();
            Log.Info($"RenoDX list: {_mods.Count} entries, {_mods.Count(m => m.Direct)} with direct download.");
            return _mods;
        }

        static readonly Regex BadgeLink = new Regex(@"\[!\[([^\]]*)\]\([^)]*\)\]\(([^)\s]+)\)");
        static readonly Regex PlainLink = new Regex(@"(?<!!)\[([^\]]+)\]\((https?://[^)\s]+)\)");

        static List<HdrMod> Parse(string md)
        {
            var list = new List<HdrMod>();
            var lines = md.Replace("\r", "").Split('\n');
            string section = "";   // "", "main", "Unreal", "UnrealLegacy", "Unity", "Source", "stop"
            HdrMod generic = null;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (Regex.IsMatch(line, @"^#\s+List")) { section = "main"; continue; }
                if (Regex.IsMatch(line, @"^#\s+(Related Mods|Deprecated)")) { section = "stop"; continue; }
                if (section == "stop" || section == "") continue;
                if (line.StartsWith("<summary>") && line.Contains("Legacy")) { section = "UnrealLegacy"; continue; }
                var h = Regex.Match(line, @"^###\s+(.+)$");
                if (h.Success)
                {
                    var title = h.Groups[1].Value;
                    if (title.StartsWith("Legend")) continue;
                    generic = new HdrMod { Working = true };
                    if (title.Contains("Unreal Engine Extended")) { section = "Unreal"; generic.Name = "Unreal Engine (generic)"; generic.Generic = "Unreal"; UnrealGeneric = generic; }
                    else if (title.Contains("Unreal Engine")) { section = "UnrealLegacy"; }
                    else if (title.Contains("Unity")) { section = "Unity"; generic.Name = "Unity (generic)"; generic.Generic = "Unity"; UnityGeneric = generic; }
                    else if (title.Contains("Source Engine")) { section = "Source"; generic.Name = "Source Engine (generic)"; generic.Generic = "Source"; }
                    else section = "other";
                    if (section != "other" && section != "UnrealLegacy") FillLinks(generic, title);
                    continue;
                }
                if (section == "Unity" && generic != null && line.Contains("addon")) FillLinks(generic, line);
                if (!line.StartsWith("|") || line.StartsWith("| :") || line.StartsWith("|:") || Regex.IsMatch(line, @"^\|\s*Name\s*\|")) continue;
                if (section == "other" || section == "UnrealLegacy") continue;
                var cells = SplitRow(line);
                if (cells.Count < 2) continue;
                var name = Clean(cells[0]);
                if (name.Length < 2 || name.StartsWith("-")) continue;
                var mod = new HdrMod { Name = name };
                if (section == "main")
                {
                    if (cells.Count < 4) continue;
                    mod.Maintainer = Clean(cells[1]);
                    FillLinks(mod, cells[2]);
                    ParseStatus(mod, cells[3]);
                }
                else
                {
                    if (generic == null) continue;
                    ParseStatus(mod, cells[1]);
                    if (cells.Count > 2) { var extra = Clean(cells[2]); if (extra.Length > 0) mod.Note = (mod.Note.Length > 0 ? mod.Note + " · " : "") + extra; }
                    mod.Generic = generic.Generic; mod.Addon64 = generic.Addon64; mod.Addon32 = generic.Addon32; mod.Maintainer = "RenoDX community";
                    if (mod.Generic == "Source") { mod.Addon64 = ""; mod.Addon32 = ""; mod.Page = ModsPage; mod.Note = "DXVK proxy required (manual setup). " + mod.Note; }
                }
                mod.Keys = NameVariants(name).Select(GameScanner.NameKey).Where(k => k.Length >= 3).Distinct().ToList();
                mod.Key = mod.Keys.FirstOrDefault() ?? "";
                if (mod.Key.Length > 0) list.Add(mod);
            }
            return list;
        }

        static List<string> SplitRow(string line)
        {
            // Split on | that are not inside [...] or (...) - notes can contain pipes inside links
            var cells = new List<string>(); var sb = new StringBuilder(); int depth = 0;
            var s = line.Trim().Trim('|');
            foreach (var c in s)
            {
                if (c == '[' || c == '(') depth++;
                if (c == ']' || c == ')') depth = Math.Max(0, depth - 1);
                if (c == '|' && depth == 0) { cells.Add(sb.ToString().Trim()); sb.Clear(); } else sb.Append(c);
            }
            cells.Add(sb.ToString().Trim());
            return cells;
        }

        static void FillLinks(HdrMod m, string cell)
        {
            foreach (Match b in BadgeLink.Matches(cell)) Classify(m, b.Groups[2].Value, b.Groups[1].Value);
            foreach (Match p in PlainLink.Matches(cell)) Classify(m, p.Groups[2].Value, p.Groups[1].Value);
        }

        static void Classify(HdrMod m, string url, string label)
        {
            url = url.Trim();
            if (url.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase)) { if (m.Addon64.Length == 0) m.Addon64 = url; }
            else if (url.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase)) { if (m.Addon32.Length == 0) m.Addon32 = url; }
            else if (url.IndexOf("nexusmods.com", StringComparison.OrdinalIgnoreCase) >= 0) { if (m.Nexus.Length == 0) m.Nexus = url; }
            else if (url.StartsWith("http") && m.Page.Length == 0 && url.IndexOf("img.shields.io", StringComparison.OrdinalIgnoreCase) < 0) m.Page = url;
        }

        static void ParseStatus(HdrMod m, string cell)
        {
            m.Working = cell.Contains(":white_check_mark:") || cell.Contains("\u2705");
            var note = Regex.Match(cell, "\\(#\\s*\"([^\"]*)\"\\)");
            if (note.Success && note.Groups[1].Value.Trim().Length > 0) m.Note = note.Groups[1].Value.Trim();
        }

        static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"\[([^\]]*)\]\([^)]*\)", "$1");
            s = Regex.Replace(s, @"<[^>]+>", " ");
            s = s.Replace("`", "").Replace("**", "").Replace(":white_check_mark:", "").Replace(":construction:", "");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        /// <summary>"Resident Evil 2, 3 &amp; Village" style rows match several games.</summary>
        static IEnumerable<string> NameVariants(string name)
        {
            yield return name;
            var noParen = Regex.Replace(name, @"\s*\([^)]*\)", "").Trim();
            if (noParen != name) yield return noParen;
            foreach (var part in Regex.Split(noParen, @"\s*(?:/|,|&|\+|\band\b)\s*").Where(p => p.Length > 0))
                if (part != noParen) yield return part;
            // "Resident Evil 2/3" -> "Resident Evil 3"
            var m = Regex.Match(noParen, @"^(.*?\D)\s*(\d+)\s*(?:/|,|&)\s*(.+)$");
            if (m.Success)
                foreach (var tail in Regex.Split(m.Groups[3].Value, @"\s*(?:/|,|&)\s*"))
                    yield return m.Groups[1].Value.Trim() + " " + tail.Trim();
        }

        public static HdrMod Find(Game g, List<HdrMod> mods)
        {
            var k = GameScanner.NameKey(g.Name);
            var direct = mods.Where(m => m.Generic.Length == 0).ToList();
            var hit = direct.FirstOrDefault(m => m.Keys.Contains(k))
                   ?? mods.FirstOrDefault(m => m.Generic.Length > 0 && m.Keys.Contains(k));
            if (hit != null) return hit;
            if (k.Length >= 6)
                hit = mods.Where(m => m.Keys.Any(x => x.Length >= 6 && (x.StartsWith(k) || k.StartsWith(x))))
                          .OrderBy(m => m.Keys.Min(x => Math.Abs(x.Length - k.Length))).FirstOrDefault();
            return hit;
        }

        /// <summary>Generic engine mod for games that are not on the list (experimental).</summary>
        /// <summary>A RenoDX mod that someone else put into the game folder (by hand or with another tool).</summary>
        public static string FindForeign(Game g)
        {
            try
            {
                var ours = Manifests.AllOurFiles();
                foreach (var f in Directory.GetFiles(g.GameDir))
                {
                    var n = Path.GetFileName(f);
                    if ((n.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".addon", StringComparison.OrdinalIgnoreCase))
                        && n.IndexOf("renodx", StringComparison.OrdinalIgnoreCase) >= 0 && !ours.Contains(f)) return n;
                }
            }
            catch { }
            return "";
        }

        public static HdrMod GenericFor(Game g)
        {
            if (g.Engine == "Unreal" && UnrealGeneric?.Direct == true) return UnrealGeneric;
            if (g.Engine == "Unity" && UnityGeneric?.Direct == true) return UnityGeneric;
            return null;
        }

        // ---------- ReShade (add-on version, from reshade.me) ----------
        public class ReShadeLib { public string Version; public string Dir; }

        public static ReShadeLib CurrentReShade()
        {
            var d = Directory.GetDirectories(AppPaths.ReShadeLib).Where(x => File.Exists(Path.Combine(x, "ReShade64.dll")))
                .OrderByDescending(x => Upscaler.ParseVersion(Path.GetFileName(x))).FirstOrDefault();
            return d == null ? null : new ReShadeLib { Version = Path.GetFileName(d), Dir = d };
        }

        public static async Task<ReShadeLib> EnsureReShade(IProgress<string> status, bool force = false)
        {
            var cur = CurrentReShade();
            bool recent = File.Exists(ReShadeChecked) && (DateTime.Now - File.GetLastWriteTime(ReShadeChecked)).TotalDays < 3;
            if (cur != null && recent && !force) return cur;
            try
            {
                var file = Path.Combine(AppPaths.Downloads, "ReShade_Setup_Addon.exe");
                await Net.Download(ReShadeUrl, file, new Progress<int>(p => status?.Report(Loc.F("st_downloading", "ReShade", p)))).ConfigureAwait(false);
                var ver = Regex.Match(FileVersionInfo.GetVersionInfo(file).ProductVersion ?? "", @"\d+(\.\d+)+").Value;
                if (ver.Length == 0) { File.Delete(file); throw new UserException("err_bad_package"); }
                File.WriteAllText(ReShadeChecked, DateTime.Now.ToString("s"));
                if (cur != null && Upscaler.ParseVersion(cur.Version) >= Upscaler.ParseVersion(ver)) { File.Delete(file); return cur; }
                status?.Report(Loc.T("st_scanning_virus"));
                if (!FileUtil.VirusScan(file)) { File.Delete(file); throw new UserException("err_virus"); }
                status?.Report(Loc.T("st_extracting"));
                var target = Path.Combine(AppPaths.ReShadeLib, ver); var tmp = target + ".tmp";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                await FileUtil.Extract(file, tmp, status).ConfigureAwait(false);
                if (!File.Exists(Path.Combine(tmp, "ReShade64.dll"))) throw new UserException("err_bad_package");
                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(tmp, target);
                File.Delete(file);
                Log.Info("ReShade " + ver + " (add-on version) ready.");
                foreach (var old in Directory.GetDirectories(AppPaths.ReShadeLib).Where(x => x != target).ToList()) try { Directory.Delete(old, true); } catch { }
                return CurrentReShade();
            }
            catch (Exception ex)
            {
                if (cur != null) { Log.Warn("ReShade update check failed: " + ex.Message); return cur; }
                throw;
            }
        }

        // ---------- Install / remove ----------
        public static string BlockReason(Game g)
        {
            if (g.AntiCheat) return Loc.F("blk_anticheat", g.AntiCheatName);
            if (g.Online) return Loc.T("blk_online");
            if (g.LockedStoreApp) return Loc.T("blk_store_locked");
            if (g.Api == "Vulkan" || g.Api == "OpenGL") return Loc.F("blk_hdr_api", g.Api);
            return "";
        }

        static bool IsReShade(string file)
        {
            try { var vi = FileVersionInfo.GetVersionInfo(file); return (vi.ProductName ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; }
        }

        static string OptiProxyIn(Game g)
        {
            var m = Manifests.Read(g, "upscale");
            if (m != null) return m.Proxy;
            return Upscaler.FindForeign(g);
        }

        /// <summary>Gets the mod file: download from the author's GitHub page, or a file the user picked (addon or archive).</summary>
        static async Task<string> GetAddon(Game g, HdrMod mod, string userFile, IProgress<string> status)
        {
            string ext = g.Bits == 32 ? ".addon32" : ".addon64";
            if (!string.IsNullOrEmpty(userFile))
            {
                if (userFile.EndsWith(".addon64", StringComparison.OrdinalIgnoreCase) || userFile.EndsWith(".addon32", StringComparison.OrdinalIgnoreCase)) return userFile;
                var tmp = Path.Combine(AppPaths.Downloads, "unpack-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                await FileUtil.Extract(userFile, tmp, status).ConfigureAwait(false);
                var found = Directory.GetFiles(tmp, "*" + ext, SearchOption.AllDirectories).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault()
                         ?? Directory.GetFiles(tmp, "*.addon*", SearchOption.AllDirectories).FirstOrDefault();
                if (found == null) throw new UserException("err_no_addon_in_file");
                var keep = Path.Combine(AppPaths.AddonCache, Path.GetFileName(found));
                File.Copy(found, keep, true);
                try { Directory.Delete(tmp, true); } catch { }
                return keep;
            }
            var url = g.Bits == 32 ? mod.Addon32 : mod.Addon64;
            if (url.Length == 0) throw new UserException(g.Bits == 32 ? "err_no_32bit" : "err_manual_needed");
            if (!Net.IsTrustedCodeHost(url)) throw new UserException("err_untrusted_source", url);
            var file = Path.Combine(AppPaths.AddonCache, Path.GetFileName(new Uri(url).LocalPath));
            await Net.Download(url, file, new Progress<int>(p => status?.Report(Loc.F("st_downloading", mod.Name, p)))).ConfigureAwait(false);
            if (!FileUtil.IsPe(file)) { File.Delete(file); throw new UserException("err_bad_package"); }
            status?.Report(Loc.T("st_scanning_virus"));
            if (!FileUtil.VirusScan(file)) { File.Delete(file); throw new UserException("err_virus"); }
            return file;
        }

        public static async Task Install(Game g, HdrMod mod, string userFile, IProgress<string> status)
        {
            var reason = BlockReason(g);
            if (reason.Length > 0) throw new UserException("err_plain", reason);
            if (GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            if (!FileUtil.CanWrite(g.GameDir)) throw new UserException("err_readonly", g.GameDir);
            if (Manifests.Read(g, "hdr") != null) Remove(g, null);
            else { var other = FindForeign(g); if (other.Length > 0) throw new UserException("err_hdr_foreign", other); }
            var rs = await EnsureReShade(status).ConfigureAwait(false);
            var addon = await GetAddon(g, mod, userFile, status).ConfigureAwait(false);
            status?.Report(Loc.F("st_installing", g.Name));

            string rsSrc = Path.Combine(rs.Dir, g.Bits == 32 ? "ReShade32.dll" : "ReShade64.dll");
            var m = new InstallManifest { Kind = "hdr", Version = rs.Version, Installed = DateTime.Now.ToString("s"), Name = g.Name, GameDir = g.GameDir, Exe = g.ExeName, ModName = mod?.Name ?? Path.GetFileNameWithoutExtension(addon), ModFile = Path.GetFileName(addon) };
            var opti = g.Bits == 64 ? OptiProxyIn(g) : "";
            string target;
            if (opti.Length > 0)
            {
                target = "ReShade64.dll";   // OptiScaler loads ReShade itself (LoadReshade) - the documented way to combine both
            }
            else
            {
                var names = g.Api == "DX9" ? new[] { "d3d9.dll" } : g.Api == "DX12" ? new[] { "dxgi.dll", "d3d12.dll" } : new[] { "dxgi.dll", "d3d11.dll" };
                target = names.FirstOrDefault(n => !File.Exists(Path.Combine(g.GameDir, n)) || IsReShade(Path.Combine(g.GameDir, n)))
                         ?? throw new UserException("err_no_proxy");
            }
            m.Proxy = target;
            var plan = new List<(string src, string rel)> { (rsSrc, target), (addon, Path.GetFileName(addon)) };
            foreach (var p in plan) (File.Exists(Path.Combine(g.GameDir, p.rel)) ? m.Replaced : m.Files).Add(p.rel);
            var rsIni = Path.Combine(g.GameDir, "ReShade.ini");
            if (!File.Exists(rsIni)) m.Extra.Add("ReShade.ini");
            m.Extra.AddRange(new[] { "ReShade.log", "ReShade.log1", "ReShadePreset.ini", "ReShadeGUI.ini" });
            Manifests.Write(g, "hdr", m);
            try
            {
                var bak = Manifests.BackupDir(g, "hdr");
                foreach (var r in m.Replaced) { var d = Path.Combine(bak, r); Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(Path.Combine(g.GameDir, r), d, true); }
                foreach (var p in plan) File.Copy(p.src, Path.Combine(g.GameDir, p.rel), true);
                if (opti.Length > 0) Ini.Set(Path.Combine(g.GameDir, "OptiScaler.ini"), new Dictionary<string, string> { ["Plugins.LoadReshade"] = "true" }, true, m);
                var st = AppSettings.Current;
                var values = new Dictionary<string, string>();
                if (st.PeakNits > 0)
                {
                    foreach (var sec in new[] { "renodx-preset1" })
                    {
                        values[sec + ".ToneMapPeakNits"] = st.PeakNits.ToString();
                        values[sec + ".ToneMapGameNits"] = st.GameNits.ToString();
                        values[sec + ".ToneMapUINits"] = st.UiNits.ToString();
                    }
                }
                values["OVERLAY.TutorialProgress"] = "4";
                Ini.Set(rsIni, values, true, m.Extra.Contains("ReShade.ini") ? null : m);
                GameFixes.Apply(g, m);
                Manifests.Write(g, "hdr", m);
            }
            catch
            {
                try { Remove(g, null, true); } catch { }
                throw;
            }
            Log.Info($"{g.Name}: HDR mod '{m.ModName}' installed with ReShade {rs.Version} as {target}{(opti.Length > 0 ? " (loaded by OptiScaler)" : "")}.");
        }

        public static void Remove(Game g, IProgress<string> status, bool force = false)
        {
            if (!force && GameScanner.IsRunning(g)) throw new UserException("err_running", g.Name);
            var m = Manifests.Read(g, "hdr");
            if (m == null) return;
            status?.Report(Loc.F("st_removing", g.Name));
            foreach (var rel in m.Files.Concat(m.Extra))
            {
                var t = Path.Combine(m.GameDir, rel);
                try { if (File.Exists(t)) File.Delete(t); } catch (Exception ex) { Log.Warn("Delete " + t + ": " + ex.Message); }
            }
            var bak = Manifests.BackupDir(g, "hdr");
            foreach (var rel in m.Replaced) { var b = Path.Combine(bak, rel); if (File.Exists(b)) File.Copy(b, Path.Combine(m.GameDir, rel), true); }
            Ini.Restore(m, "OptiScaler.ini");
            if (!m.Extra.Contains("ReShade.ini")) Ini.Restore(m, "ReShade.ini");
            GameFixes.Undo(m);
            try { if (Directory.Exists(bak)) Directory.Delete(bak, true); } catch { }
            Manifests.Delete(g, "hdr");
            Log.Info(g.Name + ": HDR mod removed, original files restored.");
        }

        // ---------- Honest warnings before installing ----------
        static readonly Regex ReAgsHdrGames = new Regex(@"(?i)^(resident evil|biohazard)\s*(2|3|7)\b");

        /// <summary>Known cases where a mod from the list does not work on this PC. "" = nothing known.</summary>
        public static string KnownIssue(Game g, HdrMod mod)
        {
            // RE2 / RE3 / RE7 send HDR on AMD cards through AMD's own FreeSync 2 HDR; the RenoDX mod only handles the normal Windows HDR path
            // (own test with Resident Evil 2 on an RX 9070 XT, December 2026, and github.com/clshortfuse/renodx/issues/513)
            if (Hardware.Gpu.IsAmd && (ReAgsHdrGames.IsMatch(g.Name ?? "") || ReAgsHdrGames.IsMatch(mod?.Name ?? ""))) return Loc.T("hdr_issue_re_amd");
            return "";
        }

        // ---------- Check after the game was started ----------
        public enum Check { None, Pending, Active, NoSignal, NotLoaded }

        static readonly Regex HdrSignal = new Regex(@"SetColorSpace1\(ColorSpace = (10|12)\)|ChangeColorSpace\(Updated runtime\)|resize_buffer\(Color Space: OK\)|colorspace: (hdr10_st2084|extended_srgb_linear|hdr10_hlg)", RegexOptions.IgnoreCase);

        /// <summary>Reads ReShade's log from the last game start: was RenoDX loaded, and did the game really switch to HDR?</summary>
        public static Check Verify(Game g)
        {
            var m = Manifests.Read(g, "hdr");
            if (m == null) return Check.None;
            var log = Path.Combine(g.GameDir, "ReShade.log");
            DateTime.TryParse(m.Installed, out var installed);
            if (!File.Exists(log) || File.GetLastWriteTime(log) < installed) return Check.Pending;
            string text;
            try { using (var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs)) text = r.ReadToEnd(); }
            catch { return Check.Pending; }
            if (text.IndexOf("Registered add-on \"RenoDX\"", StringComparison.OrdinalIgnoreCase) < 0) return Check.NotLoaded;
            return HdrSignal.IsMatch(text) ? Check.Active : Check.NoSignal;
        }

        /// <summary>After OptiScaler was added or removed: move ReShade so it keeps loading.</summary>
        public static void Relink(Game g)
        {
            var m = Manifests.Read(g, "hdr");
            if (m == null || g.Bits != 64) return;
            var opti = OptiProxyIn(g);
            var cur = Path.Combine(g.GameDir, m.Proxy);
            if (!File.Exists(cur)) return;
            if (opti.Length > 0 && m.Proxy != "ReShade64.dll")
            {
                if (m.Replaced.Contains(m.Proxy, StringComparer.OrdinalIgnoreCase)) return;   // keep it simple: only files we added are moved
                var to = Path.Combine(g.GameDir, "ReShade64.dll");
                if (File.Exists(to)) return;
                File.Move(cur, to);
                m.Files.Remove(m.Proxy); m.Files.Add("ReShade64.dll"); m.Proxy = "ReShade64.dll";
                Ini.Set(Path.Combine(g.GameDir, "OptiScaler.ini"), new Dictionary<string, string> { ["Plugins.LoadReshade"] = "true" }, true, m);
                Manifests.Write(g, "hdr", m);
                Log.Info(g.Name + ": ReShade is now loaded by OptiScaler.");
            }
            else if (opti.Length == 0 && m.Proxy == "ReShade64.dll")
            {
                var name = new[] { "dxgi.dll", g.Api == "DX12" ? "d3d12.dll" : "d3d11.dll" }.FirstOrDefault(n => !File.Exists(Path.Combine(g.GameDir, n)));
                if (name == null) return;
                File.Move(cur, Path.Combine(g.GameDir, name));
                m.Files.Remove("ReShade64.dll"); m.Files.Add(name); m.Proxy = name;
                m.IniBefore = m.IniBefore.Where(kv => !kv.Key.StartsWith("OptiScaler.ini|", StringComparison.OrdinalIgnoreCase)).ToDictionary(kv => kv.Key, kv => kv.Value);
                Manifests.Write(g, "hdr", m);
                Log.Info(g.Name + ": ReShade now loads directly as " + name + ".");
            }
        }
    }

    /// <summary>Known game problems with ReShade that have a simple fix. Everything is undone when the HDR mod is removed.</summary>
    public static class GameFixes
    {
        class Fix { public Regex Exe; public string File; public string Key; }

        static readonly Fix[] All =
        {
            // Black Myth: Wukong crashes as soon as ReShade hooks the input while the game's built-in web browser (CEF) is loaded.
            // Without chrome_elf.dll the game simply skips the browser ("Failed to get CEF3 DLL handle") and runs normally.
            new Fix { Exe = new Regex(@"(?i)^b1-Win64-Shipping\.exe$"), File = @"Engine\Binaries\ThirdParty\CEF3\Win64\chrome_elf.dll", Key = "fix_wukong_cef" },
        };

        /// <summary>Texts (current language) of the fixes that apply to this game.</summary>
        public static List<string> For(Game g) => All.Where(f => f.Exe.IsMatch(g.ExeName ?? "")).Select(f => Loc.T(f.Key)).ToList();

        public static void Apply(Game g, InstallManifest m)
        {
            foreach (var f in All.Where(x => x.Exe.IsMatch(g.ExeName ?? "")))
            {
                string file = null;
                for (var d = g.GameDir; d != null && file == null; d = Path.GetDirectoryName(d))
                {
                    var c = Path.Combine(d, f.File);
                    if (System.IO.File.Exists(c)) file = c;
                    if (Path.GetPathRoot(d) == d) break;
                }
                if (file == null) continue;   // not there, or already switched off by someone else
                var off = file + ".lumis-off";
                if (System.IO.File.Exists(off)) System.IO.File.Delete(off);
                System.IO.File.Move(file, off);
                m.Renamed[file] = off;
                Log.Info($"{g.Name}: game fix '{f.Key}' applied ({Path.GetFileName(file)} switched off).");
            }
        }

        public static void Undo(InstallManifest m)
        {
            foreach (var kv in m.Renamed)
            {
                try { if (System.IO.File.Exists(kv.Value) && !System.IO.File.Exists(kv.Key)) System.IO.File.Move(kv.Value, kv.Key); }
                catch (Exception ex) { Log.Warn("Undo game fix " + kv.Key + ": " + ex.Message); }
            }
        }
    }
}
