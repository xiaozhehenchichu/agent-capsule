using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

static partial class Capsule {
    internal const int BudgetMs = 8000;
    internal const int SlowMs = 2000;
    internal const long TokenLimit = 999999999999999L;

    internal static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    internal static readonly Dictionary<string, string> States = new Dictionary<string, string> {
        {"working", "会话执行中"},
        {"pending", "等待确认或后台任务"},
        {"reply", "会话已完成"},
        {"interrupted", "会话已中断"},
        {"error", "会话异常"},
        {"ended", "会话已结束"},
        {"unknown", "状态久未更新"}
    };

    internal static readonly Dictionary<string, string> ShortStates = new Dictionary<string, string> {
        {"working", "执行中"},
        {"pending", "等待中"},
        {"reply", "已完成"},
        {"interrupted", "已中断"},
        {"error", "异常"},
        {"ended", "已结束"},
        {"unknown", "超时"}
    };

    internal sealed class Source {
        public readonly string Distribution;
        public readonly string User;

        private Source(string distro, string user) {
            Distribution = distro;
            User = user;
        }

        public static Source Config(string value) {
            if (value == null || value.Length > 256) return null;
            var match = Regex.Match(value, @"\Adistribution=([a-zA-Z0-9][a-zA-Z0-9._-]{0,62})\r?\nuser=([a-z_][a-z0-9_-]{0,31})\r?\n?\z");
            if (!match.Success || match.Groups[2].Value == "root" || value.EndsWith("\r", StringComparison.Ordinal)) return null;
            return new Source(match.Groups[1].Value, match.Groups[2].Value);
        }

        public static Source Load(string path) {
            try {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 256 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                return Config(File.ReadAllText(path, new UTF8Encoding(false, true)));
            } catch (IOException) {
                return null;
            } catch (UnauthorizedAccessException) {
                return null;
            } catch (ArgumentException) {
                return null;
            }
        }

        public bool Same(Source other) {
            return other != null && Distribution == other.Distribution && User == other.User;
        }

        // Only validated ASCII tokens are passed as separate arguments.
        // Resolve the selected UID's home inside the guest without a login shell.
        internal const string SnapshotBootstrap =
            "import os,pwd,sys,runpy,pathlib; " +
            "u=pwd.getpwuid(os.getuid()); " +
            "u.pw_uid!=0 and u.pw_name==sys.argv[1] and os.geteuid()==u.pw_uid or sys.exit(2); " +
            "h=pathlib.Path(u.pw_dir); " +
            "h.is_absolute() and h.resolve()==h and h.stat().st_uid==u.pw_uid or sys.exit(2); " +
            "p=h/'.local/lib/agent-capsule/bridge.py'; " +
            "p.resolve()==p and p.stat().st_uid==u.pw_uid or sys.exit(2); " +
            "os.environ.clear(); os.environ.update(HOME=str(h),PATH='/usr/bin:/bin',LANG='C.UTF-8'); " +
            "sys.argv=[str(p)]+sys.argv[2:]; runpy.run_path(str(p),run_name='__main__')";

        internal const string SendBootstrap =
            "import os,pwd,sys,runpy,pathlib; " +
            "u=pwd.getpwuid(os.getuid()); " +
            "u.pw_uid!=0 and u.pw_name==sys.argv[1] and os.geteuid()==u.pw_uid or sys.exit(2); " +
            "h=pathlib.Path(u.pw_dir); " +
            "h.is_absolute() and h.resolve()==h and h.stat().st_uid==u.pw_uid or sys.exit(2); " +
            "p=h/'.local/lib/agent-capsule/status.py'; " +
            "p.resolve()==p and p.stat().st_uid==u.pw_uid or sys.exit(2); " +
            "os.environ.clear(); os.environ.update(HOME=str(h),PATH='/usr/bin:/bin',LANG='C.UTF-8'); " +
            "sys.argv=[str(p),'send']; runpy.run_path(str(p),run_name='__main__')";

        internal string SnapshotArgs(string previousTag) {
            string args = "--distribution " + Distribution + " --user " + User +
                " --cd / --exec /usr/bin/python3 -I -B -c \"" + SnapshotBootstrap + "\" " + User;
            if (!string.IsNullOrEmpty(previousTag) && Regex.IsMatch(previousTag, @"\A[a-f0-9]{20}\z")) {
                args = args + " " + previousTag;
            }
            return args;
        }

        internal string SendArgs {
            get {
                return "--distribution " + Distribution + " --user " + User +
                    " --cd / --exec /usr/bin/python3 -I -B -c \"" + SendBootstrap + "\" " + User;
            }
        }
    }

