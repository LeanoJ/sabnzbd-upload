// Uebergibt NZB-Dateien per API an SABnzbd. Gebaut mit dem C#-5-Compiler von .NET Framework (siehe build.ps1).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("SABnzbd Upload")]
[assembly: AssemblyProduct("SABnzbd Upload")]
[assembly: AssemblyVersion("2.0.0.0")]

class BadKeyException : Exception
{
    public BadKeyException(string message) : base(message) { }
}

class ProxyException : Exception
{
    public ProxyException(string message) : base(message) { }
}

class Config
{
    public const string DefaultUrl = "http://localhost:8080/sabnzbd/";

    public string Url = DefaultUrl;
    public string Key = "";

    static string FilePath
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.txt"); }
    }

    // Zeile 1: Adresse, Zeile 2: Schluessel, per DPAPI an dieses Windows-Konto gebunden.
    public static Config Load()
    {
        var config = new Config();
        if (!File.Exists(FilePath)) return config;
        var lines = File.ReadAllLines(FilePath, Encoding.UTF8);
        if (lines.Length > 0 && lines[0].Trim() != "") config.Url = lines[0].Trim();
        if (lines.Length > 1)
        {
            try
            {
                var raw = ProtectedData.Unprotect(Convert.FromBase64String(lines[1].Trim()), null, DataProtectionScope.CurrentUser);
                config.Key = Encoding.UTF8.GetString(raw);
            }
            catch (CryptographicException) { }
            catch (FormatException) { }
        }
        return config;
    }

    public void Save()
    {
        var secret = ProtectedData.Protect(Encoding.UTF8.GetBytes(Key), null, DataProtectionScope.CurrentUser);
        File.WriteAllLines(FilePath, new[] { Url, Convert.ToBase64String(secret) }, new UTF8Encoding(false));
    }
}

class Job
{
    public string Id, Name, Status, TimeLeft = "", Action = "", FailMessage = "", Labels = "";
    public double Mb, MbLeft;
    public bool First;
}

class Snapshot
{
    public bool Paused;
    public double MbPerSecond, MbLeft;
    public string TimeLeft;
    public int QueueCount;
    public readonly List<Job> Queue = new List<Job>();
    public readonly List<Job> History = new List<Job>(); // enthaelt auch Downloads, die gerade entpackt werden
}

static class Sab
{
    static string ApiUrl(string baseUrl)
    {
        return baseUrl.TrimEnd('/') + "/api";
    }

