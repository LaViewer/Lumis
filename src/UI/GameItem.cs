using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lumis.Core;

namespace Lumis.UI
{
    public enum UpState { Ready, Installed, Update, Foreign, ForeignUpdate, Native, Blocked }
    public enum HdrState { Installed, Foreign, Ready, Generic, Manual, NoMod, Blocked }

    /// <summary>One game card. Holds the state for both pages (upscaling and HDR).</summary>
    public class GameItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
        void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public Game Game { get; private set; }
        public GameItem(Game g) { Game = g; MakeArt(); }
        public void Replace(Game g) { Game = g; Raise(nameof(Name)); Raise(nameof(MetaText)); Raise(nameof(Store)); }

        public string Name => Game.Name;
        public string Store => Game.Store == "Manual" ? Loc.T("store_manual") : Game.Store;
        public string Initials { get; private set; }
        public Brush ArtBrush { get; private set; }
        ImageSource _cover; public ImageSource Cover { get => _cover; set { Set(ref _cover, value); Raise(nameof(HasCover)); } }
        public bool HasCover => _cover != null;
        ImageSource _icon; public ImageSource Icon { get => _icon; set => Set(ref _icon, value); }

        public string MetaText
        {
            get
            {
                var parts = new System.Collections.Generic.List<string>();
                if (Game.Api != "?") parts.Add(Game.Api);
                if (Game.Engine.Length > 0) parts.Add(Game.Engine);
                if (Game.Bits == 32) parts.Add("32-bit");
                if (Game.Inputs.Count > 0) parts.Add(string.Join(", ", Game.Inputs));
                return string.Join("  ·  ", parts);
            }
        }

        // ----- busy -----
        bool _busy; public bool Busy { get => _busy; set { Set(ref _busy, value); Raise(nameof(NotBusy)); } }
        public bool NotBusy => !_busy;
        string _busyText = ""; public string BusyText { get => _busyText; set => Set(ref _busyText, value); }

        // ----- upscaling -----
        public UpState Up { get; set; }
        public string UpVersion { get; set; } = "";
        public string UpLatest { get; set; } = "";
        public string UpBlock { get; set; } = "";
        public string UpForeignFile { get; set; } = "";
        public string Fsr4Driver { get; set; } = "";
        public string WikiPage { get; set; } = "";
        public string WikiNotes { get; set; } = "";
        public string WikiStatus { get; set; } = "";
        bool _fg; public bool FrameGen { get => _fg; set => Set(ref _fg, value); }

        public string UpStatus { get; private set; } = "";
        public Brush UpBrush { get; private set; }
        public string UpPrimary { get; private set; } = "";
        public bool UpCanPrimary { get; private set; }
        public bool UpCanRemove { get; private set; }
        public bool UpShowFg { get; private set; }
        public string UpTip { get; private set; } = "";
        public bool UpHasWiki => WikiPage.Length > 0;

        // ----- HDR -----
        public HdrState Hdr { get; set; }
        public HdrMod Mod { get; set; }
        public string HdrBlock { get; set; } = "";
        public string HdrInstalledName { get; set; } = "";
        public HdrInstaller.Check HdrCheck { get; set; }         // result of the last game start (ReShade log)
        public string HdrIssue { get; set; } = "";                // known problem on this PC (shown before installing)
        public string HdrStatus { get; private set; } = "";
        public Brush HdrBrush { get; private set; }
        public string HdrModText { get; private set; } = "";
        public string HdrNote { get; private set; } = "";
        public bool HdrHasNote => HdrNote.Length > 0;
        public string HdrPrimary { get; private set; } = "";
        public bool HdrCanPrimary { get; private set; }
        public bool HdrCanRemove { get; private set; }
        public bool HdrCanPick { get; private set; }
        public bool HdrHasPage => ModPage.Length > 0;
        public string ModPage => Mod == null ? "" : (Mod.Nexus.Length > 0 ? Mod.Nexus : Mod.Page.Length > 0 ? Mod.Page : HdrInstaller.ModsPage);

        // ----- other mods already in the folder, native HDR (PCGamingWiki) -----
        public System.Collections.Generic.List<string> OtherMods { get; set; } = new System.Collections.Generic.List<string>();
        public string ModsText { get; private set; } = "";
        public bool HasMods => ModsText.Length > 0;
        public string NativeHdr { get; set; } = "";
        public string NativeHdrNotes { get; set; } = "";
        public string NativeHdrText { get; private set; } = "";
        public Brush NativeHdrBrush { get; private set; }
        public string NativeHdrTip { get; private set; } = "";
        public bool HasNativeHdr => NativeHdrText.Length > 0;