    internal sealed class Prefs {
        public bool HasPos;
        public int X;
        public int Y;
        public bool TopMost = true;
        public int Tab;
        public string Theme = "obsidian";
        public bool MobileLan;

        public static string NormalizeTheme(string value) {
            if (value == "porcelain" || value == "midnight" || value == "obsidian") return value;
            return "obsidian";
        }

        public static Prefs Load(string path) {
            var p = new Prefs();
            try {
                if (!File.Exists(path)) return p;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                bool hasX = false;
                bool hasY = false;
                int x = 0;
                int y = 0;
                for (int i = 0; i < lines.Length; i++) {
                    string ln = lines[i].Trim();
                    if (ln.Length == 0 || ln.StartsWith("#", StringComparison.Ordinal)) continue;
                    int eq = ln.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = ln.Substring(0, eq).Trim();
                    string val = ln.Substring(eq + 1).Trim();
                    if (key == "x") {
                        int n;
                        if (int.TryParse(val, NumberStyles.Integer, Inv, out n)) { x = n; hasX = true; }
                    } else if (key == "y") {
                        int n;
                        if (int.TryParse(val, NumberStyles.Integer, Inv, out n)) { y = n; hasY = true; }
                    } else if (key == "top_most") {
                        p.TopMost = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                    } else if (key == "tab") {
                        int t;
                        if (int.TryParse(val, NumberStyles.Integer, Inv, out t)) {
                            if (t < 0) t = 0;
                            if (t > 2) t = 2;
                            p.Tab = t;
                        }
                    } else if (key == "theme") {
                        p.Theme = NormalizeTheme(val.ToLowerInvariant());
                    } else if (key == "mobile_lan") {
                        p.MobileLan = (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase));
                    }
                }
                if (hasX && hasY) {
                    p.HasPos = true;
                    p.X = x;
                    p.Y = y;
                }
            } catch (Exception) {
                return new Prefs();
            }
            return p;
        }