    // Der Proxy vor SABnzbd meldet vereinzelt 502, obwohl alles laeuft: dann kurz warten und erneut senden.
    static string Post(string url, Dictionary<string, string> fields, string filePath, int timeout)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return PostOnce(url, fields, filePath, timeout); }
            catch (ProxyException)
            {
                if (attempt == 3) throw;
                Thread.Sleep(1500);
            }
        }
    }

    static string PostOnce(string url, Dictionary<string, string> fields, string filePath, int timeout)
    {
        var boundary = "----SabUpload" + Guid.NewGuid().ToString("N");
        var utf8 = new UTF8Encoding(false);
        var body = new MemoryStream();
        Action<string> write = delegate(string s)
        {
            var bytes = utf8.GetBytes(s);
            body.Write(bytes, 0, bytes.Length);
        };
        foreach (var field in fields)
        {
            write("--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + field.Key + "\"\r\n\r\n" + field.Value + "\r\n");
        }
        if (filePath != null)
        {
            // Dateiname als rohes UTF-8, so wie Browser ihn senden, damit Umlaute erhalten bleiben.
            write("--" + boundary + "\r\nContent-Disposition: form-data; name=\"name\"; filename=\"" + Path.GetFileName(filePath)
                + "\"\r\nContent-Type: application/x-nzb\r\n\r\n");
            var content = File.ReadAllBytes(filePath);
            body.Write(content, 0, content.Length);
            write("\r\n");
        }
        write("--" + boundary + "--\r\n");

        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Method = "POST";
        request.ContentType = "multipart/form-data; boundary=" + boundary;
        request.UserAgent = "SABnzbd-Upload/2.0";
        request.Timeout = timeout;
        request.AllowAutoRedirect = false; // den Schluessel nie an eine andere Adresse weiterreichen
        request.ServicePoint.Expect100Continue = false;
        request.ContentLength = body.Length;
        try
        {
            using (var stream = request.GetRequestStream()) body.WriteTo(stream);
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if ((int)response.StatusCode != 200)
                    throw new Exception("Der Server antwortet mit HTTP " + (int)response.StatusCode + ". Stimmt die Adresse?");
                return ReadText(response);
            }
        }
        catch (WebException ex)
        {
            var response = ex.Response as HttpWebResponse;
            if (response == null) throw new Exception("SABnzbd ist nicht erreichbar: " + ex.Message);
            var text = ReadText(response).Trim();
            var code = (int)response.StatusCode;
            if (code == 403 && text.IndexOf("API Key", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new BadKeyException("SABnzbd lehnt den Schlüssel ab (" + text + ").");
            if (code == 413) throw new Exception("Die Datei ist dem Server zu groß (HTTP 413).");
            if (code == 502 || code == 503) throw new ProxyException("SABnzbd ist gerade nicht erreichbar (HTTP " + code + ").");
            throw new Exception("Der Server antwortet mit HTTP " + code + ".");
        }
    }

    static string ReadText(HttpWebResponse response)
    {
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
    }

    static Dictionary<string, object> ParseJson(string text)
    {
        try
        {
            var result = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
            if (result != null) return result;
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        throw new Exception("Unter dieser Adresse antwortet keine SABnzbd-API.");
    }

    // "apikey": voller Zugriff samt Live-Stand, "nzbkey": darf nur Downloads hinzufuegen, "badkey": unbekannt.
    public static string KeyKind(string url, string key)
    {
        var fields = new Dictionary<string, string> { { "mode", "auth" }, { "output", "json" }, { "key", key } };
        var auth = Text(ParseJson(Post(ApiUrl(url), fields, null, 10000)), "auth");
        if (auth == "") throw new Exception("Unter dieser Adresse antwortet keine SABnzbd-API.");
        return auth;
    }

    static string Text(Dictionary<string, object> source, string name)
    {
        object value;
        return source.TryGetValue(name, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
    }

    static double Number(Dictionary<string, object> source, string name)
    {
        double value;
        return double.TryParse(Text(source, name), NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
    }

    static Dictionary<string, object> Query(Config config, string mode)
    {
        var fields = new Dictionary<string, string> { { "mode", mode }, { "output", "json" }, { "limit", "20" }, { "apikey", config.Key } };
        object section;
        ParseJson(Post(ApiUrl(config.Url), fields, null, 10000)).TryGetValue(mode, out section);
        var result = section as Dictionary<string, object>;
        if (result == null) throw new Exception("SABnzbd hat eine unerwartete Antwort geschickt.");
        return result;
    }

    static IEnumerable<Dictionary<string, object>> Slots(Dictionary<string, object> section)
    {
        object slots;
        section.TryGetValue("slots", out slots);
        foreach (var slot in (slots as object[]) ?? new object[0])
        {
            var entry = slot as Dictionary<string, object>;
            if (entry != null) yield return entry;
        }
    }

    public static Snapshot GetSnapshot(Config config)
    {
        var queue = Query(config, "queue");
        var history = Query(config, "history");
        var snapshot = new Snapshot
        {
            Paused = Text(queue, "paused") == "True",
            MbPerSecond = Number(queue, "kbpersec") / 1024,
            MbLeft = Number(queue, "mbleft"),
            TimeLeft = Text(queue, "timeleft"),
            QueueCount = (int)Number(queue, "noofslots_total")
        };
        foreach (var slot in Slots(queue))
        {
            object labels;
            slot.TryGetValue("labels", out labels);
            snapshot.Queue.Add(new Job
            {
                Id = Text(slot, "nzo_id"),
                Name = Text(slot, "filename"),
                Status = Text(slot, "status"),
                Mb = Number(slot, "mb"),
                MbLeft = Number(slot, "mbleft"),
                TimeLeft = Text(slot, "timeleft"),
                First = snapshot.Queue.Count == 0,
                Labels = labels is object[] ? string.Join(" ", (object[])labels) : ""
            });
        }
        foreach (var slot in Slots(history))
        {
            snapshot.History.Add(new Job
            {
                Id = Text(slot, "nzo_id"),
                Name = Text(slot, "name"),
                Status = Text(slot, "status"),
                Mb = Number(slot, "bytes") / 1048576,
                Action = Text(slot, "action_line"),
                FailMessage = Text(slot, "fail_message")
            });
        }
        return snapshot;
    }

    // Liefert die Kennung, unter der SABnzbd den Download fuehrt.
    public static string AddFile(Config config, string filePath)
    {
        var fields = new Dictionary<string, string> { { "mode", "addfile" }, { "output", "json" }, { "apikey", config.Key } };
        var answer = ParseJson(Post(ApiUrl(config.Url), fields, filePath, 60000));
        object status, ids, error;
        answer.TryGetValue("status", out status);
        answer.TryGetValue("nzo_ids", out ids);
        answer.TryGetValue("error", out error);
        var list = ids as ICollection;
        if (!(status is bool) || !(bool)status || list == null || list.Count == 0)
        {
            throw new Exception(error != null
                ? "SABnzbd meldet: " + error
                : "SABnzbd hat die Datei nicht angenommen. Sie ist vielleicht beschädigt, leer oder schon einmal geladen worden.");
        }
        foreach (var id in list) return Convert.ToString(id, CultureInfo.InvariantCulture);
        return "";
    }
}

class SetupForm : Form
{
    readonly TextBox url = new TextBox();
    readonly TextBox key = new TextBox();
    readonly Label message = new Label();
    readonly Button save = new Button();
    string acceptedNzbKey;

    public SetupForm(Config config, string hint)
    {
        Text = "SABnzbd Upload einrichten";
        Font = new Font("Segoe UI", 9f);
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 238);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Program.AppIcon;

        AddLabel("Adresse von SABnzbd", 14);
        url.SetBounds(16, 34, 428, 23);
        url.Text = config.Url;
        AddLabel("API-Schlüssel (SABnzbd: Config → Allgemein → API-Schlüssel)", 68);
        key.SetBounds(16, 88, 428, 23);
        key.UseSystemPasswordChar = true;
        message.SetBounds(16, 122, 428, 62);
        message.Text = hint ?? "Der API-Schlüssel wird für den Live-Stand gebraucht. Er erlaubt vollen Zugriff auf SABnzbd und wird deshalb verschlüsselt auf diesem PC gespeichert.";

        save.Text = "Prüfen und speichern";
        save.SetBounds(196, 194, 150, 30);
        save.Click += OnSave;
        var cancel = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel };
        cancel.SetBounds(354, 194, 90, 30);
        Controls.AddRange(new Control[] { url, key, message, save, cancel });
        AcceptButton = save;
        CancelButton = cancel;
        Shown += delegate { Activate(); (config.Key == "" ? url : key).Focus(); };
    }

    void AddLabel(string text, int top)
    {
        var label = new Label { Text = text };
        label.SetBounds(16, top, 428, 18);
        Controls.Add(label);
    }

    void OnSave(object sender, EventArgs e)
    {
        var address = url.Text.Trim();
        var secret = key.Text.Trim();
        Uri parsed;
        if (!Uri.TryCreate(address, UriKind.Absolute, out parsed) || (parsed.Scheme != "https" && parsed.Scheme != "http"))
        {
            ShowError("Bitte eine vollständige Adresse mit https:// eingeben.");
            return;
        }
        if (secret == "")
        {
            ShowError("Bitte den API-Schlüssel einfügen.");
            return;
        }
        save.Enabled = false;
        UseWaitCursor = true;
        try
        {
            var kind = Sab.KeyKind(address, secret);
            if (kind == "badkey") throw new BadKeyException("SABnzbd kennt diesen Schlüssel nicht.");
            if (kind == "nzbkey" && acceptedNzbKey != secret)
            {
                acceptedNzbKey = secret;
                throw new Exception("Das ist der NZB-Schlüssel. Damit klappt nur das Übergeben, nicht der Live-Stand. "
                    + "Zum Speichern trotzdem noch einmal klicken.");
            }
            new Config { Url = address, Key = secret }.Save();
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            save.Enabled = true;
            UseWaitCursor = false;
        }
    }

    void ShowError(string text)
    {
        message.ForeColor = Color.Firebrick;
        message.Text = text;
    }
}

static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    public static Icon AppIcon
    {
        get { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
    }

    // Eigener Name je Installationsordner, damit sich Testkopien und Installation nicht in die Quere kommen.
    static string InstanceName
    {
        get
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(AppDomain.CurrentDomain.BaseDirectory.ToLowerInvariant()));
                return "SABnzbdUpload-" + Process.GetCurrentProcess().SessionId + "-" + BitConverter.ToString(hash, 0, 8).Replace("-", "");
            }
        }
    }

    // Aufruf mit NZB-Dateien, ohne alles (Anzeige oeffnen), mit --setup oder --quit.
    [STAThread]
    static int Main(string[] args)
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // TLS 1.2 und 1.3

        var messages = new List<string>();
        foreach (var arg in args)
        {
            messages.Add(arg == "--setup" || arg == "--quit" ? arg : "file:" + Path.GetFullPath(arg));
        }
        if (messages.Count == 0) messages.Add("--open");

        // Der erste Prozess zeigt das Fenster, jeder weitere reicht seine Dateien dorthin weiter.
        using (var mutex = new Mutex(false, InstanceName))
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                bool first;
                try { first = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { first = true; }
                if (first)
                {
                    try
                    {
                        if (!messages.Contains("--quit")) Application.Run(new WidgetForm(InstanceName, messages));
                        return 0;
                    }
                    finally { mutex.ReleaseMutex(); }
                }
                if (Forward(messages)) return 0;
            }
        }
        MessageBox.Show("Das laufende SABnzbd-Fenster reagiert nicht. Bitte noch einmal versuchen.", "SABnzbd Upload",
            MessageBoxButtons.OK, MessageBoxIcon.Error);
        return 1;
    }

    static bool Forward(List<string> messages)
    {
        try
        {
            using (var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out))
            {
                pipe.Connect(3000);
                using (var writer = new StreamWriter(pipe, new UTF8Encoding(false)))
                {
                    foreach (var message in messages) writer.WriteLine(message);
                }
            }
            return true;
        }
        catch (TimeoutException) { return false; }
        catch (IOException) { return false; }
    }

    public static bool Setup(string hint)
    {
        using (var form = new SetupForm(Config.Load(), hint)) return form.ShowDialog() == DialogResult.OK;
    }

    public static void Log(string line)
    {
        try
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "upload.log");
            File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n", new UTF8Encoding(false));
        }
        catch (IOException) { }
    }
}
