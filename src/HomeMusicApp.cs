using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HomeMusicApp
{
    static class NativeMethods
    {
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    public class AppConfig
    {
        public string ServerDir = "";
        public string HubUrl = "http://localhost:8080/";
        public string DockerExe = "";
        public string DockerDesktopExe = "";
        public string DiscordClientId = "";
        public string FallbackCoverUrl = "https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png";

        public static AppConfig Load(string appDir)
        {
            AppConfig cfg = new AppConfig();
            try
            {
                string jsonPath = Path.Combine(appDir, "homemusic.json");
                if (File.Exists(jsonPath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> d = ser.DeserializeObject(File.ReadAllText(jsonPath, Encoding.UTF8)) as Dictionary<string, object>;
                    if (d != null)
                    {
                        if (d.ContainsKey("serverDir") && d["serverDir"] is string) cfg.ServerDir = ((string)d["serverDir"]).Trim();
                        if (d.ContainsKey("hubUrl") && d["hubUrl"] is string && !string.IsNullOrWhiteSpace((string)d["hubUrl"]))
                        {
                            cfg.HubUrl = ((string)d["hubUrl"]).Trim();
                            if (!cfg.HubUrl.EndsWith("/")) cfg.HubUrl += "/";
                        }
                        if (d.ContainsKey("dockerExe") && d["dockerExe"] is string) cfg.DockerExe = ((string)d["dockerExe"]).Trim();
                        if (d.ContainsKey("dockerDesktopExe") && d["dockerDesktopExe"] is string) cfg.DockerDesktopExe = ((string)d["dockerDesktopExe"]).Trim();
                        if (d.ContainsKey("discordClientId") && d["discordClientId"] is string) cfg.DiscordClientId = ((string)d["discordClientId"]).Trim();
                        if (d.ContainsKey("fallbackCoverUrl") && d["fallbackCoverUrl"] is string && !string.IsNullOrWhiteSpace((string)d["fallbackCoverUrl"]))
                        {
                            cfg.FallbackCoverUrl = ((string)d["fallbackCoverUrl"]).Trim();
                        }
                    }
                }

                if (string.IsNullOrEmpty(cfg.DiscordClientId))
                {
                    string txtPath = Path.Combine(appDir, "discord_client_id.txt");
                    if (File.Exists(txtPath))
                    {
                        cfg.DiscordClientId = File.ReadAllText(txtPath, Encoding.UTF8).Trim();
                    }
                }
            }
            catch
            {
            }

            if (string.IsNullOrEmpty(cfg.ServerDir))
            {
                string parent = Directory.GetParent(appDir.TrimEnd('\\')) != null
                    ? Directory.GetParent(appDir.TrimEnd('\\')).FullName
                    : "";
                string[] candidates = new string[]
                {
                    parent,
                    @"D:\HomeMusic",
                    @"C:\HomeMusic"
                };
                foreach (string c in candidates)
                {
                    if (!string.IsNullOrEmpty(c) && File.Exists(Path.Combine(c, "docker-compose.yml")))
                    {
                        cfg.ServerDir = c;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(cfg.DockerExe))
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string[] dockerCandidates = new string[]
                {
                    Path.Combine(pf, @"Docker\Docker\resources\bin\docker.exe"),
                    @"D:\Docker\Docker\resources\bin\docker.exe"
                };
                foreach (string dc in dockerCandidates)
                {
                    if (File.Exists(dc))
                    {
                        cfg.DockerExe = dc;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(cfg.DockerExe)) cfg.DockerExe = "docker";
            }

            if (string.IsNullOrEmpty(cfg.DockerDesktopExe))
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string[] ddCandidates = new string[]
                {
                    Path.Combine(pf, @"Docker\Docker\Docker Desktop.exe"),
                    @"D:\Docker\Docker\Docker Desktop.exe"
                };
                foreach (string dd in ddCandidates)
                {
                    if (File.Exists(dd))
                    {
                        cfg.DockerDesktopExe = dd;
                        break;
                    }
                }
            }

            return cfg;
        }
    }

    public class PlaybackSnapshot
    {
        public bool HasTrack;
        public bool Playing;
        public string TrackRef;
        public string Title;
        public string Artist;
        public string Album;
        public string CoverUrl;
        public double Position;
        public double Duration;
        public double Volume = 1.0;
        public long CapturedAtMs;
    }

    public sealed class DiscordPresenceClient : IDisposable
    {
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly string _clientId;
        private readonly string _fallbackCoverUrl;
        private readonly string _logPath;
        private readonly string _coverCachePath;
        private readonly int _pid;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly object _stateLock = new object();
        private readonly object _pipeLock = new object();
        private readonly object _coverFileLock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly ConcurrentDictionary<string, string> _coverCache = new ConcurrentDictionary<string, string>();
        private readonly ConcurrentDictionary<string, byte> _coverInflight = new ConcurrentDictionary<string, byte>();
        private readonly Thread _worker;

        public event Action<string, string> CoverResolved;

        private volatile bool _disposed;
        private PlaybackSnapshot _desired;
        private NamedPipeClientStream _pipe;
        private DateTime _lastConnectAttemptUtc = DateTime.MinValue;

        private string _waitCoverKey = "";
        private DateTime _waitCoverUntilUtc = DateTime.MinValue;

        private bool _lastSentActive;
        private string _lastSentTitle = "";
        private string _lastSentArtist = "";
        private string _lastSentAlbum = "";
        private string _lastSentCover = "";
        private long _lastSentStartSec;
        private long _lastSentEndSec;

        public DiscordPresenceClient(AppConfig cfg, string logDir)
        {
            _pid = Process.GetCurrentProcess().Id;
            _clientId = (cfg.DiscordClientId ?? "").Trim();
            _fallbackCoverUrl = cfg.FallbackCoverUrl;
            _logPath = Path.Combine(logDir, "rpc.log");
            _coverCachePath = Path.Combine(logDir, "covers.tsv");
            LoadDiskCoverCache();

            if (!string.IsNullOrEmpty(_clientId))
            {
                _worker = new Thread(WorkerLoop);
                _worker.IsBackground = true;
                _worker.Name = "DiscordRpcWorker";
                _worker.Start();
            }
        }

        private void LoadDiskCoverCache()
        {
            try
            {
                if (!File.Exists(_coverCachePath)) return;
                foreach (string line in File.ReadAllLines(_coverCachePath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    int tab = line.IndexOf('\t');
                    if (tab <= 0 || tab >= line.Length - 1) continue;
                    string k = line.Substring(0, tab);
                    string v = line.Substring(tab + 1).Trim();
                    if (IsPublicHttpUrl(v)) _coverCache[k] = v;
                }
            }
            catch
            {
            }
        }

        private void SaveDiskCoverCache(string key, string url)
        {
            if (string.IsNullOrEmpty(key) || !IsPublicHttpUrl(url)) return;
            lock (_coverFileLock)
            {
                try
                {
                    File.AppendAllText(_coverCachePath, key + "\t" + url + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                }
            }
        }

        private void Log(string msg)
        {
            try
            {
                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 131072)
                {
                    File.WriteAllText(_logPath, "");
                }
                File.AppendAllText(_logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + msg + Environment.NewLine);
            }
            catch
            {
            }
        }

        public void UpdatePlayback(PlaybackSnapshot snapshot)
        {
            if (_disposed || snapshot == null) return;
            lock (_stateLock)
            {
                _desired = snapshot;
            }

            if (snapshot.HasTrack && !IsPublicHttpUrl(snapshot.CoverUrl))
            {
                EnsureCoverLookup(snapshot.TrackRef, snapshot.Artist, snapshot.Title, snapshot.Album);
            }

            if (!string.IsNullOrEmpty(_clientId))
            {
                _signal.Set();
            }
        }

        public string PeekResolvedCover(PlaybackSnapshot snapshot)
        {
            if (snapshot == null) return null;
            if (IsPublicHttpUrl(snapshot.CoverUrl)) return snapshot.CoverUrl;
            string key = GetCoverCacheKey(snapshot.TrackRef, snapshot.Artist, snapshot.Title, snapshot.Album);
            string cached;
            if (!string.IsNullOrEmpty(key) && _coverCache.TryGetValue(key, out cached) && IsPublicHttpUrl(cached))
            {
                return cached;
            }
            return null;
        }

        private static bool IsPublicHttpUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return false;
            if (u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
            if (u.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        public static string GetCoverCacheKey(string trackRef, string artist, string title, string album)
        {
            string r = (trackRef ?? "").Trim().ToLowerInvariant();
            if (r.StartsWith("dz:", StringComparison.Ordinal) && r.Length > 3)
            {
                return "ref:" + r;
            }
            string a = (artist ?? "").Trim();
            string t = (title ?? "").Trim();
            string al = (album ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return "";
            if (string.Equals(al, "HomeMusic", StringComparison.OrdinalIgnoreCase)) al = "";
            return (a + "|" + t + "|" + al).ToLowerInvariant();
        }

        private string ResolveCoverUrl(string rawCover, string trackRef, string artist, string title, string album, out bool lookupPending)
        {
            lookupPending = false;
            if (IsPublicHttpUrl(rawCover)) return rawCover;
            string key = GetCoverCacheKey(trackRef, artist, title, album);
            string cached;
            if (!string.IsNullOrEmpty(key) && _coverCache.TryGetValue(key, out cached))
            {
                return !string.IsNullOrEmpty(cached) ? cached : _fallbackCoverUrl;
            }
            lookupPending = !string.IsNullOrEmpty(key) && _coverInflight.ContainsKey(key);
            return _fallbackCoverUrl;
        }

        private void EnsureCoverLookup(string trackRef, string artist, string title, string album)
        {
            string cleanRef = (trackRef ?? "").Trim();
            string cleanTitle = (title ?? "").Trim();
            string cleanArtist = (artist ?? "").Trim();
            string cleanAlbum = (album ?? "").Trim();
            if (string.IsNullOrEmpty(cleanTitle) && !cleanRef.StartsWith("dz:", StringComparison.OrdinalIgnoreCase)) return;

            string key = GetCoverCacheKey(cleanRef, cleanArtist, cleanTitle, cleanAlbum);
            if (string.IsNullOrEmpty(key)) return;
            if (_coverCache.ContainsKey(key)) return;
            if (!_coverInflight.TryAdd(key, 1)) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                string sourceUsed = "none";
                try
                {
                    string found = null;
                    if (cleanRef.StartsWith("dz:", StringComparison.OrdinalIgnoreCase))
                    {
                        found = FetchDeezerTrackCover(cleanRef.Substring(3).Trim());
                        if (!string.IsNullOrEmpty(found)) sourceUsed = "dz-id";
                    }
                    if (string.IsNullOrEmpty(found))
                    {
                        found = FetchDeezerSearchCover(cleanArtist, cleanTitle, cleanAlbum);
                        if (!string.IsNullOrEmpty(found)) sourceUsed = "dz-search";
                    }
                    if (string.IsNullOrEmpty(found))
                    {
                        found = FetchItunesCover(cleanArtist, cleanTitle, cleanAlbum);
                        if (!string.IsNullOrEmpty(found)) sourceUsed = "itunes";
                    }

                    _coverCache[key] = found ?? "";
                    if (!string.IsNullOrEmpty(found))
                    {
                        SaveDiskCoverCache(key, found);
                        Log(string.Format("COVER ({0}) key={1} -> {2}", sourceUsed, key, found));
                        Action<string, string> handler = CoverResolved;
                        if (handler != null) handler(key, found);
                    }
                    else
                    {
                        Log("COVER (miss) key=" + key);
                    }
                }
                catch
                {
                    _coverCache[key] = "";
                }
                finally
                {
                    byte ignored;
                    _coverInflight.TryRemove(key, out ignored);
                    _signal.Set();
                }
            });
        }

        private string HttpGetString(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "HomeMusic/1.0";
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream st = resp.GetResponseStream())
            using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private string FetchDeezerTrackCover(string dzId)
        {
            if (string.IsNullOrWhiteSpace(dzId)) return null;
            try
            {
                string body = HttpGetString("https://api.deezer.com/track/" + Uri.EscapeDataString(dzId), 2500);
                Dictionary<string, object> parsed = _json.DeserializeObject(body) as Dictionary<string, object>;
                if (parsed == null) return null;
                Dictionary<string, object> alb = parsed.ContainsKey("album") ? parsed["album"] as Dictionary<string, object> : null;
                if (alb == null) return null;
                foreach (string field in new string[] { "cover_xl", "cover_big", "cover_medium" })
                {
                    if (alb.ContainsKey(field) && alb[field] is string)
                    {
                        string u = (string)alb[field];
                        if (IsPublicHttpUrl(u)) return u;
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        private static string PrimaryArtist(string artist)
        {
            string s = (artist ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s+(feat\.?|ft\.?|featuring)\s+.*$", "", RegexOptions.IgnoreCase);
            int comma = s.IndexOf(',');
            if (comma > 0) s = s.Substring(0, comma);
            int amp = s.IndexOf(" & ", StringComparison.Ordinal);
            if (amp > 0) s = s.Substring(0, amp);
            return s.Trim();
        }

        private static string CleanTitle(string title)
        {
            string s = (title ?? "").Trim();
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, @"\s*[\(\[](feat\.?|ft\.?|slowed|reverb|remaster|speed up|sped up)[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s{2,}", " ").Trim();
        }

        private string QueryDeezerSearch(string q, string targetArtist, string targetTitle)
        {
            try
            {
                string url = "https://api.deezer.com/search?q=" + Uri.EscapeDataString(q) + "&limit=5";
                string body = HttpGetString(url, 2200);
                Dictionary<string, object> parsed = _json.DeserializeObject(body) as Dictionary<string, object>;
                if (parsed == null || !parsed.ContainsKey("data")) return null;
                object[] data = parsed["data"] as object[];
                if (data == null || data.Length == 0) return null;

                string normTitle = CleanTitle(targetTitle).ToLowerInvariant();
                string normArtist = PrimaryArtist(targetArtist).ToLowerInvariant();
                string fallback = null;

                foreach (object entry in data)
                {
                    Dictionary<string, object> item = entry as Dictionary<string, object>;
                    if (item == null || !item.ContainsKey("album")) continue;
                    Dictionary<string, object> alb = item["album"] as Dictionary<string, object>;
                    if (alb == null) continue;

                    string cover = null;
                    foreach (string f in new string[] { "cover_xl", "cover_big", "cover_medium" })
                    {
                        if (alb.ContainsKey(f) && alb[f] is string && IsPublicHttpUrl((string)alb[f]))
                        {
                            cover = (string)alb[f];
                            break;
                        }
                    }
                    if (string.IsNullOrEmpty(cover)) continue;
                    if (fallback == null) fallback = cover;

                    string candTitle = (item.ContainsKey("title") ? item["title"] as string : "") ?? "";
                    Dictionary<string, object> artObj = item.ContainsKey("artist") ? item["artist"] as Dictionary<string, object> : null;
                    string candArtist = (artObj != null && artObj.ContainsKey("name") ? artObj["name"] as string : "") ?? "";
                    bool titleMatch = !string.IsNullOrEmpty(normTitle) && candTitle.ToLowerInvariant().Contains(normTitle);
                    bool artistMatch = string.IsNullOrEmpty(normArtist) || candArtist.ToLowerInvariant().Contains(normArtist);
                    if (titleMatch && artistMatch) return cover;
                }
                return fallback;
            }
            catch
            {
                return null;
            }
        }

        private string FetchDeezerSearchCover(string artist, string title, string album)
        {
            string a1 = PrimaryArtist(artist);
            string t1 = (title ?? "").Trim();
            string tClean = CleanTitle(t1);
            bool hasKnownArtist = !string.IsNullOrEmpty(a1) && !string.Equals(a1, "Unknown Artist", StringComparison.OrdinalIgnoreCase);

            if (hasKnownArtist && !string.IsNullOrEmpty(t1))
            {
                string strict = string.Format("artist:\"{0}\" track:\"{1}\"", a1.Replace("\"", ""), t1.Replace("\"", ""));
                string r = QueryDeezerSearch(strict, artist, t1);
                if (!string.IsNullOrEmpty(r)) return r;

                r = QueryDeezerSearch(a1 + " " + t1, artist, t1);
                if (!string.IsNullOrEmpty(r)) return r;

                if (tClean != t1 && !string.IsNullOrEmpty(tClean))
                {
                    r = QueryDeezerSearch(a1 + " " + tClean, artist, tClean);
                    if (!string.IsNullOrEmpty(r)) return r;
                }
            }
            else if (!string.IsNullOrEmpty(t1))
            {
                string r = QueryDeezerSearch(t1, "", t1);
                if (!string.IsNullOrEmpty(r)) return r;
            }
            return null;
        }

        private string QueryItunes(string term, string entity)
        {
            try
            {
                string url = "https://itunes.apple.com/search?term=" + Uri.EscapeDataString(term) + "&media=music&entity=" + entity + "&limit=3";
                string body = HttpGetString(url, 2200);
                Dictionary<string, object> parsed = _json.DeserializeObject(body) as Dictionary<string, object>;
                if (parsed == null || !parsed.ContainsKey("results")) return null;
                object[] results = parsed["results"] as object[];
                if (results == null || results.Length == 0) return null;
                Dictionary<string, object> item = results[0] as Dictionary<string, object>;
                if (item == null || !item.ContainsKey("artworkUrl100")) return null;
                string art = item["artworkUrl100"] as string;
                if (string.IsNullOrEmpty(art)) return null;
                return art.Replace("100x100bb", "512x512bb");
            }
            catch
            {
                return null;
            }
        }

        private string FetchItunesCover(string artist, string title, string album)
        {
            string a = string.Equals(artist, "Unknown Artist", StringComparison.OrdinalIgnoreCase) ? "" : PrimaryArtist(artist);
            string t = (title ?? "").Trim();
            string tClean = CleanTitle(t);

            string r = QueryItunes((a + " " + t).Trim(), "song");
            if (!string.IsNullOrEmpty(r)) return r;

            if (tClean != t && !string.IsNullOrEmpty(tClean))
            {
                r = QueryItunes((a + " " + tClean).Trim(), "song");
                if (!string.IsNullOrEmpty(r)) return r;
            }

            if (!string.IsNullOrEmpty(album) && !string.Equals(album, "HomeMusic", StringComparison.OrdinalIgnoreCase))
            {
                r = QueryItunes((a + " " + album).Trim(), "album");
                if (!string.IsNullOrEmpty(r)) return r;
            }
            return null;
        }

        public void PreloadCovers(IEnumerable<PlaybackSnapshot> upcoming)
        {
            if (_disposed || upcoming == null) return;
            foreach (PlaybackSnapshot item in upcoming)
            {
                if (item == null || IsPublicHttpUrl(item.CoverUrl)) continue;
                EnsureCoverLookup(item.TrackRef, item.Artist, item.Title, item.Album);
            }
        }

        private void RecordRpcSend()
        {
        }

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                int waitMs = 2000;
                DateTime now = DateTime.UtcNow;
                if (_waitCoverUntilUtc > now)
                {
                    waitMs = Math.Min(waitMs, Math.Max(15, (int)Math.Ceiling((_waitCoverUntilUtc - now).TotalMilliseconds)));
                }
                _signal.WaitOne(waitMs);
                if (_disposed) break;

                lock (_pipeLock)
                {
                    if (_disposed) break;
                    try
                    {
                        SyncOnce();
                    }
                    catch (Exception ex)
                    {
                        Log("SyncOnce err: " + ex.Message);
                        DisconnectPipe();
                    }
                }
            }
        }

        private void SyncOnce()
        {
            PlaybackSnapshot snap;
            lock (_stateLock)
            {
                snap = _desired;
            }

            if (snap == null) return;

            bool shouldPlay = snap.HasTrack && snap.Playing && !string.IsNullOrWhiteSpace(snap.Title);

            if (_pipe == null || !_pipe.IsConnected)
            {
                if (!shouldPlay && !_lastSentActive) return;
                if ((DateTime.UtcNow - _lastConnectAttemptUtc).TotalSeconds < 2.0) return;
                _lastConnectAttemptUtc = DateTime.UtcNow;
                if (!ConnectAndHandshake()) return;
            }

            if (!shouldPlay)
            {
                _waitCoverKey = "";
                _waitCoverUntilUtc = DateTime.MinValue;
                if (!_lastSentActive) return;
                SendClear();
                return;
            }

            string rawTitle = (snap.Title ?? "").Trim();
            string rawArtist = string.IsNullOrWhiteSpace(snap.Artist) ? "Unknown Artist" : snap.Artist.Trim();
            string rawAlbum = string.IsNullOrWhiteSpace(snap.Album) ? "HomeMusic" : snap.Album.Trim();

            bool lookupPending;
            string cover = ResolveCoverUrl(snap.CoverUrl, snap.TrackRef, rawArtist, rawTitle, rawAlbum, out lookupPending);

            string coverKey = GetCoverCacheKey(snap.TrackRef, rawArtist, rawTitle, rawAlbum);
            if (coverKey != _waitCoverKey)
            {
                _waitCoverKey = coverKey;
                _waitCoverUntilUtc = lookupPending ? DateTime.UtcNow.AddMilliseconds(280) : DateTime.MinValue;
            }
            if (lookupPending && DateTime.UtcNow < _waitCoverUntilUtc)
            {
                return;
            }
            _waitCoverUntilUtc = DateTime.MinValue;

            string title = FitRpcText(rawTitle, "HomeMusic");
            string artist = FitRpcText(rawArtist, "Unknown Artist");
            string album = FitRpcText(rawAlbum, "HomeMusic");

            long capMs = snap.CapturedAtMs > 0
                ? snap.CapturedAtMs
                : (long)(DateTime.UtcNow - UnixEpoch).TotalMilliseconds;
            double posMs = Math.Max(0.0, snap.Position) * 1000.0;
            long startSec = (long)Math.Round((capMs - posMs) / 1000.0);
            long durSec = snap.Duration > 0.5 ? (long)Math.Round(snap.Duration) : 0;
            long endSec = durSec > 0 ? (startSec + durSec) : 0;

            bool sameTrack = _lastSentActive && _lastSentTitle == title && _lastSentArtist == artist;
            bool upgradeFallbackCover = sameTrack
                && _lastSentCover == _fallbackCoverUrl
                && !string.IsNullOrEmpty(cover)
                && cover != _fallbackCoverUrl;
            if (sameTrack && _lastSentCover != cover && !upgradeFallbackCover && Math.Abs(startSec - _lastSentStartSec) <= 2 && Math.Abs(endSec - _lastSentEndSec) <= 4)
            {
                return;
            }

            bool changed = !_lastSentActive
                || _lastSentTitle != title
                || _lastSentArtist != artist
                || _lastSentAlbum != album
                || _lastSentCover != cover
                || Math.Abs(startSec - _lastSentStartSec) > 2
                || (endSec > 0 && _lastSentEndSec == 0)
                || Math.Abs(endSec - _lastSentEndSec) > 4;

            if (!changed) return;

            SendPlayingActivity(title, artist, album, cover, startSec, endSec, snap.Position, durSec);
        }

        private static string FitRpcText(string text, string fallback)
        {
            string s = (text ?? "").Trim();
            if (string.IsNullOrEmpty(s)) s = fallback;
            if (s.Length < 2) s = s + " ";
            if (s.Length > 128) s = s.Substring(0, 125) + "...";
            return s;
        }

        private bool ConnectAndHandshake()
        {
            DisconnectPipe();
            for (int i = 0; i < 10; i++)
            {
                NamedPipeClientStream candidate = null;
                try
                {
                    candidate = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut);
                    candidate.Connect(100);

                    Dictionary<string, object> hs = new Dictionary<string, object>();
                    hs["v"] = 1;
                    hs["client_id"] = _clientId;
                    WriteFrame(candidate, 0, _json.Serialize(hs));
                    string reply = ReadFrame(candidate);
                    if (string.IsNullOrEmpty(reply) || reply.IndexOf("\"READY\"", StringComparison.Ordinal) < 0)
                    {
                        candidate.Dispose();
                        continue;
                    }

                    _pipe = candidate;
                    _lastSentActive = false;
                    Log("Connected discord-ipc-" + i);
                    return true;
                }
                catch
                {
                    if (candidate != null)
                    {
                        try { candidate.Dispose(); } catch { }
                    }
                }
            }
            return false;
        }

        private void SendPlayingActivity(string title, string artist, string album, string cover, long startSec, long endSec, double posSecRaw, long durSec)
        {
            Dictionary<string, object> timestamps = new Dictionary<string, object>();
            timestamps["start"] = startSec;
            if (endSec > startSec)
            {
                timestamps["end"] = endSec;
            }

            Dictionary<string, object> assets = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(cover)) assets["large_image"] = cover;
            assets["large_text"] = album;

            Dictionary<string, object> activity = new Dictionary<string, object>();
            activity["type"] = 2;
            activity["status_display_type"] = 1;
            activity["details"] = title;
            activity["state"] = artist;
            activity["timestamps"] = timestamps;
            activity["assets"] = assets;

            Dictionary<string, object> args = new Dictionary<string, object>();
            args["pid"] = _pid;
            args["activity"] = activity;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["cmd"] = "SET_ACTIVITY";
            payload["args"] = args;
            payload["nonce"] = Guid.NewGuid().ToString("N");

            Stopwatch sw = Stopwatch.StartNew();
            WriteFrame(_pipe, 1, _json.Serialize(payload));
            string reply = ReadFrame(_pipe);
            RecordRpcSend();
            Log(string.Format("PLAY ({0}ms) title={1} pos={2:0.0} dur={3} start={4} end={5} reply={6}",
                sw.ElapsedMilliseconds, title, posSecRaw, durSec, startSec, endSec,
                reply != null && reply.IndexOf("ERROR", StringComparison.Ordinal) >= 0 ? reply : "OK"));

            _lastSentActive = true;
            _lastSentTitle = title;
            _lastSentArtist = artist;
            _lastSentAlbum = album;
            _lastSentCover = cover;
            _lastSentStartSec = startSec;
            _lastSentEndSec = endSec;
        }

        private void SendClear()
        {
            if (_pipe == null || !_pipe.IsConnected) return;

            Dictionary<string, object> args = new Dictionary<string, object>();
            args["pid"] = _pid;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["cmd"] = "SET_ACTIVITY";
            payload["args"] = args;
            payload["nonce"] = Guid.NewGuid().ToString("N");

            Stopwatch sw = Stopwatch.StartNew();
            WriteFrame(_pipe, 1, _json.Serialize(payload));
            ReadFrame(_pipe);
            RecordRpcSend();
            Log(string.Format("CLEAR ({0}ms)", sw.ElapsedMilliseconds));

            _lastSentActive = false;
            _lastSentTitle = "";
            _lastSentArtist = "";
            _lastSentAlbum = "";
            _lastSentCover = "";
            _lastSentStartSec = 0;
            _lastSentEndSec = 0;
        }

        private static void WriteFrame(NamedPipeClientStream pipe, int opcode, string json)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] hdr = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(opcode), 0, hdr, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, hdr, 4, 4);
            pipe.Write(hdr, 0, 8);
            pipe.Write(body, 0, body.Length);
            pipe.Flush();
        }

        private static string ReadFrame(NamedPipeClientStream pipe)
        {
            byte[] hdr = new byte[8];
            int hRead = ReadExact(pipe, hdr, 8);
            if (hRead < 8) return null;
            int len = BitConverter.ToInt32(hdr, 4);
            if (len <= 0 || len > 1048576) return null;
            byte[] buf = new byte[len];
            int bRead = ReadExact(pipe, buf, len);
            if (bRead < len) return null;
            return Encoding.UTF8.GetString(buf);
        }

        private static int ReadExact(Stream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int n = stream.Read(buffer, offset, count - offset);
                if (n <= 0) break;
                offset += n;
            }
            return offset;
        }

        private void DisconnectPipe()
        {
            if (_pipe != null)
            {
                try { _pipe.Dispose(); } catch { }
                _pipe = null;
            }
            _lastSentActive = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _signal.Set();

            try
            {
                Task closeTask = Task.Run(delegate
                {
                    lock (_pipeLock)
                    {
                        try
                        {
                            if (_pipe != null && _pipe.IsConnected)
                            {
                                SendClear();
                                WriteFrame(_pipe, 2, "{}");
                            }
                        }
                        catch
                        {
                        }
                        DisconnectPipe();
                    }
                });
                closeTask.Wait(500);
            }
            catch
            {
            }
        }
    }

    public class MiniPlayerForm : Form
    {
        private readonly string _posCfgPath;
        private readonly string _fallbackIconPath;
        private readonly Dictionary<string, Image> _imageCache = new Dictionary<string, Image>();
        private readonly Queue<string> _imageOrder = new Queue<string>();
        private readonly HashSet<string> _imageInflight = new HashSet<string>();
        private readonly System.Windows.Forms.Timer _tickTimer;
        private readonly ToolTip _toolTip;
        private readonly Image _fallbackLogo;

        private string _trackKey = "";
        private string _title = "HomeMusic";
        private string _artist = "Нет активного трека";
        private string _rawCoverUrl = "";
        private string _publicCoverUrl = "";
        private bool _hasTrack;
        private bool _playing;
        private double _pos;
        private double _dur;
        private double _volume = 1.0;
        private double _prevNonZeroVolume = 0.7;
        private DateTime _capturedUtc = DateTime.MinValue;
        private DateTime _lastVolSendUtc = DateTime.MinValue;
        private bool _topMostPinned = true;

        private bool _dragging;
        private bool _draggingVolume;
        private Point _dragStartMouse;
        private Point _dragStartForm;
        private string _hoverId = "";
        private string _lastTipId = "";

        private readonly Rectangle _rcCover = new Rectangle(12, 12, 66, 66);
        private readonly Rectangle _rcPin = new Rectangle(328, 8, 22, 22);
        private readonly Rectangle _rcExpand = new Rectangle(354, 8, 22, 22);
        private readonly Rectangle _rcHide = new Rectangle(380, 8, 22, 22);
        private readonly Rectangle _rcPrev = new Rectangle(282, 41, 34, 34);
        private readonly Rectangle _rcPlay = new Rectangle(320, 37, 42, 42);
        private readonly Rectangle _rcNext = new Rectangle(366, 41, 34, 34);
        private readonly Rectangle _rcVolIcon = new Rectangle(12, 83, 22, 20);
        private readonly Rectangle _rcVolTrack = new Rectangle(38, 83, 322, 20);
        private readonly Rectangle _rcProgress = new Rectangle(0, 106, 412, 8);

        public event Action<string, double> CommandRequested;
        public event Action ExpandRequested;

        public MiniPlayerForm(string userDataDir, string fallbackLogoPath)
        {
            _posCfgPath = Path.Combine(userDataDir, "miniwindow.txt");
            _fallbackIconPath = fallbackLogoPath;
            _fallbackLogo = LoadFallbackLogo(fallbackLogoPath);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            Width = 412;
            Height = 114;
            BackColor = Color.FromArgb(17, 24, 20);
            Text = "HomeMusic Mini";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            _toolTip = new ToolTip();
            _toolTip.InitialDelay = 350;
            _toolTip.ReshowDelay = 150;

            _tickTimer = new System.Windows.Forms.Timer();
            _tickTimer.Interval = 250;
            _tickTimer.Tick += delegate
            {
                if (Visible && _hasTrack && _playing) Invalidate();
            };
            _tickTimer.Start();

            RestorePosition();
        }

        private static Image LoadFallbackLogo(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    using (Image src = Image.FromFile(path))
                    {
                        return new Bitmap(src);
                    }
                }
            }
            catch
            {
            }
            return null;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int corner = 2; // DWMWCP_ROUND on Windows 11
                NativeMethods.DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
            }
            catch
            {
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                SavePosition();
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        public void ForceClose()
        {
            SavePosition();
            try { _tickTimer.Stop(); _tickTimer.Dispose(); } catch { }
            try { _toolTip.Dispose(); } catch { }
            try
            {
                foreach (Image img in _imageCache.Values)
                {
                    if (img != null) img.Dispose();
                }
                _imageCache.Clear();
            }
            catch { }
            if (_fallbackLogo != null) { try { _fallbackLogo.Dispose(); } catch { } }
            Dispose();
        }

        public void ShowMini()
        {
            TopMost = _topMostPinned;
            if (!Visible) Show();
            BringToFront();
            Invalidate();
        }

        public void UpdateState(PlaybackSnapshot snap, string resolvedPublicCover)
        {
            if (snap == null) return;
            _hasTrack = snap.HasTrack && !string.IsNullOrWhiteSpace(snap.Title);
            _playing = _hasTrack && snap.Playing;
            _title = _hasTrack ? snap.Title.Trim() : "HomeMusic";
            _artist = _hasTrack ? (string.IsNullOrWhiteSpace(snap.Artist) ? "Unknown Artist" : snap.Artist.Trim()) : "Выберите трек в приложении";
            _rawCoverUrl = _hasTrack ? (snap.CoverUrl ?? "") : "";
            _pos = Math.Max(0.0, snap.Position);
            _dur = Math.Max(0.0, snap.Duration);
            if (!_draggingVolume && snap.Volume >= 0.0 && snap.Volume <= 1.0)
            {
                _volume = snap.Volume;
                if (_volume > 0.02) _prevNonZeroVolume = _volume;
            }
            _capturedUtc = DateTime.UtcNow;
            _trackKey = DiscordPresenceClient.GetCoverCacheKey(snap.TrackRef, snap.Artist, snap.Title, snap.Album);

            if (!string.IsNullOrEmpty(resolvedPublicCover))
            {
                _publicCoverUrl = resolvedPublicCover;
                EnsureRemoteImage(_publicCoverUrl);
            }
            else if (_hasTrack && IsPublicUrl(_rawCoverUrl))
            {
                _publicCoverUrl = _rawCoverUrl;
                EnsureRemoteImage(_publicCoverUrl);
            }
            else
            {
                _publicCoverUrl = "";
            }

            if (Visible) Invalidate();
        }

        public void UpdateResolvedCover(string key, string url)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key)) return;
            if (_trackKey == key)
            {
                _publicCoverUrl = url;
                EnsureRemoteImage(url);
                if (Visible) Invalidate();
            }
        }

        public void SetLocalCoverBytes(string rawUrl, byte[] bytes)
        {
            if (string.IsNullOrEmpty(rawUrl) || bytes == null || bytes.Length == 0) return;
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image decoded = Image.FromStream(ms))
                {
                    Image copy = new Bitmap(decoded);
                    CacheImage(rawUrl, copy);
                    if (Visible) Invalidate();
                }
            }
            catch
            {
            }
        }

        private static bool IsPublicUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return false;
            if (u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
            if (u.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private void CacheImage(string key, Image img)
        {
            Image existing;
            if (_imageCache.TryGetValue(key, out existing))
            {
                if (existing != null) existing.Dispose();
                _imageCache[key] = img;
                return;
            }
            _imageCache[key] = img;
            _imageOrder.Enqueue(key);
            while (_imageOrder.Count > 24)
            {
                string oldKey = _imageOrder.Dequeue();
                Image oldImg;
                if (_imageCache.TryGetValue(oldKey, out oldImg))
                {
                    if (oldImg != null) oldImg.Dispose();
                    _imageCache.Remove(oldKey);
                }
            }
        }

        private void EnsureRemoteImage(string url)
        {
            if (string.IsNullOrEmpty(url) || _imageCache.ContainsKey(url) || _imageInflight.Contains(url)) return;
            _imageInflight.Add(url);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = "GET";
                    req.Timeout = 3500;
                    req.ReadWriteTimeout = 3500;
                    req.UserAgent = "HomeMusic/1.0";
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (Stream st = resp.GetResponseStream())
                    using (Image decoded = Image.FromStream(st))
                    {
                        Image bmp = new Bitmap(decoded);
                        if (!IsDisposed && IsHandleCreated)
                        {
                            BeginInvoke((Action)delegate
                            {
                                _imageInflight.Remove(url);
                                CacheImage(url, bmp);
                                if (Visible) Invalidate();
                            });
                        }
                        else
                        {
                            bmp.Dispose();
                        }
                        return;
                    }
                }
                catch
                {
                }
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke((Action)delegate { _imageInflight.Remove(url); });
                }
            });
        }

        private Image GetCurrentCoverImage()
        {
            if (!string.IsNullOrEmpty(_rawCoverUrl))
            {
                Image img;
                if (_imageCache.TryGetValue(_rawCoverUrl, out img)) return img;
            }
            if (!string.IsNullOrEmpty(_publicCoverUrl))
            {
                Image img;
                if (_imageCache.TryGetValue(_publicCoverUrl, out img)) return img;
            }
            return _fallbackLogo;
        }

        private double GetLivePosition()
        {
            double p = _pos;
            if (_hasTrack && _playing && _capturedUtc != DateTime.MinValue)
            {
                p += (DateTime.UtcNow - _capturedUtc).TotalSeconds;
            }
            if (p < 0) p = 0;
            if (_dur > 0 && p > _dur) p = _dur;
            return p;
        }

        private static string FormatSec(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) return "0:00";
            int total = (int)Math.Floor(sec);
            int m = total / 60;
            int s = total % 60;
            return string.Format("{0}:{1:00}", m, s);
        }

        private string HitTest(Point pt)
        {
            if (_rcPin.Contains(pt)) return "pin";
            if (_rcExpand.Contains(pt)) return "expand";
            if (_rcHide.Contains(pt)) return "hide";
            if (_rcPrev.Contains(pt)) return "prev";
            if (_rcPlay.Contains(pt)) return "play";
            if (_rcNext.Contains(pt)) return "next";
            if (_rcVolIcon.Contains(pt)) return "mute";
            if (_rcVolTrack.Contains(pt)) return "volume";
            if (_hasTrack && _dur > 0 && _rcProgress.Contains(pt)) return "progress";
            return "";
        }

        private void ApplyVolumeFromX(int x, bool forceSend)
        {
            int trackStart = _rcVolTrack.X + 4;
            int trackLen = Math.Max(1, _rcVolTrack.Width - 8);
            double v = Math.Max(0.0, Math.Min(1.0, (double)(x - trackStart) / trackLen));
            _volume = Math.Round(v, 2);
            if (_volume > 0.02) _prevNonZeroVolume = _volume;
            Invalidate();
            DateTime now = DateTime.UtcNow;
            if (forceSend || (now - _lastVolSendUtc).TotalMilliseconds >= 35)
            {
                _lastVolSendUtc = now;
                Action<string, double> cmd = CommandRequested;
                if (cmd != null) cmd("volume", _volume);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            double delta = e.Delta > 0 ? 0.05 : -0.05;
            _volume = Math.Round(Math.Max(0.0, Math.Min(1.0, _volume + delta)), 2);
            if (_volume > 0.02) _prevNonZeroVolume = _volume;
            Invalidate();
            Action<string, double> cmd = CommandRequested;
            if (cmd != null) cmd("volume", _volume);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_draggingVolume)
            {
                ApplyVolumeFromX(e.X, false);
                return;
            }
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(_dragStartForm.X + (cur.X - _dragStartMouse.X), _dragStartForm.Y + (cur.Y - _dragStartMouse.Y));
                return;
            }

            string hit = HitTest(e.Location);
            if (hit != _hoverId)
            {
                _hoverId = hit;
                Cursor = string.IsNullOrEmpty(hit) ? Cursors.Default : Cursors.Hand;
                Invalidate();
            }

            if (hit != _lastTipId)
            {
                _lastTipId = hit;
                string tip = "";
                if (hit == "pin") tip = _topMostPinned ? "Открепить поверх окон" : "Закрепить поверх всех окон";
                else if (hit == "expand") tip = "Развернуть HomeMusic";
                else if (hit == "hide") tip = "Скрыть в трей";
                else if (hit == "prev") tip = "Предыдущий трек (Ctrl+Alt+Влево)";
                else if (hit == "play") tip = _playing ? "Пауза" : "Воспроизвести";
                else if (hit == "next") tip = "Следующий трек (Ctrl+Alt+Вправо)";
                else if (hit == "mute") tip = _volume <= 0.005 ? "Включить звук" : "Выключить звук";
                else if (hit == "volume") tip = string.Format("Громкость: {0}% (колёсико мыши тоже работает)", (int)Math.Round(_volume * 100));
                else if (hit == "progress") tip = "Перемотать трек";
                _toolTip.SetToolTip(this, tip);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!string.IsNullOrEmpty(_hoverId))
            {
                _hoverId = "";
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            string hit = HitTest(e.Location);
            if (!string.IsNullOrEmpty(hit))
            {
                if (hit == "pin")
                {
                    _topMostPinned = !_topMostPinned;
                    TopMost = _topMostPinned;
                    Invalidate();
                }
                else if (hit == "expand")
                {
                    Action h = ExpandRequested;
                    if (h != null) h();
                }
                else if (hit == "hide")
                {
                    SavePosition();
                    Hide();
                }
                else if (hit == "prev")
                {
                    Action<string, double> cmd = CommandRequested;
                    if (cmd != null) cmd("prev", 0);
                }
                else if (hit == "play")
                {
                    Action<string, double> cmd = CommandRequested;
                    if (cmd != null) cmd("toggle", 0);
                }
                else if (hit == "next")
                {
                    Action<string, double> cmd = CommandRequested;
                    if (cmd != null) cmd("next", 0);
                }
                else if (hit == "mute")
                {
                    if (_volume <= 0.01)
                    {
                        _volume = _prevNonZeroVolume > 0.05 ? _prevNonZeroVolume : 0.7;
                    }
                    else
                    {
                        _prevNonZeroVolume = _volume;
                        _volume = 0.0;
                    }
                    Invalidate();
                    Action<string, double> cmd = CommandRequested;
                    if (cmd != null) cmd("volume", _volume);
                }
                else if (hit == "volume")
                {
                    _draggingVolume = true;
                    ApplyVolumeFromX(e.X, true);
                }
                else if (hit == "progress" && _dur > 0)
                {
                    double frac = Math.Max(0.0, Math.Min(1.0, (double)e.X / Math.Max(1, Width)));
                    double sec = frac * _dur;
                    _pos = sec;
                    _capturedUtc = DateTime.UtcNow;
                    Invalidate();
                    Action<string, double> cmd = CommandRequested;
                    if (cmd != null) cmd("seek", sec);
                }
                return;
            }

            _dragging = true;
            _dragStartMouse = Cursor.Position;
            _dragStartForm = Location;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_draggingVolume)
            {
                _draggingVolume = false;
                ApplyVolumeFromX(e.X, true);
            }
            if (_dragging)
            {
                _dragging = false;
                ClampToScreen();
                SavePosition();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && string.IsNullOrEmpty(HitTest(e.Location)))
            {
                Action h = ExpandRequested;
                if (h != null) h();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            Rectangle bounds = new Rectangle(0, 0, Width, Height);
            using (LinearGradientBrush bg = new LinearGradientBrush(bounds, Color.FromArgb(20, 30, 24), Color.FromArgb(14, 18, 16), 35f))
            {
                g.FillRectangle(bg, bounds);
            }
            using (Pen border = new Pen(Color.FromArgb(46, 68, 54), 1f))
            {
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }

            // Cover art
            Image cover = GetCurrentCoverImage();
            using (GraphicsPath path = RoundedRect(_rcCover, 8))
            {
                Region oldClip = g.Clip;
                g.SetClip(path);
                if (cover != null)
                {
                    g.DrawImage(cover, _rcCover);
                }
                else
                {
                    using (SolidBrush fb = new SolidBrush(Color.FromArgb(29, 185, 84)))
                    {
                        g.FillRectangle(fb, _rcCover);
                    }
                }
                g.Clip = oldClip;
                using (Pen cp = new Pen(Color.FromArgb(45, 255, 255, 255), 1f))
                {
                    g.DrawPath(cp, path);
                }
            }

            // Track text & time
            Rectangle rcTitle = new Rectangle(88, 12, 232, 22);
            Rectangle rcArtist = new Rectangle(88, 35, 186, 18);
            Rectangle rcTime = new Rectangle(88, 56, 186, 16);
            StringFormat sf = new StringFormat();
            sf.Trimming = StringTrimming.EllipsisCharacter;
            sf.FormatFlags = StringFormatFlags.NoWrap;

            using (Font fTitle = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (Font fArtist = new Font("Segoe UI", 9f, FontStyle.Regular))
            using (Font fTime = new Font("Segoe UI", 8f, FontStyle.Regular))
            using (SolidBrush bWhite = new SolidBrush(Color.White))
            using (SolidBrush bMuted = new SolidBrush(Color.FromArgb(176, 190, 182)))
            using (SolidBrush bDim = new SolidBrush(Color.FromArgb(124, 142, 132)))
            {
                g.DrawString(_title, fTitle, bWhite, rcTitle, sf);
                g.DrawString(_artist, fArtist, bMuted, rcArtist, sf);
                if (_hasTrack && _dur > 0)
                {
                    string tStr = FormatSec(GetLivePosition()) + " / " + FormatSec(_dur);
                    g.DrawString(tStr, fTime, bDim, rcTime, sf);
                }
            }
            sf.Dispose();

            // Top mini utility buttons
            DrawHoverCircle(g, _rcPin, _hoverId == "pin", Color.FromArgb(30, 255, 255, 255));
            DrawPinIcon(g, _rcPin, _topMostPinned ? Color.FromArgb(29, 185, 84) : Color.FromArgb(150, 165, 156));

            DrawHoverCircle(g, _rcExpand, _hoverId == "expand", Color.FromArgb(30, 255, 255, 255));
            DrawExpandIcon(g, _rcExpand, _hoverId == "expand" ? Color.White : Color.FromArgb(175, 190, 182));

            DrawHoverCircle(g, _rcHide, _hoverId == "hide", Color.FromArgb(36, 255, 255, 255));
            DrawCloseIcon(g, _rcHide, _hoverId == "hide" ? Color.White : Color.FromArgb(175, 190, 182));

            // Main transport controls (Prev / Play / Next)
            Color navColor = _hasTrack ? (_hoverId == "prev" ? Color.White : Color.FromArgb(228, 236, 231)) : Color.FromArgb(80, 92, 85);
            if (_hasTrack) DrawHoverCircle(g, _rcPrev, _hoverId == "prev", Color.FromArgb(28, 255, 255, 255));
            DrawPrevIcon(g, _rcPrev, navColor);

            Color nextColor = _hasTrack ? (_hoverId == "next" ? Color.White : Color.FromArgb(228, 236, 231)) : Color.FromArgb(80, 92, 85);
            if (_hasTrack) DrawHoverCircle(g, _rcNext, _hoverId == "next", Color.FromArgb(28, 255, 255, 255));
            DrawNextIcon(g, _rcNext, nextColor);

            Color playBg = !_hasTrack
                ? Color.FromArgb(52, 68, 58)
                : (_hoverId == "play" ? Color.FromArgb(34, 214, 98) : Color.FromArgb(29, 185, 84));
            using (SolidBrush pb = new SolidBrush(playBg))
            {
                g.FillEllipse(pb, _rcPlay);
            }
            Color playFg = _hasTrack ? Color.FromArgb(10, 16, 12) : Color.FromArgb(130, 145, 136);
            if (_playing) DrawPauseIcon(g, _rcPlay, playFg);
            else DrawPlayIcon(g, _rcPlay, playFg);

            // Volume bar row
            DrawHoverCircle(g, _rcVolIcon, _hoverId == "mute", Color.FromArgb(24, 255, 255, 255));
            DrawVolumeIcon(g, _rcVolIcon, _volume <= 0.005, _hoverId == "mute" ? Color.White : Color.FromArgb(175, 190, 182));

            int vtX = _rcVolTrack.X + 4;
            int vtW = _rcVolTrack.Width - 8;
            int vtY = _rcVolTrack.Y + (_rcVolTrack.Height / 2) - 2;
            using (GraphicsPath vBgPath = RoundedRect(new Rectangle(vtX, vtY, vtW, 4), 2))
            using (SolidBrush vbBg = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
            {
                g.FillPath(vbBg, vBgPath);
            }
            int vFillW = (int)Math.Round(vtW * Math.Max(0.0, Math.Min(1.0, _volume)));
            if (vFillW > 0)
            {
                Color vCol = (_hoverId == "volume" || _draggingVolume) ? Color.FromArgb(34, 214, 98) : Color.FromArgb(29, 185, 84);
                using (SolidBrush vbFill = new SolidBrush(vCol))
                {
                    if (vFillW >= 4)
                    {
                        using (GraphicsPath vFillPath = RoundedRect(new Rectangle(vtX, vtY, vFillW, 4), 2))
                        {
                            g.FillPath(vbFill, vFillPath);
                        }
                    }
                    else
                    {
                        g.FillRectangle(vbFill, vtX, vtY, vFillW, 4);
                    }
                }
            }
            if (_hoverId == "volume" || _draggingVolume)
            {
                float knobX = vtX + vFillW;
                float knobY = vtY + 2f;
                using (SolidBrush kb = new SolidBrush(Color.White))
                {
                    g.FillEllipse(kb, knobX - 5f, knobY - 5f, 10f, 10f);
                }
            }
            using (Font fVol = new Font("Segoe UI", 8f, FontStyle.Regular))
            using (SolidBrush bVolTxt = new SolidBrush(Color.FromArgb(148, 164, 155)))
            {
                string pctTxt = string.Format("{0}%", (int)Math.Round(_volume * 100));
                g.DrawString(pctTxt, fVol, bVolTxt, new Rectangle(366, 84, 38, 18));
            }

            // Bottom progress bar
            int barH = _hoverId == "progress" ? 6 : 4;
            int barY = Height - barH;
            using (SolidBrush trackBg = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
            {
                g.FillRectangle(trackBg, 0, barY, Width, barH);
            }
            if (_hasTrack && _dur > 0)
            {
                double frac = Math.Max(0.0, Math.Min(1.0, GetLivePosition() / _dur));
                int fw = (int)Math.Round(Width * frac);
                if (fw > 0)
                {
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(29, 185, 84)))
                    {
                        g.FillRectangle(fill, 0, barY, fw, barH);
                    }
                }
            }
        }

        private static void DrawVolumeIcon(Graphics g, Rectangle rc, bool muted, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (SolidBrush b = new SolidBrush(c))
            using (Pen p = new Pen(c, 1.5f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                PointF[] spk = new PointF[]
                {
                    new PointF(cx - 6f, cy - 2.5f),
                    new PointF(cx - 3f, cy - 2.5f),
                    new PointF(cx + 0.5f, cy - 5.5f),
                    new PointF(cx + 0.5f, cy + 5.5f),
                    new PointF(cx - 3f, cy + 2.5f),
                    new PointF(cx - 6f, cy + 2.5f)
                };
                g.FillPolygon(b, spk);
                if (muted)
                {
                    g.DrawLine(p, cx + 3f, cy - 2.5f, cx + 7f, cy + 2.5f);
                    g.DrawLine(p, cx + 7f, cy - 2.5f, cx + 3f, cy + 2.5f);
                }
                else
                {
                    g.DrawArc(p, cx - 1f, cy - 3.5f, 5.5f, 7f, -55, 110);
                    g.DrawArc(p, cx + 0.5f, cy - 5.5f, 7.5f, 11f, -55, 110);
                }
            }
        }

        private static void DrawHoverCircle(Graphics g, Rectangle rc, bool active, Color color)
        {
            if (!active) return;
            using (SolidBrush b = new SolidBrush(color))
            {
                g.FillEllipse(b, rc);
            }
        }

        private static void DrawPrevIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillRectangle(b, cx - 7f, cy - 6f, 2.3f, 12f);
                PointF[] tri = new PointF[]
                {
                    new PointF(cx - 4.2f, cy),
                    new PointF(cx + 6.5f, cy - 6f),
                    new PointF(cx + 6.5f, cy + 6f)
                };
                g.FillPolygon(b, tri);
            }
        }

        private static void DrawNextIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillRectangle(b, cx + 4.7f, cy - 6f, 2.3f, 12f);
                PointF[] tri = new PointF[]
                {
                    new PointF(cx + 4.2f, cy),
                    new PointF(cx - 6.5f, cy - 6f),
                    new PointF(cx - 6.5f, cy + 6f)
                };
                g.FillPolygon(b, tri);
            }
        }

        private static void DrawPlayIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f + 1.2f;
            float cy = rc.Y + rc.Height / 2f;
            using (SolidBrush b = new SolidBrush(c))
            {
                PointF[] tri = new PointF[]
                {
                    new PointF(cx - 5.5f, cy - 7.5f),
                    new PointF(cx + 7.5f, cy),
                    new PointF(cx - 5.5f, cy + 7.5f)
                };
                g.FillPolygon(b, tri);
            }
        }

        private static void DrawPauseIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (SolidBrush b = new SolidBrush(c))
            {
                g.FillRectangle(b, cx - 5.5f, cy - 6.5f, 3.6f, 13f);
                g.FillRectangle(b, cx + 1.9f, cy - 6.5f, 3.6f, 13f);
            }
        }

        private static void DrawPinIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (Pen p = new Pen(c, 1.7f))
            using (SolidBrush b = new SolidBrush(c))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.FillEllipse(b, cx - 3.2f, cy - 4.5f, 6.4f, 6.4f);
                g.DrawLine(p, cx, cy + 1.5f, cx, cy + 6f);
            }
        }

        private static void DrawExpandIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (Pen p = new Pen(c, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - 4f, cy + 4f, cx + 4f, cy - 4f);
                g.DrawLine(p, cx + 0.5f, cy - 4f, cx + 4f, cy - 4f);
                g.DrawLine(p, cx + 4f, cy - 4f, cx + 4f, cy - 0.5f);
                g.DrawLine(p, cx - 4f, cy + 0.5f, cx - 4f, cy + 4f);
                g.DrawLine(p, cx - 4f, cy + 4f, cx - 0.5f, cy + 4f);
            }
        }

        private static void DrawCloseIcon(Graphics g, Rectangle rc, Color c)
        {
            float cx = rc.X + rc.Width / 2f;
            float cy = rc.Y + rc.Height / 2f;
            using (Pen p = new Pen(c, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - 4f, cy - 4f, cx + 4f, cy + 4f);
                g.DrawLine(p, cx + 4f, cy - 4f, cx - 4f, cy + 4f);
            }
        }

        private static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void ClampToScreen()
        {
            Rectangle work = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(work.Left, Math.Min(work.Right - Width, Left));
            int y = Math.Max(work.Top, Math.Min(work.Bottom - Height, Top));
            Location = new Point(x, y);
        }

        private void RestorePosition()
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(work.Right - Width - 18, work.Bottom - Height - 18);

            if (!File.Exists(_posCfgPath)) return;
            try
            {
                string[] parts = File.ReadAllText(_posCfgPath).Trim().Split(',');
                if (parts.Length >= 3)
                {
                    int x = int.Parse(parts[0]);
                    int y = int.Parse(parts[1]);
                    _topMostPinned = parts[2] == "1";
                    TopMost = _topMostPinned;
                    Rectangle test = new Rectangle(x, y, Width, Height);
                    Rectangle scr = Screen.FromRectangle(test).WorkingArea;
                    x = Math.Max(scr.Left, Math.Min(scr.Right - Width, x));
                    y = Math.Max(scr.Top, Math.Min(scr.Bottom - Height, y));
                    Location = new Point(x, y);
                }
            }
            catch
            {
            }
        }

        private void SavePosition()
        {
            try
            {
                File.WriteAllText(_posCfgPath, string.Format("{0},{1},{2}", Left, Top, _topMostPinned ? "1" : "0"));
            }
            catch
            {
            }
        }
    }

    public class MainForm : Form
    {
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_MEDIA_NEXT_TRACK = 0xB0;
        private const uint VK_MEDIA_PREV_TRACK = 0xB1;
        private const uint VK_MEDIA_STOP = 0xB2;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3;

        private const string DiscordBridgeScript = @"(function() {
  if (window.__hmDiscordHooked) return;
  window.__hmDiscordHooked = true;
  var OrigAudio = window.Audio;
  var activeAudio = null;
  var lastKey = '';
  var lastStartEst = 0;
  var lastFetchedLocalCover = '';
  var pauseTimer = 0;
  var emitTimer = 0;
  var uiQueued = false;

  function scheduleEmit(force, delayMs) {
    if (emitTimer) clearTimeout(emitTimer);
    emitTimer = setTimeout(function() {
      emitTimer = 0;
      emitState(force);
    }, delayMs || 10);
  }

  function isPublicCover(url) {
    return !!(url && /^https?:\/\/(?!localhost\b|127\.0\.0\.1\b)/i.test(url));
  }

  function isUiPlayingOrLoading() {
    try {
      var region = document.querySelector('[role=""region""][aria-label=""Прослушивание""]');
      if (region && region.querySelector('button[aria-label=""Пауза""]')) return true;
      if (!region && document.querySelector('button[aria-label=""Пауза""]')) return true;
    } catch (e) {}
    return false;
  }

  function findSessionInfo(metaTitle, metaArtist) {
    try {
      var best = null;
      var byTitle = null;
      var fallback = null;
      for (var i = 0; i < localStorage.length; i++) {
        var k = localStorage.key(i);
        if (!k || k.indexOf('hm-listen-session:') !== 0) continue;
        var raw = localStorage.getItem(k);
        if (!raw) continue;
        var s = JSON.parse(raw);
        if (!s || !Array.isArray(s.queue) || typeof s.index !== 'number') continue;
        var t = s.queue[s.index];
        if (!t || !t.title) continue;
        var res = { track: t, session: s };
        if (metaTitle && t.title === metaTitle && (!metaArtist || t.artist === metaArtist)) { best = res; break; }
        if (metaTitle && t.title === metaTitle && !byTitle) byTitle = res;
        if (!fallback) fallback = res;
      }
      return best || byTitle || fallback;
    } catch (e) {
      return null;
    }
  }

  function collectUpcoming(sessionObj) {
    var list = [];
    if (!sessionObj || !Array.isArray(sessionObj.queue) || typeof sessionObj.index !== 'number') return list;
    var offsets = [1, 2, -1];
    for (var i = 0; i < offsets.length; i++) {
      var idx = sessionObj.index + offsets[i];
      if (idx >= 0 && idx < sessionObj.queue.length) {
        var nt = sessionObj.queue[idx];
        if (nt && nt.title) {
          list.push({
            ref: nt.ref ? String(nt.ref) : '',
            title: nt.title || '',
            artist: nt.artist || '',
            album: nt.album || '',
            cover: (nt.cover_url || nt.cover_small_url || '')
          });
        }
      }
    }
    return list;
  }

  function getSavedVolume() {
    try {
      if (activeAudio && typeof activeAudio.volume === 'number') return activeAudio.volume;
      var v = parseFloat(localStorage.getItem('hm-listen-volume'));
      if (isFinite(v) && v >= 0 && v <= 1) return v;
    } catch (e) {}
    return 1.0;
  }

  function maybeFetchLocalCover(url) {
    if (!url || isPublicCover(url) || url === lastFetchedLocalCover) return;
    lastFetchedLocalCover = url;
    try {
      fetch(url, { credentials: 'include' })
        .then(function(r) { return r.ok ? r.blob() : null; })
        .then(function(b) {
          if (!b) return;
          var fr = new FileReader();
          fr.onloadend = function() {
            try {
              if (typeof fr.result === 'string' && window.chrome && window.chrome.webview) {
                window.chrome.webview.postMessage(JSON.stringify({
                  type: 'local_cover_data',
                  coverUrl: url,
                  dataUrl: fr.result
                }));
              }
            } catch (err) {}
          };
          fr.readAsDataURL(b);
        })
        .catch(function() {});
    } catch (e) {}
  }

  function emitState(force) {
    try {
      if (!window.chrome || !window.chrome.webview) return;
      var msMeta = (navigator.mediaSession && navigator.mediaSession.metadata) ? navigator.mediaSession.metadata : null;
      var metaTitle = msMeta && msMeta.title ? msMeta.title : '';
      var metaArtist = msMeta && msMeta.artist ? msMeta.artist : '';
      var found = findSessionInfo(metaTitle, metaArtist);
      var t = found ? found.track : null;

      var title = metaTitle || (t ? t.title : '');
      var artist = metaArtist || (t ? t.artist : '');
      var album = (msMeta && msMeta.album) ? msMeta.album : (t && t.album ? t.album : '');
      var ref = (t && t.ref) ? String(t.ref) : '';

      var tCover = (t && (t.cover_url || t.cover_small_url)) ? (t.cover_url || t.cover_small_url) : '';
      var msCover = (msMeta && msMeta.artwork && msMeta.artwork.length > 0 && msMeta.artwork[0].src) ? msMeta.artwork[0].src : '';
      var cover = isPublicCover(tCover) ? tCover : (isPublicCover(msCover) ? msCover : (msCover || tCover || ''));

      var hasAudio = !!(activeAudio && (activeAudio.currentSrc || activeAudio.src));
      var ended = !!(activeAudio && activeAudio.ended);
      var uiPlaying = isUiPlayingOrLoading();
      var hasTrack = !!((hasAudio || uiPlaying) && !ended && title);
      var playing = !!(hasTrack && ((activeAudio && !activeAudio.paused) || uiPlaying));

      if (hasTrack && cover && !isPublicCover(cover)) {
        maybeFetchLocalCover(cover);
      }

      var pos = (hasAudio && Number.isFinite(activeAudio.currentTime)) ? activeAudio.currentTime : 0;
      var dur = (hasAudio && Number.isFinite(activeAudio.duration) && activeAudio.duration > 0)
        ? activeAudio.duration
        : (t && Number.isFinite(t.duration_s) && t.duration_s > 0 ? t.duration_s : 0);
      var vol = getSavedVolume();

      var now = Date.now();
      var startEst = Math.round((now - pos * 1000) / 1000);
      var stateKey = [hasTrack ? 1 : 0, playing ? 1 : 0, ref, title, artist, album, cover, Math.round(dur), Math.round(vol * 100)].join('|');
      var drift = playing && lastStartEst > 0 ? Math.abs(startEst - lastStartEst) : 0;

      if (!force && stateKey === lastKey && drift < 3) return;
      lastKey = stateKey;
      lastStartEst = playing ? startEst : 0;

      window.chrome.webview.postMessage(JSON.stringify({
        type: 'discord_state',
        hasTrack: hasTrack,
        playing: playing,
        ref: ref,
        title: title || '',
        artist: artist || '',
        album: album || '',
        cover: cover || '',
        position: pos,
        duration: dur,
        volume: vol,
        capturedAtMs: now,
        preload: found ? collectUpcoming(found.session) : []
      }));
    } catch (e) {}
  }

  function injectDesktopCss() {
    if (document.getElementById('hm-desktop-style') || !document.head) return;
    var st = document.createElement('style');
    st.id = 'hm-desktop-style';
    st.textContent = [
      '.hm-bottom-row .hm-orig-nav { display: none !important; }',
      '.hm-bottom-row { padding-left: 12px !important; padding-right: 12px !important; padding-bottom: 6px !important; }',
      '.hm-orig-play { order: 6 !important; }',
      '.hm-orig-close { order: 9 !important; }',
      '.hm-ext-btn { display: inline-flex; align-items: center; justify-content: center; width: 36px; height: 36px; border-radius: 9999px; flex-shrink: 0; color: rgba(255,255,255,0.9); background: transparent; border: none; cursor: pointer; transition: background-color 140ms ease, color 140ms ease, transform 100ms ease, opacity 140ms ease; }',
      '.hm-ext-btn:hover:not(:disabled) { background: rgba(255,255,255,0.12); color: #ffffff; }',
      '.hm-ext-btn:active:not(:disabled) { transform: scale(0.92); }',
      '.hm-ext-btn:disabled { opacity: 0.3; cursor: default; }',
      '.hm-ext-mini { width: 32px; height: 32px; color: rgba(255,255,255,0.62); margin-left: 2px; }'
    ].join('\n');
    document.head.appendChild(st);
  }

  function makeExtBtn(kind, title, pathD, onClick, extraCls) {
    var b = document.createElement('button');
    b.type = 'button';
    b.setAttribute('data-hm-ext', kind);
    b.title = title;
    b.className = 'hm-ext-btn' + (extraCls ? (' ' + extraCls) : '');
    var svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('width', kind === 'mini' ? '18' : '20');
    svg.setAttribute('height', kind === 'mini' ? '18' : '20');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('fill', 'none');
    svg.setAttribute('stroke', 'currentColor');
    svg.setAttribute('stroke-width', '2');
    svg.setAttribute('stroke-linecap', 'round');
    svg.setAttribute('stroke-linejoin', 'round');
    svg.setAttribute('aria-hidden', 'true');
    var p = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    p.setAttribute('d', pathD);
    svg.appendChild(p);
    b.appendChild(svg);
    b.addEventListener('click', function(ev) {
      ev.preventDefault();
      ev.stopPropagation();
      onClick();
    });
    return b;
  }

  function enhanceMiniPlayerUi() {
    uiQueued = false;
    try {
      injectDesktopCss();
      var region = document.querySelector('[role=""region""][aria-label=""Прослушивание""]');
      if (!region) return;
      var origClose = region.querySelector('button[aria-label=""Закрыть плеер""]');
      var range = region.querySelector('input[aria-label=""Перемотка""]');
      if (!origClose || !range) return;
      var topRow = origClose.parentElement;
      var bottomRow = range.parentElement;
      if (!topRow || !bottomRow) return;

      var origPrev = bottomRow.querySelector('button[aria-label=""Предыдущий трек""], button[aria-label=""Сначала""]');
      var origNext = bottomRow.querySelector('button[aria-label=""Следующий трек""]');
      var origPlay = topRow.querySelector('button[aria-label=""Пауза""], button[aria-label=""Слушать""], button[aria-label=""Повторить""]');
      if (!origPrev || !origNext || !origPlay) return;

      topRow.classList.add('hm-top-row');
      bottomRow.classList.add('hm-bottom-row');
      origPlay.classList.add('hm-orig-play');
      origClose.classList.add('hm-orig-close');
      origPrev.classList.add('hm-orig-nav');
      origNext.classList.add('hm-orig-nav');

      var children = topRow.children;
      for (var i = 0; i < children.length; i++) {
        var el = children[i];
        if (el.getAttribute && el.getAttribute('data-hm-ext')) continue;
        if (el === origPlay || el === origClose) continue;
        var aria = el.getAttribute ? (el.getAttribute('aria-label') || '') : '';
        if (el.tagName === 'A' || (el.className && String(el.className).indexOf('flex-1') >= 0)) {
          el.style.order = '1';
        } else if (el.querySelector && el.querySelector('input[aria-label=""Громкость""]')) {
          el.style.order = '2';
        } else if (aria.indexOf('Ещё:') === 0) {
          el.style.order = '3';
        } else {
          el.style.order = '4';
        }
      }

      if (!topRow.querySelector('[data-hm-ext=""prev""]')) {
        var bPrev = makeExtBtn('prev', 'Предыдущий трек', 'M18 5v14l-9-7 9-7ZM6 5v14', function() {
          var p = bottomRow.querySelector('button[aria-label=""Предыдущий трек""], button[aria-label=""Сначала""]');
          if (p) p.click();
        });
        bPrev.style.order = '5';
        topRow.appendChild(bPrev);

        var bNext = makeExtBtn('next', 'Следующий трек', 'M6 5v14l9-7-9-7Zm12 0v14', function() {
          var n = bottomRow.querySelector('button[aria-label=""Следующий трек""]');
          if (n && !n.disabled) n.click();
        });
        bNext.style.order = '7';
        topRow.appendChild(bNext);

        var bMini = makeExtBtn('mini', 'Компактный мини-плеер (Ctrl+Alt+M)', 'M3 5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5Zm9 7h7v5h-7v-5Z', function() {
          if (window.chrome && window.chrome.webview) {
            window.chrome.webview.postMessage(JSON.stringify({ type: 'open_mini' }));
          }
        }, 'hm-ext-mini');
        bMini.style.order = '8';
        topRow.appendChild(bMini);
      }

      var extPrev = topRow.querySelector('[data-hm-ext=""prev""]');
      var extNext = topRow.querySelector('[data-hm-ext=""next""]');
      if (extPrev) {
        extPrev.disabled = !!origPrev.disabled;
        extPrev.title = origPrev.getAttribute('aria-label') || 'Предыдущий трек';
      }
      if (extNext) {
        extNext.disabled = !!origNext.disabled;
      }
    } catch (e) {}
  }

  function scheduleEnhance() {
    if (uiQueued) return;
    uiQueued = true;
    if (typeof requestAnimationFrame === 'function') requestAnimationFrame(enhanceMiniPlayerUi);
    else setTimeout(enhanceMiniPlayerUi, 16);
  }

  window.__hmControl = function(action, arg) {
    try {
      var region = document.querySelector('[role=""region""][aria-label=""Прослушивание""]');
      var root = region || document;
      if (action === 'next') {
        var n = root.querySelector('button[aria-label=""Следующий трек""]') || document.querySelector('button[aria-label=""Следующий трек""]');
        if (n && !n.disabled) n.click();
      } else if (action === 'prev') {
        var p = root.querySelector('button[aria-label=""Предыдущий трек""], button[aria-label=""Сначала""]') || document.querySelector('button[aria-label=""Предыдущий трек""], button[aria-label=""Сначала""]');
        if (p) p.click();
      } else if (action === 'toggle') {
        var t = root.querySelector('button[aria-label=""Пауза""], button[aria-label=""Слушать""], button[aria-label=""Повторить""]') || document.querySelector('button[aria-label=""Пауза""], button[aria-label=""Слушать""], button[aria-label=""Повторить""]');
        if (t) t.click();
        else if (activeAudio) {
          if (activeAudio.paused) activeAudio.play().catch(function(){});
          else activeAudio.pause();
        }
      } else if (action === 'pause') {
        var ps = root.querySelector('button[aria-label=""Пауза""]') || document.querySelector('button[aria-label=""Пауза""]');
        if (ps) ps.click();
        else if (activeAudio && !activeAudio.paused) activeAudio.pause();
      } else if (action === 'seek') {
        var sec = Number(arg);
        if (!isFinite(sec) || !activeAudio) return;
        var dur = (isFinite(activeAudio.duration) && activeAudio.duration > 0) ? activeAudio.duration : 0;
        if (dur <= 0) return;
        if (sec < 0) sec = 0;
        if (sec > dur - 0.15) sec = Math.max(0, dur - 0.15);
        activeAudio.currentTime = sec;
      } else if (action === 'volume') {
        var vol = Number(arg);
        if (!isFinite(vol)) return;
        if (vol < 0) vol = 0;
        if (vol > 1) vol = 1;
        var pct = String(Math.round(vol * 100));
        var volInput = document.querySelector('input[aria-label=""Громкость""]');
        if (volInput) {
          var nativeSetter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value');
          if (nativeSetter && nativeSetter.set) nativeSetter.set.call(volInput, pct);
          else volInput.value = pct;
          if (volInput._valueTracker) volInput._valueTracker.setValue('');
          volInput.dispatchEvent(new Event('input', { bubbles: true }));
          volInput.dispatchEvent(new Event('change', { bubbles: true }));
        } else {
          if (activeAudio) activeAudio.volume = vol;
          try { localStorage.setItem('hm-listen-volume', String(vol)); } catch (e) {}
        }
        scheduleEmit(false, 10);
      }
    } catch (e) {}
  };

  document.addEventListener('keydown', function(e) {
    try {
      if (e.defaultPrevented) return;
      var ae = document.activeElement;
      var tag = ae && ae.tagName ? ae.tagName.toUpperCase() : '';
      var isInput = (tag === 'INPUT' && ae.type !== 'range') || tag === 'TEXTAREA' || tag === 'SELECT' || (ae && ae.isContentEditable);
      if (isInput) return;

      if (e.altKey && !e.ctrlKey && e.key === 'ArrowRight') {
        e.preventDefault();
        window.__hmControl('next');
      } else if (e.altKey && !e.ctrlKey && e.key === 'ArrowLeft') {
        e.preventDefault();
        window.__hmControl('prev');
      } else if (!e.ctrlKey && !e.altKey && !e.metaKey && e.code === 'Space') {
        if (tag === 'BUTTON' || tag === 'A') return;
        if (document.querySelector('[role=""region""][aria-label=""Прослушивание""]') || activeAudio) {
          e.preventDefault();
          window.__hmControl('toggle');
        }
      }
    } catch (err) {}
  });

  function startObserver() {
    scheduleEnhance();
    if (!document.body || typeof MutationObserver === 'undefined') return;
    var mo = new MutationObserver(scheduleEnhance);
    mo.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['disabled', 'aria-label'] });
  }
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', startObserver);
  } else {
    startObserver();
  }

  function attach(a) {
    if (!a || a.__hmAttached) return;
    a.__hmAttached = true;
    activeAudio = a;
    ['play', 'playing', 'seeked'].forEach(function(ev) {
      a.addEventListener(ev, function() {
        if (pauseTimer) { clearTimeout(pauseTimer); pauseTimer = 0; }
        scheduleEmit(true, 0);
      });
    });
    a.addEventListener('volumechange', function() {
      scheduleEmit(false, 25);
    });
    ['pause', 'ended', 'emptied'].forEach(function(ev) {
      a.addEventListener(ev, function() {
        if (emitTimer) { clearTimeout(emitTimer); emitTimer = 0; }
        if (pauseTimer) clearTimeout(pauseTimer);
        pauseTimer = setTimeout(function() {
          pauseTimer = 0;
          if (ev !== 'ended' && isUiPlayingOrLoading()) return;
          emitState(true);
        }, 120);
      });
    });
  }

  window.Audio = function(src) {
    var a = arguments.length ? new OrigAudio(src) : new OrigAudio();
    attach(a);
    return a;
  };
  window.Audio.prototype = OrigAudio.prototype;
  try { Object.setPrototypeOf(window.Audio, OrigAudio); } catch (e) {}

  try {
    var origPlay = HTMLMediaElement.prototype.play;
    HTMLMediaElement.prototype.play = function() {
      if (this instanceof HTMLAudioElement) {
        attach(this);
        if (pauseTimer) { clearTimeout(pauseTimer); pauseTimer = 0; }
      }
      return origPlay.apply(this, arguments);
    };
  } catch (e) {}

  try {
    if (typeof MediaSession !== 'undefined') {
      var desc = Object.getOwnPropertyDescriptor(MediaSession.prototype, 'metadata');
      if (desc && desc.set && desc.configurable) {
        Object.defineProperty(MediaSession.prototype, 'metadata', {
          get: desc.get,
          set: function(val) {
            desc.set.call(this, val);
            if (pauseTimer) { clearTimeout(pauseTimer); pauseTimer = 0; }
            scheduleEmit(true, 0);
          },
          configurable: true
        });
      }
    }
  } catch (e) {}

  setInterval(function() { emitState(false); }, 500);
  window.addEventListener('beforeunload', function() {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(JSON.stringify({
          type: 'discord_state', hasTrack: false, playing: false, ref: '', title: '', artist: '', album: '', cover: '', position: 0, duration: 0, capturedAtMs: 0
        }));
      }
    } catch (e) {}
  });
})();";

        private readonly string _appDir;
        private readonly string _userDataDir;
        private readonly string _windowCfgPath;
        private readonly AppConfig _cfg;
        private readonly WebView2 _webView;
        private readonly DiscordPresenceClient _discord;
        private readonly MiniPlayerForm _miniPlayer;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly NotifyIcon _trayIcon;
        private readonly EventWaitHandle _showEvent;
        private readonly Thread _showListener;

        private bool _startingServer;
        private bool _allowExit;
        private bool _shuttingDown;
        private bool _restoring;
        private bool _mediaHotkeysRegistered;
        private bool _globalHotkeysRegistered;
        private FormWindowState _lastNonMinimizedState = FormWindowState.Normal;

        public MainForm(EventWaitHandle showEvent)
        {
            _appDir = AppDomain.CurrentDomain.BaseDirectory;
            _userDataDir = Path.Combine(_appDir, "userdata");
            _windowCfgPath = Path.Combine(_userDataDir, "window.txt");
            Directory.CreateDirectory(_userDataDir);

            _showEvent = showEvent;
            _cfg = AppConfig.Load(_appDir);
            _discord = new DiscordPresenceClient(_cfg, _userDataDir);

            Text = "HomeMusic";
            BackColor = Color.FromArgb(14, 24, 18);
            MinimumSize = new Size(480, 560);

            string resolvedLogoPng = "";
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                string[] pngCandidates = new string[]
                {
                    Path.Combine(_appDir, "homemusic.png"),
                    Path.Combine(_appDir, @"assets\homemusic.png"),
                    !string.IsNullOrEmpty(_cfg.ServerDir) ? Path.Combine(_cfg.ServerDir, @"web\public\icons\icon-512.png") : ""
                };
                foreach (string png in pngCandidates)
                {
                    if (!string.IsNullOrEmpty(png) && File.Exists(png))
                    {
                        resolvedLogoPng = png;
                        if (Icon == null)
                        {
                            using (Bitmap bmp = new Bitmap(png))
                            using (Bitmap resized = new Bitmap(bmp, new Size(64, 64)))
                            {
                                Icon = Icon.FromHandle(resized.GetHicon());
                            }
                        }
                        break;
                    }
                }
            }
            catch
            {
            }

            _miniPlayer = new MiniPlayerForm(_userDataDir, resolvedLogoPng);
            if (Icon != null) _miniPlayer.Icon = Icon;
            _miniPlayer.CommandRequested += delegate(string cmd, double arg)
            {
                SendPlayerCommand(cmd, arg);
            };
            _miniPlayer.ExpandRequested += delegate
            {
                _miniPlayer.Hide();
                RestoreFromTray();
            };

            _discord.CoverResolved += delegate(string key, string url)
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        _miniPlayer.UpdateResolvedCover(key, url);
                    });
                }
                catch
                {
                }
            };

            RestoreWindowBounds();

            ContextMenuStrip trayMenu = new ContextMenuStrip();
            ToolStripMenuItem exitItem = new ToolStripMenuItem("Закрыть");
            exitItem.Click += delegate { ExitCompletely(); };
            trayMenu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = Icon != null ? Icon : SystemIcons.Application;
            _trayIcon.Text = "HomeMusic";
            _trayIcon.ContextMenuStrip = trayMenu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) RestoreFromTray();
            };

            _webView = new WebView2();
            _webView.Dock = DockStyle.Fill;
            _webView.DefaultBackgroundColor = Color.FromArgb(14, 24, 18);
            Controls.Add(_webView);

            Load += MainForm_Load;
            Resize += MainForm_Resize;
            FormClosing += MainForm_FormClosing;

            _showListener = new Thread(ShowEventLoop);
            _showListener.IsBackground = true;
            _showListener.Name = "TrayShowListener";
            _showListener.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int useDark = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, 20, ref useDark, sizeof(int));
            }
            catch
            {
            }
            RegisterGlobalHotkeys();
        }

        private void RegisterGlobalHotkeys()
        {
            if (_globalHotkeysRegistered || !IsHandleCreated) return;
            try
            {
                NativeMethods.RegisterHotKey(Handle, 10, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Right);
                NativeMethods.RegisterHotKey(Handle, 11, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Left);
                NativeMethods.RegisterHotKey(Handle, 12, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.Down);
                NativeMethods.RegisterHotKey(Handle, 13, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, (uint)Keys.M);
                _globalHotkeysRegistered = true;
            }
            catch
            {
            }
        }

        private void SetMediaHotkeysActive(bool active)
        {
            if (!IsHandleCreated || IsDisposed) return;
            if (active && !_mediaHotkeysRegistered)
            {
                try
                {
                    NativeMethods.RegisterHotKey(Handle, 1, MOD_NOREPEAT, VK_MEDIA_NEXT_TRACK);
                    NativeMethods.RegisterHotKey(Handle, 2, MOD_NOREPEAT, VK_MEDIA_PREV_TRACK);
                    NativeMethods.RegisterHotKey(Handle, 3, MOD_NOREPEAT, VK_MEDIA_PLAY_PAUSE);
                    NativeMethods.RegisterHotKey(Handle, 4, MOD_NOREPEAT, VK_MEDIA_STOP);
                    _mediaHotkeysRegistered = true;
                }
                catch
                {
                }
            }
            else if (!active && _mediaHotkeysRegistered)
            {
                try
                {
                    for (int id = 1; id <= 4; id++) NativeMethods.UnregisterHotKey(Handle, id);
                }
                catch
                {
                }
                _mediaHotkeysRegistered = false;
            }
        }

        private void UnregisterAllHotkeys()
        {
            if (!IsHandleCreated) return;
            SetMediaHotkeysActive(false);
            if (_globalHotkeysRegistered)
            {
                try
                {
                    for (int id = 10; id <= 13; id++) NativeMethods.UnregisterHotKey(Handle, id);
                }
                catch
                {
                }
                _globalHotkeysRegistered = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == 1 || id == 10) SendPlayerCommand("next", 0);
                else if (id == 2 || id == 11) SendPlayerCommand("prev", 0);
                else if (id == 3 || id == 12) SendPlayerCommand("toggle", 0);
                else if (id == 4) SendPlayerCommand("pause", 0);
                else if (id == 13) ToggleMiniMode();
                return;
            }
            base.WndProc(ref m);
        }

        private async void SendPlayerCommand(string action, double arg)
        {
            try
            {
                if (_webView == null || _webView.CoreWebView2 == null) return;
                string js = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "if (window.__hmControl) window.__hmControl('{0}', {1});",
                    action.Replace("'", ""),
                    arg);
                await _webView.CoreWebView2.ExecuteScriptAsync(js);
            }
            catch
            {
            }
        }

        private void OpenMiniPlayer()
        {
            if (_shuttingDown) return;
            SaveWindowBounds();
            HideToTray();
            _miniPlayer.ShowMini();
        }

        private void ToggleMiniMode()
        {
            if (_shuttingDown) return;
            if (_miniPlayer.Visible)
            {
                _miniPlayer.Hide();
                RestoreFromTray();
            }
            else
            {
                OpenMiniPlayer();
            }
        }

        private void ShowEventLoop()
        {
            while (!_shuttingDown && _showEvent != null)
            {
                try
                {
                    if (_showEvent.WaitOne())
                    {
                        if (_shuttingDown) break;
                        if (IsHandleCreated && !IsDisposed)
                        {
                            BeginInvoke((Action)RestoreFromTray);
                        }
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        private void HideToTray()
        {
            ShowInTaskbar = false;
            Hide();
        }

        private void RestoreFromTray()
        {
            if (_shuttingDown) return;
            _restoring = true;
            try
            {
                if (_miniPlayer != null && _miniPlayer.Visible) _miniPlayer.Hide();
                if (WindowState == FormWindowState.Minimized)
                {
                    WindowState = _lastNonMinimizedState;
                }
                ShowInTaskbar = true;
                if (!Visible) Show();
                Activate();
                try
                {
                    NativeMethods.ShowWindow(Handle, _lastNonMinimizedState == FormWindowState.Maximized ? 3 : 9);
                    NativeMethods.SetForegroundWindow(Handle);
                }
                catch
                {
                }
            }
            finally
            {
                _restoring = false;
            }
        }

        private void ExitCompletely()
        {
            _allowExit = true;
            Close();
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            if (_restoring) return;
            if (WindowState == FormWindowState.Minimized)
            {
                OpenMiniPlayer();
            }
            else if (Visible)
            {
                _lastNonMinimizedState = WindowState;
            }
        }

        private void RestoreWindowBounds()
        {
            Width = 1280;
            Height = 840;
            StartPosition = FormStartPosition.CenterScreen;

            if (!File.Exists(_windowCfgPath)) return;
            try
            {
                string[] parts = File.ReadAllText(_windowCfgPath).Trim().Split(',');
                if (parts.Length >= 5)
                {
                    int x = int.Parse(parts[0]);
                    int y = int.Parse(parts[1]);
                    int w = Math.Max(480, int.Parse(parts[2]));
                    int h = Math.Max(560, int.Parse(parts[3]));
                    bool max = parts[4] == "1";

                    Rectangle rect = new Rectangle(x, y, w, h);
                    Rectangle work = Screen.FromRectangle(rect).WorkingArea;
                    if (w > work.Width) w = work.Width;
                    if (h > work.Height) h = work.Height;
                    if (x < work.Left || x > work.Right - 100) x = work.Left + (work.Width - w) / 2;
                    if (y < work.Top || y > work.Bottom - 80) y = work.Top + (work.Height - h) / 2;

                    StartPosition = FormStartPosition.Manual;
                    Bounds = new Rectangle(x, y, w, h);
                    if (max)
                    {
                        _lastNonMinimizedState = FormWindowState.Maximized;
                        WindowState = FormWindowState.Maximized;
                    }
                }
            }
            catch
            {
            }
        }

        private void SaveWindowBounds()
        {
            try
            {
                Rectangle b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                if (b.Width < 200 || b.Height < 200) return;
                string line = string.Format("{0},{1},{2},{3},{4}",
                    b.X, b.Y, b.Width, b.Height,
                    _lastNonMinimizedState == FormWindowState.Maximized ? "1" : "0");
                File.WriteAllText(_windowCfgPath, line);
            }
            catch
            {
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                SaveWindowBounds();
                HideToTray();
                return;
            }

            _shuttingDown = true;
            UnregisterAllHotkeys();
            try
            {
                if (_showEvent != null) _showEvent.Set();
            }
            catch
            {
            }

            SaveWindowBounds();
            if (_miniPlayer != null) _miniPlayer.ForceClose();
            _discord.Dispose();

            try
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            catch
            {
            }

            try
            {
                if (_webView != null) _webView.Dispose();
            }
            catch
            {
            }
        }

        private async void MainForm_Load(object sender, EventArgs e)
        {
            try
            {
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, _userDataDir);
                await _webView.EnsureCoreWebView2Async(env);

                CoreWebView2 core = _webView.CoreWebView2;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.IsBuiltInErrorPageEnabled = true;

                core.NewWindowRequested += Core_NewWindowRequested;
                core.DocumentTitleChanged += Core_DocumentTitleChanged;
                core.WebMessageReceived += Core_WebMessageReceived;

                await core.AddScriptToExecuteOnDocumentCreatedAsync(DiscordBridgeScript);

                await StartServerAndLoadAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось инициализировать WebView2:\n" + ex.Message,
                    "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Error);
                _allowExit = true;
                Close();
            }
        }

        private void Core_DocumentTitleChanged(object sender, object e)
        {
            string title = _webView.CoreWebView2.DocumentTitle;
            if (string.IsNullOrWhiteSpace(title))
            {
                Text = "HomeMusic";
            }
            else if (title.IndexOf("HomeMusic", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Text = title;
            }
            else
            {
                Text = title + " — HomeMusic";
            }
        }

        private void Core_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            try
            {
                Uri uri = new Uri(e.Uri);
                if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                {
                    e.Handled = true;
                    _webView.CoreWebView2.Navigate(e.Uri);
                    return;
                }

                e.Handled = true;
                Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
            }
            catch
            {
            }
        }

        private void UpdateTrayUi(PlaybackSnapshot snap)
        {
            if (snap == null || !snap.HasTrack || string.IsNullOrWhiteSpace(snap.Title))
            {
                _trayIcon.Text = "HomeMusic";
                return;
            }

            string tip = (snap.Playing ? "▶ " : "⏸ ") + snap.Title;
            if (tip.Length > 63) tip = tip.Substring(0, 60) + "...";
            _trayIcon.Text = tip;
        }

        private async void Core_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string msg = e.TryGetWebMessageAsString();
                if (msg == "retry" && !_startingServer)
                {
                    await StartServerAndLoadAsync();
                    return;
                }

                if (!string.IsNullOrEmpty(msg) && msg[0] == '{')
                {
                    Dictionary<string, object> obj = _json.DeserializeObject(msg) as Dictionary<string, object>;
                    string msgType = (obj != null && obj.ContainsKey("type")) ? (obj["type"] as string ?? "") : "";
                    if (msgType == "open_mini")
                    {
                        OpenMiniPlayer();
                        return;
                    }
                    if (msgType == "local_cover_data")
                    {
                        string cUrl = obj.ContainsKey("coverUrl") ? (obj["coverUrl"] as string ?? "") : "";
                        string dataUrl = obj.ContainsKey("dataUrl") ? (obj["dataUrl"] as string ?? "") : "";
                        int comma = dataUrl.IndexOf(',');
                        if (!string.IsNullOrEmpty(cUrl) && comma > 0)
                        {
                            try
                            {
                                byte[] bytes = Convert.FromBase64String(dataUrl.Substring(comma + 1));
                                _miniPlayer.SetLocalCoverBytes(cUrl, bytes);
                            }
                            catch
                            {
                            }
                        }
                        return;
                    }
                    if (msgType == "discord_state")
                    {
                        PlaybackSnapshot snap = new PlaybackSnapshot();
                        snap.HasTrack = obj.ContainsKey("hasTrack") && obj["hasTrack"] is bool && (bool)obj["hasTrack"];
                        snap.Playing = obj.ContainsKey("playing") && obj["playing"] is bool && (bool)obj["playing"];
                        snap.TrackRef = obj.ContainsKey("ref") ? (obj["ref"] as string ?? "") : "";
                        snap.Title = obj.ContainsKey("title") ? (obj["title"] as string ?? "") : "";
                        snap.Artist = obj.ContainsKey("artist") ? (obj["artist"] as string ?? "") : "";
                        snap.Album = obj.ContainsKey("album") ? (obj["album"] as string ?? "") : "";
                        snap.CoverUrl = obj.ContainsKey("cover") ? (obj["cover"] as string ?? "") : "";
                        snap.Position = obj.ContainsKey("position") && obj["position"] != null ? Convert.ToDouble(obj["position"]) : 0.0;
                        snap.Duration = obj.ContainsKey("duration") && obj["duration"] != null ? Convert.ToDouble(obj["duration"]) : 0.0;
                        snap.Volume = obj.ContainsKey("volume") && obj["volume"] != null ? Convert.ToDouble(obj["volume"]) : 1.0;
                        snap.CapturedAtMs = obj.ContainsKey("capturedAtMs") && obj["capturedAtMs"] != null ? Convert.ToInt64(obj["capturedAtMs"]) : 0;

                        UpdateTrayUi(snap);
                        SetMediaHotkeysActive(snap.HasTrack);
                        _discord.UpdatePlayback(snap);
                        _miniPlayer.UpdateState(snap, _discord.PeekResolvedCover(snap));

                        if (obj.ContainsKey("preload"))
                        {
                            object[] preloadArr = obj["preload"] as object[];
                            if (preloadArr != null && preloadArr.Length > 0)
                            {
                                List<PlaybackSnapshot> upcoming = new List<PlaybackSnapshot>();
                                foreach (object pItem in preloadArr)
                                {
                                    Dictionary<string, object> pd = pItem as Dictionary<string, object>;
                                    if (pd == null) continue;
                                    PlaybackSnapshot ps = new PlaybackSnapshot();
                                    ps.TrackRef = pd.ContainsKey("ref") ? (pd["ref"] as string ?? "") : "";
                                    ps.Title = pd.ContainsKey("title") ? (pd["title"] as string ?? "") : "";
                                    ps.Artist = pd.ContainsKey("artist") ? (pd["artist"] as string ?? "") : "";
                                    ps.Album = pd.ContainsKey("album") ? (pd["album"] as string ?? "") : "";
                                    ps.CoverUrl = pd.ContainsKey("cover") ? (pd["cover"] as string ?? "") : "";
                                    upcoming.Add(ps);
                                }
                                _discord.PreloadCovers(upcoming);
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private bool IsHubHealthy()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_cfg.HubUrl + "healthz");
                req.Method = "GET";
                req.Timeout = 1200;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        private bool IsDockerReady()
        {
            string workDir = !string.IsNullOrEmpty(_cfg.ServerDir) && Directory.Exists(_cfg.ServerDir) ? _cfg.ServerDir : _appDir;
            int code = RunHidden(_cfg.DockerExe, "info", workDir, 5000);
            return code == 0;
        }

        private static int RunHidden(string exe, string args, string workDir, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.WorkingDirectory = workDir;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
        }

        private void ShowSplash(string status, bool showRetry)
        {
            string escaped = status.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            string retryBlock = showRetry
                ? "<button onclick=\"window.chrome.webview.postMessage('retry')\">Повторить</button>"
                : "<div class=\"spinner\"></div>";
            string html = "<!doctype html><html><head><meta charset=\"utf-8\"><style>"
                + "body{margin:0;height:100vh;display:flex;align-items:center;justify-content:center;"
                + "background:radial-gradient(circle at top,#143a24 0%,#0b130e 65%);color:#eef5f0;"
                + "font-family:'Segoe UI',system-ui,sans-serif;user-select:none;}"
                + ".box{text-align:center;max-width:440px;padding:32px;}"
                + "h1{margin:0 0 12px;font-size:28px;font-weight:600;letter-spacing:-0.02em;}"
                + "p{margin:0 0 24px;color:#9eb3a6;font-size:15px;line-height:1.45;}"
                + ".spinner{width:28px;height:28px;margin:0 auto;border:3px solid rgba(255,255,255,.15);"
                + "border-top-color:#29d173;border-radius:50%;animation:s .8s linear infinite;}"
                + "@keyframes s{to{transform:rotate(360deg);}}"
                + "button{background:#22c55e;color:#08120c;border:0;border-radius:10px;padding:10px 22px;"
                + "font-size:14px;font-weight:600;cursor:pointer;}"
                + "button:hover{background:#2fd66c;}"
                + "</style></head><body><div class=\"box\"><h1>HomeMusic</h1><p id=\"st\">"
                + escaped + "</p>" + retryBlock + "</div></body></html>";

            if (InvokeRequired)
            {
                BeginInvoke((Action)(delegate { _webView.NavigateToString(html); }));
            }
            else
            {
                _webView.NavigateToString(html);
            }
        }

        private void UpdateSplashStatus(string status)
        {
            string safe = status.Replace("\\", "\\\\").Replace("'", "\\'");
            string js = "var el=document.getElementById('st');if(el)el.textContent='" + safe + "';";
            if (InvokeRequired)
            {
                BeginInvoke((Action)(delegate
                {
                    if (_webView.CoreWebView2 != null) _webView.CoreWebView2.ExecuteScriptAsync(js);
                }));
            }
            else
            {
                if (_webView.CoreWebView2 != null) _webView.CoreWebView2.ExecuteScriptAsync(js);
            }
        }

        private async Task StartServerAndLoadAsync()
        {
            if (_startingServer) return;
            _startingServer = true;
            try
            {
                bool quickReady = await Task.Run((Func<bool>)IsHubHealthy);
                if (quickReady)
                {
                    _webView.CoreWebView2.Navigate(_cfg.HubUrl);
                    return;
                }

                ShowSplash("Проверяю состояние Docker и сервера HomeMusic...", false);

                string errorMsg = await Task.Run((Func<string>)(delegate
                {
                    if (string.IsNullOrEmpty(_cfg.ServerDir) || !File.Exists(Path.Combine(_cfg.ServerDir, "docker-compose.yml")))
                    {
                        return "Не найдена папка сервера HomeMusic (docker-compose.yml). Укажите serverDir в homemusic.json.";
                    }

                    if (!IsDockerReady())
                    {
                        UpdateSplashStatus("Запуск Docker Desktop...");
                        if (string.IsNullOrEmpty(_cfg.DockerDesktopExe) || !File.Exists(_cfg.DockerDesktopExe))
                        {
                            return "Не найден Docker Desktop. Запустите Docker вручную или укажите dockerDesktopExe в homemusic.json.";
                        }
                        Process.Start(new ProcessStartInfo(_cfg.DockerDesktopExe) { UseShellExecute = true });

                        int waited = 0;
                        while (!IsDockerReady())
                        {
                            Thread.Sleep(2500);
                            waited += 2500;
                            if (waited >= 240000)
                            {
                                return "Docker Desktop не запустился за 4 минуты.";
                            }
                        }
                    }

                    UpdateSplashStatus("Запуск сервисов HomeMusic...");
                    int upCode = RunHidden(_cfg.DockerExe, "compose up -d", _cfg.ServerDir, 120000);
                    if (upCode != 0)
                    {
                        return "Не удалось запустить контейнеры (docker compose up -d).";
                    }

                    UpdateSplashStatus("Ожидание ответа Хаба...");
                    int hubWait = 0;
                    while (!IsHubHealthy())
                    {
                        Thread.Sleep(1500);
                        hubWait += 1500;
                        if (hubWait >= 120000)
                        {
                            return "Хаб не ответил за 2 минуты.";
                        }
                    }

                    return null;
                }));

                if (errorMsg == null)
                {
                    _webView.CoreWebView2.Navigate(_cfg.HubUrl);
                }
                else
                {
                    ShowSplash(errorMsg, true);
                }
            }
            finally
            {
                _startingServer = false;
            }
        }
    }

    static class Program
    {
        private const string ShowEventName = @"Local\HomeMusicShowWindowEvent";

        [STAThread]
        static void Main()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            }
            catch
            {
            }
            try
            {
                NativeMethods.SetCurrentProcessExplicitAppUserModelID("HomeMusic.DesktopApp");
            }
            catch
            {
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\HomeMusicDesktopAppMutex", out createdNew))
            {
                if (!createdNew)
                {
                    if (SignalExistingInstance() || ActivateExistingInstance())
                    {
                        return;
                    }
                }

                EventWaitHandle showEvent = null;
                try
                {
                    showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                }
                catch
                {
                }

                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm(showEvent));
                }
                catch (Exception ex)
                {
                    try
                    {
                        string logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "userdata");
                        Directory.CreateDirectory(logDir);
                        File.AppendAllText(Path.Combine(logDir, "app.log"),
                            DateTime.Now.ToString("s") + " " + ex.ToString() + Environment.NewLine);
                    }
                    catch
                    {
                    }
                    MessageBox.Show("Ошибка запуска HomeMusic:\n" + ex.Message,
                        "HomeMusic", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    if (showEvent != null)
                    {
                        try { showEvent.Dispose(); } catch { }
                    }
                }
            }
        }

        private static bool SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                {
                    ev.Set();
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool ActivateExistingInstance()
        {
            try
            {
                Process current = Process.GetCurrentProcess();
                Process[] procs = Process.GetProcessesByName(current.ProcessName);
                foreach (Process p in procs)
                {
                    if (p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero)
                    {
                        if (NativeMethods.IsIconic(p.MainWindowHandle))
                        {
                            NativeMethods.ShowWindow(p.MainWindowHandle, 9);
                        }
                        NativeMethods.SetForegroundWindow(p.MainWindowHandle);
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }
    }
}
