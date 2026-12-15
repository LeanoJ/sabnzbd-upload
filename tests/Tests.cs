// Tests for the category rules and for how the category reaches SABnzbd. Run them with test.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class Tests
{
    static int passed, failed;

    static int Main()
    {
        RuleTests();
        ApiTests();
        Console.WriteLine(failed == 0 ? "OK: " + passed + " checks passed" : failed + " of " + (passed + failed) + " checks failed");
        return failed == 0 ? 0 : 1;
    }

    static void Check(bool ok, string what)
    {
        if (ok) passed++;
        else { failed++; Console.WriteLine("FAIL  " + what); }
    }

    static string CategoryFor(string rules, string file)
    {
        var rule = Rules.Parse(rules.Split('\n')).Find(file);
        return rule == null ? null : rule.Category;
    }

    static void RuleTests()
    {
        const string rules = "# comment\r\n\r\nNSW, Switch = games\nSuper Mario = mario\n*.S??E??.* = tv\nUbuntu = software\nubuntu = never\n";
        Check(CategoryFor(rules, @"C:\Downloads\Stray_NSW-VENOM.nzb") == "games", "word between _ and -");
        Check(CategoryFor(rules, "Some.Game.nsw.Update.nzb") == "games", "upper and lower case");
        Check(CategoryFor(rules, "Some Switch Game.nzb") == "games", "second pattern of a rule");
        Check(CategoryFor(rules, "NSW.nzb") == "games", "pattern is the whole name");
        Check(CategoryFor(rules, "SNSWX.Release.nzb") == null, "not inside a word");
        Check(CategoryFor(rules, "Game.NSW2.nzb") == null, "NSW2 is another word");
        Check(CategoryFor(rules, "Super_Mario_Bros_Wonder.nzb") == "mario", "words separated by _");
        Check(CategoryFor(rules, "Super.Mario-Party.nzb") == "mario", "words separated by . and -");
        Check(CategoryFor(rules, "SuperMario.nzb") == null, "words need a separator");
        Check(CategoryFor(rules, "Show.S01E02.1080p.nzb") == "tv", "wildcards");
        Check(CategoryFor(rules, "Show.1080p.nzb") == null, "wildcards cover the whole name");
        Check(CategoryFor(rules, "Ubuntu_24.04-Desktop.nzb") == "software", "first matching rule wins");
        Check(CategoryFor(rules, "Kubuntu_24.04.nzb") == null, "Kubuntu is not Ubuntu");
        Check(CategoryFor(rules, "Star.Fox.[0400E88025B1A000] (1).nzb") == null, "no rule matches");
        Check(Rules.Parse(new string[0]).Find("x.nzb") == null, "no rules at all");

        var broken = Rules.Parse(new[] { "just text", "= games", " - = games", "NSW =", "Good = ok" });
        Check(broken.Rules.Count == 1 && broken.Rules[0].Category == "ok", "only the valid rule is kept");
        Check(broken.Problems.Count == 4, "every broken line is reported");
        Check(broken.Problems.Count > 0 && broken.Problems[0].Contains(" 1 "), "report names the line");

        foreach (var template in Rules.Templates)
        {
            var set = Rules.Parse(template.Split('\n'));
            Check(set.Rules.Count == 0 && set.Problems.Count == 0, "new rules.txt holds only comments");
            var lines = template.TrimEnd().Split('\n');
            var lastTwo = new[] { lines[lines.Length - 2].Substring(2), lines[lines.Length - 1].Substring(2) };
            var examples = Rules.Parse(lastTwo);
            Check(examples.Rules.Count == 4 && examples.Problems.Count == 0, "examples in rules.txt work once enabled");
            var episode = examples.Find("Show.S01E02.1080p.nzb");
            Check(examples.Find("Linux_Mint_22-Cinnamon.nzb") != null && episode != null && episode.Category == "tv",
                "examples in rules.txt match what they promise");
        }
    }

    static void ApiTests()
    {
        var sab = new FakeSab();
        var config = new Config { Url = sab.Url, Key = "test" };
        var nzb = Path.Combine(Path.GetTempPath(), "sabnzbd-upload-test.nzb");
        File.WriteAllText(nzb, "<nzb/>");
        try
        {
            Check(Sab.AddFile(config, nzb, null) == "SABnzbd_nzo_test", "upload without a rule");
            var sent = sab.Take();
            Check(sent.Count == 1 && FakeSab.Field(sent[0], "cat") == null, "no category and no lookup without a rule");

            Sab.AddFile(config, nzb, "Games");
            sent = sab.Take();
            Check(sent.Count == 2 && FakeSab.Field(sent[0], "mode") == "get_cats", "categories are looked up first");
            Check(sent.Count == 2 && FakeSab.Field(sent[1], "cat") == "games", "category is sent as SABnzbd spells it");

            string error = null;
            try { Sab.AddFile(config, nzb, "gamez"); }
            catch (Exception ex) { error = ex.Message; }
            Check(error != null && error.Contains("gamez"), "unknown category is refused with its name");
            Check(sab.Take().Count == 1, "nothing is uploaded with an unknown category");

            sab.CategoriesForbidden = true;
            Sab.AddFile(config, nzb, "games");
            sent = sab.Take();
            Check(sent.Count == 2 && FakeSab.Field(sent[1], "cat") == "games", "sent unchecked if the key may not list categories");
        }
        catch (Exception ex) { Check(false, "API test crashed: " + ex.Message); }
        finally { File.Delete(nzb); }
    }

    // Answers like the SABnzbd API on a free port of this PC and records every request body.
    class FakeSab
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly List<string> bodies = new List<string>();
        public volatile bool CategoriesForbidden;

        public FakeSab()
        {
            listener.Start();
            new Thread(Serve) { IsBackground = true }.Start();
        }

        public string Url
        {
            get { return "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/sabnzbd/"; }
        }

        public List<string> Take()
        {
            lock (bodies)
            {
                var copy = new List<string>(bodies);
                bodies.Clear();
                return copy;
            }
        }

        public static string Field(string body, string name)
        {
            var match = Regex.Match(body, "name=\"" + name + "\"\r\n\r\n(.*?)\r\n");
            return match.Success ? match.Groups[1].Value : null;
        }

        void Serve()
        {
            while (true)
            {
                try
                {
                    using (var client = listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        var head = ReadHead(stream);
                        var length = int.Parse(Regex.Match(head, @"Content-Length:\s*(\d+)", RegexOptions.IgnoreCase).Groups[1].Value);
                        var body = Encoding.UTF8.GetString(ReadBytes(stream, length));
                        lock (bodies) bodies.Add(body);
                        var status = "200 OK";
                        string reply;
                        if (Field(body, "mode") == "get_cats" && CategoriesForbidden) { status = "403 Forbidden"; reply = "API Key Incorrect"; }
                        else if (Field(body, "mode") == "get_cats") reply = "{\"categories\":[\"*\",\"games\",\"movies\"]}";
                        else reply = "{\"status\":true,\"nzo_ids\":[\"SABnzbd_nzo_test\"]}";
                        var content = Encoding.UTF8.GetBytes(reply);
                        var header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: "
                            + content.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(header, 0, header.Length);
                        stream.Write(content, 0, content.Length);
                    }
                }
                catch (IOException) { }
                catch (SocketException) { }
            }
        }

        static string ReadHead(Stream stream)
        {
            var head = new StringBuilder();
            while (!head.ToString().EndsWith("\r\n\r\n"))
            {
                var b = stream.ReadByte();
                if (b < 0) throw new IOException("connection closed");
                head.Append((char)b);
            }
            return head.ToString();
        }

        static byte[] ReadBytes(Stream stream, int length)
        {
            var buffer = new byte[length];
            for (var read = 0; read < length; )
            {
                var n = stream.Read(buffer, read, length - read);
                if (n <= 0) throw new IOException("connection closed");
                read += n;
            }
            return buffer;
        }
    }
}
