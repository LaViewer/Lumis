using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Lumis.Core;
using Lumis.UI;

namespace Lumis
{
    public partial class MainWindow : Window
    {
        readonly ObservableCollection<GameItem> _items = new ObservableCollection<GameItem>();
        readonly ListCollectionView _upView, _hdrView;
        List<WikiEntry> _wiki = new List<WikiEntry>();
        List<HdrMod> _mods = new List<HdrMod>();
        OptiRelease _latest;
        DisplayInfo _display = new DisplayInfo();
        bool _ready;
        int _busyCount;
        readonly DispatcherTimer _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        TaskCompletionSource<bool> _dialog;
        static string GamesCache => Path.Combine(AppPaths.Cache, "games.json");
        AppSettings S => AppSettings.Current;

        public MainWindow()
        {
            InitializeComponent();
            Title = AppInfo.Name;
            AppNameText.Text = AppInfo.Name;
            AboutName.Text = AppInfo.Name;
            _upView = new ListCollectionView(_items) { Filter = UpFilter };
            _upView.SortDescriptions.Add(new SortDescription(nameof(GameItem.UpOrder), ListSortDirection.Ascending));
            _upView.SortDescriptions.Add(new SortDescription(nameof(GameItem.Name), ListSortDirection.Ascending));
            _hdrView = new ListCollectionView(_items) { Filter = HdrFilter };
            _hdrView.SortDescriptions.Add(new SortDescription(nameof(GameItem.HdrOrder), ListSortDirection.Ascending));
            _hdrView.SortDescriptions.Add(new SortDescription(nameof(GameItem.Name), ListSortDirection.Ascending));
            UpList.ItemsSource = _upView;
            HdrList.ItemsSource = _hdrView;
            _toastTimer.Tick += (s, e) => HideToast();
            Loc.I.Changed += OnLanguageChanged;
            SourceInitialized += (s, e) => StyleWindowFrame();
            StateChanged += (s, e) =>
            {
                Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            };
            Loaded += async (s, e) => await Start();
            Activated += OnWindowActivated;
        }

