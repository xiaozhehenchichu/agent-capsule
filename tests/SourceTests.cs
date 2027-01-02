using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using Source = Capsule.Source;
using View = Capsule.View;
using Usage = Capsule.Usage;
using Journal = Capsule.Journal;
using Prefs = Capsule.Prefs;
using EventItem = Capsule.EventItem;

static class SourceTests {
    const string Empty = "AGENTCAPSULE1\npanel\tAGY\t1\npanel\tCodex\t1\n";
    const string Active = Empty + "event\tAGY\t01234567\tworking\t1760000000\n";
    const string Reply = Empty + "event\tCodex\t89abcdef\treply\t1760000001\n";

    static void Check(bool condition, string message) {
        if (!condition) throw new Exception(message);
    }

    static int Fake(string[] args) {
        if (string.Join(" ", args) == "--list --running --quiet") {
            Console.WriteLine("Test-One\nTest.Two");
            return 0;
        }
        if ((args.Length != 13 && args.Length != 14)
            || args[0] != "--distribution"
            || args[2] != "--user"
            || args[4] != "--cd" || args[5] != "/"
            || args[6] != "--exec" || args[7] != "/usr/bin/python3"
            || args[8] != "-I" || args[9] != "-B" || args[10] != "-c"
            || args[3] != args[12]
            || !args[11].Contains("getpwuid")) {
            return 2;
        }
        bool isSnap = args[11].Contains(".local/lib/agent-capsule/bridge.py");
        bool isSend = args[11].Contains(".local/lib/agent-capsule/status.py") && args[11].Contains("'send'");
        if (!isSnap && !isSend) return 2;
        if (args[1] == "Test-One" && args[3] == "sample_a") {
            if (isSnap) Console.Write(Active);
            else Console.WriteLine("{\"ok\":true,\"error\":\"\",\"message\":\"已发送到 AGY\"}");
            return 0;
        }
        if (args[1] == "Test.Two" && args[3] == "sample-b") {
            if (isSnap) Console.Write(Reply);
            else Console.WriteLine("{\"ok\":true,\"error\":\"\",\"message\":\"已发送到 Codex\"}");
            return 0;
        }
        return 3;
    }

    static string Transport(string args, int limit, Stopwatch clock, string stdinText) {
        var start = new ProcessStartInfo(typeof(SourceTests).Assembly.Location, args);
        start.UseShellExecute = false;
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.CreateNoWindow = true;
        start.StandardOutputEncoding = new UTF8Encoding(false, true);
        using (var child = Process.Start(start)) {
            if (!string.IsNullOrEmpty(stdinText)) {
                byte[] buf = Encoding.UTF8.GetBytes(stdinText);
                child.StandardInput.BaseStream.Write(buf, 0, buf.Length);
                child.StandardInput.BaseStream.Flush();
            }
            child.StandardInput.Close();
            string data = child.StandardOutput.ReadToEnd();
            Check(child.WaitForExit(3000), "stub blocked");
            if (child.ExitCode != 0) throw new IOException("rejected");
            return data;
        }
    }

    static void RejectWire(string wire) {
        try {
            Capsule.Parse(wire, null);
        } catch (FormatException) {
            return;
        }
        throw new Exception("malformed data accepted: " + wire);
    }

