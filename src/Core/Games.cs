using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Win32;

namespace Lumis.Core
{
    /// <summary>One installed game (found automatically or added by hand).</summary>
    public class Game
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Store { get; set; } = "";
        public string RootDir { get; set; } = "";
        public string GameDir { get; set; } = "";
        public string ExePath { get; set; } = "";
        public string ExeName { get; set; } = "";
        public string ProcessName { get; set; } = "";
        public string Launch { get; set; } = "";
        public string SteamAppId { get; set; } = "";
        public string LogoPath { get; set; } = "";
        public string Api { get; set; } = "?";            // DX12, DX11, DX9, Vulkan, OpenGL
        public int Bits { get; set; } = 64;
        public string Engine { get; set; } = "";          // Unreal, Unity, ""
        public List<string> Inputs { get; set; } = new List<string>();   // DLSS, FSR 3.1, XeSS ...
        /// <summary>Added by hand, no upscaler file found and no upscaler traces inside the exe either.</summary>
        public bool ExeWithoutUpscaler { get; set; }
        public bool AntiCheat { get; set; }
        public string AntiCheatName { get; set; } = "";
        public bool Online { get; set; }
        public bool Writable { get; set; } = true;
        public bool Manual { get; set; }
        public string ForeignOpti { get; set; } = "";     // file name of an OptiScaler not installed by Lumis
    }

    class GameSource
    {
        public string Name, Store, Dir, Launch, ExeHint, SteamAppId, LogoPath;
        public bool Manual;
    }

    public class ManualGame
    {
        public string name { get; set; }
        public string exe { get; set; }
    }

    public static class GameScanner
    {
        // Files that show which upscaler a game ships (OptiScaler needs one of them as input)
        public static readonly Dictionary<string, string> InputDlls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["amd_fidelityfx_dx12.dll"] = "FSR 3.1", ["amd_fidelityfx_upscaler_dx12.dll"] = "FSR 3.1", ["amd_fidelityfx_loader_dx12.dll"] = "FSR 3.1",
            ["ffx_fsr3upscaler_x64.dll"] = "FSR 3", ["ffx_fsr3_x64.dll"] = "FSR 3", ["ffx_backend_dx12_x64.dll"] = "FSR 3",
            ["ffx_fsr2_api_dx12_x64.dll"] = "FSR 2", ["ffx_fsr2_api_x64.dll"] = "FSR 2", ["ffx_fsr2_api_vk_x64.dll"] = "FSR 2",
            ["libxess.dll"] = "XeSS", ["nvngx_dlss.dll"] = "DLSS", ["sl.interposer.dll"] = "DLSS",
        };

        static readonly Regex AntiCheatMarks = new Regex(@"(?i)^(EasyAntiCheat|BattlEye|BEClient|BEService|EAAntiCheat|start_protected_game|PunkBuster|GameGuard|XIGNCODE|nProtect|mhyprot|AntiCheatExpert|ACE-|vgc|vgk|Vanguard|EOSAC|anticheat|Ricochet|randgrid|FairFight|nProtect|Wellbia|Denuvo Anti-Cheat|xhunter)");
        static readonly Regex OnlineGames = new Regex(@"(?i)call of duty|warzone|battlefield|fortnite|valorant|apex legends|pubg|rainbow six|destiny|overwatch|counter-strike|rocket league|the finals|marvel rivals|delta force|arc raiders|league of legends|dota|tarkov|hunt: showdown|naraka|ea sports|grand theft auto v|gta v|^cod\.exe$|war thunder|world of tanks|world of warships|warframe|path of exile|lost ark|new world|black desert|elden ring nightreign|helldivers|deadlock|xdefiant|splitgate|rust$|dayz|halo infinite|sea of thieves|genshin|honkai|zenless|wuthering waves");
        static readonly Regex ExeIgnore = new Regex(@"(?i)crash|report|launcher|unins|setup|redist|helper|handler|install|update|patcher|bootstrap|cefprocess|webhelper|dxsetup|vc_redist|touchup|activation|overlay|anticheat|beservice|^play|benchmark|config|editor|server|cleanup|dotnet|ue4prereq|ueprereq|quicksfv|easyanticheat");
        static readonly Regex AppIgnore = new Regex(@"(?i)^(Steam|Epic Games Launcher|Epic Online Services|Ubisoft Connect|EA app|EA|Rockstar Games Launcher|Rockstar Games Social Club|GOG GALAXY|Battle\.net|Xbox|AMD |NVIDIA |MSI |Microsoft |Windows |Intel|Realtek|Logitech|Razer|Corsair|Discord|Spotify|Google|Mozilla|Opera|Brave|Python|Git|Node|Java|Visual Studio|7-Zip|WinRAR|VLC|OBS|Adobe|Zoom|Teams|Skype|Dropbox|OneDrive|iCloud|Wallpaper Engine|Playnite|Lumis|ReShade|OptiScaler)");

        public static List<Game> Scan(IProgress<string> status = null)
        {
            var sw = Stopwatch.StartNew();
            var games = new List<Game>();
            var seenExe = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
            var sources = Sources();
            int n = 0;
            foreach (var s in sources)
            {
                n++;
                status?.Report($"{n}/{sources.Count}  {s.Name}");
                Game g = null;
                try { g = Inspect(s); } catch (Exception ex) { Log.Warn("Scan " + s.Name + ": " + ex.Message); }
                if (g == null) continue;
                var key = FileUtil.RealPath(g.ExePath);
                if (seenExe.TryGetValue(key, out var prev))
                {
                    // Same game seen twice (e.g. Xbox folder and WindowsApps) - keep the writable path
                    if (prev.ExePath.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0 && g.ExePath.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        if (string.IsNullOrEmpty(g.Launch) || g.Launch == g.ExePath) g.Launch = prev.Launch;
                        if (string.IsNullOrEmpty(g.LogoPath)) g.LogoPath = prev.LogoPath;
                        if (prev.Name.Length > 0 && g.Store == "PC") { g.Name = prev.Name; g.Store = prev.Store; }
                        games[games.IndexOf(prev)] = g; seenExe[key] = g;
                    }
                    continue;
                }
                seenExe[key] = g;
                games.Add(g);
            }
            var ids = new HashSet<string>();
            foreach (var g in games)
            {
                var id = Regex.Replace(g.ProcessName, "[^A-Za-z0-9]", "").ToLowerInvariant();
                if (id.Length == 0) id = "game";
                var baseId = id; int i = 2;
                while (!ids.Add(id)) id = baseId + i++;
                g.Id = id;
            }
            Log.Info($"Scan finished: {games.Count} games in {sw.Elapsed.TotalSeconds:0.0} s");
            return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static List<GameSource> Sources()
        {
            var list = new List<GameSource>();
            void Add(string name, string store, string dir, string launch, string hint, bool manual = false, string appId = "", string logo = "")
            {
                if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(name)) return;
                try { dir = Path.GetFullPath(dir.Replace('/', '\\')).TrimEnd('\\'); } catch { return; }
                if (dir.Length > 3 && Directory.Exists(dir) && !list.Any(x => string.Equals(x.Dir, dir, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new GameSource { Name = name.Trim(), Store = store, Dir = dir, Launch = launch, ExeHint = hint, Manual = manual, SteamAppId = appId, LogoPath = logo });
            }

            // Games added by hand first (their exe is trusted)
            foreach (var m in Json.Read<List<ManualGame>>(AppPaths.ManualGamesFile) ?? new List<ManualGame>())
                if (m?.exe != null && File.Exists(m.exe)) Add(m.name, "Manual", Path.GetDirectoryName(m.exe), null, m.exe, true);

            // Steam
            try
            {
                var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
                if (!string.IsNullOrEmpty(steam))
                {
                    steam = steam.Replace('/', '\\');
                    var libs = new List<string> { steam };
                    var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
                    if (File.Exists(vdf)) foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
                    foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var apps = Path.Combine(lib, "steamapps");
                        if (!Directory.Exists(apps)) continue;
                        foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                        {
                            var t = File.ReadAllText(acf);
                            var appid = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                            var name = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value;
                            var idir = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                            if (appid.Length > 0 && idir.Length > 0 && !Regex.IsMatch(name, "Steamworks|Redistributable|Proton|Steam Linux|SteamVR|Soundtrack"))
                                Add(name, "Steam", Path.Combine(apps, "common", idir), "steam://rungameid/" + appid, null, false, appid);
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Steam: " + ex.Message); }

            // Epic Games
            try
            {
                var man = @"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests";
                if (Directory.Exists(man))
                    foreach (var f in Directory.GetFiles(man, "*.item"))
                    {
                        var j = Json.ParseAny(File.ReadAllText(f));
                        var cats = string.Join(",", Json.Arr(j, "AppCategories").Select(x => x?.ToString()));
                        if (cats.Length > 0 && !cats.Contains("games")) continue;
                        Add(Json.Str(j, "DisplayName"), "Epic", Json.Str(j, "InstallLocation"), $"com.epicgames.launcher://apps/{Json.Str(j, "AppName")}?action=launch&silent=true", Json.Str(j, "LaunchExecutable"));
                    }
            }
            catch (Exception ex) { Log.Warn("Epic: " + ex.Message); }

            // GOG
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
                    if (k != null) foreach (var sub in k.GetSubKeyNames())
                            using (var g = k.OpenSubKey(sub))
                                Add(g?.GetValue("gameName") as string, "GOG", g?.GetValue("path") as string, g?.GetValue("exe") as string, g?.GetValue("exeFile") as string);
            }
            catch (Exception ex) { Log.Warn("GOG: " + ex.Message); }

            // Ubisoft Connect
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs"))
                    if (k != null) foreach (var sub in k.GetSubKeyNames())
                            using (var g = k.OpenSubKey(sub))
                            {
                                var d = (g?.GetValue("InstallDir") as string ?? "").Replace('/', '\\').TrimEnd('\\');
                                if (d.Length > 0) Add(Path.GetFileName(d), "Ubisoft", d, $"uplay://launch/{sub}/0", null);
                            }
            }
            catch (Exception ex) { Log.Warn("Ubisoft: " + ex.Message); }

            // Xbox app / Game Pass (XboxGames folders on every drive)
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            {
                try
                {
                    var xg = Path.Combine(drive.RootDirectory.FullName, "XboxGames");
                    if (!Directory.Exists(xg)) continue;
                    foreach (var dir in Directory.GetDirectories(xg))
                    {
                        var content = Path.Combine(dir, "Content");
                        if (!Directory.Exists(content)) continue;
                        var (name, launch, logo) = ReadAppx(content, Path.GetFileName(dir));
                        Add(name, "Xbox", content, launch, null, false, "", logo);
                    }
                }
                catch { }
            }

            // Store / Xbox packages registered for this user
            try
            {
                using (var repo = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    if (repo != null) foreach (var pkg in repo.GetSubKeyNames())
                        {
                            if (Regex.IsMatch(pkg, @"^(Microsoft\.|MicrosoftWindows\.|MicrosoftCorporationII\.|Windows\.|windows\.|AdvancedMicroDevices|RealtekSemiconductor|NVIDIACorp|AppUp\.|Clipchamp|9426MICRO|Claude|Anthropic)", RegexOptions.IgnoreCase)) continue;
                            using (var k = repo.OpenSubKey(pkg))
                            {
                                var root = k?.GetValue("PackageRootFolder") as string;
                                if (string.IsNullOrEmpty(root) || !File.Exists(Path.Combine(root, "MicrosoftGame.config"))) continue;   // only real games
                                var (name, launch, logo) = ReadAppx(root, pkg.Split('_')[0]);
                                Add(name, "Xbox", root, launch, null, false, "", logo);
                            }
                        }
            }
            catch (Exception ex) { Log.Warn("Store: " + ex.Message); }

            // Everything else that is installed normally (EA app, Rockstar, Battle.net, stand-alone installers)
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    try
                    {
                        using (var k = hive.OpenSubKey(path))
                            if (k != null) foreach (var sub in k.GetSubKeyNames())
                                    using (var e = k.OpenSubKey(sub))
                                    {
                                        var name = e?.GetValue("DisplayName") as string;
                                        var dir = (e?.GetValue("InstallLocation") as string ?? "").Trim('"').TrimEnd('\\');
                                        if (string.IsNullOrEmpty(name) || dir.Length <= 3 || AppIgnore.IsMatch(name)) continue;
                                        if (Regex.IsMatch(dir, @"(?i)^[a-z]:\\(Windows|ProgramData)|\\Common Files|\\WindowsApps|\\Microsoft|\\Steam$|\\steamapps$")) continue;
                                        Add(name, "PC", dir, null, null);
                                    }
                    }
                    catch { }
                }
            return list;
        }

        static (string name, string launch, string logo) ReadAppx(string dir, string fallbackName)
        {
            string name = fallbackName, launch = null, logo = "";
            try
            {
                var mf = Path.Combine(dir, "appxmanifest.xml");
                if (!File.Exists(mf)) mf = Path.Combine(dir, "AppxManifest.xml");
                if (!File.Exists(mf)) return (name, launch, logo);
                var x = new XmlDocument(); x.Load(mf);
                var ns = new XmlNamespaceManager(x.NameTable);
                ns.AddNamespace("m", x.DocumentElement.NamespaceURI);
                ns.AddNamespace("uap", "http://schemas.microsoft.com/appx/manifest/uap/windows10");
                var dn = x.SelectSingleNode("/m:Package/m:Properties/m:DisplayName", ns)?.InnerText;
                var idName = x.SelectSingleNode("/m:Package/m:Identity/@Name", ns)?.Value;
                var publisher = x.SelectSingleNode("/m:Package/m:Identity/@Publisher", ns)?.Value;
                var app = x.SelectSingleNode("/m:Package/m:Applications/m:Application", ns) as XmlElement;
                if (!string.IsNullOrEmpty(dn) && !dn.StartsWith("ms-resource")) name = dn;
                else
                {
                    var cfg = Path.Combine(dir, "MicrosoftGame.config");
                    if (File.Exists(cfg)) { var m = Regex.Match(File.ReadAllText(cfg), "DefaultDisplayName=\"([^\"]+)\""); if (m.Success) name = m.Groups[1].Value; }
                }
                if (app != null && idName != null && publisher != null) launch = $"shell:AppsFolder\\{idName}_{PublisherHash(publisher)}!{app.GetAttribute("Id")}";
                var vis = app?.SelectSingleNode("uap:VisualElements", ns) as XmlElement;
                var logoRel = vis?.SelectSingleNode("uap:DefaultTile/@Wide310x150Logo", ns)?.Value ?? vis?.GetAttribute("Square150x150Logo");
                if (!string.IsNullOrEmpty(logoRel)) logo = ResolveScaledAsset(dir, logoRel);
            }
            catch { }
            return (name, launch, logo);
        }

        static string ResolveScaledAsset(string dir, string rel)
        {
            var full = Path.Combine(dir, rel);
            if (File.Exists(full)) return full;
            var folder = Path.GetDirectoryName(full);
            if (!Directory.Exists(folder)) return "";
            var stem = Path.GetFileNameWithoutExtension(full);
            return Directory.GetFiles(folder, stem + "*" + Path.GetExtension(full)).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault() ?? "";
        }

        /// <summary>Package family name hash (same algorithm Windows uses).</summary>
        static string PublisherHash(string publisher)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var h = sha.ComputeHash(System.Text.Encoding.Unicode.GetBytes(publisher));
                const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
                ulong bits = 0; int nbits = 0; var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 8; i++)
                {
                    bits = (bits << 8) | h[i]; nbits += 8;
                    while (nbits >= 5) { sb.Append(alphabet[(int)((bits >> (nbits - 5)) & 31)]); nbits -= 5; }
                }
                if (nbits > 0) sb.Append(alphabet[(int)((bits << (5 - nbits)) & 31)]);
                return sb.ToString().Substring(0, 13);
            }
        }

        static void WalkTree(string root, List<string> files, List<string> dirs, int maxDepth = 10, int maxDirs = 4000)
        {
            var q = new Queue<(string p, int d)>(); q.Enqueue((root, 0)); int n = 0;
            while (q.Count > 0 && n < maxDirs)
            {
                var (p, d) = q.Dequeue(); n++;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(p))
                    {
                        var ext = Path.GetExtension(f);
                        if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) files.Add(f);
                    }
                    if (d < maxDepth) foreach (var sd in Directory.EnumerateDirectories(p)) { dirs.Add(Path.GetFileName(sd)); q.Enqueue((sd, d + 1)); }
                }
                catch { }
            }
        }

        /// <summary>Texts (lower case) that upscalers built into an exe leave behind: FSR 2/3, FidelityFX API, NVIDIA NGX, XeSS.</summary>
        static readonly string[] ExeUpscalerMarks = { "ffxfsr", "ffx_fsr", "fidelityfx", "ffxcreatecontext", "nvsdk_ngx", "nvngx", "xessd3d12", "libxess" };

        static Game Inspect(GameSource s)
        {
            var files = new List<string>(); var dirs = new List<string>();
            WalkTree(s.Dir, files, dirs);
            if (files.Count == 0) return null;
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files) { var n = Path.GetFileName(f); if (!byName.ContainsKey(n)) byName[n] = f; }
            var inputKeys = InputDlls.Keys.Where(byName.ContainsKey).ToList();
            var exes = files.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !ExeIgnore.IsMatch(Path.GetFileName(f))).ToList();

            // Main executable
            string exe = null;
            if (s.Manual && s.ExeHint != null && File.Exists(s.ExeHint)) exe = s.ExeHint;
            if (exe == null)
            {
                var cand = new List<string>();
                var shipping = exes.Where(f => Regex.IsMatch(Path.GetFileName(f), @"(?i)-(Win64|WinGDK|Win32)-Shipping\.exe$")).ToList();
                if (shipping.Count > 0) cand = shipping;
                if (cand.Count == 0 && inputKeys.Count > 0) { var upDir = Path.GetDirectoryName(byName[inputKeys[0]]); cand = exes.Where(f => string.Equals(Path.GetDirectoryName(f), upDir, StringComparison.OrdinalIgnoreCase)).ToList(); }
                if (cand.Count == 0 && !string.IsNullOrEmpty(s.ExeHint)) { var h = Path.Combine(s.Dir, s.ExeHint); if (File.Exists(h) && !ExeIgnore.IsMatch(Path.GetFileName(h))) cand.Add(h); }
                if (cand.Count == 0) cand = exes;
                if (cand.Count == 0) return null;
                var sized = cand.Select(f => new { f, len = SafeLen(f) }).ToList();
                long max = sized.Max(x => x.len);
                exe = sized.Where(x => x.len >= max * 0.5).OrderBy(x => Path.GetFileName(x.f).Length).ThenBy(x => x.f).First().f;
            }
            if (SafeLen(exe) < 300 * 1024 && !s.Manual) return null;   // tiny exe = tool or launcher, not a game
            exe = Path.GetFullPath(exe);
            var g = new Game
            {
                Name = s.Name, Store = s.Store, RootDir = s.Dir, ExePath = exe, ExeName = Path.GetFileName(exe), GameDir = Path.GetDirectoryName(exe),
                ProcessName = Path.GetFileNameWithoutExtension(exe), Launch = s.Launch ?? exe, Manual = s.Manual, SteamAppId = s.SteamAppId ?? "", LogoPath = s.LogoPath ?? "",
                Inputs = inputKeys.Select(k => InputDlls[k]).Distinct().ToList()
            };
            // Engine
            if (Regex.IsMatch(g.ExeName, @"(?i)-(Win64|WinGDK|Win32)-Shipping\.exe$") || dirs.Any(d => d.Equals("Engine", StringComparison.OrdinalIgnoreCase)) && dirs.Any(d => d.Equals("Binaries", StringComparison.OrdinalIgnoreCase))) g.Engine = "Unreal";
            else if (byName.ContainsKey("UnityPlayer.dll")) g.Engine = "Unity";
            // Graphics API and bitness
            g.Bits = FileUtil.PeBits(exe) == 32 ? 32 : 64;
            var readable = FileUtil.IsPe(exe);
            if (readable)
            {
                bool checkUpscaler = s.Manual && inputKeys.Count == 0;
                var t = FileUtil.FindTexts(exe, new[] { "d3d12.dll", "d3d11.dll", "dxgi.dll", "d3d9.dll", "vulkan-1.dll", "opengl32.dll" }.Concat(checkUpscaler ? ExeUpscalerMarks : new string[0]), checkUpscaler ? 2048 : 400);
                g.Api = t["d3d12.dll"] ? "DX12" : t["d3d11.dll"] ? "DX11" : t["dxgi.dll"] ? "DX11" : t["d3d9.dll"] ? "DX9" : t["vulkan-1.dll"] ? "Vulkan" : t["opengl32.dll"] ? "OpenGL" : "?";
                // Games added by hand may have FSR/DLSS/XeSS built into the exe; without any trace FSR 4 has nothing to replace
                if (checkUpscaler) g.ExeWithoutUpscaler = !ExeUpscalerMarks.Any(m => t[m]);
            }
            if (g.Api == "?" && byName.Keys.Any(k => Regex.IsMatch(k, "(?i)d3d12core|_dx12"))) g.Api = "DX12";
            if (g.Api == "?" && g.Engine == "Unity") g.Api = "DX11";
            if (g.Api == "?" && !readable) g.Api = "DX12";   // protected store games are practically always DirectX 12
            // Safety: anti-cheat and online games
            var mark = dirs.Concat(files.Select(Path.GetFileName)).FirstOrDefault(x => AntiCheatMarks.IsMatch(x));
            if (mark != null) { g.AntiCheat = true; g.AntiCheatName = Path.GetFileNameWithoutExtension(mark); }
            g.Online = OnlineGames.IsMatch(g.Name) || OnlineGames.IsMatch(g.ExeName);
            // Programs found only through the Windows uninstall list are often tools (CPU-Z, HWiNFO …): keep only clear games
            if (s.Store == "PC" && !s.Manual && g.Engine.Length == 0 && g.Inputs.Count == 0 &&
                !(SafeLen(exe) >= 100L * 1024 * 1024 && (g.Api == "DX12" || g.Api == "DX11" || g.Api == "Vulkan"))) return null;
            g.Writable = FileUtil.CanWrite(g.GameDir);
            return g;
        }

        static long SafeLen(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

        public static void AddManual(string exe)
        {
            exe = Path.GetFullPath(exe);
            string name = "";
            try { name = (FileVersionInfo.GetVersionInfo(exe).ProductName ?? "").Trim(); } catch { }
            if (name.Length == 0 || Regex.IsMatch(name, "(?i)^(unreal engine|unity|game|unity player)$")) name = Path.GetFileName(Path.GetDirectoryName(exe));
            if (Regex.IsMatch(Path.GetFileName(Path.GetDirectoryName(exe)), "(?i)^(win64|wingdk|binaries|bin|x64)$"))
            {
                var up = Path.GetDirectoryName(exe);
                for (int i = 0; i < 3 && up != null; i++) { up = Path.GetDirectoryName(up); if (up != null && !Regex.IsMatch(Path.GetFileName(up), "(?i)^(win64|wingdk|binaries|bin|x64)$")) { if (name == Path.GetFileName(Path.GetDirectoryName(exe))) name = Path.GetFileName(up); break; } }
            }
            var list = (Json.Read<List<ManualGame>>(AppPaths.ManualGamesFile) ?? new List<ManualGame>()).Where(m => !string.Equals(m.exe, exe, StringComparison.OrdinalIgnoreCase)).ToList();
            list.Add(new ManualGame { name = name, exe = exe });
            Json.Write(AppPaths.ManualGamesFile, list);
            Log.Info("Game added by hand: " + name + " (" + exe + ")");
        }

        public static bool IsRunning(Game g)
        {
            var root = g.GameDir.TrimEnd('\\') + "\\";
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (string.Equals(p.ProcessName, g.ProcessName, StringComparison.OrdinalIgnoreCase)) return true;
                    string path = null;
                    try { path = p.MainModule?.FileName; } catch { }
                    if (path != null && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
        }

        public static void Launch(Game g)
        {
            Log.Info("Starting " + g.Name);
            if (g.Launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo(g.Launch) { WorkingDirectory = Path.GetDirectoryName(g.Launch), UseShellExecute = true });
            else if (g.Launch.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("explorer.exe", g.Launch) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(g.Launch) { UseShellExecute = true });
        }

        public static string NameKey(string name)
        {
            var s = (name ?? "").ToLowerInvariant().Replace("\u2122", "").Replace("\u00AE", "").Replace("&", "and");
            s = Regex.Replace(s, @"\b(the|edition|remastered|definitive|complete|goty|game of the year|enhanced|directors cut|director's cut|deluxe|ultimate|anniversary)\b", "");
            return Regex.Replace(s, "[^a-z0-9]", "");
        }

        /// <summary>Is the given file an OptiScaler build?</summary>
        public static bool IsOptiScaler(string file)
        {
            try { var vi = FileVersionInfo.GetVersionInfo(file); return string.Equals(vi.FileDescription, "OptiScaler", StringComparison.OrdinalIgnoreCase) || string.Equals(vi.ProductName, "OptiScaler", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }
    }
}