        // ================= Start =================
        async Task Start()
        {
            LanguageBox.ItemsSource = Loc.Languages; LanguageBox.DisplayMemberPath = "NativeName";
            DialogLanguage.ItemsSource = Loc.Languages; DialogLanguage.DisplayMemberPath = "NativeName";
            LanguageBox.SelectedItem = Loc.I.Current;
            SetFg.IsChecked = S.FrameGenDefault; SetInt8.IsChecked = S.ForceInt8; SetBlocked.IsChecked = S.ShowBlocked;
            SetUpdates.IsChecked = S.CheckUpdatesOnStart; SetCovers.IsChecked = S.OnlineCovers; SetInfo.IsChecked = S.OnlineInfo;
            DataPathText.Text = AppPaths.Root;
            VersionText.Text = AppInfo.Name + " " + AppInfo.Version;
            AboutVersion.Text = Loc.F("about_version", AppInfo.Version);
            BuildCredits();
            ApplyFlowDirection();

            await Task.Run(() => { var _ = Hardware.Gpu; _display = Hardware.MainDisplay(); });
            ShowHardware();
            InitNits();
            _ready = true;

            if (!S.DisclaimerAccepted)
            {
                var ok = await Ask(Loc.T("disclaimer_title"), Loc.T("disclaimer_text"), Loc.T("btn_understand"), Loc.T("btn_quit"), true);
                if (!ok) { Close(); return; }
                S.DisclaimerAccepted = true; S.Save();
            }
            // Like Discord: a new version is installed right at the start, before anything else happens
            if (AppUpdate.Enabled)
            {
                AppRelease rel = null;
                BusyOn(Loc.T("st_checking"));
                try { rel = await AppUpdate.Check(); } catch (Exception ex) { Log.Warn("App update check: " + ex.Message); }
                finally { BusyOff(); }
                if (rel != null && await AutoUpdate(rel, true)) return;
#if DEBUG
                if (double.TryParse(Environment.GetEnvironmentVariable("LUMIS_TEST_UPDATE_MINUTES"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var testMin)) _updateTimer.Interval = TimeSpan.FromMinutes(testMin);
#endif
                _updateTimer.Tick += async (s, e) => await BackgroundUpdate();
                _updateTimer.Start();
            }

            var cached = Json.Read<List<Game>>(GamesCache);
            if (cached != null && cached.Count > 0) { Merge(cached); }
            BusyOn(Loc.T("st_loading_lists"));
            try
            {
                var t1 = Upscaler.WikiList();
                var t2 = HdrInstaller.Mods();
                var t3 = S.CheckUpdatesOnStart ? Upscaler.LatestRelease() : Task.FromResult<OptiRelease>(null);
                await Task.WhenAll(t1, t2, t3);
                _wiki = t1.Result; _mods = t2.Result; _latest = t3.Result;
            }
            catch (Exception ex) { Log.Warn("Lists: " + ex.Message); }
            finally { BusyOff(); }
            if (_items.Count > 0) await RefreshStates(_items.ToList());
            await Rescan();
        }

        void StyleWindowFrame()
        {
            try
            {
                var h = new WindowInteropHelper(this).Handle;
                int dark = 1; DwmSetWindowAttribute(h, 20, ref dark, 4);       // dark frame
                int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);     // rounded corners (Windows 11)
                int border = 0x00302A22; DwmSetWindowAttribute(h, 34, ref border, 4);
            }
            catch { }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // ================= Hardware =================
        void ShowHardware()
        {
            var g = Hardware.Gpu;
            GpuName.Text = g.Name; GpuName.ToolTip = g.Name;
            GpuFamilyText.Text = g.FamilyName;
            SetGpuName.Text = g.Name;
            SetGpuArch.Text = g.FamilyName;
            SetGpuDriver.Text = g.IsAmd && g.AmdSoftwareVersion.Length > 0 ? $"AMD Software {g.AmdSoftwareVersion}  ({g.DriverVersion})" : g.DriverVersion;
            string chip; Brush chipBrush;
            switch (g.Fsr4Level)
            {
                case 2: chip = "FSR 4"; chipBrush = (Brush)FindResource("B.Green"); Fsr4Info.Text = Loc.T("gpu_fsr4_native"); break;
                case 1:
                    chip = "FSR 4 INT8"; chipBrush = (Brush)FindResource("B.Yellow");
                    Fsr4Info.Text = g.Family == GpuFamily.Rdna3
                        ? (g.DriverNewEnoughForRdna3 ? Loc.T("gpu_fsr4_rdna3") : Loc.F("gpu_fsr4_rdna3_old", g.AmdSoftwareVersion.Length > 0 ? g.AmdSoftwareVersion : "?"))
                        : Loc.T("gpu_fsr4_rdna2");
                    break;
                default: chip = "FSR 3.1"; chipBrush = (Brush)FindResource("B.Blue"); Fsr4Info.Text = Loc.T("gpu_fsr4_none"); break;
            }
            Fsr4ChipText.Text = chip; Fsr4ChipText.Foreground = chipBrush;
            UpPill.Text = g.Fsr4Level > 0 ? "FSR 4" : "FSR 3.1";
            HdrChipText.Text = _display.HdrOn ? "HDR ✓" : "HDR ✕";
            HdrChipText.Foreground = (Brush)FindResource(_display.HdrOn ? "B.Green" : "B.Text3");
            SetDisplay.Text = _display.MaxNits <= 0 ? _display.Name
                : _display.NitsKnown ? Loc.F("display_desc", _display.Name, _display.HdrOn ? Loc.T("on") : Loc.T("off"), Math.Round(_display.MaxNits))
                : Loc.F("display_desc_unknown", _display.Name, _display.HdrOn ? Loc.T("on") : Loc.T("off"));
            NitsHint.Visibility = _display.HdrOn && !_display.NitsKnown ? Visibility.Visible : Visibility.Collapsed;
            HdrOffWarning.Visibility = _display.HdrOn ? Visibility.Collapsed : Visibility.Visible;
        }

        void InitNits()
        {
            int detected = _display.SuggestedPeak;
            HdrApplyValues.IsChecked = S.PeakNits > 0 || !S.DisclaimerAccepted;
            PeakSlider.Value = S.PeakNits > 0 ? S.PeakNits : detected;
            GameSlider.Value = S.GameNits; UiSlider.Value = S.UiNits;
            if (!S.DisclaimerAccepted && S.PeakNits == 0) { S.PeakNits = detected; S.Save(); }
            UpdateNitsTexts();
        }

        void UpdateNitsTexts()
        {
            PeakValue.Text = $"{PeakSlider.Value:0} nits"; GameValue.Text = $"{GameSlider.Value:0} nits"; UiValue.Text = $"{UiSlider.Value:0} nits";
            HdrSliders.Opacity = HdrApplyValues.IsChecked == true ? 1 : 0.4;
            HdrSliders.IsEnabled = HdrApplyValues.IsChecked == true;
        }

        void OnNitsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready) return;
            S.PeakNits = HdrApplyValues.IsChecked == true ? (int)PeakSlider.Value : 0;
            S.GameNits = (int)GameSlider.Value; S.UiNits = (int)UiSlider.Value;
            S.Save(); UpdateNitsTexts();
        }
        void OnHdrApplyToggle(object sender, RoutedEventArgs e) { OnNitsChanged(null, null); UpdateNitsTexts(); }
        void OnNitsReset(object sender, RoutedEventArgs e)
        {
            PeakSlider.Value = _display.SuggestedPeak;
            GameSlider.Value = 203; UiSlider.Value = 203;
        }

        // ================= Games and states =================
        void Merge(List<Game> games)
        {
            var byExe = _items.ToDictionary(i => i.Game.ExePath, StringComparer.OrdinalIgnoreCase);
            var keep = new HashSet<string>(games.Select(g => g.ExePath), StringComparer.OrdinalIgnoreCase);
            foreach (var old in _items.Where(i => !keep.Contains(i.Game.ExePath)).ToList()) _items.Remove(old);
            var fresh = new List<GameItem>();
            foreach (var g in games)
            {
                if (byExe.TryGetValue(g.ExePath, out var item)) item.Replace(g);
                else { item = new GameItem(g) { FrameGen = S.FrameGenDefault }; _items.Add(item); fresh.Add(item); }
            }
            _ = LoadCovers(fresh);
        }

        async Task LoadCovers(List<GameItem> items)
        {
            foreach (var i in items) await Covers.Load(i, S.OnlineCovers);
        }

        class State
        {
            public UpState Up; public string UpVersion = "", UpLatest = "", UpBlock = "", Foreign = "", Fsr4 = "", WikiPage = "", WikiNotes = "", WikiStatus = ""; public bool? FrameGen;
            public HdrState Hdr; public HdrMod Mod; public string HdrBlock = "", HdrName = "", HdrIssue = ""; public HdrInstaller.Check HdrCheck;
            public List<string> Mods = new List<string>(); public GameInfoData Info;
        }

