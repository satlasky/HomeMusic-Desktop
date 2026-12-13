using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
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
    }

    public class AppConfig
    {
        public string ServerDir = "";
        public string HubUrl = "http://localhost:8080/";
        public string DockerExe = "";
        public string DockerDesktopExe = "";
        public string DiscordClientId = "";
        public string FallbackCoverUrl = "https://raw.githubusercontent.com/justman-1/HomeMusic-public/master/web/public/icons/icon-512.png";
        public string PauseBadgeUrl = "https://raw.githubusercontent.com/satlasky/HomeMusic-Desktop/main/assets/pause.png";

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
                        if (d.ContainsKey("pauseBadgeUrl") && d["pauseBadgeUrl"] is string && !string.IsNullOrWhiteSpace((string)d["pauseBadgeUrl"]))
                        {
                            cfg.PauseBadgeUrl = ((string)d["pauseBadgeUrl"]).Trim();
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
        public string Title;
        public string Artist;
        public string Album;
        public string CoverUrl;
        public double Position;
        public double Duration;
    }

    public sealed class DiscordPresenceClient : IDisposable
    {
        private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        private readonly string _clientId;
        private readonly string _fallbackCoverUrl;
        private readonly string _pauseBadgeUrl;
        private readonly string _logPath;
        private readonly int _pid;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly object _stateLock = new object();
        private readonly object _pipeLock = new object();
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);
        private readonly ConcurrentDictionary<string, string> _coverCache = new ConcurrentDictionary<string, string>();
        private readonly ConcurrentDictionary<string, byte> _coverInflight = new ConcurrentDictionary<string, byte>();
        private readonly Thread _worker;

        private volatile bool _disposed;
        private PlaybackSnapshot _desired;
        private NamedPipeClientStream _pipe;
        private DateTime _lastConnectAttemptUtc = DateTime.MinValue;

        private string _waitCoverKey = "";
        private DateTime _waitCoverUntilUtc = DateTime.MinValue;
        private DateTime _lastRpcSendUtc = DateTime.MinValue;

        private bool _lastSentActive;
        private bool _lastSentPlaying;
        private string _lastSentTitle = "";
        private string _lastSentArtist = "";
        private string _lastSentAlbum = "";
        private string _lastSentCover = "";
        private long _lastSentStartSec;
        private long _lastSentEndSec;
        private long _lastSentPausedPosSec;

        public DiscordPresenceClient(AppConfig cfg, string logDir)
        {
            _pid = Process.GetCurrentProcess().Id;
            _clientId = (cfg.DiscordClientId ?? "").Trim();
            _fallbackCoverUrl = cfg.FallbackCoverUrl;
            _pauseBadgeUrl = cfg.PauseBadgeUrl;
            _logPath = Path.Combine(logDir, "rpc.log");

            if (!string.IsNullOrEmpty(_clientId))
            {
                _worker = new Thread(WorkerLoop);
                _worker.IsBackground = true;
                _worker.Name = "DiscordRpcWorker";
                _worker.Start();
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
            if (_disposed || snapshot == null || string.IsNullOrEmpty(_clientId)) return;
            lock (_stateLock)
            {
                _desired = snapshot;
            }

            if (snapshot.HasTrack && !IsPublicHttpUrl(snapshot.CoverUrl))
            {
                EnsureCoverLookup(snapshot.Artist, snapshot.Title);
            }

            _signal.Set();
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

        private string ResolveCoverUrl(string rawCover, string artist, string title, out bool lookupPending)
        {
            lookupPending = false;
            if (IsPublicHttpUrl(rawCover)) return rawCover;
            string key = ((artist ?? "") + "|" + (title ?? "")).ToLowerInvariant();
            string cached;
            if (_coverCache.TryGetValue(key, out cached))
            {
                return !string.IsNullOrEmpty(cached) ? cached : _fallbackCoverUrl;
            }
            lookupPending = _coverInflight.ContainsKey(key);
            return _fallbackCoverUrl;
        }

        private void EnsureCoverLookup(string artist, string title)
        {
            string cleanTitle = (title ?? "").Trim();
            string cleanArtist = (artist ?? "").Trim();
            if (string.IsNullOrEmpty(cleanTitle)) return;

            string key = (cleanArtist + "|" + cleanTitle).ToLowerInvariant();
            if (_coverCache.ContainsKey(key)) return;
            if (!_coverInflight.TryAdd(key, 1)) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string found = FetchItunesCover(cleanArtist, cleanTitle);
                    _coverCache[key] = found ?? "";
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

        private string FetchItunesCover(string artist, string title)
        {
            try
            {
                string query = Uri.EscapeDataString((artist + " " + title).Trim());
                string url = "https://itunes.apple.com/search?term=" + query + "&media=music&entity=song&limit=1";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 1800;
                req.ReadWriteTimeout = 1800;
                req.UserAgent = "HomeMusic/1.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    string body = sr.ReadToEnd();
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
            }
            catch
            {
                return null;
            }
        }

        private void WorkerLoop()
        {
            while (!_disposed)
            {
                int waitMs = 2000;
                if (_waitCoverUntilUtc > DateTime.UtcNow)
                {
                    waitMs = Math.Max(20, Math.Min(250, (int)(_waitCoverUntilUtc - DateTime.UtcNow).TotalMilliseconds));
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

            bool hasActiveTrack = snap.HasTrack && !string.IsNullOrWhiteSpace(snap.Title);

            if (_pipe == null || !_pipe.IsConnected)
            {
                if (!hasActiveTrack && !_lastSentActive) return;
                if ((DateTime.UtcNow - _lastConnectAttemptUtc).TotalSeconds < 2.0) return;
                _lastConnectAttemptUtc = DateTime.UtcNow;
                if (!ConnectAndHandshake()) return;
            }

            if (!hasActiveTrack)
            {
                _waitCoverKey = "";
                _waitCoverUntilUtc = DateTime.MinValue;
                if (_lastSentActive)
                {
                    SendClear();
                }
                return;
            }

            string rawTitle = (snap.Title ?? "").Trim();
            string rawArtist = string.IsNullOrWhiteSpace(snap.Artist) ? "Unknown Artist" : snap.Artist.Trim();
            string rawAlbum = string.IsNullOrWhiteSpace(snap.Album) ? "HomeMusic" : snap.Album.Trim();

            bool lookupPending;
            string cover = ResolveCoverUrl(snap.CoverUrl, rawArtist, rawTitle, out lookupPending);

            // Wait up to 220ms ONLY once per uncached local track so cover + metadata go in 1 packet instead of 2 bursts.
            string coverKey = rawArtist.ToLowerInvariant() + "|" + rawTitle.ToLowerInvariant();
            if (coverKey != _waitCoverKey)
            {
                _waitCoverKey = coverKey;
                _waitCoverUntilUtc = lookupPending ? DateTime.UtcNow.AddMilliseconds(220) : DateTime.MinValue;
            }
            if (lookupPending && DateTime.UtcNow < _waitCoverUntilUtc)
            {
                return;
            }
            _waitCoverUntilUtc = DateTime.MinValue;

            long posSec = (long)Math.Round(Math.Max(0.0, snap.Position));
            long durSec = snap.Duration > 0.5 ? (long)Math.Round(snap.Duration) : 0;

            if (snap.Playing)
            {
                string title = FitRpcText(rawTitle, "HomeMusic");
                string artist = FitRpcText(rawArtist, "Unknown Artist");
                string album = FitRpcText(rawAlbum, "HomeMusic");

                long nowSec = (long)(DateTime.UtcNow - UnixEpoch).TotalSeconds;
                long startSec = nowSec - posSec;
                long endSec = durSec > 0 ? (startSec + durSec) : 0;

                bool sameTrack = _lastSentActive && _lastSentPlaying && _lastSentTitle == title && _lastSentArtist == artist;

                // If only a late iTunes cover arrived within <4s of sending the track, skip spamming a 2nd packet right away.
                bool coverOnlyChange = sameTrack && _lastSentCover != cover && Math.Abs(startSec - _lastSentStartSec) <= 2 && Math.Abs(endSec - _lastSentEndSec) <= 4;
                if (coverOnlyChange && (DateTime.UtcNow - _lastRpcSendUtc).TotalSeconds < 4.0)
                {
                    return;
                }

                bool changed = !_lastSentActive
                    || !_lastSentPlaying
                    || _lastSentTitle != title
                    || _lastSentArtist != artist
                    || _lastSentAlbum != album
                    || _lastSentCover != cover
                    || Math.Abs(startSec - _lastSentStartSec) > 2
                    || (endSec > 0 && _lastSentEndSec == 0)
                    || Math.Abs(endSec - _lastSentEndSec) > 4;

                if (!changed) return;

                SendPlayingActivity(title, artist, album, cover, startSec, endSec);
            }
            else
            {
                string posLabel = FormatTime(posSec) + (durSec > 0 ? " / " + FormatTime(durSec) : "");
                string barLine = durSec > 0
                    ? BuildFrozenProgressBar(posSec, durSec)
                    : ("⏸ На паузе · " + FormatTime(posSec));

                string title = FitRpcText("⏸ " + rawTitle, "⏸ HomeMusic");
                string artist = FitRpcText(rawArtist, "Unknown Artist");
                string line3 = FitRpcText(barLine, "На паузе");

                bool changed = !_lastSentActive
                    || _lastSentPlaying
                    || _lastSentTitle != title
                    || _lastSentArtist != artist
                    || _lastSentAlbum != line3
                    || _lastSentCover != cover
                    || Math.Abs(posSec - _lastSentPausedPosSec) > 1;

                if (!changed) return;

                SendPausedActivity(title, artist, line3, cover, posLabel, posSec);
            }
        }

        private static string BuildFrozenProgressBar(long posSec, long durSec)
        {
            if (durSec <= 0) return "⏸ " + FormatTime(posSec);
            if (posSec < 0) posSec = 0;
            if (posSec > durSec) posSec = durSec;

            const int slots = 13;
            int knob = (int)Math.Round(((double)posSec / (double)durSec) * (slots - 1));
            if (knob < 0) knob = 0;
            if (knob >= slots) knob = slots - 1;

            StringBuilder sb = new StringBuilder();
            sb.Append(FormatTime(posSec));
            sb.Append(' ');
            for (int i = 0; i < slots; i++)
            {
                if (i == knob) sb.Append('●');
                else if (i < knob) sb.Append('━');
                else sb.Append('─');
            }
            sb.Append(' ');
            sb.Append(FormatTime(durSec));
            return sb.ToString();
        }

        private static string FormatTime(long totalSeconds)
        {
            if (totalSeconds < 0) totalSeconds = 0;
            long mins = totalSeconds / 60;
            long secs = totalSeconds % 60;
            return string.Format("{0:00}:{1:00}", mins, secs);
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

        private void SendPlayingActivity(string title, string artist, string album, string cover, long startSec, long endSec)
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
            _lastRpcSendUtc = DateTime.UtcNow;
            Log(string.Format("PLAY ({0}ms) title={1} dur={2} reply={3}",
                sw.ElapsedMilliseconds, title, endSec - startSec,
                reply != null && reply.IndexOf("ERROR", StringComparison.Ordinal) >= 0 ? reply : "OK"));

            _lastSentActive = true;
            _lastSentPlaying = true;
            _lastSentTitle = title;
            _lastSentArtist = artist;
            _lastSentAlbum = album;
            _lastSentCover = cover;
            _lastSentStartSec = startSec;
            _lastSentEndSec = endSec;
            _lastSentPausedPosSec = 0;
        }

        private void SendPausedActivity(string title, string artist, string line3, string cover, string posLabel, long posSec)
        {
            Dictionary<string, object> assets = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(cover)) assets["large_image"] = cover;
            assets["large_text"] = line3;
            if (!string.IsNullOrEmpty(_pauseBadgeUrl))
            {
                assets["small_image"] = _pauseBadgeUrl;
                assets["small_text"] = "На паузе (" + posLabel + ")";
            }

            Dictionary<string, object> activity = new Dictionary<string, object>();
            activity["type"] = 2;
            activity["status_display_type"] = 0;
            activity["details"] = title;
            activity["state"] = artist;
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
            _lastRpcSendUtc = DateTime.UtcNow;
            Log(string.Format("PAUSE ({0}ms) title={1} pos={2} reply={3}",
                sw.ElapsedMilliseconds, title, posLabel,
                reply != null && reply.IndexOf("ERROR", StringComparison.Ordinal) >= 0 ? reply : "OK"));

            _lastSentActive = true;
            _lastSentPlaying = false;
            _lastSentTitle = title;
            _lastSentArtist = artist;
            _lastSentAlbum = line3;
            _lastSentCover = cover;
            _lastSentStartSec = 0;
            _lastSentEndSec = 0;
            _lastSentPausedPosSec = posSec;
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
            _lastRpcSendUtc = DateTime.UtcNow;
            Log(string.Format("CLEAR ({0}ms)", sw.ElapsedMilliseconds));

            _lastSentActive = false;
            _lastSentPlaying = false;
            _lastSentTitle = "";
            _lastSentArtist = "";
            _lastSentAlbum = "";
            _lastSentCover = "";
            _lastSentStartSec = 0;
            _lastSentEndSec = 0;
            _lastSentPausedPosSec = 0;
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

    public class MainForm : Form
    {
        private const string DiscordBridgeScript = @"(function() {
  if (window.__hmDiscordHooked) return;
  window.__hmDiscordHooked = true;
  var OrigAudio = window.Audio;
  var activeAudio = null;
  var lastKey = '';
  var lastPos = -1;
  var lastPosTs = 0;
  var pauseTimer = 0;
  var emitTimer = 0;

  function scheduleEmit(force, delayMs) {
    if (emitTimer) clearTimeout(emitTimer);
    emitTimer = setTimeout(function() {
      emitTimer = 0;
      emitState(force);
    }, delayMs || 15);
  }

  function findSessionTrack(metaTitle) {
    try {
      var best = null;
      for (var i = 0; i < localStorage.length; i++) {
        var k = localStorage.key(i);
        if (!k || k.indexOf('hm-listen-session:') !== 0) continue;
        var raw = localStorage.getItem(k);
        if (!raw) continue;
        var s = JSON.parse(raw);
        if (!s || !Array.isArray(s.queue) || typeof s.index !== 'number') continue;
        var t = s.queue[s.index];
        if (!t || !t.title) continue;
        if (metaTitle && t.title === metaTitle) return t;
        if (!best) best = t;
      }
      return best;
    } catch (e) {
      return null;
    }
  }

  function emitState(force) {
    try {
      if (!window.chrome || !window.chrome.webview) return;
      var msMeta = (navigator.mediaSession && navigator.mediaSession.metadata) ? navigator.mediaSession.metadata : null;
      var metaTitle = msMeta && msMeta.title ? msMeta.title : '';
      var t = findSessionTrack(metaTitle);

      var title = metaTitle || (t ? t.title : '');
      var artist = (msMeta && msMeta.artist) ? msMeta.artist : (t ? t.artist : '');
      var album = (msMeta && msMeta.album) ? msMeta.album : (t && t.album ? t.album : '');
      var cover = '';
      if (msMeta && msMeta.artwork && msMeta.artwork.length > 0 && msMeta.artwork[0].src) {
        cover = msMeta.artwork[0].src;
      } else if (t && (t.cover_url || t.cover_small_url)) {
        cover = t.cover_url || t.cover_small_url || '';
      }

      var hasAudio = !!(activeAudio && (activeAudio.currentSrc || activeAudio.src));
      var ended = !!(activeAudio && activeAudio.ended);
      var hasTrack = !!(hasAudio && !ended && title);
      var playing = !!(hasTrack && !activeAudio.paused);
      var pos = (hasAudio && Number.isFinite(activeAudio.currentTime)) ? activeAudio.currentTime : 0;
      var dur = (hasAudio && Number.isFinite(activeAudio.duration) && activeAudio.duration > 0)
        ? activeAudio.duration
        : (t && Number.isFinite(t.duration_s) && t.duration_s > 0 ? t.duration_s : 0);

      var now = Date.now();
      var stateKey = [hasTrack ? 1 : 0, playing ? 1 : 0, title, artist, album, cover, Math.round(dur)].join('|');
      var drift = 0;
      if (playing && lastPos >= 0 && lastPosTs > 0) {
        var expected = lastPos + (now - lastPosTs) / 1000.0;
        drift = Math.abs(pos - expected);
      } else if (!playing && hasTrack && lastPos >= 0) {
        drift = Math.abs(pos - lastPos);
      }

      if (!force && stateKey === lastKey && drift < 1.5) return;
      lastKey = stateKey;
      lastPos = pos;
      lastPosTs = now;

      window.chrome.webview.postMessage(JSON.stringify({
        type: 'discord_state',
        hasTrack: hasTrack,
        playing: playing,
        title: title || '',
        artist: artist || '',
        album: album || '',
        cover: cover || '',
        position: pos,
        duration: dur
      }));
    } catch (e) {}
  }

  function attach(a) {
    if (!a || a.__hmAttached) return;
    a.__hmAttached = true;
    activeAudio = a;
    ['play', 'playing', 'seeked', 'loadedmetadata', 'durationchange'].forEach(function(ev) {
      a.addEventListener(ev, function() {
        if (pauseTimer) { clearTimeout(pauseTimer); pauseTimer = 0; }
        // Defer 15ms on 'play' so mediaSession.metadata and localStorage are already updated on track switches.
        if (ev === 'play') scheduleEmit(true, 15);
        else emitState(true);
      });
    });
    ['pause', 'ended', 'emptied'].forEach(function(ev) {
      a.addEventListener(ev, function() {
        // Delay 55ms so track switches (emptied/pause -> play in 1ms) do not emit a false pause/clear packet.
        if (pauseTimer) clearTimeout(pauseTimer);
        pauseTimer = setTimeout(function() {
          pauseTimer = 0;
          emitState(true);
        }, 55);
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
            emitState(true);
          },
          configurable: true
        });
      }
    }
  } catch (e) {}

  setInterval(function() { emitState(false); }, 300);
  window.addEventListener('beforeunload', function() {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(JSON.stringify({
          type: 'discord_state', hasTrack: false, playing: false, title: '', artist: '', album: '', cover: '', position: 0, duration: 0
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
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private readonly NotifyIcon _trayIcon;
        private readonly EventWaitHandle _showEvent;
        private readonly Thread _showListener;

        private bool _startingServer;
        private bool _allowExit;
        private bool _shuttingDown;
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
            MinimumSize = new Size(420, 560);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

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
            ShowInTaskbar = true;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = _lastNonMinimizedState;
            }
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

        private void ExitCompletely()
        {
            _allowExit = true;
            Close();
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray();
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
            try
            {
                if (_showEvent != null) _showEvent.Set();
            }
            catch
            {
            }

            SaveWindowBounds();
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
                    if (obj != null && obj.ContainsKey("type") && (obj["type"] as string) == "discord_state")
                    {
                        PlaybackSnapshot snap = new PlaybackSnapshot();
                        snap.HasTrack = obj.ContainsKey("hasTrack") && obj["hasTrack"] is bool && (bool)obj["hasTrack"];
                        snap.Playing = obj.ContainsKey("playing") && obj["playing"] is bool && (bool)obj["playing"];
                        snap.Title = obj.ContainsKey("title") ? (obj["title"] as string ?? "") : "";
                        snap.Artist = obj.ContainsKey("artist") ? (obj["artist"] as string ?? "") : "";
                        snap.Album = obj.ContainsKey("album") ? (obj["album"] as string ?? "") : "";
                        snap.CoverUrl = obj.ContainsKey("cover") ? (obj["cover"] as string ?? "") : "";
                        snap.Position = obj.ContainsKey("position") && obj["position"] != null ? Convert.ToDouble(obj["position"]) : 0.0;
                        snap.Duration = obj.ContainsKey("duration") && obj["duration"] != null ? Convert.ToDouble(obj["duration"]) : 0.0;

                        UpdateTrayUi(snap);
                        _discord.UpdatePlayback(snap);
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
