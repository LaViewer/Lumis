using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Lumis.Core
{
    /// <summary>Name, version and the folders the app uses.</summary>
    public static class AppInfo
    {
        public const string Name = "Lumis";
        public const string Tagline = "Upscaling & HDR";
        public const string RepoUrl = "https://github.com/LaViewer/Lumis";
        public static readonly string Version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        public static readonly string ExePath = Process.GetCurrentProcess().MainModule.FileName;
        public static readonly string UserAgent = Name + "/" + Version + " (+community tool)";
    }

    public static class AppPaths
    {
        public static readonly string Root;
        public static string OptiLib => Dir("optiscaler");
        public static string ReShadeLib => Dir("reshade");
        public static string AddonCache => Dir("renodx");
        public static string Games => Dir("games");
        public static string Cache => Dir("cache");
        public static string Covers => Dir(Path.Combine("cache", "covers"));
        public static string WikiPages => Dir(Path.Combine("cache", "optiscaler-wiki"));
        public static string Tools => Dir("tools");
        public static string Downloads => Dir("downloads");
        public static string Logs => Dir("logs");
        public static string SettingsFile => Path.Combine(Root, "settings.json");
        public static string ManualGamesFile => Path.Combine(Root, "manual-games.json");

        static AppPaths()
        {
            var exeDir = Path.GetDirectoryName(AppInfo.ExePath);
            // Portable mode: a file "portable.txt" next to the exe keeps all data beside it
            if (File.Exists(Path.Combine(exeDir, "portable.txt")))
                Root = Path.Combine(exeDir, "Lumis-Data");
            else
                Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name);
            Directory.CreateDirectory(Root);
        }

        static string Dir(string sub)
        {
            var p = Path.Combine(Root, sub);
            Directory.CreateDirectory(p);
            return p;
        }
    }

    public static class Log
    {
        static readonly object Gate = new object();
        public static string File => Path.Combine(AppPaths.Logs, "lumis.log");
        public static event Action<string> Line;

        public static void Info(string text) => Write("INFO", text);
        public static void Warn(string text) => Write("WARN", text);
        public static void Error(string text) => Write("ERROR", text);

        static void Write(string level, string text)
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {text}";
            lock (Gate)
            {
                try
                {
                    var f = File;
                    if (System.IO.File.Exists(f) && new FileInfo(f).Length > 4 * 1024 * 1024)
                    {
                        var old = f + ".old";
                        if (System.IO.File.Exists(old)) System.IO.File.Delete(old);
                        System.IO.File.Move(f, old);
                    }
                    System.IO.File.AppendAllText(f, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }
            try { Line?.Invoke(line); } catch { }
        }
    }

    public static class Json
    {
        static JavaScriptSerializer Make() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };

        public static T Read<T>(string path) where T : class
        {
            try
            {
                if (path == null || !File.Exists(path)) return null;
                return Make().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception ex) { Log.Warn("JSON read failed (" + path + "): " + ex.Message); return null; }
        }

        public static T Parse<T>(string text) where T : class
        {
            try { return Make().Deserialize<T>(text); } catch { return null; }
        }

        public static object ParseAny(string text)
        {
            try { return Make().DeserializeObject(text); } catch { return null; }
        }

        public static string ToText(object o) => Pretty(Make().Serialize(o));

        public static void Write(string path, object o)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToText(o), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>Minimal JSON pretty printer (keeps files readable for users).</summary>
        static string Pretty(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            int indent = 0; bool inStr = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); continue; }
                    if (c == '"') inStr = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inStr = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(json[++i]); break; }
                        indent++; sb.Append('\n').Append(' ', indent * 2); break;
                    case '}':
                    case ']': indent--; sb.Append('\n').Append(' ', indent * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', indent * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        // Helpers for loosely typed JSON (GitHub API)
        public static string Str(object dict, string key)
        {
            if (dict is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v != null) return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            return "";
        }
        public static long Long(object dict, string key)
        {
            if (dict is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v != null) { try { return Convert.ToInt64(v); } catch { } }
            return 0;
        }
        public static IEnumerable<object> Arr(object dict, string key)
        {
            if (dict is Dictionary<string, object> d && d.TryGetValue(key, out var v) && v is object[] a) return a;
            if (dict is Dictionary<string, object> d2 && d2.TryGetValue(key, out var v2) && v2 is System.Collections.ArrayList al) return al.Cast<object>();
            return Enumerable.Empty<object>();
        }
    }

    public static class Net
    {
        static readonly HttpClient Client;

        static Net()
        {
            try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; }
            catch { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; }
            var h = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate, AllowAutoRedirect = true };
            Client = new HttpClient(h) { Timeout = TimeSpan.FromMinutes(10) };
            Client.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.Name + "/" + AppInfo.Version);
        }

        public static async Task<string> GetText(string url, int timeoutSec = 25)
        {
            using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSec)))
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (url.Contains("api.github.com")) req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using (var resp = await Client.SendAsync(req, cts.Token).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }

        /// <summary>Downloads to a file; reports percentage (0-100) through progress.</summary>
        public static async Task Download(string url, string file, IProgress<int> progress = null, long expectedSize = 0)
        {
            var tmp = file + ".part";
            using (var resp = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? expectedSize;
                using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dst = File.Create(tmp))
                {
                    var buf = new byte[1 << 16]; long done = 0; int read, last = -1;
                    while ((read = await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, read).ConfigureAwait(false);
                        done += read;
                        if (total > 0 && progress != null) { int pct = (int)(done * 100 / total); if (pct != last) { last = pct; progress.Report(pct); } }
                    }
                }
            }
            if (expectedSize > 0 && new FileInfo(tmp).Length != expectedSize) { File.Delete(tmp); throw new IOException("Download incomplete."); }
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }

        /// <summary>Only https downloads from known code hosts are fetched automatically.</summary>
        public static bool IsTrustedCodeHost(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") return false;
            var h = u.Host.ToLowerInvariant();
            return h.EndsWith(".github.io") || h == "github.com" || h.EndsWith(".githubusercontent.com") || h == "objects.githubusercontent.com";
        }
    }

    public static class FileUtil
    {
        public static string Sha256(string file)
        {
            using (var s = File.OpenRead(file))
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        public static bool IsPe(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    return fs.ReadByte() == 'M' && fs.ReadByte() == 'Z';
            }
            catch { return false; }
        }

        /// <summary>Returns 64 for x64 executables, 32 for x86, 0 if unknown.</summary>
        public static int PeBits(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var br = new BinaryReader(fs))
                {
                    if (br.ReadUInt16() != 0x5A4D) return 0;
                    fs.Position = 0x3C; int pe = br.ReadInt32();
                    fs.Position = pe; if (br.ReadUInt32() != 0x00004550) return 0;
                    ushort machine = br.ReadUInt16();
                    if (machine == 0x8664 || machine == 0xAA64) return 64;
                    if (machine == 0x14C) return 32;
                }
            }
            catch { }
            return 0;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr template);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandleW(Microsoft.Win32.SafeHandles.SafeFileHandle h, StringBuilder buf, uint len, uint flags);

        /// <summary>Resolves junctions/links so the same folder reached two ways is recognized.</summary>
        public static string RealPath(string path)
        {
            try
            {
                using (var h = CreateFileW(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
                {
                    if (h.IsInvalid) return path;
                    var sb = new StringBuilder(1024);
                    if (GetFinalPathNameByHandleW(h, sb, 1024, 0) == 0) return path;
                    var r = sb.ToString();
                    if (r.StartsWith(@"\\?\UNC\")) r = @"\\" + r.Substring(8);
                    else if (r.StartsWith(@"\\?\")) r = r.Substring(4);
                    return r;
                }
            }
            catch { return path; }
        }

        public static bool CanWrite(string dir)
        {
            try
            {
                var probe = Path.Combine(dir, "_lumis_probe_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static string Relative(string root, string full)
        {
            root = root.TrimEnd('\\') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
        }

        /// <summary>Searches several ASCII texts (lower case) in a big binary, e.g. "d3d12.dll" in an exe.</summary>
        public static Dictionary<string, bool> FindTexts(string path, IEnumerable<string> needles, int maxMb = 400)
        {
            var found = needles.ToDictionary(n => n, n => false);
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20))
                {
                    var buf = new byte[8 << 20]; string carry = ""; long total = 0;
                    while (total < (long)maxMb << 20)
                    {
                        int r = fs.Read(buf, 0, buf.Length); if (r <= 0) break;
                        var s = carry + Encoding.ASCII.GetString(buf, 0, r).ToLowerInvariant();
                        foreach (var n in found.Keys.ToList()) if (!found[n] && s.IndexOf(n, StringComparison.Ordinal) >= 0) found[n] = true;
                        if (found.Values.All(v => v)) break;
                        carry = s.Substring(Math.Max(0, s.Length - 48)); total += r;
                    }
                }
            }
            catch { }
            return found;
        }

        /// <summary>Extracts .7z/.zip/self-extracting archives with Windows' tar.exe; falls back to the official 7-Zip console extractor.</summary>
        public static async Task Extract(string archive, string targetDir, IProgress<string> status = null)
        {
            Directory.CreateDirectory(targetDir);
            var tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
            if (File.Exists(tar) && Run(tar, $"-xf \"{archive}\" -C \"{targetDir}\"") == 0 && Directory.EnumerateFileSystemEntries(targetDir).Any()) return;
            // Older Windows 10 tar.exe cannot read 7z (no LZMA) - use 7-Zip's official standalone extractor
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                System.IO.Compression.ZipFile.ExtractToDirectory(archive, targetDir);
                return;
            }
            var sevenZip = Path.Combine(AppPaths.Tools, "7zr.exe");
            if (!File.Exists(sevenZip))
            {
                status?.Report("7-Zip");
                await Net.Download("https://www.7-zip.org/a/7zr.exe", sevenZip).ConfigureAwait(false);
            }
            if (Run(sevenZip, $"x \"{archive}\" -o\"{targetDir}\" -y") != 0) throw new IOException("Could not extract " + Path.GetFileName(archive));
        }

        public static int Run(string exe, string args, int timeoutMs = 300000) => Run(exe, args, timeoutMs, out _);

        public static int Run(string exe, string args, int timeoutMs, out string output)
        {
            var sb = new System.Text.StringBuilder();
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -1; }
                    p.WaitForExit();
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { Log.Warn("Run " + exe + ": " + ex.Message); return -1; }
        }

        /// <summary>Scans a file with Microsoft Defender if it is the active antivirus. True = clean or no scanner available.</summary>
        public static bool VirusScan(string file)
        {
            var mp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
            if (!File.Exists(mp)) return true;
            int code = Run(mp, $"-Scan -ScanType 3 -File \"{file}\" -DisableRemediation", 180000, out var output);
            // Exit code 2 also comes back for scan errors (file busy, scan already running …): only the threat list counts
            bool threat = Regex.IsMatch(output, @"LIST OF DETECTED THREATS|found\s+[1-9]\d*\s+threat", RegexOptions.IgnoreCase);
            if (threat) { Log.Error("Defender reported a threat in " + file + ":\n" + output.Trim()); return false; }
            if (code != 0) Log.Warn("Defender scan not possible (code " + code + ") - continuing. " + output.Trim().Replace("\r", "").Replace("\n", " | "));
            return true;
        }

        public static void OpenFolder(string dir)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true }); } catch { }
        }

        public static void OpenUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http" && u.Scheme != "ms-settings")) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }
    }

    public class AppSettings
    {
        public string Language { get; set; } = "";
        public bool DisclaimerAccepted { get; set; }
        public bool FrameGenDefault { get; set; }
        public bool ForceInt8 { get; set; }
        public bool ShowBlocked { get; set; } = true;
        public bool CheckUpdatesOnStart { get; set; } = true;
        public bool OnlineCovers { get; set; } = true;
        public bool OnlineInfo { get; set; } = true;
        public int PeakNits { get; set; }
        public int GameNits { get; set; } = 203;
        public int UiNits { get; set; } = 203;

        static AppSettings _current;
        public static AppSettings Current => _current ?? (_current = Json.Read<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings());
        public void Save() { try { Json.Write(AppPaths.SettingsFile, this); } catch (Exception ex) { Log.Warn("Settings: " + ex.Message); } }
    }

    /// <summary>Exception whose message is a translation key plus arguments (shown to the user in their language).</summary>
    public class UserException : Exception
    {
        public string Key { get; }
        public object[] Args { get; }
        public UserException(string key, params object[] args) : base(key + (args.Length > 0 ? ": " + string.Join(", ", args) : "")) { Key = key; Args = args; }
    }
}