        State Compute(Game g, string latest)
        {
            var s = new State();
            var we = Upscaler.FindWiki(g.Name, _wiki);
            if (we != null) { s.WikiPage = we.Page; s.WikiNotes = we.Notes; s.WikiStatus = we.Status; }
            var latestV = Upscaler.ParseVersion(latest);
            var m = Manifests.Read(g, "upscale");
            if (m != null)
            {
                s.UpVersion = Upscaler.InstalledVersion(g, m); s.UpLatest = latest; s.FrameGen = m.FrameGen;
                s.Up = latestV > Upscaler.ParseVersion(s.UpVersion) ? UpState.Update : UpState.Installed;
                if (Hardware.Gpu.IsAmd) s.Fsr4 = Upscaler.Fsr4ConfirmedByDriver(g.ExeName);
            }
            else if ((s.Foreign = Upscaler.FindForeign(g)).Length > 0)
            {
                try { s.UpVersion = System.Text.RegularExpressions.Regex.Match(FileVersionInfo.GetVersionInfo(Path.Combine(g.GameDir, s.Foreign)).ProductVersion ?? "", @"\d+(\.\d+)+").Value; } catch { }
                s.UpLatest = latest;
                s.Up = latestV > Upscaler.ParseVersion(s.UpVersion) && s.UpVersion.Length > 0 ? UpState.ForeignUpdate : UpState.Foreign;
                if (Hardware.Gpu.IsAmd) s.Fsr4 = Upscaler.Fsr4ConfirmedByDriver(g.ExeName);
            }
            else if (we != null && System.Text.RegularExpressions.Regex.IsMatch(we.Inputs, @"(?i)\bFSR\s?4\b")) s.Up = UpState.Native;
            else
            {
                s.UpBlock = Upscaler.BlockReason(g, we);
                if (s.UpBlock.Length == 0 && !g.Writable) s.UpBlock = Loc.T("blk_readonly");
                s.Up = s.UpBlock.Length > 0 ? UpState.Blocked : UpState.Ready;
            }

            var h = Manifests.Read(g, "hdr");
            string otherHdr;
            if (h != null) { s.Hdr = HdrState.Installed; s.HdrName = h.ModName; s.Mod = HdrInstaller.Find(g, _mods) ?? HdrInstaller.GenericFor(g); }
            else if ((otherHdr = HdrInstaller.FindForeign(g)).Length > 0) { s.Hdr = HdrState.Foreign; s.HdrName = otherHdr; s.Mod = HdrInstaller.Find(g, _mods); }
            else
            {
                s.HdrBlock = HdrInstaller.BlockReason(g);
                if (s.HdrBlock.Length == 0 && !g.Writable) s.HdrBlock = Loc.T("blk_readonly");
                var mod = HdrInstaller.Find(g, _mods);
                s.Mod = mod;
                if (s.HdrBlock.Length > 0) s.Hdr = mod == null ? HdrState.NoMod : HdrState.Blocked;
                else if (mod != null)
                {
                    bool canDirect = g.Bits == 32 ? mod.Addon32.Length > 0 : mod.Addon64.Length > 0;
                    s.Hdr = canDirect ? HdrState.Ready : HdrState.Manual;
                }
                else if ((s.Mod = HdrInstaller.GenericFor(g)) != null) s.Hdr = HdrState.Generic;
                else s.Hdr = HdrState.NoMod;
            }
            if (s.Hdr == HdrState.Installed) s.HdrCheck = HdrInstaller.Verify(g);
            if (s.Hdr == HdrState.Ready || s.Hdr == HdrState.Manual || s.Hdr == HdrState.Installed) s.HdrIssue = HdrInstaller.KnownIssue(g, s.Mod);
            try { s.Mods = ModScanner.Detect(g); } catch { }
            s.Info = GameInfo.Cached(g);
            return s;
        }

        async Task RefreshStates(List<GameItem> items)
        {
            var latest = new[] { Upscaler.Lib?.Version ?? "", _latest?.Version ?? "" }.OrderByDescending(Upscaler.ParseVersion).First();
            var results = await Task.Run(() => items.Select(i => { try { return (i, Compute(i.Game, latest)); } catch (Exception ex) { Log.Warn("State " + i.Name + ": " + ex.Message); return (i, (State)null); } }).ToList());
            foreach (var (i, s) in results)
            {
                if (s == null) continue;
                i.Up = s.Up; i.UpVersion = s.UpVersion; i.UpLatest = s.UpLatest; i.UpBlock = s.UpBlock; i.UpForeignFile = s.Foreign; i.Fsr4Driver = s.Fsr4;
                i.WikiPage = s.WikiPage; i.WikiNotes = s.WikiNotes; i.WikiStatus = s.WikiStatus;
                if (s.FrameGen.HasValue) i.FrameGen = s.FrameGen.Value;
                i.Hdr = s.Hdr; i.Mod = s.Mod; i.HdrBlock = s.HdrBlock; i.HdrInstalledName = s.HdrName; i.HdrCheck = s.HdrCheck; i.HdrIssue = s.HdrIssue;
                i.OtherMods = s.Mods;
                if (s.Info != null) { i.NativeHdr = s.Info.Hdr; i.NativeHdrNotes = s.Info.HdrNotes; }
                i.UpdateTexts();
            }
            _upView.Refresh(); _hdrView.Refresh();
            UpdateHero();
        }