        static readonly Brush Green = Frozen("#34D399"), Yellow = Frozen("#FBBF24"), Red = Frozen("#F87171"), Blue = Frozen("#60A5FA"), Grey = Frozen("#6B7386"), Violet = Frozen("#A78BFA");
        static Brush Frozen(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex); b.Freeze(); return b; }

        /// <summary>Recomputes all visible texts (also after a language switch).</summary>
        public void UpdateTexts()
        {
            switch (Up)
            {
                case UpState.Installed:
                    UpStatus = Fsr4Driver.Length > 0 ? Loc.F("up_installed_confirmed", UpVersion, Fsr4Driver) : Loc.F("up_installed", UpVersion);
                    UpBrush = Green; UpPrimary = ""; UpCanPrimary = false; UpCanRemove = true; break;
                case UpState.Update:
                    UpStatus = Loc.F("up_update", UpVersion, UpLatest); UpBrush = Blue; UpPrimary = Loc.T("btn_update"); UpCanPrimary = true; UpCanRemove = true; break;
                case UpState.Foreign:
                    UpStatus = Loc.F("up_foreign", UpForeignFile, UpVersion); UpBrush = Violet; UpPrimary = ""; UpCanPrimary = false; UpCanRemove = false; break;
                case UpState.ForeignUpdate:
                    UpStatus = Loc.F("up_foreign_update", UpForeignFile, UpVersion, UpLatest); UpBrush = Blue; UpPrimary = Loc.T("btn_update"); UpCanPrimary = true; UpCanRemove = false; break;
                case UpState.Native:
                    UpStatus = Loc.T("up_native"); UpBrush = Green; UpPrimary = ""; UpCanPrimary = false; UpCanRemove = false; break;
                case UpState.Blocked:
                    UpStatus = UpBlock; UpBrush = Red; UpPrimary = ""; UpCanPrimary = false; UpCanRemove = false; break;
                default:
                    UpStatus = WikiStatus == "partial" ? Loc.T("up_ready_partial") : Loc.T("up_ready"); UpBrush = WikiStatus == "partial" ? Yellow : Grey;
                    UpPrimary = Hardware.Gpu.Fsr4Level > 0 ? Loc.T("btn_install_fsr4") : Loc.T("btn_install_upscaler"); UpCanPrimary = true; UpCanRemove = false; break;
            }
            UpShowFg = Game.Api == "DX12" && (Up == UpState.Ready || Up == UpState.Installed || Up == UpState.Update);
            UpTip = WikiNotes;

            switch (Hdr)
            {
                case HdrState.Installed:
                    HdrStatus = Loc.F("hdr_installed", HdrInstalledName);
                    HdrBrush = Green;
                    switch (HdrCheck)
                    {
                        case HdrInstaller.Check.Active: HdrStatus += " · " + Loc.T("hdr_check_ok"); break;
                        case HdrInstaller.Check.Pending: HdrStatus += " · " + Loc.T("hdr_check_pending"); break;
                        case HdrInstaller.Check.NoSignal: HdrStatus += " · " + Loc.T("hdr_check_nosignal"); HdrBrush = Yellow; break;
                        case HdrInstaller.Check.NotLoaded: HdrStatus += " · " + Loc.T("hdr_check_notloaded"); HdrBrush = Red; break;
                    }
                    HdrPrimary = ""; HdrCanPrimary = false; HdrCanRemove = true; HdrCanPick = false; break;
                case HdrState.Foreign:
                    HdrStatus = Loc.F("hdr_foreign", HdrInstalledName); HdrBrush = Violet; HdrPrimary = ""; HdrCanPrimary = false; HdrCanRemove = false; HdrCanPick = false; break;
                case HdrState.Ready:
                    HdrStatus = Mod.Working ? Loc.T("hdr_ready") : Loc.T("hdr_ready_wip"); HdrBrush = Mod.Working && HdrIssue.Length == 0 ? Grey : Yellow;
                    HdrPrimary = Loc.T("btn_install_hdr"); HdrCanPrimary = true; HdrCanRemove = false; HdrCanPick = false; break;
                case HdrState.Generic:
                    HdrStatus = Loc.F("hdr_generic", Mod.Generic); HdrBrush = Yellow; HdrPrimary = Loc.T("btn_try_hdr"); HdrCanPrimary = true; HdrCanRemove = false; HdrCanPick = false; break;
                case HdrState.Manual:
                    HdrStatus = Loc.T("hdr_manual"); HdrBrush = Blue; HdrPrimary = ""; HdrCanPrimary = false; HdrCanRemove = false; HdrCanPick = true; break;
                case HdrState.Blocked:
                    HdrStatus = HdrBlock; HdrBrush = Red; HdrPrimary = ""; HdrCanPrimary = false; HdrCanRemove = false; HdrCanPick = false; break;
                default:
                    bool native = NativeHdr == "true";
                    HdrStatus = Loc.T(native ? "hdr_none_native" : "hdr_none"); HdrBrush = native ? Green : Grey; HdrPrimary = ""; HdrCanPrimary = false; HdrCanRemove = false; HdrCanPick = true; break;
            }
            switch (NativeHdr)
            {
                case "true": NativeHdrText = Loc.T("hdr_native_yes"); NativeHdrBrush = Green; break;
                case "limited": NativeHdrText = Loc.T("hdr_native_limited"); NativeHdrBrush = Yellow; break;
                case "hackable": NativeHdrText = Loc.T("hdr_native_hackable"); NativeHdrBrush = Blue; break;
                case "false": NativeHdrText = Loc.T("hdr_native_no"); NativeHdrBrush = Grey; break;
                default: NativeHdrText = ""; NativeHdrBrush = Grey; break;
            }
            NativeHdrTip = (NativeHdrNotes.Length > 0 ? NativeHdrNotes + "\n\n" : "") + Loc.T("info_source");
            // Mods shown in the status line already (OptiScaler / RenoDX) are not repeated
            var others = OtherMods.Where(m => !(m == "OptiScaler" && Up != UpState.Ready && Up != UpState.Blocked) && !(m == "RenoDX" && (Hdr == HdrState.Foreign || Hdr == HdrState.Installed))).ToList();
            ModsText = others.Count == 0 ? "" : Loc.F("mods_found", string.Join(", ", others));
            HdrModText = Mod == null ? "" : (Mod.Generic.Length > 0 && Mod.Maintainer == "" ? Mod.Name : Loc.F("hdr_mod_by", Mod.Name, Mod.Maintainer.Length > 0 ? Mod.Maintainer : "RenoDX"));
            HdrNote = string.Join("\n\n", new[] { HdrIssue, Mod?.Note ?? "" }.Where(x => x.Length > 0));
            foreach (var p in new[] { nameof(UpStatus), nameof(UpBrush), nameof(UpPrimary), nameof(UpCanPrimary), nameof(UpCanRemove), nameof(UpShowFg), nameof(UpTip), nameof(UpHasWiki),
                                      nameof(HdrStatus), nameof(HdrBrush), nameof(HdrModText), nameof(HdrNote), nameof(HdrHasNote), nameof(HdrPrimary), nameof(HdrCanPrimary), nameof(HdrCanRemove), nameof(HdrCanPick), nameof(HdrHasPage), nameof(MetaText), nameof(Store),
                                      nameof(ModsText), nameof(HasMods), nameof(NativeHdrText), nameof(NativeHdrBrush), nameof(NativeHdrTip), nameof(HasNativeHdr) })
                Raise(p);
        }

        // Sorting: useful items first
        public int UpOrder => Up switch { UpState.Update => 0, UpState.ForeignUpdate => 0, UpState.Installed => 1, UpState.Foreign => 1, UpState.Ready => 2, UpState.Native => 3, _ => 4 };
        public int HdrOrder => Hdr switch { HdrState.Installed => 0, HdrState.Foreign => 0, HdrState.Ready => 1, HdrState.Manual => 2, HdrState.Generic => 3, HdrState.NoMod => 4, _ => 5 };

        void MakeArt()
        {
            var words = Name.Split(new[] { ' ', ':', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetterOrDigit(w[0])).ToList();
            Initials = string.Concat(words.Take(2).Select(w => char.ToUpperInvariant(w[0])));
            if (Initials.Length == 0) Initials = "?";
            int h = 0; foreach (var c in Name) h = h * 31 + c;
            double hue = Math.Abs(h % 360);
            var a = FromHsl(hue, 0.55, 0.32); var b = FromHsl((hue + 50) % 360, 0.6, 0.18);
            var br = new LinearGradientBrush(a, b, 35); br.Freeze();
            ArtBrush = br;
        }

        static Color FromHsl(double h, double s, double l)
        {
            double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }

        public static ImageSource LoadImage(string file, int width = 480)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.DecodePixelWidth = width;
                bi.UriSource = new Uri(file);
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch { return null; }
        }
    }

    public class InverseBoolConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
        public object ConvertBack(object v, Type t, object p, CultureInfo c) => !(v is bool b && b);
    }
}