        public void Save(string path) {
            try {
                var sb = new StringBuilder();
                if (HasPos) {
                    sb.Append("x=").Append(X.ToString(Inv)).Append("\r\n");
                    sb.Append("y=").Append(Y.ToString(Inv)).Append("\r\n");
                }
                sb.Append("top_most=").Append(TopMost ? "1" : "0").Append("\r\n");
                sb.Append("tab=").Append(Tab.ToString(Inv)).Append("\r\n");
                sb.Append("theme=").Append(NormalizeTheme(Theme)).Append("\r\n");
                sb.Append("mobile_lan=").Append(MobileLan ? "1" : "0").Append("\r\n");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) {
                    try {
                        File.Replace(tmp, path, null);
                    } catch (IOException) {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                } else {
                    File.Move(tmp, path);
                }
            } catch (Exception) {
                // Ignore preference persistence errors gracefully.
            }
        }
    }

    internal sealed class Day {
        public long? AIn;
        public long? AOut;
        public long? ACache;
        public long? CIn;
        public long? COut;
        public long? CCache;

        public long? A {
            get { return Plus(AIn, Plus(AOut, ACache)); }
        }
        public long? C {
            get { return Plus(CIn, Plus(COut, CCache)); }
        }
        public long? Total {
            get { return Plus(A, C); }
        }
        public long? Net {
            get { return Plus(Plus(AIn, AOut), Plus(CIn, COut)); }
        }
        public long? CacheTotal {
            get { return Plus(ACache, CCache); }
        }

        public void Add(Day d) {
            if (d == null) return;
            AIn = Plus(AIn, d.AIn);
            AOut = Plus(AOut, d.AOut);
            ACache = Plus(ACache, d.ACache);
            CIn = Plus(CIn, d.CIn);
            COut = Plus(COut, d.COut);
            CCache = Plus(CCache, d.CCache);
        }
    }

    internal sealed class Usage {
        public DateTime Date;
        public string Sync = "";
        public long? Native;
        public bool NativeError;
        public bool HubError;
        public bool SaveError;
        public string Key = "";
        public Day[] Days = EmptyDays();

        static Day[] EmptyDays() {
            Day[] arr = new Day[8];
            for (int i = 0; i < 8; i++) arr[i] = new Day();
            return arr;
        }

        public static Usage Decode(string line, Usage cache) {
            Usage u = new Usage();
            u.Sync = DateTime.Now.ToString("HH:mm");
            string[] parts = line.Split('\t');
            if (parts.Length != 4 || parts[0] != "usage") {
                u.HubError = true;
                u.NativeError = true;
                return u;
            }
            DateTime d;
            if (!DateTime.TryParseExact(parts[1], "yyyy-MM-dd", Inv, DateTimeStyles.None, out d)) {
                u.HubError = true;
                u.NativeError = true;
                return u;
            }
            u.Date = d;
            if (parts[2] == "!") {
                u.NativeError = true;
            } else if (parts[2] != "-") {
                long? n = Count(parts[2]);
                if (n.HasValue) u.Native = n.Value;
                else u.NativeError = true;
            }

            string hub = parts[3];
            if (hub == "!") {
                u.HubError = true;
                return u;
            }
            if (hub.StartsWith("same:", StringComparison.Ordinal)) {
                string sameTag = hub.Substring(5);
                if (cache != null && !cache.HubError && cache.Key == sameTag && cache.Date == u.Date) {
                    u.Key = sameTag;
                    u.Days = cache.Days;
                    return u;
                }
                u.HubError = true;
                return u;
            }
            int colon = hub.IndexOf(':');
            if (colon != 20 || !Regex.IsMatch(hub.Substring(0, 20), @"\A[a-f0-9]{20}\z")) {
                u.HubError = true;
                return u;
            }
            string tag = hub.Substring(0, 20);
            string[] cells = hub.Substring(21).Split(',');
            if (cells.Length != 64) {
                u.HubError = true;
                return u;
            }
            Day[] rows = EmptyDays();
            for (int r = 0; r < 8; r++) {
                int b = r * 8;
                rows[r].AIn = Count(cells[b]);
                rows[r].AOut = Count(cells[b + 1]);
                rows[r].ACache = Plus(Count(cells[b + 2]), Count(cells[b + 3]));
                rows[r].CIn = Count(cells[b + 4]);
                rows[r].COut = Count(cells[b + 5]);
                rows[r].CCache = Plus(Count(cells[b + 6]), Count(cells[b + 7]));
            }
            u.Key = tag;
            u.Days = rows;
            return u;
        }

        public Day Period(int idx) {
            if (idx == 0) return Days[0];
            if (idx == 2) return Days[7];
            Day sum = new Day();
            for (int i = 0; i < 7; i++) sum.Add(Days[i]);
            return sum;
        }
    }

    internal sealed class JournalRow {
        public long? HubAgy;
        public long? HubCodex;
        public long? CodexSnap;
        public long? CodexDelta;
    }

    internal sealed class Journal {
        const string Header = "date\thub_agy\thub_codex\tcodex_snapshot\tcodex_observed_delta";
        readonly string path;
        readonly SortedDictionary<string, JournalRow> rows = new SortedDictionary<string, JournalRow>(StringComparer.Ordinal);
        string lastSaved = "";

        public Journal(string filePath) {
            path = filePath;
            Load();
        }

        void Load() {
            try {
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++) {
                    string ln = lines[i].Trim();
                    if (ln.Length == 0 || ln == Header) continue;
                    string[] p = ln.Split('\t');
                    if (p.Length != 5) continue;
                    DateTime dt;
                    if (!DateTime.TryParseExact(p[0], "yyyy-MM-dd", Inv, DateTimeStyles.None, out dt)) continue;
                    rows[p[0]] = new JournalRow {
                        HubAgy = Count(p[1]),
                        HubCodex = Count(p[2]),
                        CodexSnap = Count(p[3]),
                        CodexDelta = Count(p[4])
                    };
                }
                lastSaved = BuildText();
            } catch (Exception) {
                // Keep empty journal on unreadable file; retry on write.
            }
        }

        public long? TodayDelta(DateTime date) {
            string k = date.ToString("yyyy-MM-dd", Inv);
            JournalRow r;
            if (rows.TryGetValue(k, out r)) return r.CodexDelta;
            return null;
        }

        public List<KeyValuePair<string, JournalRow>> Recent(int maxCount) {
            var all = new List<KeyValuePair<string, JournalRow>>(rows);
            all.Sort(delegate(KeyValuePair<string, JournalRow> x, KeyValuePair<string, JournalRow> y) {
                return string.CompareOrdinal(y.Key, x.Key);
            });
            if (all.Count > maxCount) all.RemoveRange(maxCount, all.Count - maxCount);
            return all;
        }

        static string Field(long? n) {
            return n.HasValue ? n.Value.ToString(Inv) : "-";
        }

        string BuildText() {
            var sb = new StringBuilder();
            sb.Append(Header).Append("\r\n");
            foreach (var kv in rows) {
                JournalRow r = kv.Value;
                sb.Append(kv.Key).Append('\t')
                  .Append(Field(r.HubAgy)).Append('\t')
                  .Append(Field(r.HubCodex)).Append('\t')
                  .Append(Field(r.CodexSnap)).Append('\t')
                  .Append(Field(r.CodexDelta)).Append("\r\n");
            }
            return sb.ToString();
        }

        public void Update(Usage u) {
            if (u == null || u.Date == DateTime.MinValue) return;
            bool changed = false;
            if (!u.HubError) {
                for (int i = 0; i < 7; i++) {
                    DateTime d = u.Date.AddDays(-i);
                    string k = d.ToString("yyyy-MM-dd", Inv);
                    long? agy = u.Days[i].A;
                    long? cdx = u.Days[i].C;
                    if (!agy.HasValue && !cdx.HasValue) continue;
                    JournalRow r;
                    if (!rows.TryGetValue(k, out r)) {
                        r = new JournalRow();
                        rows[k] = r;
                        changed = true;
                    }
                    if (agy.HasValue && (!r.HubAgy.HasValue || agy.Value != r.HubAgy.Value)) {
                        r.HubAgy = agy.Value;
                        changed = true;
                    }
                    if (cdx.HasValue && (!r.HubCodex.HasValue || cdx.Value != r.HubCodex.Value)) {
                        r.HubCodex = cdx.Value;
                        changed = true;
                    }
                }
            }
            if (!u.NativeError && u.Native.HasValue) {
                string tk = u.Date.ToString("yyyy-MM-dd", Inv);
                JournalRow tr;
                if (!rows.TryGetValue(tk, out tr)) {
                    tr = new JournalRow();
                    tr.CodexSnap = u.Native.Value;
                    tr.CodexDelta = 0;
                    rows[tk] = tr;
                    changed = true;
                } else {
                    if (!tr.CodexDelta.HasValue) {
                        tr.CodexDelta = 0;
                        changed = true;
                    }
                    if (!tr.CodexSnap.HasValue) {
                        tr.CodexSnap = u.Native.Value;
                        changed = true;
                    } else if (u.Native.Value > tr.CodexSnap.Value) {
                        long inc = u.Native.Value - tr.CodexSnap.Value;
                        tr.CodexSnap = u.Native.Value;
                        tr.CodexDelta = Math.Min(TokenLimit, tr.CodexDelta.Value + inc);
                        changed = true;
                    }
                }
            }
            if (!changed) return;
            string text = BuildText();
            if (text == lastSaved) return;
            try {
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(path)) {
                    try {
                        File.Replace(tmp, path, null);
                    } catch (IOException) {
                        File.Delete(path);
                        File.Move(tmp, path);
                    }
                } else {
                    File.Move(tmp, path);
                }
                lastSaved = text;
                u.SaveError = false;
            } catch (Exception) {
                u.SaveError = true;
            }
        }
    }

    internal sealed class EventItem {
        public string Tool;
        public string Id;
        public string State;
        public long Epoch;
    }

    internal sealed class ChoiceOption {
        public int Index;
        public string Key;
        public string Label;
    }

    internal sealed class PromptInfo {
        public string Tool;
        public string Hash;
        public string Mode;
        public bool Risky;
        public int Cur;
        public string Title;
        public readonly List<ChoiceOption> Options = new List<ChoiceOption>();
    }

    internal sealed class View {
        public readonly Dictionary<string, bool> Panes = new Dictionary<string, bool>();
        public readonly List<EventItem> Events = new List<EventItem>();
        public readonly Dictionary<string, bool> Ready = new Dictionary<string, bool>();
        public readonly Dictionary<string, string> ReadyReason = new Dictionary<string, string>();
        public readonly Dictionary<string, PromptInfo> Prompts = new Dictionary<string, PromptInfo>();
        public Usage Tokens;
    }

    internal sealed class TransitionAlert {
        public string Tool;
        public string State;
        public string Title;
        public string Body;
    }

    internal static List<TransitionAlert> DetectTransitions(View next, Dictionary<string, EventItem> lastSeen, ref bool initialized) {
        var alerts = new List<TransitionAlert>();
        if (next == null) return alerts;
        string[] tools = new[] { "AGY", "Codex" };
        if (!initialized) {
            for (int i = 0; i < tools.Length; i++) {
                EventItem ev = LatestEvent(next, tools[i]);
                if (ev != null) lastSeen[tools[i]] = ev;
            }
            initialized = true;
            return alerts;
        }
        for (int i = 0; i < tools.Length; i++) {
            string tool = tools[i];
            EventItem ev = LatestEvent(next, tool);
            if (ev == null) continue;
            EventItem prev;
            lastSeen.TryGetValue(tool, out prev);
            if (prev != null && ev.Id == prev.Id && ev.State == prev.State && ev.Epoch == prev.Epoch) {
                continue;
            }
            lastSeen[tool] = ev;
            bool terminal = (ev.State == "reply" || ev.State == "error" || ev.State == "interrupted");
            if (!terminal || prev == null) continue;
            bool sameFromActive = (ev.Id == prev.Id && (prev.State == "working" || prev.State == "pending"));
            bool newCompleted = (ev.Id != prev.Id && ev.Epoch > prev.Epoch);
            if (!sameFromActive && !newCompleted) continue;

            string hhmm = LocalTime(ev.Epoch).ToString("HH:mm");
            if (ev.State == "reply") {
                alerts.Add(new TransitionAlert {
                    Tool = tool,
                    State = ev.State,
                    Title = tool + " 会话已完成",
                    Body = "会话 " + ev.Id + " 已完成 (" + hhmm + ")"
                });
            } else if (ev.State == "error") {
                alerts.Add(new TransitionAlert {
                    Tool = tool,
                    State = ev.State,
                    Title = tool + " 会话异常",
                    Body = "会话 " + ev.Id + " 出现异常 (" + hhmm + ")"
                });
            } else if (ev.State == "interrupted") {
                alerts.Add(new TransitionAlert {
                    Tool = tool,
                    State = ev.State,
                    Title = tool + " 会话已中断",
                    Body = "会话 " + ev.Id + " 已中断 (" + hhmm + ")"
                });
            }
        }
        return alerts;
    }

    internal static string JsonEscape(string s) {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length + 8);
        for (int i = 0; i < s.Length; i++) {
            char c = s[i];
            if (c == '\\') sb.Append("\\\\");
            else if (c == '"') sb.Append("\\\"");
            else if (c == '\b') sb.Append("\\b");
            else if (c == '\f') sb.Append("\\f");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", Inv));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    internal static string BuildSendChoiceJson(string tool, string hash, int index) {
        return "{\"tool\":\"" + JsonEscape(tool)
             + "\",\"action\":\"choice\",\"hash\":\"" + JsonEscape(hash)
             + "\",\"index\":" + index.ToString(Inv) + "}";
    }

    internal static string BuildSendCancelJson(string tool, string hash) {
        return "{\"tool\":\"" + JsonEscape(tool)
             + "\",\"action\":\"cancel\",\"hash\":\"" + JsonEscape(hash) + "\"}";
    }

    internal static string BuildSendTextJson(string tool, string text) {
        return "{\"tool\":\"" + JsonEscape(tool)
             + "\",\"action\":\"text\",\"text\":\"" + JsonEscape(text) + "\"}";
    }

    static string ReadJsonString(string json, string key) {
        string pattern = "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"";
        Match m = Regex.Match(json, pattern);
        if (!m.Success) return "";
        int i = m.Index + m.Length;
        var sb = new StringBuilder();
        while (i < json.Length) {
            char c = json[i++];
            if (c == '"') break;
            if (c == '\\' && i < json.Length) {
                char esc = json[i++];
                if (esc == '"') sb.Append('"');
                else if (esc == '\\') sb.Append('\\');
                else if (esc == '/') sb.Append('/');
                else if (esc == 'b') sb.Append('\b');
                else if (esc == 'f') sb.Append('\f');
                else if (esc == 'n') sb.Append('\n');
                else if (esc == 'r') sb.Append('\r');
                else if (esc == 't') sb.Append('\t');
                else if (esc == 'u' && i + 4 <= json.Length) {
                    string hex = json.Substring(i, 4);
                    int code;
                    if (int.TryParse(hex, NumberStyles.HexNumber, Inv, out code)) {
                        sb.Append((char)code);
                        i += 4;
                    }
                } else {
                    sb.Append(esc);
                }
            } else {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    internal static void ParseSendResult(string stdout, out bool ok, out string msg) {
        ok = false;
        msg = "操作失败";
        if (string.IsNullOrEmpty(stdout)) return;
        string trimmed = stdout.Trim();
        Match okMatch = Regex.Match(trimmed, "\"ok\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
        if (okMatch.Success) {
            ok = string.Equals(okMatch.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
        }
        string parsed = ReadJsonString(trimmed, "message");
        if (!string.IsNullOrEmpty(parsed)) {
            msg = parsed;
        } else {
            msg = ok ? "已发送" : "发送失败";
        }
    }

    internal static long? Count(string text) {
        if (string.IsNullOrEmpty(text) || text == "-") return null;
        long n;
        if (long.TryParse(text, NumberStyles.None, Inv, out n) && n >= 0 && n <= TokenLimit) return n;
        return null;
    }

    internal static long? Plus(long? a, long? b) {
        if (!a.HasValue && !b.HasValue) return null;
        long s = (a.HasValue ? a.Value : 0L) + (b.HasValue ? b.Value : 0L);
        return s > TokenLimit ? TokenLimit : s;
    }

    internal static string ShortNum(long? n) {
        if (!n.HasValue) return "-";
        long v = n.Value;
        if (v >= 1000000000000L) return (v / 1000000000000.0).ToString("0.##", Inv) + "T";
        if (v >= 1000000000L) return (v / 1000000000.0).ToString("0.##", Inv) + "B";
        if (v >= 1000000L) return (v / 1000000.0).ToString("0.##", Inv) + "M";
        if (v >= 1000L) return (v / 1000.0).ToString("0.#", Inv) + "k";
        return v.ToString(Inv);
    }

    internal static string ExactNum(long? n) {
        return n.HasValue ? n.Value.ToString("N0", Inv) : "-";
    }

    internal static string CnScale(long? n) {
        if (!n.HasValue || n.Value < 10000L) return "";
        long v = n.Value;
        if (v < 1000000L) return (v / 10000.0).ToString("0.#", Inv) + "万";
        if (v < 100000000L) return (v / 10000.0).ToString("0", Inv) + "万";
        if (v < 1000000000L) return (v / 100000000.0).ToString("0.##", Inv) + "亿 (" + (v / 1000000000.0).ToString("0.##", Inv) + "B)";
        return (v / 100000000.0).ToString("0.#", Inv) + "亿";
    }

    internal static string SafeTrayText(string raw) {
        if (string.IsNullOrEmpty(raw)) return "AgentCapsule";
        if (raw.Length <= 63) return raw;
        return raw.Substring(0, 62) + "…";
    }

    internal static EventItem LatestEvent(View view, string tool) {
        if (view == null) return null;
        EventItem best = null;
        for (int i = 0; i < view.Events.Count; i++) {
            EventItem e = view.Events[i];
            if (e.Tool != tool) continue;
            if (best == null || e.Epoch > best.Epoch) best = e;
        }
        return best;
    }

    internal static int CountActiveSessions(View view, string tool) {
        if (view == null) return 0;
        var seenIds = new HashSet<string>();
        for (int i = 0; i < view.Events.Count; i++) {
            EventItem e = view.Events[i];
            if (e.Tool == tool && (e.State == "working" || e.State == "pending")) {
                seenIds.Add(e.Id);
            }
        }
        return seenIds.Count;
    }

    internal static DateTime LocalTime(long epoch) {
        return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epoch).ToLocalTime();
    }

    internal static string AggregateTrayState(View view) {
        if (view == null) return "offline";
        if (view.Prompts.Count > 0) return "pending";
        string[] order = new[] { "working", "pending", "error", "interrupted", "reply" };
        EventItem agy = LatestEvent(view, "AGY");
        EventItem cdx = LatestEvent(view, "Codex");
        for (int i = 0; i < order.Length; i++) {
            string s = order[i];
            if ((agy != null && agy.State == s) || (cdx != null && cdx.State == s)) {
                return s;
            }
        }
        return "idle";
    }

    internal static View Parse(string wire, Usage cache) {
        if (wire == null || wire.Length > 16384) throw new FormatException("bad length");
        string[] lines = wire.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0].Trim('\uFEFF') != "AGENTCAPSULE1") throw new FormatException("bad header");
        var view = new View();
        for (int i = 1; i < lines.Length; i++) {
            string line = lines[i];
            if (line.StartsWith("usage\t", StringComparison.Ordinal)) {
                view.Tokens = Usage.Decode(line, cache);
                continue;
            }
            if (line.StartsWith("ready\t", StringComparison.Ordinal)) {
                string[] r = line.Split('\t');
                if (r.Length != 4 || (r[1] != "AGY" && r[1] != "Codex") || (r[2] != "0" && r[2] != "1")) {
                    throw new FormatException("bad ready");
                }
                view.Ready[r[1]] = (r[2] == "1");
                view.ReadyReason[r[1]] = r[3];
                continue;
            }
            if (line.StartsWith("prompt\t", StringComparison.Ordinal)) {
                string[] pr = line.Split(new[] { '\t' }, 7);
                int cur;
                if (pr.Length != 7
                    || (pr[1] != "AGY" && pr[1] != "Codex")
                    || !Regex.IsMatch(pr[2], @"\A[0-9a-f]{12}\z")
                    || (pr[3] != "cursor" && pr[3] != "number" && pr[3] != "yn")
                    || (pr[4] != "0" && pr[4] != "1")
                    || !int.TryParse(pr[5], NumberStyles.None, Inv, out cur)
                    || cur < 0 || cur > 5) {
                    throw new FormatException("bad prompt");
                }
                view.Prompts[pr[1]] = new PromptInfo {
                    Tool = pr[1],
                    Hash = pr[2],
                    Mode = pr[3],
                    Risky = (pr[4] == "1"),
                    Cur = cur,
                    Title = pr[6]
                };
                continue;
            }
            if (line.StartsWith("opt\t", StringComparison.Ordinal)) {
                string[] op = line.Split(new[] { '\t' }, 6);
                int idx;
                if (op.Length != 6
                    || (op[1] != "AGY" && op[1] != "Codex")
                    || !int.TryParse(op[3], NumberStyles.None, Inv, out idx)
                    || idx < 0 || idx > 5) {
                    throw new FormatException("bad opt");
                }
                PromptInfo target;
                if (view.Prompts.TryGetValue(op[1], out target) && target.Hash == op[2] && target.Options.Count < 6) {
                    target.Options.Add(new ChoiceOption {
                        Index = idx,
                        Key = op[4],
                        Label = op[5]
                    });
                }
                continue;
            }
            string[] x = line.Split('\t');
            if (x.Length < 2 || (x[1] != "AGY" && x[1] != "Codex")) throw new FormatException("bad line");
            if (x.Length == 3 && x[0] == "panel" && (x[2] == "0" || x[2] == "1")) {
                if (view.Panes.ContainsKey(x[1])) throw new FormatException("dup panel");
                view.Panes[x[1]] = (x[2] == "1");
                continue;
            }
            long epoch;
            if (x.Length == 5 && x[0] == "event"
                && view.Events.Count < 8
                && Regex.IsMatch(x[2], @"\A[0-9a-f]{8}\z")
                && States.ContainsKey(x[3])
                && long.TryParse(x[4], NumberStyles.None, Inv, out epoch)
                && epoch >= 1600000000L && epoch < 4102444800L) {
                view.Events.Add(new EventItem { Tool = x[1], Id = x[2], State = x[3], Epoch = epoch });
                continue;
            }
            throw new FormatException("unexpected record");
        }
        var emptyPrompts = new List<string>();
        foreach (var kv in view.Prompts) {
            if (kv.Value.Options.Count == 0) emptyPrompts.Add(kv.Key);
        }
        for (int i = 0; i < emptyPrompts.Count; i++) view.Prompts.Remove(emptyPrompts[i]);
        if (view.Panes.Count != 2) throw new FormatException("missing panels");
        return view;
    }

    static async Task<string> Limited(StreamReader reader, int maximum) {
        var buffer = new char[maximum + 1];
        int have = 0;
        while (have < buffer.Length) {
            int count = await reader.ReadAsync(buffer, have, buffer.Length - have).ConfigureAwait(false);
            if (count == 0) return new string(buffer, 0, have);
            have += count;
        }
        throw new FormatException("output too large");
    }

    internal static string InvokeWsl(string args, int limit, Stopwatch clock, string stdinText) {
        string wslExe = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        var info = new ProcessStartInfo(wslExe, args);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardOutputEncoding = new UTF8Encoding(false, true);
        info.StandardErrorEncoding = new UTF8Encoding(false, false);
        info.EnvironmentVariables["WSL_UTF8"] = "1";
        using (var child = Process.Start(info)) {
            if (child == null) throw new IOException("WSL start failed");
            if (!string.IsNullOrEmpty(stdinText)) {
                byte[] buf = Encoding.UTF8.GetBytes(stdinText);
                child.StandardInput.BaseStream.Write(buf, 0, buf.Length);
                child.StandardInput.BaseStream.Flush();
            }
            child.StandardInput.Close();
            Task<string> output = Limited(child.StandardOutput, limit);
            Task<string> errors = Limited(child.StandardError, 8192);
            try {
                int left = Math.Max(200, BudgetMs - (int)clock.ElapsedMilliseconds);
                if (!child.WaitForExit(left) || !Task.WaitAll(new Task[] { output, errors }, 1500)) {
                    throw new TimeoutException("WSL timeout");
                }
                if (child.ExitCode != 0) throw new IOException("WSL exit failed");
                return output.Result.Replace("\0", "");
            } finally {
                try {
                    if (!child.HasExited) child.Kill();
                } catch (InvalidOperationException) { }
            }
        }
    }

    internal static bool IsRunning(Source src, Func<string, int, Stopwatch, string, string> transport, Stopwatch clock) {
        if (src == null) return false;
        string list = transport("--list --running --quiet", 8192, clock, null);
        string[] lines = list.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < lines.Length; i++) {
            if (lines[i].Trim().Trim('\uFEFF') == src.Distribution) return true;
        }
        return false;
    }

    internal static View Query(Source src, Func<string, int, Stopwatch, string, string> transport, Usage cache, Stopwatch clock) {
        if (src == null) return null;
        if (!IsRunning(src, transport, clock)) return null;
        string prevTag = (cache != null && !cache.HubError) ? cache.Key : "";
        string wire = transport(src.SnapshotArgs(prevTag), 16384, clock, null);
        return Parse(wire, cache);
    }

    internal static string SendToSource(Source src, Func<string, int, Stopwatch, string, string> transport, string jsonPayload, Stopwatch clock) {
        if (src == null) return "{\"ok\":false,\"error\":\"no_source\",\"message\":\"未配置 source.conf\"}";
        if (!IsRunning(src, transport, clock)) {
            return "{\"ok\":false,\"error\":\"wsl_offline\",\"message\":\"WSL 未运行\"}";
        }
        return transport(src.SendArgs, 4096, clock, jsonPayload);
    }

    internal sealed class TcpLanRelay : IDisposable {
        readonly int listenPort;
        readonly string targetHost;
        readonly int targetPort;
        readonly object gate = new object();
        TcpListener listener;
        Thread acceptThread;
        volatile bool running;
        int activeConns;
        public int ActivePort { get; private set; }
        public bool IsRunning { get { return running; } }
        public string LastError { get; private set; }

        public TcpLanRelay(int port, string host, int dstPort) {
            listenPort = port;
            targetHost = host;
            targetPort = dstPort;
            LastError = "";
        }

        public bool Start(IPAddress bindAddr) {
            lock (gate) {
                if (running) return true;
                try {
                    var l = new TcpListener(bindAddr, listenPort);
                    l.Start(16);
                    listener = l;
                    ActivePort = ((IPEndPoint)l.LocalEndpoint).Port;
                    running = true;
                    LastError = "";
                    acceptThread = new Thread(AcceptLoop);
                    acceptThread.IsBackground = true;
                    acceptThread.Start();
                    return true;
                } catch (Exception ex) {
                    LastError = ex.GetType().Name;
                    running = false;
                    return false;
                }
            }
        }

        void AcceptLoop() {
            while (running) {
                TcpClient client = null;
                try {
                    TcpListener l = listener;
                    if (l == null) break;
                    client = l.AcceptTcpClient();
                } catch (SocketException) {
                    if (!running) break;
                    continue;
                } catch (ObjectDisposedException) {
                    break;
                } catch (Exception) {
                    if (!running) break;
                    continue;
                }
                if (Interlocked.Increment(ref activeConns) > 32) {
                    Interlocked.Decrement(ref activeConns);
                    try { client.Close(); } catch (Exception) { }
                    continue;
                }
                TcpClient captured = client;
                ThreadPool.QueueUserWorkItem(delegate { HandleClient(captured); });
            }
        }

        void HandleClient(TcpClient inbound) {
            TcpClient outbound = null;
            try {
                inbound.NoDelay = true;
                outbound = new TcpClient();
                outbound.NoDelay = true;
                IAsyncResult ar = outbound.BeginConnect(targetHost, targetPort, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(2000)) return;
                outbound.EndConnect(ar);
                NetworkStream sIn = inbound.GetStream();
                NetworkStream sOut = outbound.GetStream();
                Task t1 = sIn.CopyToAsync(sOut, 65536);
                Task t2 = sOut.CopyToAsync(sIn, 65536);
                Task.WaitAny(new[] { t1, t2 });
            } catch (Exception) {
            } finally {
                try { inbound.Close(); } catch (Exception) { }
                if (outbound != null) { try { outbound.Close(); } catch (Exception) { } }
                Interlocked.Decrement(ref activeConns);
            }
        }

        public void Stop() {
            lock (gate) {
                running = false;
                TcpListener l = listener;
                listener = null;
                if (l != null) {
                    try { l.Stop(); } catch (Exception) { }
                }
            }
        }

        public void Dispose() {
            Stop();
        }
    }
}