        void UpdateHero()
        {
            int inst = _items.Count(i => i.Up == UpState.Installed || i.Up == UpState.Update || i.Up == UpState.Foreign || i.Up == UpState.ForeignUpdate);
            int ready = _items.Count(i => i.Up == UpState.Ready);
            int blocked = _items.Count(i => i.Up == UpState.Blocked);
            int updates = _items.Count(i => i.Up == UpState.Update);
            StatInstalled.Text = inst.ToString(); StatReady.Text = ready.ToString(); StatBlocked.Text = blocked.ToString();
            UpHeroTitle.Text = Loc.F(Hardware.Gpu.Fsr4Level > 0 ? "up_hero_title" : "up_hero_title_31", _items.Count, ready);
            var lib = Upscaler.Lib?.Version; var latest = _latest?.Version;
            UpHeroSub.Text = updates > 0 ? Loc.F("up_hero_updates", updates, latest)
                : lib != null ? Loc.F("up_hero_lib", lib, latest ?? lib) : Loc.T("up_hero_nolib");
            UpdateAllButton.IsEnabled = _items.Any(i => i.Up == UpState.Installed || i.Up == UpState.Update);
            int hdrInst = _items.Count(i => i.Hdr == HdrState.Installed || i.Hdr == HdrState.Foreign);
            int hdrAvail = _items.Count(i => i.Hdr == HdrState.Ready || i.Hdr == HdrState.Manual);
            HdrHeroTitle.Text = Loc.F("hdr_hero_title", hdrAvail, _mods.Count);
            HdrHeroSub.Text = Loc.F("hdr_hero_sub", hdrInst, HdrInstaller.CurrentReShade()?.Version ?? "–");
            UpEmpty.Visibility = _upView.Count == 0 && _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            HdrEmpty.Visibility = _hdrView.Count == 0 && _items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task Rescan()
        {
            BusyOn(Loc.T("st_scanning"));
            try
            {
                var prog = new Progress<string>(t => StatusText.Text = Loc.T("st_scanning") + "  " + t);
                var games = await Task.Run(() => GameScanner.Scan(prog));
                try { Json.Write(GamesCache, games); } catch { }
                Merge(games);
                await RefreshStates(_items.ToList());
                _ = LoadGameInfos();
                StatusText.Text = Loc.F("st_found", games.Count);
            }
            catch (Exception ex) { Toast(Loc.Error(ex), true); }
            finally { BusyOff(); }
        }

        // ================= Filters =================
        bool Matches(GameItem i, string q) => string.IsNullOrWhiteSpace(q) || i.Name.IndexOf(q.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;

        bool UpFilter(object o)
        {
            var i = (GameItem)o;
            if (!Matches(i, UpSearch?.Text)) return false;
            if (UpFReady?.IsChecked == true) return i.Up == UpState.Ready;
            if (UpFInstalled?.IsChecked == true) return i.Up == UpState.Installed || i.Up == UpState.Update || i.Up == UpState.Foreign || i.Up == UpState.ForeignUpdate;
            if (UpFBlocked?.IsChecked == true) return i.Up == UpState.Blocked || i.Up == UpState.Native;
            return S.ShowBlocked || i.Up != UpState.Blocked;
        }

        bool HdrFilter(object o)
        {
            var i = (GameItem)o;
            if (!Matches(i, HdrSearch?.Text)) return false;
            if (HdrFInstalled?.IsChecked == true) return i.Hdr == HdrState.Installed || i.Hdr == HdrState.Foreign;
            if (HdrFMods?.IsChecked == true) return i.Hdr == HdrState.Installed || i.Hdr == HdrState.Foreign || i.Hdr == HdrState.Ready || i.Hdr == HdrState.Manual || i.Hdr == HdrState.Generic || (i.Hdr == HdrState.Blocked && S.ShowBlocked);
            return S.ShowBlocked || i.Hdr != HdrState.Blocked;
        }

        void OnUpFilter(object sender, RoutedEventArgs e) { if (_upView == null) return; _upView.Refresh(); UpdateHero(); }
        void OnHdrFilter(object sender, RoutedEventArgs e) { if (_hdrView == null) return; _hdrView.Refresh(); UpdateHero(); }

        // ================= Busy / toast / dialog =================
        void BusyOn(string text) { _busyCount++; GlobalBusy.Visibility = Visibility.Visible; StatusText.Text = text; }
        void BusyOff()
        {
            _busyCount = Math.Max(0, _busyCount - 1);
            if (_busyCount == 0) GlobalBusy.Visibility = Visibility.Collapsed;
            if (_restartPending && !IsWorking) Dispatcher.BeginInvoke(new Action(() => { if (_restartPending && !IsWorking) { _restartPending = false; RestartForUpdate(); } }));
        }

        void Toast(string text, bool error = false, bool warn = false)
        {
            ToastText.Text = text;
            ToastDot.Background = (Brush)FindResource(error ? "B.Red" : warn ? "B.Yellow" : "B.Green");
            ToastBox.Visibility = Visibility.Visible;
            ToastBox.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            ToastMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            _toastTimer.Stop(); _toastTimer.Interval = TimeSpan.FromSeconds(error ? 14 : 9); _toastTimer.Start();
            StatusText.Text = text.Split('\n')[0];
        }
        void HideToast()
        {
            _toastTimer.Stop();
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
            a.Completed += (s, e) => ToastBox.Visibility = Visibility.Collapsed;
            ToastBox.BeginAnimation(OpacityProperty, a);
            ToastMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, TimeSpan.FromMilliseconds(160)));
        }
        void OnToastClose(object sender, RoutedEventArgs e) => HideToast();

        Task<bool> Ask(string title, string text, string yes, string no = null, bool showLanguage = false)
        {
            DialogTitle.Text = title; DialogText.Text = text;
            DialogYes.Content = yes; DialogNo.Content = no ?? ""; DialogNo.Visibility = no == null ? Visibility.Collapsed : Visibility.Visible;
            DialogLanguage.Visibility = showLanguage ? Visibility.Visible : Visibility.Collapsed;
            if (showLanguage) DialogLanguage.SelectedItem = Loc.I.Current;
            Dialog.Visibility = Visibility.Visible;
            Dialog.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            _dialog = new TaskCompletionSource<bool>();
            return _dialog.Task;
        }
        void CloseDialog(bool result) { Dialog.Visibility = Visibility.Collapsed; var d = _dialog; _dialog = null; d?.TrySetResult(result); }
        void OnDialogYes(object sender, RoutedEventArgs e) => CloseDialog(true);
        void OnDialogNo(object sender, RoutedEventArgs e) => CloseDialog(false);
        void OnDialogLanguage(object sender, SelectionChangedEventArgs e)
        {
            if (DialogLanguage.SelectedItem is LanguageInfo li && li.Code != Loc.I.Code)
            {
                SetLanguage(li.Code);
                DialogTitle.Text = Loc.T("disclaimer_title"); DialogText.Text = Loc.T("disclaimer_text");
                DialogYes.Content = Loc.T("btn_understand"); DialogNo.Content = Loc.T("btn_quit");
            }
        }

