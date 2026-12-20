using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Lumis.Core
{
    /// <summary>Finds mods and mod frameworks that are already in a game folder (put there by hand or by other tools).</summary>
    public static class ModScanner
    {
        static readonly string[] WrapperNames = { "d3d8.dll", "d3d9.dll", "d3d10.dll", "d3d10core.dll", "d3d11.dll", "dxgi.dll", "d3d12.dll", "ddraw.dll", "opengl32.dll" };

        public static List<string> Detect(Game g)
        {
            var found = new List<string>();
            void Add(string n) { if (!found.Contains(n)) found.Add(n); }
            var ours = Manifests.AllOurFiles();
            var dirs = new List<string> { g.GameDir };
            if (!string.IsNullOrEmpty(g.RootDir) && !string.Equals(g.RootDir.TrimEnd('\\'), g.GameDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) dirs.Add(g.RootDir);
            foreach (var dir in dirs)
            {
                string[] files, subdirs;
                try { files = Directory.GetFiles(dir); subdirs = Directory.GetDirectories(dir).Select(Path.GetFileName).ToArray(); }
                catch { continue; }
                foreach (var f in files)
                {
                    if (ours.Contains(f)) continue;
                    var n = Path.GetFileName(f).ToLowerInvariant();
                    var ext = Path.GetExtension(n);
                    if (ext == ".addon64" || ext == ".addon32" || ext == ".addon")
                    {
                        Add(n.Contains("renodx") ? "RenoDX" : n.Contains("luma") ? "Luma" : "ReShade-Add-on");
                        continue;
                    }
                    if (ext == ".asi") { Add(n.Contains("optiscaler") ? "OptiScaler" : "ASI-Mods"); continue; }
                    if (n == "enbseries.ini" || n == "enblocal.ini") { Add("ENB"); continue; }
                    if (n == "reshade.ini") { Add("ReShade"); continue; }
                    if (n == "dxvk.conf") { Add("DXVK"); continue; }
                    if (ext != ".dll") continue;
                    if (n.StartsWith("scripthook")) { Add("Script Hook"); continue; }
                    if (n == "ue4ss.dll") { Add("UE4SS"); continue; }
                    if (n == "dlss-enabler.dll" || n.StartsWith("dlss-enabler")) { Add("DLSS Enabler"); continue; }
                    if (n == "dlssg_to_fsr3_amd_is_better.dll") { Add("DLSSG to FSR3"); continue; }
                    if (n == "specialk64.dll" || n == "specialk32.dll") { Add("Special K"); continue; }
                    bool wrapper = WrapperNames.Contains(n) || n == "dinput8.dll" || n == "winmm.dll" || n == "version.dll" || n == "dsound.dll" || n == "winhttp.dll" || n == "xinput1_3.dll";
                    if (!wrapper) continue;
                    string desc = "";
                    try { var vi = FileVersionInfo.GetVersionInfo(f); desc = ((vi.ProductName ?? "") + " " + (vi.FileDescription ?? "") + " " + (vi.CompanyName ?? "")).ToLowerInvariant(); } catch { }
                    if (desc.Contains("optiscaler")) Add("OptiScaler");
                    else if (desc.Contains("reshade")) Add("ReShade");
                    else if (desc.Contains("special k")) Add("Special K");
                    else if (desc.Contains("enbseries") || desc.Contains("enb series")) Add("ENB");
                    else if (desc.Contains("asi loader")) Add("ASI Loader");
                    else if (desc.Contains("dxvk") || (WrapperNames.Contains(n) && FileUtil.FindTexts(f, new[] { "dxvk" }, 40)["dxvk"])) Add("DXVK");
                    else if (n == "dinput8.dll" && subdirs.Any(s => s.Equals("reframework", StringComparison.OrdinalIgnoreCase))) Add("REFramework");
                }
                foreach (var s in subdirs)
                {
                    var l = s.ToLowerInvariant();
                    if (l == "reframework") Add("REFramework");
                    else if (l == "bepinex") Add("BepInEx");
                    else if (l == "melonloader") Add("MelonLoader");
                    else if (l == "ue4ss") Add("UE4SS");
                    else if (l == "reshade-shaders") Add("ReShade");
                    else if ((l == "plugins" || l == "scripts") && SafeAny(Path.Combine(dir, s), "*.asi")) Add("ASI-Mods");
                }
            }
            return found;
        }

        static bool SafeAny(string dir, string pattern) { try { return Directory.EnumerateFiles(dir, pattern).Any(); } catch { return false; } }
    }
}
