using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lumis.Core;
using Microsoft.Win32;

namespace Lumis.UI
{
    /// <summary>Finds cover art: Steam's local library cache, the Steam CDN, Xbox package logos, or the program icon.</summary>
    public static class Covers
    {
        static string _steamDir;
        static string SteamDir => _steamDir ?? (_steamDir = ((Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string) ?? "").Replace('/', '\\'));

        public static async Task Load(GameItem item, bool online)
        {
            var g = item.Game;
            try
            {
                var icon = await Task.Run(() => ExeIcon(g.ExePath)).ConfigureAwait(true);
                if (icon != null) item.Icon = icon;
                string file = await Task.Run(() => FindLocal(g)).ConfigureAwait(true);
                if (file == null && online) file = await FindOnline(g).ConfigureAwait(true);
                if (file != null)
                {
                    var img = await Task.Run(() => GameItem.LoadImage(file)).ConfigureAwait(true);
                    if (img != null) item.Cover = img;
                }
            }
            catch (Exception ex) { Log.Warn("Cover " + g.Name + ": " + ex.Message); }
        }

        static string Cached(string key) { var f = Path.Combine(AppPaths.Covers, key + ".jpg"); return File.Exists(f) && new FileInfo(f).Length > 1000 ? f : null; }

        static string FindLocal(Game g)
        {
            var c = Cached(g.Id);
            if (c != null) return c;
            if (g.SteamAppId.Length > 0 && SteamDir.Length > 0)
            {
                var lc = Path.Combine(SteamDir, "appcache", "librarycache");
                var old = Path.Combine(lc, g.SteamAppId + "_header.jpg");
                if (File.Exists(old)) return old;
                var dir = Path.Combine(lc, g.SteamAppId);
                if (Directory.Exists(dir))
                {
                    var f = Directory.GetFiles(dir, "header.jpg", SearchOption.AllDirectories).FirstOrDefault()
                         ?? Directory.GetFiles(dir, "library_header*.jpg", SearchOption.AllDirectories).FirstOrDefault();
                    if (f != null) return f;
                }
            }
            if (g.LogoPath.Length > 0 && File.Exists(g.LogoPath)) return g.LogoPath;
            return null;
        }

        static async Task<string> FindOnline(Game g)
        {
            var target = Path.Combine(AppPaths.Covers, g.Id + ".jpg");
            var miss = target + ".none";
            if (File.Exists(miss) && (DateTime.Now - File.GetLastWriteTime(miss)).TotalDays < 14) return null;
            var appId = g.SteamAppId;
            try
            {
                if (appId.Length == 0)
                {
                    // Find the game on the Steam store by name (only the game name is sent)
                    var json = await Net.GetText("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(Regex.Replace(g.Name, @"[\u2122\u00AE]", ""))).ConfigureAwait(false);
                    var key = GameScanner.NameKey(g.Name);
                    var hit = Json.Arr(Json.ParseAny(json), "items").FirstOrDefault(i => GameScanner.NameKey(Json.Str(i, "name")) == key)
                           ?? Json.Arr(Json.ParseAny(json), "items").FirstOrDefault(i => { var k = GameScanner.NameKey(Json.Str(i, "name")); return k.Length > 5 && key.Length > 5 && (k.StartsWith(key) || key.StartsWith(k)); });
                    if (hit != null) appId = Json.Str(hit, "id");
                }
                if (appId.Length > 0)
                {
                    foreach (var url in new[] { $"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{appId}/header.jpg", $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg" })
                    {
                        try { await Net.Download(url, target).ConfigureAwait(false); if (new FileInfo(target).Length > 1000) return target; } catch { }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Online cover " + g.Name + ": " + ex.Message); }
            try { File.WriteAllText(miss, ""); } catch { }
            return null;
        }

        static ImageSource ExeIcon(string exe)
        {
            try
            {
                if (!File.Exists(exe)) return null;
                using (var ic = Icon.ExtractAssociatedIcon(exe))
                {
                    if (ic == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch { return null; }
        }
    }
}