        /// <summary>Runs a game action with the card's busy overlay and a result toast.</summary>
        async Task RunOnItem(GameItem item, Func<IProgress<string>, Task> work, string successText)
        {
            if (item.Busy) return;
            item.Busy = true; item.BusyText = Loc.T("st_working");
            BusyOn(Loc.F("st_working_on", item.Name));
            var prog = new Progress<string>(t => { item.BusyText = t; StatusText.Text = item.Name + ": " + t; });
            try
            {
                await Task.Run(() => work(prog));
                if (successText != null) Toast(successText);
            }
            catch (Exception ex)
            {
                Log.Error(item.Name + ": " + ex);
                if (ex is UserException ue && ue.Key == "err_readonly" && !IsAdmin())
                {
                    if (await Ask(Loc.T("admin_title"), Loc.F("admin_text", item.Game.GameDir), Loc.T("btn_restart_admin"), Loc.T("btn_cancel"))) RestartAsAdmin();
                }
                else Toast(Loc.Error(ex), true);
            }
            finally
            {
                item.Busy = false; BusyOff();
                if (successText == null && _busyCount == 0) StatusText.Text = "";
                await RefreshStates(new List<GameItem> { item });
            }
        }

        static bool IsAdmin()
        {
            try { return new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
        void RestartAsAdmin()
        {
            try { Process.Start(new ProcessStartInfo(AppInfo.ExePath) { UseShellExecute = true, Verb = "runas" }); Application.Current.Shutdown(); }
            catch { }
        }

        static GameItem ItemOf(object sender) => (sender as FrameworkElement)?.Tag as GameItem;

        // ================= Upscaling actions =================
        async void OnUpPrimary(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            var g = i.Game;
            switch (i.Up)
            {
                case UpState.Ready:
                    await RunOnItem(i, async p => { await Upscaler.Install(g, i.FrameGen, p); HdrInstaller.Relink(g); },
                        Loc.F(Hardware.Gpu.Fsr4Level > 0 ? "ok_installed_fsr4" : "ok_installed_upscaler", g.Name));
                    break;
                case UpState.Update:
                    await RunOnItem(i, async p => await Upscaler.Update(g, p), Loc.F("ok_updated", g.Name));
                    break;
                case UpState.ForeignUpdate:
                    if (!await Ask(Loc.T("foreign_title"), Loc.F("foreign_text", g.Name, i.UpForeignFile), Loc.T("btn_update"), Loc.T("btn_cancel"))) return;
                    await RunOnItem(i, async p => await Upscaler.UpdateForeign(g, p), Loc.F("ok_updated", g.Name));
                    break;
            }
        }

        async void OnUpRemove(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            if (!await Ask(Loc.T("remove_title"), Loc.F("remove_up_text", i.Name), Loc.T("btn_remove"), Loc.T("btn_cancel"))) return;
            await RunOnItem(i, p => { Upscaler.Remove(i.Game, p); HdrInstaller.Relink(i.Game); return Task.CompletedTask; }, Loc.F("ok_removed", i.Name));
        }

        async void OnFrameGen(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            if (i.Up == UpState.Installed || i.Up == UpState.Update)
            {
                bool on = i.FrameGen;
                await RunOnItem(i, p => { if (GameScanner.IsRunning(i.Game)) throw new UserException("err_running", i.Name); Upscaler.SetFrameGen(i.Game, on); return Task.CompletedTask; },
                    Loc.F(on ? "ok_fg_on" : "ok_fg_off", i.Name));
            }
        }

        async void OnUpdateAll(object sender, RoutedEventArgs e)
        {
            BusyOn(Loc.T("st_updating_all"));
            try
            {
                var prog = new Progress<string>(t => StatusText.Text = t);
                await Task.Run(() => Upscaler.EnsureLatest(prog));
                _latest = await Upscaler.LatestRelease();
                int ok = 0, total = 0; var later = new List<string>();
                foreach (var i in _items.Where(x => x.Up == UpState.Installed || x.Up == UpState.Update).ToList())
                {
                    total++;
                    try { if (await Task.Run(() => Upscaler.Update(i.Game, prog))) ok++; }
                    catch (Exception ex) { later.Add(i.Name); Log.Warn(i.Name + ": " + ex.Message); }
                }
                await RefreshStates(_items.ToList());
                Toast(later.Count == 0 ? Loc.F("ok_update_all", ok, Upscaler.Lib?.Version) : Loc.F("ok_update_all_partial", ok, total, string.Join(", ", later)), false, later.Count > 0);
            }
            catch (Exception ex) { Toast(Loc.Error(ex), true); }
            finally { BusyOff(); }
        }

        // ================= HDR actions =================
        async void OnHdrPrimary(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null || i.Mod == null) return;
            if (i.Hdr == HdrState.Generic && !await Ask(Loc.T("generic_title"), Loc.F("generic_text", i.Name, i.Mod.Generic), Loc.T("btn_try_hdr"), Loc.T("btn_cancel"))) return;
            if (!_display.HdrOn && !await Ask(Loc.T("hdr_off_title"), Loc.T("hdr_off_text"), Loc.T("btn_install_anyway"), Loc.T("btn_cancel"))) return;
            if (!await AskKnownIssue(i)) return;
            await InstallHdr(i, null);
        }

        /// <summary>Says honestly before installing when the mod is known not to work on this PC.</summary>
        async Task<bool> AskKnownIssue(GameItem i)
        {
            var issue = HdrInstaller.KnownIssue(i.Game, i.Mod);
            return issue.Length == 0 || await Ask(Loc.T("hdr_issue_title"), issue, Loc.T("btn_install_anyway"), Loc.T("btn_cancel"));
        }

        async Task InstallHdr(GameItem i, string file)
        {
            var mod = i.Mod;
            await RunOnItem(i, async p => await HdrInstaller.Install(i.Game, mod, file, p), null);
            var m = Manifests.Read(i.Game, "hdr");
            if (m != null)
            {
                var tip = Loc.F("ok_hdr_installed", i.Name);
                if (m.Renamed.Count > 0) tip += "\n\n" + Loc.F("ok_hdr_fix", string.Join(", ", GameFixes.For(i.Game)));
                if (!string.IsNullOrEmpty(mod?.Note)) tip += "\n\n" + Loc.F("ok_hdr_note", mod.Note);
                tip += "\n\n" + Loc.T("ok_hdr_check_later");
                await Ask(Loc.T("hdr_done_title"), tip, Loc.T("btn_ok"));
            }
        }

        // After playing: when the user comes back to Lumis, check the last game start of every game with an HDR mod
        DateTime _lastHdrCheck;
        async void OnWindowActivated(object sender, EventArgs e)
        {
            if (!_ready || (DateTime.Now - _lastHdrCheck).TotalSeconds < 5) return;
            _lastHdrCheck = DateTime.Now;
            var items = _items.Where(x => x.Hdr == HdrState.Installed).ToList();
            if (items.Count == 0) return;
            var results = await Task.Run(() => items.Select(x => { try { return (x, HdrInstaller.Verify(x.Game)); } catch { return (x, x.HdrCheck); } }).ToList());
            foreach (var (x, c) in results)
            {
                if (c == x.HdrCheck) continue;
                x.HdrCheck = c; x.UpdateTexts();
                if (c == HdrInstaller.Check.Active) Toast(Loc.F("ok_hdr_verified", x.Name));
                else if (c == HdrInstaller.Check.NoSignal || c == HdrInstaller.Check.NotLoaded) Toast(x.Name + ": " + Loc.T(c == HdrInstaller.Check.NoSignal ? "hdr_check_nosignal" : "hdr_check_notloaded"), false, true);
            }
        }

        async void OnHdrRemove(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            if (!await Ask(Loc.T("remove_title"), Loc.F("remove_hdr_text", i.Name), Loc.T("btn_remove"), Loc.T("btn_cancel"))) return;
            await RunOnItem(i, p => { HdrInstaller.Remove(i.Game, p); return Task.CompletedTask; }, Loc.F("ok_removed_hdr", i.Name));
        }

        async void OnHdrPick(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            if (i.Mod != null && i.ModPage.Length > 0)
            {
                if (await Ask(Loc.T("manual_title"), Loc.F("manual_text", i.Name, i.Mod.Name), Loc.T("btn_open_mod_page"), Loc.T("btn_have_file")))
                { FileUtil.OpenUrl(i.ModPage); return; }
            }
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("pick_addon_title"), Filter = Loc.T("pick_addon_filter") + "|*.addon64;*.addon32;*.zip;*.7z;*.rar", CheckFileExists = true };
            dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads";
            if (dlg.ShowDialog(this) != true) return;
            if (i.Mod == null) i.Mod = new HdrMod { Name = Path.GetFileNameWithoutExtension(dlg.FileName), Maintainer = "" };
            if (!await AskKnownIssue(i)) return;
            await InstallHdr(i, dlg.FileName);
        }