    static int Main(string[] args) {
        if (args.Length != 0) return Fake(args);

        // 1. Source config & validation
        Source a = Source.Config("distribution=Test-One\nuser=sample_a\n");
        Source b = Source.Config("distribution=Test.Two\r\nuser=sample-b\r\n");
        Source missing = Source.Config("distribution=Absent\nuser=sample_a");
        Check(a != null && b != null && missing != null, "valid source");
        foreach (var bad in new[] { "", "-x", "a b", "a\"b", "a/other", "a&b", "a;b", "$x", "a\nb", "a\\b", "a\0b", "*", "a\tb" }) {
            Check(Source.Config("distribution=" + bad + "\nuser=sample_a") == null, "invalid distro: " + bad);
            Check(Source.Config("distribution=Test-One\nuser=" + bad) == null, "invalid user: " + bad);
        }
        foreach (var bad in new[] { "user=root", "user=sample_a\nuser=sample_b", "user=a\ncommand=other", "user=a\n\n" }) {
            Check(Source.Config("distribution=Test-One\n" + bad) == null, "invalid record: " + bad);
        }
        Check(Source.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "missing-test.conf")) == null, "no default");

        // 2. Query / Send transport & offline / alternate-user protection
        var clock = Stopwatch.StartNew();
        View va = Capsule.Query(a, Transport, null, clock);
        View vb = Capsule.Query(b, Transport, null, clock);
        Check(va != null && vb != null, "valid queries");
        Check(Capsule.Query(missing, Transport, null, clock) == null, "offline returns null");

        string offlineSend = Capsule.SendToSource(missing, Transport, "{\"tool\":\"AGY\",\"action\":\"text\",\"text\":\"hi\"}", clock);
        bool offOk;
        string offMsg;
        Capsule.ParseSendResult(offlineSend, out offOk, out offMsg);
        Check(!offOk && offMsg == "WSL 未运行", "offline send rejected");

        bool denied = false;
        try {
            Capsule.Query(Source.Config("distribution=Test-One\nuser=sample-b"), Transport, null, clock);
        } catch (IOException) {
            denied = true;
        }
        Check(denied, "no alternate user");

        // 3. Labels: zero forbidden wording
        foreach (var kv in Capsule.States) Check(!kv.Value.Contains("回复"), "forbidden in States: " + kv.Value);
        foreach (var kv in Capsule.ShortStates) Check(!kv.Value.Contains("回复"), "forbidden in ShortStates: " + kv.Value);
        Check(Capsule.States["reply"] == "会话已完成" && Capsule.ShortStates["reply"] == "已完成", "reply mapping");

        // 4. Strict wire parsing & malformed rejection
        RejectWire("unrelated");
        RejectWire(Active + "unexpected\n");
        RejectWire(Active.Replace("working", "success"));
        RejectWire(Empty.Replace("Codex", "AGY"));

        string[] cells = new string[64];
        for (int i = 0; i < 64; i++) cells[i] = "-";
        cells[0] = "100"; cells[1] = "200"; cells[2] = "300"; cells[3] = "0";
        cells[56] = "100"; cells[57] = "200"; cells[58] = "300"; cells[59] = "0";
        cells[60] = "500"; cells[61] = "50"; cells[62] = "10"; cells[63] = "0";
        string fullWire = "AGENTCAPSULE1\npanel\tAGY\t1\npanel\tCodex\t1\n"
                        + "event\tAGY\t12345678\treply\t1798180000\n"
                        + "ready\tAGY\t1\tok\n"
                        + "ready\tCodex\t0\tlayer2\n"
                        + "prompt\tAGY\t0123456789ab\tcursor\t1\t1\tAllow command?\n"
                        + "opt\tAGY\t0123456789ab\t0\t1\tAllow once\n"
                        + "opt\tAGY\t0123456789ab\t1\t2\tDeny\n"
                        + "usage\t2026-12-26\t560\t0123456789abcdef0123:" + string.Join(",", cells);
        View vf = Capsule.Parse(fullWire, null);
        Check(vf.Tokens != null && vf.Tokens.Days[0].A == 600 && vf.Tokens.Days[7].C == 560, "usage parse");
        Check(vf.Ready["AGY"] && !vf.Ready["Codex"] && vf.ReadyReason["Codex"] == "layer2", "ready parse");
        Check(vf.Prompts.ContainsKey("AGY") && vf.Prompts["AGY"].Risky && vf.Prompts["AGY"].Cur == 1 && vf.Prompts["AGY"].Options.Count == 2, "prompt parse");
        View vs = Capsule.Parse(Empty + "usage\t2026-12-26\t560\tsame:0123456789abcdef0123", vf.Tokens);
        Check(vs.Tokens != null && vs.Tokens.Days[7].C == 560, "same:<tag> cache reuse");

        // 5. Journal & Prefs round-trips
        string tmpTsv = Path.Combine(Path.GetTempPath(), "ac-journal-" + Guid.NewGuid().ToString("N") + ".tsv");
        string tmpPrefs = Path.Combine(Path.GetTempPath(), "ac-prefs-" + Guid.NewGuid().ToString("N") + ".ini");
        try {
            var j = new Journal(tmpTsv);
            j.Update(vf.Tokens);
            Check(File.Exists(tmpTsv) && File.ReadAllText(tmpTsv, Encoding.UTF8).Contains("2026-12-26\t600\t-\t560\t0"), "journal round-trip");

            var pOut = new Prefs { HasPos = true, X = 123, Y = 456, TopMost = false, Tab = 2, Theme = "porcelain", MobileLan = true };
            pOut.Save(tmpPrefs);
            Prefs pIn = Prefs.Load(tmpPrefs);
            Check(pIn.HasPos && pIn.X == 123 && pIn.Y == 456 && !pIn.TopMost && pIn.Tab == 2 && pIn.Theme == "porcelain" && pIn.MobileLan, "prefs round-trip");
            Check(Prefs.NormalizeTheme("bogus") == "obsidian", "prefs theme normalize");

            // End-to-end TcpLanRelay loopback test on ephemeral ports
            var echo = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            echo.Start();
            int echoPort = ((System.Net.IPEndPoint)echo.LocalEndpoint).Port;
            var echoTask = System.Threading.Tasks.Task.Run(delegate {
                using (var srv = echo.AcceptTcpClient())
                using (var st = srv.GetStream()) {
                    var buf = new byte[16];
                    int n = st.Read(buf, 0, buf.Length);
                    if (n > 0) st.Write(buf, 0, n);
                }
                echo.Stop();
            });
            using (var relay = new Capsule.TcpLanRelay(0, "127.0.0.1", echoPort)) {
                Check(relay.Start(System.Net.IPAddress.Loopback) && relay.ActivePort > 0, "relay start");
                using (var cli = new System.Net.Sockets.TcpClient("127.0.0.1", relay.ActivePort))
                using (var cs = cli.GetStream()) {
                    byte[] msgBytes = Encoding.ASCII.GetBytes("PING");
                    cs.Write(msgBytes, 0, msgBytes.Length);
                    cs.Flush();
                    byte[] rbuf = new byte[8];
                    int rn = cs.Read(rbuf, 0, rbuf.Length);
                    Check(Encoding.ASCII.GetString(rbuf, 0, rn) == "PING", "relay echo");
                }
                relay.Stop();
            }
            Check(echoTask.Wait(3000), "echo task finish");
        } finally {
            if (File.Exists(tmpTsv)) File.Delete(tmpTsv);
            if (File.Exists(tmpPrefs)) File.Delete(tmpPrefs);
        }

        // 6. Transitions, SafeTrayText, JSON helpers, icons
        var seen = new Dictionary<string, EventItem>();
        bool init = false;
        var seed = new View();
        seed.Events.Add(new EventItem { Tool = "AGY", Id = "aaaaaaaa", State = "working", Epoch = 1798180000 });
        Check(Capsule.DetectTransitions(seed, seen, ref init).Count == 0, "seed no alert");
        var done = new View();
        done.Events.Add(new EventItem { Tool = "AGY", Id = "aaaaaaaa", State = "reply", Epoch = 1798180060 });
        var alerts = Capsule.DetectTransitions(done, seen, ref init);
        Check(alerts.Count == 1 && alerts[0].Title.Contains("已完成") && !alerts[0].Title.Contains("回复"), "transition alert");
        Check(Capsule.DetectTransitions(done, seen, ref init).Count == 0, "dup no alert");
        Check(Capsule.SafeTrayText(new string('A', 120)).Length == 63, "SafeTrayText clamp");

        string payload = Capsule.BuildSendTextJson("AGY", "你好 \"WSL\"\\n路径");
        Check(payload.Contains("\\\"WSL\\\"") && payload.Contains("\\\\n"), "JsonEscape");
        bool ok;
        string msg;
        Capsule.ParseSendResult("{\"ok\":true,\"error\":\"\",\"message\":\"已发送到 \\\"AGY\\\"\"}", out ok, out msg);
        Check(ok && msg == "已发送到 \"AGY\"", "ParseSendResult");

        using (Icon baseIcon = Capsule.TestLoadBaseIcon()) {
            Check(baseIcon != null && baseIcon.Width > 0, "base icon");
            using (Bitmap baseBmp = baseIcon.ToBitmap()) {
                foreach (var st in new[] { "offline", "idle", "working", "pending", "reply", "error" }) {
                    using (Icon ti = Capsule.TestBuildTrayIcon(baseBmp, st)) {
                        Check(ti != null && ti.Width > 0, "tray icon " + st);
                    }
                }
            }
        }

        Check(Capsule.CountActiveSessions(null, "AGY") == 0, "active count null");
        var concView = new View();
        concView.Events.Add(new EventItem { Tool = "AGY", Id = "11111111", State = "working", Epoch = 1798180000 });
        concView.Events.Add(new EventItem { Tool = "AGY", Id = "11111111", State = "working", Epoch = 1798180010 });
        concView.Events.Add(new EventItem { Tool = "AGY", Id = "22222222", State = "pending", Epoch = 1798180020 });
        concView.Events.Add(new EventItem { Tool = "AGY", Id = "33333333", State = "reply", Epoch = 1798180030 });
        concView.Events.Add(new EventItem { Tool = "Codex", Id = "44444444", State = "working", Epoch = 1798180040 });
        Check(Capsule.CountActiveSessions(concView, "AGY") == 2, "active count AGY distinct");
        Check(Capsule.CountActiveSessions(concView, "Codex") == 1, "active count Codex");
        Check(Capsule.CnScale(null) == "" && Capsule.CnScale(9999L) == "", "CnScale small");
        Check(Capsule.CnScale(528800L) == "52.9万", "CnScale wan");
        Check(Capsule.CnScale(184213845L) == "1.84亿 (0.18B)", "CnScale yi+B");
        Check(Capsule.CnScale(1250000000L) == "12.5亿", "CnScale >1B");
        Check(vf.Tokens.Days[7].Net == 850L && vf.Tokens.Days[7].CacheTotal == 310L, "Day Net/CacheTotal");

        string previewDir = Environment.GetEnvironmentVariable("CAPSULE_PREVIEW_DIR");
        if (!string.IsNullOrEmpty(previewDir)) {
            Capsule.RenderPreviewSuite(previewDir);
            Console.WriteLine("Rendered UI previews to: " + previewDir);
        } else {
            string tmpPrev = Path.Combine(Path.GetTempPath(), "ac-prev-" + Guid.NewGuid().ToString("N"));
            try {
                Capsule.RenderPreviewSuite(tmpPrev);
                foreach (var fn in new[] { "1-compact-obsidian.png", "2-bento-obsidian.png", "3-bento-porcelain.png", "4-token-overview.png", "5-token-daily.png", "6-bento-concurrent.png", "7-token-cumulative.png" }) {
                    Check(File.Exists(Path.Combine(tmpPrev, fn)) && new FileInfo(Path.Combine(tmpPrev, fn)).Length > 1000, "preview " + fn);
                }
            } finally {
                if (Directory.Exists(tmpPrev)) Directory.Delete(tmpPrev, true);
            }
        }

        Console.WriteLine("PASS all AgentCapsule Windows source, protocol, journal, prefs, tray icon, and safety tests");
        return 0;
    }
}
