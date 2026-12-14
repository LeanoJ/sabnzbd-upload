// Kleines, verschiebbares Fenster: bestaetigt die Uebergabe und zeigt den Stand der Downloads.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class WidgetSettings
{
    public int Left, Edge;
    public bool HasPosition, EdgeIsBottom, KeepOpen, OnTop = true;

    static string FilePath
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "widget.txt"); }
    }

    public static WidgetSettings Load()
    {
        var settings = new WidgetSettings();
        if (!File.Exists(FilePath)) return settings;
        foreach (var line in File.ReadAllLines(FilePath))
        {
            var parts = line.Split('=');
            int value;
            if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) continue;
            switch (parts[0])
            {
                case "left": settings.Left = value; settings.HasPosition = true; break;
                case "edge": settings.Edge = value; break;
                case "edgeIsBottom": settings.EdgeIsBottom = value == 1; break;
                case "keepOpen": settings.KeepOpen = value == 1; break;
                case "onTop": settings.OnTop = value == 1; break;
            }
        }
        return settings;
    }

    public void Save()
    {
        var lines = new List<string>();
        if (HasPosition)
        {
            lines.Add("left=" + Left.ToString(CultureInfo.InvariantCulture));
            lines.Add("edge=" + Edge.ToString(CultureInfo.InvariantCulture));
            lines.Add("edgeIsBottom=" + (EdgeIsBottom ? 1 : 0));
        }
        lines.Add("keepOpen=" + (KeepOpen ? 1 : 0));
        lines.Add("onTop=" + (OnTop ? 1 : 0));
        try { File.WriteAllLines(FilePath, lines); }
        catch (IOException) { }
    }
}

enum UploadState { Sending, Sent, Failed }

class Upload
{
    public string File, Name, Id = "", Error;
    public UploadState State;
    public DateTime Changed = DateTime.UtcNow;
    public int PollsUnseen;
}

class Finished
{
    public Job Job;
    public DateTime At;
}

enum RowTone { Normal, Good, Bad, Link }

class Row
{
    public string Name, Right = "", Detail;
    public double Percent = -1;      // unter 0: kein Balken
    public bool Busy;                // laeuft ohne bekannten Fortschritt
    public bool Muted;               // wartet oder pausiert
    public RowTone Tone;
    public int Top, Height, DetailHeight;
}

class WidgetForm : Form
{
    const int MaxRows = 5;
    static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
    static readonly TimeSpan FreshTime = TimeSpan.FromSeconds(6);
    static readonly TimeSpan CloseDelay = TimeSpan.FromSeconds(20);

    readonly string pipeName;
    readonly List<string> startMessages;
    readonly WidgetSettings settings = WidgetSettings.Load();
    readonly BlockingCollection<Upload> pending = new BlockingCollection<Upload>();
    readonly AutoResetEvent pollNow = new AutoResetEvent(false);
    readonly System.Windows.Forms.Timer second = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly System.Windows.Forms.Timer animation = new System.Windows.Forms.Timer { Interval = 40 };

    // Nur im Fenster-Thread benutzt
    readonly List<Upload> uploads = new List<Upload>();
    readonly HashSet<string> known = new HashSet<string>();
    readonly Dictionary<string, Finished> finished = new Dictionary<string, Finished>();
    List<Row> rows = new List<Row>();
    int hiddenRows;
    Snapshot snapshot;
    string keyKind = "";             // leer: noch nicht geprueft
    int failedPolls;
    bool openedByHand, dialogOpen, closeAfterUploads, dragging;
    DateTime quietSince = DateTime.UtcNow;
    string title = "SABnzbd", subtitle = "Verbinde …";
    Rectangle closeButton, menuButton;
    Point mouse = new Point(-1, -1), grip;
    float phase;

    volatile bool stopping;
    volatile bool keyChanged = true;

    readonly float scale;
    readonly Font titleFont, nameFont, detailFont, closeFont, menuFont;
    Color back, text, subtle, track, accent, good, bad, hover;

    public WidgetForm(string pipeName, List<string> startMessages)
    {
        this.pipeName = pipeName;
        this.startMessages = startMessages;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        titleFont = new Font("Segoe UI Semibold", 11f);
        nameFont = new Font("Segoe UI", 9f);
        detailFont = new Font("Segoe UI", 8.25f);
        closeFont = new Font("Segoe MDL2 Assets", 7.5f);
        menuFont = new Font("Segoe MDL2 Assets", 11f);

        Text = "SABnzbd";
        Icon = Program.AppIcon;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        LoadColors();
        Rebuild();
    }

