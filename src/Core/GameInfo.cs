using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Lumis.Core
{
    /// <summary>What PCGamingWiki knows about a game. Hdr: true, false, limited, hackable, unknown or "" (not found).</summary>
    public class GameInfoData
    {
        public string Page { get; set; } = "";
        public string Hdr { get; set; } = "";
        public string HdrNotes { get; set; } = "";
        public string Fetched { get; set; } = "";
        public int V { get; set; }   // lookup version; "not found" results of older versions are looked up again
        public string Url => Page.Length == 0 ? "" : "https://www.pcgamingwiki.com/wiki/" + Uri.EscapeDataString(Page.Replace(' ', '_')).Replace("%2F", "/").Replace("%3A", ":");
    }

    /// <summary>
    /// Looks up whether a game has native HDR on PCGamingWiki (read-only MediaWiki API, cached for 30 days).
    /// Only the game name (and for non-Steam games a Steam store search by name) is sent.
    /// </summary>
    public static class GameInfo
    {
        const string Api = "https://www.pcgamingwiki.com/w/api.php";
        public const string Site = "https://www.pcgamingwiki.com";
        static string Dir { get { var d = Path.Combine(AppPaths.Cache, "gameinfo"); Directory.CreateDirectory(d); return d; } }
        static string FileFor(Game g) => Path.Combine(Dir, g.Id + ".json");
        const int LookupVersion = 2;

        public static GameInfoData Cached(Game g) => Json.Read<GameInfoData>(FileFor(g));

        public static async Task<GameInfoData> Get(Game g)
        {
            var c = Cached(g);
            if (c != null && (c.Page.Length > 0 || c.V >= LookupVersion) && DateTime.TryParse(c.Fetched, out var t) && (DateTime.Now - t).TotalDays < (c.Page.Length > 0 ? 30 : 7)) return c;
            try
            {
                var info = await Lookup(g).ConfigureAwait(false);
                info.Fetched = DateTime.Now.ToString("s"); info.V = LookupVersion;
                Json.Write(FileFor(g), info);
                return info;
            }
            catch (Exception ex) { Log.Warn("PCGamingWiki " + g.Name + ": " + ex.Message); return c; }
        }

        static async Task<GameInfoData> Lookup(Game g)
        {
            var name = Regex.Replace(g.Name, @"[\u2122\u00AE\u00A9]", "").Trim();
            var appId = g.SteamAppId;
            if (string.IsNullOrEmpty(appId)) appId = await SteamAppId(name).ConfigureAwait(false);

            // Candidate pages: the name, the name without a subtitle ("GTA IV: The Complete Edition" -> "GTA IV"), and the wiki's own search for both
            var shortName = Regex.Split(name, @"\s*(?::|\s-\s|\s\u2013\s)\s*")[0].Trim();
            var titles = new List<string> { name, shortName };
            foreach (var term in new[] { name, shortName }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var sj = await Net.GetText($"{Api}?action=query&format=json&list=search&srlimit=20&srprop=&srsearch={Uri.EscapeDataString(term)}").ConfigureAwait(false);
                if (Json.ParseAny(sj) is Dictionary<string, object> sr && sr.TryGetValue("query", out var q) && q is Dictionary<string, object> qd)
                {
                    var found = Json.Arr(qd, "search").Select(x => Json.Str(x, "title")).Where(x => x.Length > 0).ToList();
                    // Top 5 by relevance, plus further hits whose name is the game name with a prefix ("EA Sports PGA Tour")
                    var key = GameScanner.NameKey(term);
                    titles.AddRange(found.Take(5).Concat(found.Skip(5).Where(x => key.Length >= 6 && GameScanner.NameKey(x).EndsWith(key, StringComparison.Ordinal))));
                }
            }
            titles = titles.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToList();
            var pj = await Net.GetText($"{Api}?action=query&format=json&redirects=1&prop=revisions&rvprop=content&rvslots=main&titles={Uri.EscapeDataString(string.Join("|", titles))}").ConfigureAwait(false);
            var pages = new List<(string title, string text)>();
            if (Json.ParseAny(pj) is Dictionary<string, object> pr && pr.TryGetValue("query", out var pq) && pq is Dictionary<string, object> pqd
                && pqd.TryGetValue("pages", out var po) && po is Dictionary<string, object> pd)
                foreach (var kv in pd)
                    if (kv.Value is Dictionary<string, object> page)
                    {
                        var revs = Json.Arr(page, "revisions").FirstOrDefault() as Dictionary<string, object>;
                        string text = "";
                        if (revs != null && revs.TryGetValue("slots", out var so) && so is Dictionary<string, object> slots && slots.TryGetValue("main", out var mo) && mo is Dictionary<string, object> main)
                            text = main.TryGetValue("*", out var tx) ? tx as string ?? "" : "";
                        if (text.Length > 0) pages.Add((Json.Str(page, "title"), text));
                    }

            // Best page: the same Steam app id (main or side ids); otherwise the same name (edition words ignored)
            (string title, string text) best = default;
            if (!string.IsNullOrEmpty(appId))
                best = pages.FirstOrDefault(p => (Field(p.text, "steam appid") + "," + Field(p.text, "steam appid side")).Split(',', ' ').Select(s => s.Trim()).Contains(appId));
            if (best.title == null)
            {
                var keys = new[] { GameScanner.NameKey(name), GameScanner.NameKey(shortName) };
                best = pages.FirstOrDefault(p => GameScanner.NameKey(p.title) == keys[0]);
                if (best.title == null) best = pages.FirstOrDefault(p => GameScanner.NameKey(p.title) == keys[1]);
                // Publisher prefix on the wiki ("EA Sports PGA Tour" for "PGA Tour"): the page with the shortest prefix, if it is clear
                if (best.title == null && keys[0].Length >= 6)
                {
                    var tail = pages.Select(p => (p, extra: GameScanner.NameKey(p.title).Length - keys[0].Length))
                                    .Where(x => x.extra > 0 && x.extra <= 16 && GameScanner.NameKey(x.p.title).EndsWith(keys[0], StringComparison.Ordinal))
                                    .OrderBy(x => x.extra).ToList();
                    if (tail.Count == 1 || tail.Count > 1 && tail[0].extra < tail[1].extra) best = tail[0].p;
                }
            }
            if (best.title == null) return new GameInfoData();
            var hdr = Field(best.text, "hdr").ToLowerInvariant();
            if (!Regex.IsMatch(hdr, "^(true|false|limited|hackable|unknown|n/a)$")) hdr = "unknown";
            return new GameInfoData { Page = best.title, Hdr = hdr, HdrNotes = CleanWiki(Field(best.text, "hdr notes")) };
        }

        static async Task<string> SteamAppId(string name)
        {
            try
            {
                var json = await Net.GetText("https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(name)).ConfigureAwait(false);
                var key = GameScanner.NameKey(name);
                var hit = Json.Arr(Json.ParseAny(json), "items").FirstOrDefault(i => GameScanner.NameKey(Json.Str(i, "name")) == key);
                return hit == null ? "" : Json.Str(hit, "id");
            }
            catch { return ""; }
        }

        static string Field(string wikitext, string name)
        {
            var m = Regex.Match(wikitext, @"(?im)^\|\s*" + Regex.Escape(name) + @"\s*=[ \t]*(.*)$");
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        static string CleanWiki(string s)
        {
            s = Regex.Replace(s, @"<ref[^>]*/>|<ref[^>]*>.*?</ref>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]+>", "");
            for (int i = 0; i < 3; i++) s = Regex.Replace(s, @"\{\{[^{}]*\}\}", m => { var parts = m.Value.Trim('{', '}').Split('|'); return parts.Length > 1 && parts[0].Trim().ToLowerInvariant() == "term" ? parts[1] : ""; });
            s = Regex.Replace(s, @"\[\[(?:[^\]|]*\|)?([^\]]*)\]\]", "$1");
            s = Regex.Replace(s, @"\[https?://\S+\s+([^\]]*)\]", "$1");
            s = s.Replace("'''", "").Replace("''", "");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
    }
}