        void OnModPage(object sender, RoutedEventArgs e) { var i = ItemOf(sender); if (i != null) FileUtil.OpenUrl(i.ModPage); }
        void OnOpenRenoList(object sender, RoutedEventArgs e) => FileUtil.OpenUrl(HdrInstaller.ModsPage);
        void OnDisplaySettings(object sender, RoutedEventArgs e) => FileUtil.OpenUrl("ms-settings:display");

        // ================= Common card actions =================
        void OnPlay(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null) return;
            try { GameScanner.Launch(i.Game); Toast(Loc.F("st_starting", i.Name)); } catch (Exception ex) { Toast(Loc.Error(ex), true); }
        }
        void OnFolder(object sender, RoutedEventArgs e) { var i = ItemOf(sender); if (i != null) FileUtil.OpenFolder(i.Game.GameDir); }
        void OnWiki(object sender, RoutedEventArgs e)
        {
            var i = ItemOf(sender); if (i == null || i.WikiPage.Length == 0) return;
            FileUtil.OpenUrl(i.WikiPage.StartsWith("http") ? i.WikiPage : Upscaler.WikiBase + i.WikiPage);
        }
        void OnOpenOptiPage(object sender, RoutedEventArgs e) => FileUtil.OpenUrl("https://github.com/optiscaler/OptiScaler");

        async void OnRescan(object sender, RoutedEventArgs e)
        {
            BusyOn(Loc.T("st_loading_lists"));
            try
            {
                _wiki = await Upscaler.WikiList(); _mods = await HdrInstaller.Mods(true); _latest = await Upscaler.LatestRelease(true);
            }
            catch { }
            finally { BusyOff(); }
            await Rescan();
        }

        async void OnAddGame(object sender, RoutedEventArgs e)
        {
            // Shortcuts are allowed (desktop, a games folder, Steam/Epic/Store links) - Lumis finds the game behind them itself
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("add_game_title"), Filter = Loc.T("add_game_filter") + "|*.exe;*.lnk;*.url", CheckFileExists = true, DereferenceLinks = false };
            if (dlg.ShowDialog(this) != true) return;
            await AddGameFrom(dlg.FileName, (sender as FrameworkElement)?.Tag as string == "hdr");
        }

        async Task AddGameFrom(string path, bool hdrPage)
        {
            string exe;
            try
            {
                exe = await Task.Run(() => GameScanner.ResolveGameFile(path));
                GameScanner.AddManual(exe);
            }
            catch (Exception ex) { Toast(Loc.Error(ex), true); return; }
            await Rescan();
            ShowAddedGame(exe, hdrPage);
        }

        // Drag a game's exe, shortcut or folder onto the window to add it
        void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        async void OnDrop(object sender, DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files) || files.Length == 0) return;
            bool hdrPage = PageHdr.Visibility == Visibility.Visible;
            foreach (var f in files.Take(10)) await AddGameFrom(f, hdrPage);
        }

        /// <summary>Makes a game the user just added visible on the page they added it from.</summary>
        void ShowAddedGame(string exe, bool hdrPage)
        {
            var item = _items.FirstOrDefault(i => string.Equals(i.Game.ExePath, exe, StringComparison.OrdinalIgnoreCase))
                    ?? _items.FirstOrDefault(i => string.Equals(i.Game.GameDir.TrimEnd('\\'), Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase));
            if (item == null) return;
            var search = hdrPage ? HdrSearch : UpSearch;
            if (!(hdrPage ? HdrFilter(item) : UpFilter(item)))
            {
                if (!Matches(item, search.Text)) search.Text = "";
                if (hdrPage) HdrFAll.IsChecked = true; else UpFAll.IsChecked = true;
                (hdrPage ? _hdrView : _upView).Refresh(); UpdateHero();
            }
            if (!(hdrPage ? HdrFilter(item) : UpFilter(item))) { Toast(Loc.F("game_added_blocked", item.Name)); return; }
            Toast(Loc.F("ok_game_added", item.Name));
            var list = hdrPage ? HdrList : UpList;
            Dispatcher.BeginInvoke(new Action(() => (list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement)?.BringIntoView()), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ================= Navigation & window =================
        void OnNav(object sender, RoutedEventArgs e)
        {
            if (PageUpscale == null) return;
            var tag = (sender as FrameworkElement)?.Tag as string;
            PageUpscale.Visibility = tag == "upscale" ? Visibility.Visible : Visibility.Collapsed;
            PageHdr.Visibility = tag == "hdr" ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
            PageAbout.Visibility = tag == "about" ? Visibility.Visible : Visibility.Collapsed;
            var page = tag == "upscale" ? (FrameworkElement)PageUpscale : tag == "hdr" ? PageHdr : tag == "settings" ? (FrameworkElement)PageSettings : PageAbout;
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        }
        void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        void OnClose(object sender, RoutedEventArgs e) => Close();

        // ================= Settings =================
        void OnLanguage(object sender, SelectionChangedEventArgs e)
        {
            if (LanguageBox.SelectedItem is LanguageInfo li && li.Code != Loc.I.Code) SetLanguage(li.Code);
        }

        void SetLanguage(string code)
        {
            Loc.I.SetLanguage(code);
            S.Language = code; S.Save();
        }

        void OnLanguageChanged()
        {
            ApplyFlowDirection();
            if (LanguageBox.SelectedItem != Loc.I.Current) LanguageBox.SelectedItem = Loc.I.Current;
            AboutVersion.Text = Loc.F("about_version", AppInfo.Version);
            BuildCredits();
            ShowHardware();
            foreach (var i in _items) i.UpdateTexts();
            _ = RefreshStates(_items.ToList());
        }

        // Set on the content, not on the Window: a mirrored window frame (WS_EX_LAYOUTRTL) draws text backwards with WindowChrome
        void ApplyFlowDirection() => Root.FlowDirection = Loc.I.Current.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        void OnSettingToggle(object sender, RoutedEventArgs e)
        {
            S.FrameGenDefault = SetFg.IsChecked == true; S.ForceInt8 = SetInt8.IsChecked == true;
            S.ShowBlocked = SetBlocked.IsChecked == true; S.CheckUpdatesOnStart = SetUpdates.IsChecked == true;
            bool coversBefore = S.OnlineCovers; S.OnlineCovers = SetCovers.IsChecked == true;
            bool infoBefore = S.OnlineInfo; S.OnlineInfo = SetInfo.IsChecked == true;
            if (S.OnlineInfo && !infoBefore) _ = LoadGameInfos();
            S.Save();
            _upView.Refresh(); _hdrView.Refresh(); UpdateHero();
            if (S.OnlineCovers && !coversBefore) _ = LoadCovers(_items.Where(i => !i.HasCover).ToList());
        }

        void OnOpenData(object sender, RoutedEventArgs e) => FileUtil.OpenFolder(AppPaths.Root);
        void OnOpenLog(object sender, RoutedEventArgs e) { try { Process.Start(new ProcessStartInfo(Log.File) { UseShellExecute = true }); } catch { FileUtil.OpenFolder(AppPaths.Logs); } }

        async void OnCheckNow(object sender, RoutedEventArgs e)
        {
            BusyOn(Loc.T("st_checking"));
            try
            {
                _latest = await Upscaler.LatestRelease(true);
                await HdrInstaller.EnsureReShade(new Progress<string>(t => StatusText.Text = t), true);
                await RefreshStates(_items.ToList());
                AppRelease rel = AppUpdate.Enabled && AppUpdate.StagedVersion == null ? await AppUpdate.Check() : null;
                if (rel != null) { BusyOff(); if (await AutoUpdate(rel, true)) return; BusyOn(Loc.T("st_checking")); }
                Toast(Loc.F("ok_checked", _latest?.Version ?? "?", HdrInstaller.CurrentReShade()?.Version ?? "?") + (AppUpdate.Enabled && rel == null ? " · " + Loc.F("ok_app_current", AppInfo.Version) : ""));
            }
            catch (Exception ex) { Toast(Loc.Error(ex), true); }
            finally { BusyOff(); }
        }

        // ================= Game info (native HDR) =================
        bool _infoRunning;
        async Task LoadGameInfos()
        {
            if (!S.OnlineInfo || _infoRunning) return;
            _infoRunning = true;
            try
            {
                foreach (var i in _items.ToList())
                {
                    var info = await GameInfo.Get(i.Game);
                    if (info == null) continue;
                    if (info.Hdr != i.NativeHdr || info.HdrNotes != i.NativeHdrNotes) { i.NativeHdr = info.Hdr; i.NativeHdrNotes = info.HdrNotes; i.UpdateTexts(); }
                }
            }
            finally { _infoRunning = false; }
        }

        // ================= App update (automatic, like Discord / Claude) =================
        readonly DispatcherTimer _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(3) };
        bool _restartPending;

        /// <summary>Downloads and swaps in an update. restartNow: restart at once (start of the app or a required fix).
        /// Returns true when the app is closing.</summary>
        async Task<bool> AutoUpdate(AppRelease rel, bool restartNow)
        {
            BusyOn(Loc.F("st_downloading", "Lumis " + rel.Version, 0));
            try
            {
                await AppUpdate.Stage(rel, new Progress<string>(t => StatusText.Text = t));
            }
            catch (Exception ex)
            {
                Log.Error("App update: " + ex);
                BusyOff();
                if (!rel.Required) { Toast(Loc.Error(ex), true); return false; }
                // A required fix could not be installed: explain, offer the download page, close
                bool page = await Ask(Loc.T("update_title"), Loc.Error(ex) + "\n\n" + Loc.T("update_required"), Loc.T("btn_website"), Loc.T("btn_quit"));
                if (page) FileUtil.OpenUrl(rel.PageUrl.Length > 0 ? rel.PageUrl : AppUpdate.ReleasesPage);
                Close();
                return true;
            }
            BusyOff();
            if (restartNow || rel.Required) return RestartForUpdate();
            ShowUpdateReady();
            return false;
        }

        /// <summary>Checks every few hours while Lumis stays open; installs quietly, the new version starts with the next launch.</summary>
        async Task BackgroundUpdate()
        {
            if (AppUpdate.StagedVersion != null) return;
            AppRelease rel;
            try { rel = await AppUpdate.Check(); } catch (Exception ex) { Log.Warn("App update check: " + ex.Message); return; }
            if (rel != null) await AutoUpdate(rel, false);
        }

        void ShowUpdateReady()
        {
            _updateTimer.Stop();
            RestartUpdateButton.ToolTip = Loc.F("update_ready", AppUpdate.StagedVersion);
            RestartUpdateButton.Visibility = Visibility.Visible;
            Toast(Loc.F("update_ready", AppUpdate.StagedVersion));
        }

        bool IsWorking => _busyCount > 0 || _items.Any(i => i.Busy);

        /// <summary>Restarts into the new version, or as soon as running work is finished.</summary>
        bool RestartForUpdate()
        {
            if (IsWorking) { _restartPending = true; Toast(Loc.T("update_wait")); ShowUpdateReady(); return false; }
            AppUpdate.Restart();
            Application.Current.Shutdown();
            return true;
        }

        void OnRestartUpdate(object sender, RoutedEventArgs e) => RestartForUpdate();
        // ================= About =================
        class Credit { public string Name { get; set; } public string Role { get; set; } public string License { get; set; } public string Url { get; set; } public string LinkText { get; set; } }

        void BuildCredits()
        {
            string open = Loc.T("btn_website");
            CreditsList.ItemsSource = new List<Credit>
            {
                new Credit { Name = "OptiScaler", Role = Loc.T("cr_optiscaler"), License = "GPL-3.0", Url = "https://github.com/optiscaler/OptiScaler", LinkText = open },
                new Credit { Name = "AMD FidelityFX SDK (FSR)", Role = Loc.T("cr_fidelityfx"), License = "MIT / AMD", Url = "https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK", LinkText = open },
                new Credit { Name = "RenoDX", Role = Loc.T("cr_renodx"), License = "MIT", Url = "https://github.com/clshortfuse/renodx", LinkText = open },
                new Credit { Name = Loc.T("cr_mod_authors_name"), Role = Loc.T("cr_mod_authors"), License = "MIT", Url = HdrInstaller.ModsPage, LinkText = open },
                new Credit { Name = "ReShade", Role = Loc.T("cr_reshade"), License = "BSD-3-Clause", Url = "https://reshade.me", LinkText = open },
                new Credit { Name = "fakenvapi", Role = Loc.T("cr_fakenvapi"), License = "MIT", Url = "https://github.com/FakeMichau/fakenvapi", LinkText = open },
                new Credit { Name = "PCGamingWiki", Role = Loc.T("cr_pcgw"), License = "CC BY-NC-SA 3.0", Url = GameInfo.Site, LinkText = open },
                new Credit { Name = "7-Zip", Role = Loc.T("cr_7zip"), License = "LGPL-2.1", Url = "https://www.7-zip.org", LinkText = open },
            };
        }
        void OnCreditLink(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is string u) FileUtil.OpenUrl(u); }
    }
}