    // ---- Fenster ----

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80;                             // nicht in Alt+Tab
            if (settings.OnTop) p.ExStyle |= 0x8;          // die Eigenschaft TopMost wuerde den Fokus stehlen
            return p;
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var round = 2;
        DwmSetWindowAttribute(Handle, 33, ref round, 4); // runde Ecken, unter Windows 10 ohne Wirkung
        ApplyBorderColor();
    }

    void ApplyBorderColor()
    {
        var border = ColorTranslator.ToWin32(track);
        DwmSetWindowAttribute(Handle, 34, ref border, 4);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        StartThread(ListenForFiles); // zuerst, damit weitere Doppelklicks auch waehrend der Einrichtung ankommen
        foreach (var message in startMessages)
        {
            if (message != "--setup") Receive(message);
        }
        if ((startMessages.Contains("--setup") || Config.Load().Key == "") && !ChangeKey(null) && Config.Load().Key == "")
        {
            uploads.Clear();
            Close();
            return;
        }
        StartThread(SendFiles);
        StartThread(Poll);
        second.Tick += delegate { EverySecond(); };
        second.Start();
        animation.Tick += delegate { phase = (phase + 0.02f) % 1f; Invalidate(); };
    }

    static void StartThread(ThreadStart work)
    {
        new Thread(work) { IsBackground = true }.Start();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Laufende Uebergaben noch zu Ende bringen, das Fenster ist dabei schon weg.
        if (e.CloseReason == CloseReason.UserClosing && uploads.Exists(u => u.State == UploadState.Sending))
        {
            e.Cancel = true;
            closeAfterUploads = true;
            Hide();
            return;
        }
        stopping = true;
        pollNow.Set();
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        base.OnFormClosing(e);
    }

    void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        Ui(delegate { LoadColors(); ApplyBorderColor(); Invalidate(); });
    }

    void OnDisplayChanged(object sender, EventArgs e)
    {
        Ui(delegate { Place(Height); });
    }

    void Ui(Action action)
    {
        if (stopping) return;
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }

    void LoadColors()
    {
        var light = 1;
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
        {
            if (key != null) light = (key.GetValue("AppsUseLightTheme") as int?) ?? 1;
        }
        var dark = light == 0;
        back = dark ? Color.FromArgb(32, 35, 38) : Color.FromArgb(251, 251, 251);
        text = dark ? Color.FromArgb(241, 242, 243) : Color.FromArgb(27, 29, 31);
        subtle = dark ? Color.FromArgb(163, 169, 175) : Color.FromArgb(92, 97, 102);
        track = dark ? Color.FromArgb(60, 65, 70) : Color.FromArgb(219, 222, 225);
        hover = dark ? Color.FromArgb(52, 56, 60) : Color.FromArgb(232, 234, 236);
        accent = dark ? Color.FromArgb(255, 193, 7) : Color.FromArgb(222, 148, 0);
        good = dark ? Color.FromArgb(110, 200, 115) : Color.FromArgb(40, 122, 46);
        bad = dark ? Color.FromArgb(244, 125, 115) : Color.FromArgb(190, 40, 35);
        BackColor = back;
    }

    int S(float value) { return (int)Math.Round(value * scale); }

    // ---- Position: gemerkt wird die Kante, von der aus das Fenster waechst ----

    void Place(int height)
    {
        var width = S(340);
        if (dragging)
        {
            if (Height != height) Height = height;
            return;
        }
        int left = settings.Left, top;
        var area = Screen.PrimaryScreen.WorkingArea;
        if (settings.HasPosition)
        {
            top = settings.EdgeIsBottom ? settings.Edge - height : settings.Edge;
            area = Screen.FromRectangle(new Rectangle(left, top, width, height)).WorkingArea;
        }
        else
        {
            left = area.Right - width - S(16);
            top = area.Bottom - height - S(16);
        }
        left = Math.Max(area.Left, Math.Min(left, area.Right - width));
        top = Math.Max(area.Top, Math.Min(top, area.Bottom - height));
        var bounds = new Rectangle(left, top, width, height);
        if (Bounds != bounds) Bounds = bounds;
    }

    void RememberPosition()
    {
        var area = Screen.FromControl(this).WorkingArea;
        settings.HasPosition = true;
        settings.Left = Left;
        settings.EdgeIsBottom = Top + Height / 2 > area.Top + area.Height / 2;
        settings.Edge = settings.EdgeIsBottom ? Bottom : Top;
        settings.Save();
    }

    // ---- Auftraege von Doppelklicks ----

    void ListenForFiles()
    {
        while (!stopping)
        {
            try
            {
                using (var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1))
                {
                    pipe.WaitForConnection();
                    using (var reader = new StreamReader(pipe, Encoding.UTF8))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            var message = line;
                            Ui(delegate { Receive(message); });
                        }
                    }
                }
            }
            catch (IOException) { Thread.Sleep(200); }
        }
    }

    void Receive(string message)
    {
        if (message == "--quit") { Close(); return; }
        closeAfterUploads = false;
        if (!Visible) Show();
        if (message == "--setup") { ChangeKey(null); return; }
        if (message == "--open") { openedByHand = true; return; }
        var file = message.Substring("file:".Length);
        uploads.RemoveAll(u => u.State == UploadState.Failed && string.Equals(u.File, file, StringComparison.OrdinalIgnoreCase));
        var upload = new Upload { File = file, Name = Path.GetFileNameWithoutExtension(file) };
        uploads.Add(upload);
        pending.Add(upload);
        Rebuild();
    }

    void SendFiles()
    {
        foreach (var upload in pending.GetConsumingEnumerable())
        {
            var current = upload;
            string error, id = "";
            while (true)
            {
                error = null;
                try { id = Sab.AddFile(Config.Load(), current.File); }
                catch (BadKeyException ex)
                {
                    error = ex.Message;
                    var again = false;
                    var hint = ex.Message + " Bitte den aktuellen API-Schlüssel einfügen.";
                    try { Invoke((Action)delegate { again = ChangeKey(hint); }); }
                    catch (InvalidOperationException) { }
                    if (again) continue;
                }
                catch (Exception ex) { error = ex.Message; }
                break;
            }
            Program.Log((error == null ? "OK      " : "FEHLER  ") + Path.GetFileName(current.File) + (error == null ? "" : ": " + error));
            Ui(delegate
            {
                current.Changed = DateTime.UtcNow;
                current.Id = id;
                current.Error = error;
                current.State = error == null ? UploadState.Sent : UploadState.Failed;
                if (id != "") known.Add(id);
                if (error != null && !Visible) { closeAfterUploads = false; Show(); }
                Rebuild();
                if (closeAfterUploads && !uploads.Exists(u => u.State == UploadState.Sending)) Close();
            });
            pollNow.Set();
        }
    }

    bool ChangeKey(string hint)
    {
        if (dialogOpen) return false;
        dialogOpen = true;
        try
        {
            if (!Program.Setup(hint)) return false;
            keyKind = "";
            keyChanged = true;
            pollNow.Set();
            return true;
        }
        finally { dialogOpen = false; }
    }

    // ---- Stand abfragen ----

    void Poll()
    {
        var kind = "";
        while (!stopping)
        {
            try
            {
                if (keyChanged) { keyChanged = false; kind = ""; }
                var config = Config.Load();
                if (kind == "") kind = Sab.KeyKind(config.Url, config.Key);
                // Ohne gueltigen API-Schluessel nicht abfragen: SABnzbd wuerde jedes Mal eine Warnung anlegen.
                var result = kind == "apikey" ? Sab.GetSnapshot(config) : null;
                var currentKind = kind;
                Ui(delegate { failedPolls = 0; keyKind = currentKind; Apply(result); });
            }
            catch (BadKeyException)
            {
                kind = "badkey";
                Ui(delegate { failedPolls = 0; keyKind = "badkey"; Apply(null); });
            }
            catch (Exception)
            {
                Ui(delegate { failedPolls++; Rebuild(); });
            }
            pollNow.WaitOne(2000);
        }
    }

    void Apply(Snapshot next)
    {
        snapshot = next;
        if (next != null)
        {
            var present = new HashSet<string>();
            foreach (var job in next.Queue) { known.Add(job.Id); present.Add(job.Id); finished.Remove(job.Id); }
            foreach (var job in next.History)
            {
                present.Add(job.Id);
                if (!IsFinished(job)) known.Add(job.Id);
                else if (known.Contains(job.Id) && !finished.ContainsKey(job.Id))
                    finished[job.Id] = new Finished { Job = job, At = DateTime.UtcNow };
            }
            foreach (var upload in uploads)
            {
                if (upload.State != UploadState.Sent) continue;
                upload.PollsUnseen = present.Contains(upload.Id) ? 0 : upload.PollsUnseen + 1;
            }
            uploads.RemoveAll(u => u.State == UploadState.Sent && !IsFresh(u) && (present.Contains(u.Id) || u.PollsUnseen > 3));
        }
        Rebuild();
    }

    static bool IsFinished(Job job) { return job.Status == "Completed" || job.Status == "Failed"; }

    static bool IsFresh(Upload upload) { return DateTime.UtcNow - upload.Changed < FreshTime; }

    void EverySecond()
    {
        var now = DateTime.UtcNow;
        foreach (var id in new List<string>(finished.Keys))
        {
            var limit = finished[id].Job.Status == "Failed" ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(10);
            if (now - finished[id].At > limit) finished.Remove(id);
        }
        uploads.RemoveAll(u => u.State == UploadState.Sent && now - u.Changed > TimeSpan.FromMinutes(10));
        Rebuild();

        if (Busy() || Bounds.Contains(Cursor.Position)) quietSince = now;
        if (!settings.KeepOpen && !openedByHand && !dialogOpen && Visible && now - quietSince > CloseDelay) Close();
    }

    // Solange etwas laeuft, schiefging oder unklar ist, bleibt das Fenster offen.
    bool Busy()
    {
        if (uploads.Exists(u => u.State != UploadState.Sent || IsFresh(u))) return true;
        foreach (var item in finished.Values) if (item.Job.Status == "Failed") return true;
        if (keyKind == "nzbkey") return false;
        if (snapshot == null || failedPolls > 0) return true;
        return snapshot.QueueCount > 0 || snapshot.History.Exists(j => !IsFinished(j));
    }

    // ---- Inhalt ----

    void Rebuild()
    {
        var list = new List<Row>();
        var shown = new HashSet<string>();

        foreach (var upload in uploads)
        {
            if (upload.State == UploadState.Failed)
                list.Add(new Row { Name = upload.Name, Detail = upload.Error, Tone = RowTone.Bad });
            else if (upload.State == UploadState.Sending)
                list.Add(new Row { Name = upload.Name, Detail = "Wird an SABnzbd übergeben …", Busy = true, Percent = 0 });
            else if (IsFresh(upload) || snapshot == null)
            {
                list.Add(new Row { Name = upload.Name, Detail = "✓  An SABnzbd übergeben", Tone = RowTone.Good });
                shown.Add(upload.Id);
            }
        }
        var processing = 0;
        if (snapshot != null)
        {
            foreach (var job in snapshot.History)
            {
                if (IsFinished(job)) continue;
                processing++;
                if (shown.Add(job.Id)) list.Add(ProcessingRow(job));
            }
            foreach (var job in snapshot.Queue)
            {
                if (shown.Add(job.Id)) list.Add(QueueRow(job));
            }
        }
        var done = new List<Finished>(finished.Values);
        done.Sort((a, b) => b.At.CompareTo(a.At));
        foreach (var item in done)
        {
            if (!shown.Add(item.Job.Id)) continue;
            var failed = item.Job.Status == "Failed";
            var row = new Row
            {
                Name = item.Job.Name,
                Tone = failed ? RowTone.Bad : RowTone.Good,
                Detail = failed
                    ? "Fehlgeschlagen" + (item.Job.FailMessage == "" ? "" : ": " + item.Job.FailMessage)
                    : "✓  Fertig" + (item.Job.Mb > 0 ? " · " + FormatSize(item.Job.Mb) : "")
            };
            if (failed) list.Insert(0, row); else list.Add(row);
        }

        hiddenRows = Math.Max(0, list.Count - MaxRows);
        if (snapshot != null) hiddenRows += Math.Max(0, snapshot.QueueCount - snapshot.Queue.Count);
        if (list.Count > MaxRows) list.RemoveRange(MaxRows, list.Count - MaxRows);
        if (keyKind == "nzbkey")
            list.Add(new Row { Name = "Live-Stand einschalten", Detail = "Hier klicken und den API-Schlüssel eintragen", Tone = RowTone.Link });
        if (keyKind == "badkey")
            list.Add(new Row { Name = "Schlüssel wird nicht mehr angenommen", Detail = "Hier klicken und neu eintragen", Tone = RowTone.Link });

        SetHeader(processing);
        rows = list;
        var y = S(56);
        foreach (var row in rows)
        {
            row.Top = y;
            row.DetailHeight = row.Tone == RowTone.Bad ? WrappedHeight(row.Detail) : S(17);
            row.Height = (row.Percent >= 0 ? S(37) : S(27)) + row.DetailHeight;
            y += row.Height;
        }
        if (hiddenRows > 0) y += S(22);
        Place(y + S(rows.Count > 0 ? 6 : 0));
        animation.Enabled = rows.Exists(r => r.Busy);
        AccessibleName = title + ", " + subtitle;
        Invalidate();
    }

    int WrappedHeight(string value)
    {
        var needed = TextRenderer.MeasureText(value, detailFont, new Size(S(340) - 2 * S(16), 1000), Wrapped).Height;
        return Math.Max(S(17), Math.Min(needed + S(2), 3 * S(15)));
    }

    void SetHeader(int processing)
    {
        if (failedPolls >= 2) { title = "SABnzbd nicht erreichbar"; subtitle = "Neuer Versuch läuft …"; return; }
        if (snapshot == null)
        {
            title = "SABnzbd";
            subtitle = keyKind == "" ? "Verbinde …" : "Übergabe von NZB-Dateien";
            return;
        }
        var left = FormatSize(snapshot.MbLeft) + " übrig";
        if (snapshot.QueueCount > 0 && snapshot.Paused) { title = "Pausiert"; subtitle = left; }
        else if (snapshot.QueueCount > 0 && snapshot.MbPerSecond >= 0.05)
        {
            title = snapshot.MbPerSecond.ToString("0.0", German) + " MB/s";
            var time = Duration(snapshot.TimeLeft);
            subtitle = left + (time == "" ? "" : " · noch " + time);
        }
        else if (snapshot.QueueCount > 0) { title = "Wartet auf Daten"; subtitle = left; }
        else if (processing > 0) { title = "Wird verarbeitet"; subtitle = "Download abgeschlossen"; }
        else
        {
            var failed = 0;
            foreach (var item in finished.Values) if (item.Job.Status == "Failed") failed++;
            title = failed > 0 ? failed + " fehlgeschlagen" : finished.Count > 0 ? "Alles erledigt" : "Keine Downloads";
            subtitle = "Warteschlange ist leer";
        }
    }

    Row QueueRow(Job job)
    {
        var percent = job.Mb > 0 ? Math.Max(0, Math.Min(100, (job.Mb - job.MbLeft) / job.Mb * 100)) : 0;
        var amount = percent > 0 ? FormatSize(job.Mb - job.MbLeft) + " von " + FormatSize(job.Mb) : FormatSize(job.Mb);
        var row = new Row { Name = job.Name, Percent = percent, Right = Math.Floor(percent).ToString("0", German) + " %" };
        if (snapshot.Paused || job.Status == "Paused")
        {
            var duplicate = job.Labels.IndexOf("dup", StringComparison.OrdinalIgnoreCase) >= 0;
            row.Detail = (duplicate ? "Pausiert, schon einmal geladen · " : "Pausiert · ") + amount;
            row.Muted = true;
        }
        else if (job.Status == "Grabbing") row.Detail = "NZB wird geholt";
        else if (job.Status == "Checking") row.Detail = "Wird vorab geprüft";
        else if (job.Status == "Fetching") row.Detail = "Lädt Reparaturdaten · " + amount;
        else if (job.Status == "Propagating") { row.Detail = "Wartet auf Verfügbarkeit · " + amount; row.Muted = true; }
        else if (!job.First && percent <= 0) { row.Detail = "Wartet · " + amount; row.Muted = true; row.Right = ""; }
        else
        {
            var time = Duration(job.TimeLeft);
            row.Detail = amount + (time == "" ? "" : " · noch " + time);
        }
        return row;
    }

    static Row ProcessingRow(Job job)
    {
        var row = new Row { Name = job.Name, Percent = 0, Busy = true };
        switch (job.Status)
        {
            case "Queued": row.Detail = "Wartet auf Verarbeitung"; row.Muted = true; row.Busy = false; return row;
            case "QuickCheck":
            case "Verifying": row.Detail = "Wird überprüft"; break;
            case "Repairing": row.Detail = "Wird repariert"; break;
            case "Extracting": row.Detail = "Wird entpackt"; break;
            case "Moving": row.Detail = "Wird verschoben"; break;
            case "Running": row.Detail = "Skript läuft"; break;
            case "Fetching": row.Detail = "Lädt Reparaturdaten"; break;
            default: row.Detail = job.Status; break;
        }
        // SABnzbd nennt den Fortschritt nur als Text, etwa "Unpacking: 03/12" oder "Repairing: 45%".
        var percent = Regex.Match(job.Action, @"(\d{1,3})\s*%");
        var count = Regex.Match(job.Action, @"(\d+)\s*/\s*(\d+)");
        double value = -1;
        if (percent.Success) value = double.Parse(percent.Groups[1].Value, CultureInfo.InvariantCulture);
        else if (count.Success)
        {
            var total = double.Parse(count.Groups[2].Value, CultureInfo.InvariantCulture);
            if (total > 0) value = double.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture) / total * 100;
        }
        if (value >= 0)
        {
            row.Percent = Math.Min(100, value);
            row.Busy = false;
            row.Right = Math.Floor(row.Percent).ToString("0", German) + " %";
        }
        return row;
    }

    static string FormatSize(double mb)
    {
        return mb >= 1000 ? (mb / 1024).ToString("0.0", German) + " GB" : mb.ToString("0", German) + " MB";
    }

    // Macht aus "1:02:03" oder "2:01:02:03" eine lesbare Angabe.
    static string Duration(string value)
    {
        var total = 0L;
        var parts = (value ?? "").Split(':');
        var factors = new[] { 86400, 3600, 60, 1 };
        if (parts.Length < 3 || parts.Length > 4) return "";
        for (var i = 0; i < parts.Length; i++)
        {
            int number;
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return "";
            total += (long)number * factors[i + 4 - parts.Length];
        }
        if (total <= 0) return "";
        if (total < 60) return total + " Sek.";
        if (total < 3570) return (total + 30) / 60 + " Min.";
        if (total < 86400) return total / 3600 + " Std. " + total % 3600 / 60 + " Min.";
        return total / 86400 + " Tg. " + total % 86400 / 3600 + " Std.";
    }

    // ---- Zeichnen ----

    const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
        | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;

    const TextFormatFlags Wrapped = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis
        | TextFormatFlags.NoPadding;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int pad = S(16), inner = Width - 2 * pad;

        closeButton = new Rectangle(Width - S(38), S(12), S(28), S(28));
        menuButton = new Rectangle(closeButton.Left - S(30), S(12), S(28), S(28));
        TextRenderer.DrawText(g, title, titleFont, new Rectangle(pad, S(9), menuButton.Left - pad - S(6), S(22)), text, Line);
        TextRenderer.DrawText(g, subtitle, detailFont, new Rectangle(pad, S(31), menuButton.Left - pad - S(6), S(17)), subtle, Line);
        DrawButton(g, menuButton, "\uE712", menuFont);
        DrawButton(g, closeButton, "\uE8BB", closeFont);

        foreach (var row in rows)
        {
            if (row.Tone == RowTone.Link && RowAt(mouse) == row)
                using (var brush = new SolidBrush(hover)) g.FillRectangle(brush, 0, row.Top, Width, row.Height);
            var rightWidth = row.Right == "" ? 0 : S(44);
            TextRenderer.DrawText(g, row.Name, nameFont, new Rectangle(pad, row.Top + S(3), inner - rightWidth, S(19)),
                row.Tone == RowTone.Link ? accent : text, Line);
            if (rightWidth > 0)
                TextRenderer.DrawText(g, row.Right, nameFont, new Rectangle(pad + inner - rightWidth, row.Top + S(3), rightWidth, S(19)),
                    row.Muted ? subtle : text, Line | TextFormatFlags.Right);
            var detailTop = row.Top + S(22);
            if (row.Percent >= 0)
            {
                DrawBar(g, new RectangleF(pad, row.Top + S(25), inner, S(4)), row);
                detailTop = row.Top + S(32);
            }
            var color = row.Tone == RowTone.Good ? good : row.Tone == RowTone.Bad ? bad : subtle;
            TextRenderer.DrawText(g, row.Detail, detailFont, new Rectangle(pad, detailTop, inner, row.DetailHeight), color,
                row.Tone == RowTone.Bad ? Wrapped : Line);
        }
        if (hiddenRows > 0)
            TextRenderer.DrawText(g, "+ " + hiddenRows + (hiddenRows == 1 ? " weiterer" : " weitere"), detailFont,
                new Rectangle(pad, Height - S(28), inner, S(17)), subtle, Line);
    }

    void DrawButton(Graphics g, Rectangle area, string glyph, Font font)
    {
        var active = area.Contains(mouse);
        if (active)
            using (var brush = new SolidBrush(hover)) FillRound(g, brush, area, S(5));
        TextRenderer.DrawText(g, glyph, font, area, active ? text : subtle,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    void DrawBar(Graphics g, RectangleF area, Row row)
    {
        using (var brush = new SolidBrush(track)) FillRound(g, brush, area, area.Height / 2);
        using (var brush = new SolidBrush(row.Muted ? subtle : accent))
        {
            if (row.Busy)
            {
                var length = area.Width * 0.3f;
                var start = area.Left - length + (area.Width + length) * phase;
                var from = Math.Max(area.Left, start);
                var to = Math.Min(area.Right, start + length);
                if (to - from > area.Height) FillRound(g, brush, new RectangleF(from, area.Top, to - from, area.Height), area.Height / 2);
            }
            else if (row.Percent > 0)
            {
                var length = Math.Max(area.Height, (float)(area.Width * row.Percent / 100));
                FillRound(g, brush, new RectangleF(area.Left, area.Top, length, area.Height), area.Height / 2);
            }
        }
    }

    static void FillRound(Graphics g, Brush brush, RectangleF area, float radius)
    {
        var d = radius * 2;
        using (var path = new GraphicsPath())
        {
            path.AddArc(area.Left, area.Top, d, d, 180, 90);
            path.AddArc(area.Right - d, area.Top, d, d, 270, 90);
            path.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
            path.AddArc(area.Left, area.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }

    // ---- Maus ----

    Row RowAt(Point point)
    {
        return rows.Find(r => point.Y >= r.Top && point.Y < r.Top + r.Height);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragging)
        {
            Location = new Point(Left + e.X - grip.X, Top + e.Y - grip.Y);
            return;
        }
        mouse = e.Location;
        var row = RowAt(mouse);
        Cursor = row != null && row.Tone == RowTone.Link ? Cursors.Hand : Cursors.Default;
        Invalidate();
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        mouse = new Point(-1, -1);
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right) { ShowMenu(e.Location); return; }
        if (e.Button != MouseButtons.Left) return;
        if (closeButton.Contains(e.Location)) { Close(); return; }
        if (menuButton.Contains(e.Location)) { ShowMenu(new Point(menuButton.Left, menuButton.Bottom)); return; }
        var row = RowAt(e.Location);
        if (row != null && row.Tone == RowTone.Link) { ChangeKey(null); return; }

        dragging = true; // der Sekundentakt laeuft beim Ziehen weiter und darf das Fenster nicht zurueckholen
        grip = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        EndDrag();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        RememberPosition();
        Place(Height); // ganz auf den Bildschirm holen, falls ein Rand uebersteht
    }

    void ShowMenu(Point at)
    {
        var keepOpen = new MenuItem("Immer offen lassen", delegate
        {
            settings.KeepOpen = !settings.KeepOpen;
            settings.Save();
            quietSince = DateTime.UtcNow;
        });
        var onTop = new MenuItem("Immer im Vordergrund", delegate
        {
            settings.OnTop = !settings.OnTop;
            settings.Save();
            SetWindowPos(Handle, (IntPtr)(settings.OnTop ? -1 : -2), 0, 0, 0, 0, 0x13);
        });
        keepOpen.Checked = settings.KeepOpen;
        onTop.Checked = settings.OnTop;
        new ContextMenu(new[]
        {
            new MenuItem("SABnzbd im Browser öffnen", delegate { Process.Start(Config.Load().Url); }),
            new MenuItem("-"),
            keepOpen,
            onTop,
            new MenuItem("Adresse und Schlüssel ändern …", delegate { ChangeKey(null); }),
            new MenuItem("-"),
            new MenuItem("Schließen", delegate { Close(); })
        }).Show(this, at);
    }
}
