using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Lumis.Core
{
    public enum GpuFamily { Unknown, Rdna4, Rdna3, Rdna2, AmdOlder, Nvidia, Intel }

    public class GpuInfo
    {
        public string Name { get; set; } = "";
        public string Vendor { get; set; } = "";
        public GpuFamily Family { get; set; }
        public string DriverVersion { get; set; } = "";
        public string AmdSoftwareVersion { get; set; } = "";   // e.g. 26.12.1

        public bool IsAmd => Vendor == "AMD";
        public string FamilyName => Family switch
        {
            GpuFamily.Rdna4 => "RDNA 4",
            GpuFamily.Rdna3 => "RDNA 3",
            GpuFamily.Rdna2 => "RDNA 2",
            GpuFamily.AmdOlder => "GCN / RDNA 1",
            GpuFamily.Nvidia => "NVIDIA",
            GpuFamily.Intel => "Intel Arc / Xe",
            _ => "?"
        };

        /// <summary>FSR 4 level: 2 = native (FP8), 1 = via INT8 model, 0 = not available (FSR 3.1 fallback).</summary>
        public int Fsr4Level => Family == GpuFamily.Rdna4 ? 2 : (Family == GpuFamily.Rdna3 || Family == GpuFamily.Rdna2) ? 1 : 0;

        /// <summary>AMD's official FSR 4.1 for RDNA 3 needs AMD Software 26.6.2 or newer.</summary>
        public bool DriverNewEnoughForRdna3 => CompareVersion(AmdSoftwareVersion, "26.6.2") >= 0;

        static int CompareVersion(string a, string b)
        {
            var pa = (a ?? "").Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
            var pb = b.Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
            if (pa.Length == 0 || pa.All(x => x == 0)) return -1;
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }
    }

    public class DisplayInfo
    {
        public string Name { get; set; } = "";
        public bool HdrOn { get; set; }
        public float MaxNits { get; set; }
        public float MaxFullFrameNits { get; set; }

        /// <summary>
        /// False when Windows has no real peak value: below 400 nits, or the 1499 nits Windows shows when the display
        /// sends no brightness data and no Windows HDR Calibration profile applies.
        /// </summary>
        public bool NitsKnown => MaxNits >= 400 && !(MaxNits >= 1498.5f && MaxNits < 1499.5f);
        /// <summary>Peak brightness to suggest for HDR mods (1000 nits when unknown).</summary>
        public int SuggestedPeak => NitsKnown ? (int)Math.Round(MaxNits / 10) * 10 : 1000;
    }

    public static class Hardware
    {
        static GpuInfo _gpu;
        public static GpuInfo Gpu => _gpu ?? (_gpu = DetectGpu());

        static GpuInfo DetectGpu()
        {
            var list = new List<GpuInfo>();
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name, DriverVersion, PNPDeviceID, AdapterRAM FROM Win32_VideoController"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        var g = new GpuInfo { Name = (mo["Name"] as string ?? "").Trim(), DriverVersion = mo["DriverVersion"] as string ?? "" };
                        var pnp = (mo["PNPDeviceID"] as string ?? "").ToUpperInvariant();
                        var ven = Regex.Match(pnp, "VEN_([0-9A-F]{4})").Groups[1].Value;
                        var dev = Regex.Match(pnp, "DEV_([0-9A-F]{4})").Groups[1].Value;
                        g.Vendor = ven == "1002" ? "AMD" : ven == "10DE" ? "NVIDIA" : ven == "8086" ? "Intel" : "";
                        g.Family = Classify(g.Vendor, dev, g.Name);
                        list.Add(g);
                    }
            }
            catch (Exception ex) { Log.Warn("GPU detection: " + ex.Message); }
            // Prefer the strongest card (dedicated over integrated)
            var best = list.OrderByDescending(g => Rank(g)).FirstOrDefault() ?? new GpuInfo { Name = "?" };
            if (best.IsAmd) best.AmdSoftwareVersion = ReadAmdSoftwareVersion(best.Name);
            Log.Info($"GPU: {best.Name} | {best.FamilyName} | driver {best.DriverVersion} | AMD Software {best.AmdSoftwareVersion}");
            return best;
        }

        static int Rank(GpuInfo g)
        {
            int r = g.Family switch { GpuFamily.Rdna4 => 60, GpuFamily.Nvidia => 50, GpuFamily.Rdna3 => 45, GpuFamily.Rdna2 => 40, GpuFamily.Intel => 30, GpuFamily.AmdOlder => 20, _ => 0 };
            if (Regex.IsMatch(g.Name, @"(?i)\b(RX|RTX|GTX|Arc A|Arc B)\b")) r += 100;   // dedicated card
            return r;
        }

        static GpuFamily Classify(string vendor, string dev, string name)
        {
            if (vendor == "NVIDIA") return GpuFamily.Nvidia;
            if (vendor == "Intel") return GpuFamily.Intel;
            if (vendor != "AMD") return GpuFamily.Unknown;
            int id = 0; int.TryParse(dev, System.Globalization.NumberStyles.HexNumber, null, out id);
            // Device IDs: Navi 4x (RDNA 4), Navi 3x + Phoenix/Hawk/Strix (RDNA 3/3.5), Navi 2x + Rembrandt/Van Gogh/Raphael (RDNA 2)
            if (id >= 0x7550 && id <= 0x75FF) return GpuFamily.Rdna4;
            if ((id >= 0x7440 && id <= 0x74FF) || id == 0x15BF || id == 0x15C8 || id == 0x150E || id == 0x1586 || id == 0x1114 || id == 0x1900) return GpuFamily.Rdna3;
            if ((id >= 0x73A0 && id <= 0x743F) || id == 0x1681 || id == 0x163F || id == 0x164E || id == 0x1506 || id == 0x15E7 || id == 0x13C0) return GpuFamily.Rdna2;
            var n = name ?? "";
            if (Regex.IsMatch(n, @"(?i)RX\s*9\d{3}|R9700|AI PRO R9")) return GpuFamily.Rdna4;
            if (Regex.IsMatch(n, @"(?i)RX\s*7\d{3}|PRO W7\d{3}|Radeon\s*(7[0-9]0M|8[0-9]0M|80[0-9]0S)")) return GpuFamily.Rdna3;
            if (Regex.IsMatch(n, @"(?i)RX\s*6\d{3}|PRO W6\d{3}|Radeon\s*6[0-9]0M")) return GpuFamily.Rdna2;
            return GpuFamily.AmdOlder;
        }

        static string ReadAmdSoftwareVersion(string gpuName)
        {
            try
            {
                using (var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (cls == null) return "";
                    foreach (var sub in cls.GetSubKeyNames())
                    {
                        try
                        {
                            using (var k = cls.OpenSubKey(sub))
                            {
                                var desc = k?.GetValue("DriverDesc") as string;
                                var v = k?.GetValue("RadeonSoftwareVersion") as string;
                                if (!string.IsNullOrEmpty(v) && (desc == null || desc == gpuName || gpuName.Contains(desc))) return v.Trim();
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return "";
        }

        // ---------- Display (HDR state and peak brightness via DXGI) ----------
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int EnumFn(IntPtr self, uint index, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QiFn(IntPtr self, ref Guid riid, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetDesc1Fn(IntPtr self, IntPtr desc);

        static T Slot<T>(IntPtr obj, int slot) where T : class
        {
            var vtbl = Marshal.ReadIntPtr(obj);
            return Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size), typeof(T)) as T;
        }
        static void Release(IntPtr p) { if (p != IntPtr.Zero) Slot<ReleaseFn>(p, 2)(p); }

        public static List<DisplayInfo> Displays()
        {
            var result = new List<DisplayInfo>();
            IntPtr factory = IntPtr.Zero;
            try
            {
                var iidFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                var iidOutput6 = new Guid("068346e8-aaec-4b84-add7-137f513f77a1");
                if (CreateDXGIFactory1(ref iidFactory1, out factory) != 0) return result;
                for (uint a = 0; a < 8; a++)
                {
                    if (Slot<EnumFn>(factory, 12)(factory, a, out var adapter) != 0) break;   // IDXGIFactory1::EnumAdapters1
                    try
                    {
                        for (uint o = 0; o < 8; o++)
                        {
                            if (Slot<EnumFn>(adapter, 7)(adapter, o, out var output) != 0) break;   // IDXGIAdapter::EnumOutputs
                            try
                            {
                                if (Slot<QiFn>(output, 0)(output, ref iidOutput6, out var out6) != 0) continue;
                                var buf = Marshal.AllocHGlobal(512);
                                try
                                {
                                    for (int i = 0; i < 512; i++) Marshal.WriteByte(buf, i, 0);
                                    if (Slot<GetDesc1Fn>(out6, 27)(out6, buf) == 0)                         // IDXGIOutput6::GetDesc1
                                    {
                                        int baseOff = 64 + 16 + 4 + 4;                                     // DeviceName, Rect, Attached, Rotation
                                        baseOff = (baseOff + IntPtr.Size - 1) / IntPtr.Size * IntPtr.Size + IntPtr.Size; // HMONITOR
                                        int bpc = Marshal.ReadInt32(buf, baseOff);
                                        int colorSpace = Marshal.ReadInt32(buf, baseOff + 4);
                                        float max = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(buf, baseOff + 8 + 32 + 4)), 0);
                                        float full = BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(buf, baseOff + 8 + 32 + 8)), 0);
                                        result.Add(new DisplayInfo
                                        {
                                            Name = MonitorName(Marshal.PtrToStringUni(buf, 32).TrimEnd('\0')),
                                            HdrOn = colorSpace == 12,   // DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020
                                            MaxNits = max,
                                            MaxFullFrameNits = full
                                        });
                                    }
                                }
                                finally { Marshal.FreeHGlobal(buf); Release(out6); }
                            }
                            finally { Release(output); }
                        }
                    }
                    finally { Release(adapter); }
                }
            }
            catch (Exception ex) { Log.Warn("Display detection: " + ex.Message); }
            finally { Release(factory); }
            return result;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE dd, uint flags);

        /// <summary>Readable monitor name (e.g. "QBQ80D") instead of "DISPLAY1": EDID name from WMI, matched via the monitor's hardware id.</summary>
        static string MonitorName(string gdiName)
        {
            string fallback = gdiName.Replace(@"\\.\", "");
            try
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                if (!EnumDisplayDevices(gdiName, 0, ref dd, 0)) return fallback;
                var hw = Regex.Match(dd.DeviceID ?? "", @"MONITOR\\([^\\]+)", RegexOptions.IgnoreCase).Groups[1].Value;   // e.g. SAM7341
                using (var s = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                    foreach (ManagementObject mo in s.Get())
                    {
                        var inst = mo["InstanceName"] as string ?? "";
                        if (hw.Length > 0 && inst.IndexOf("\\" + hw + "\\", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (mo["UserFriendlyName"] is ushort[] chars)
                        {
                            var name = new string(chars.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim();
                            if (name.Length > 0) return name;
                        }
                    }
                if (!string.IsNullOrWhiteSpace(dd.DeviceString) && !dd.DeviceString.StartsWith("Generic", StringComparison.OrdinalIgnoreCase)) return dd.DeviceString;
            }
            catch { }
            return fallback;
        }

        /// <summary>The main HDR display (or the first one).</summary>
        public static DisplayInfo MainDisplay()
        {
            var d = Displays();
            return d.FirstOrDefault(x => x.HdrOn) ?? d.FirstOrDefault() ?? new DisplayInfo();
        }

        public static bool IsWindows10 => Environment.OSVersion.Version.Build < 22000;
    }
}
