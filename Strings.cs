// Translations. The code contains the English texts, this file maps them to German.
// The language follows the Windows display language: German on a German Windows, English everywhere else.
using System.Collections.Generic;
using System.Globalization;

static class L
{
    public static readonly bool IsGerman = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    // Decimal comma or decimal point
    public static readonly CultureInfo Numbers = IsGerman ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.InvariantCulture;

    static readonly Dictionary<string, string> German = new Dictionary<string, string>
    {
        // Errors
        { "The server replied with HTTP {0}. Is the address correct?", "Der Server antwortet mit HTTP {0}. Stimmt die Adresse?" },
        { "The server replied with HTTP {0}.", "Der Server antwortet mit HTTP {0}." },
        { "Can't reach SABnzbd: {0}", "SABnzbd ist nicht erreichbar: {0}" },
        { "SABnzbd is unavailable right now (HTTP {0}).", "SABnzbd ist gerade nicht erreichbar (HTTP {0})." },
        { "SABnzbd rejected the key ({0}).", "SABnzbd lehnt den Schlüssel ab ({0})." },
        { "SABnzbd doesn't know this key.", "SABnzbd kennt diesen Schlüssel nicht." },
        { "The file is too large for the server (HTTP 413).", "Die Datei ist dem Server zu groß (HTTP 413)." },
        { "There is no SABnzbd API at this address.", "Unter dieser Adresse antwortet keine SABnzbd-API." },
        { "SABnzbd sent an unexpected reply.", "SABnzbd hat eine unerwartete Antwort geschickt." },
        { "SABnzbd says: {0}", "SABnzbd meldet: {0}" },
        { "SABnzbd didn't accept the file. It may be damaged, empty or already downloaded.",
          "SABnzbd hat die Datei nicht angenommen. Sie ist vielleicht beschädigt, leer oder schon einmal geladen worden." },
        { "The open SABnzbd window isn't responding. Please try again.",
          "Das laufende SABnzbd-Fenster reagiert nicht. Bitte noch einmal versuchen." },
        { "SABnzbd has no category \"{0}\". Fix rules.txt or add it in SABnzbd under Config → Categories.",
          "In SABnzbd gibt es keine Kategorie „{0}“. Bitte rules.txt korrigieren oder die Kategorie in SABnzbd unter Config → Categories anlegen." },

        // Category rules
        { "rules.txt line {0} ignored, expected \"pattern = category\"", "rules.txt Zeile {0} ignoriert, erwartet wird „Muster = Kategorie“" },
        { "Category {0}", "Kategorie {0}" },

        // Setup dialog
        { "Set up SABnzbd Upload", "SABnzbd Upload einrichten" },
        { "SABnzbd address", "Adresse von SABnzbd" },
        { "API key (in SABnzbd: Config → General → API Key)", "API-Schlüssel (in SABnzbd: Config → Allgemein → API-Schlüssel)" },
        { "The API key is needed for the live status. It gives full access to SABnzbd, so it is stored encrypted on this PC.",
          "Der API-Schlüssel wird für den Live-Stand gebraucht. Er erlaubt vollen Zugriff auf SABnzbd und wird deshalb verschlüsselt auf diesem PC gespeichert." },
        { "Check and save", "Prüfen und speichern" },
        { "Cancel", "Abbrechen" },
        { "Enter a full address starting with http:// or https://.", "Bitte eine vollständige Adresse mit http:// oder https:// eingeben." },
        { "Paste the API key.", "Bitte den API-Schlüssel einfügen." },
        { "Paste the current API key.", "Bitte den aktuellen API-Schlüssel einfügen." },
        { "This is the NZB key. It can send files but not show the live status. Click again to save it anyway.",
          "Das ist der NZB-Schlüssel. Damit klappt nur das Übergeben, nicht der Live-Stand. Zum Speichern trotzdem noch einmal klicken." },

        // Window header
        { "Connecting …", "Verbinde …" },
        { "Can't reach SABnzbd", "SABnzbd nicht erreichbar" },
        { "Trying again …", "Neuer Versuch läuft …" },
        { "Sends NZB files", "Übergabe von NZB-Dateien" },
        { "Paused", "Pausiert" },
        { "{0} left", "{0} übrig" },
        { "{0} left · {1}", "{0} übrig · noch {1}" },
        { "Waiting for data", "Wartet auf Daten" },
        { "Processing", "Wird verarbeitet" },
        { "Download complete", "Download abgeschlossen" },
        { "{0} failed", "{0} fehlgeschlagen" },
        { "All done", "Alles erledigt" },
        { "No downloads", "Keine Downloads" },
        { "The queue is empty", "Warteschlange ist leer" },

        // Uploads
        { "Sending to SABnzbd …", "Wird an SABnzbd übergeben …" },
        { "Sent to SABnzbd", "An SABnzbd übergeben" },
        { "Turn on live status", "Live-Stand einschalten" },
        { "Click here and enter the API key", "Hier klicken und den API-Schlüssel eintragen" },
        { "The key is no longer accepted", "Schlüssel wird nicht mehr angenommen" },
        { "Click here and enter it again", "Hier klicken und neu eintragen" },

        // Downloads
        { "{0} of {1}", "{0} von {1}" },
        { "{0} · {1} left", "{0} · noch {1}" },
        { "Waiting · {0}", "Wartet · {0}" },
        { "Paused · {0}", "Pausiert · {0}" },
        { "Paused, downloaded before · {0}", "Pausiert, schon einmal geladen · {0}" },
        { "Fetching NZB", "NZB wird geholt" },
        { "Checking availability", "Wird vorab geprüft" },
        { "Fetching repair data · {0}", "Lädt Reparaturdaten · {0}" },
        { "Fetching repair data", "Lädt Reparaturdaten" },
        { "Waiting for propagation · {0}", "Wartet auf Verfügbarkeit · {0}" },
        { "Waiting for processing", "Wartet auf Verarbeitung" },
        { "Verifying", "Wird überprüft" },
        { "Repairing", "Wird repariert" },
        { "Unpacking", "Wird entpackt" },
        { "Moving", "Wird verschoben" },
        { "Running script", "Skript läuft" },
        { "Done", "Fertig" },
        { "Failed", "Fehlgeschlagen" },
        { "+ {0} more", "+ {0} weitere" },

        // Units
        { "{0}%", "{0} %" },
        { "{0} sec", "{0} Sek." },
        { "{0} min", "{0} Min." },
        { "{0} hr {1} min", "{0} Std. {1} Min." },
        { "{0} d {1} hr", "{0} Tg. {1} Std." },

        // Menu
        { "Open SABnzbd in browser", "SABnzbd im Browser öffnen" },
        { "Always keep open", "Immer offen lassen" },
        { "Always on top", "Immer im Vordergrund" },
        { "Change address and key …", "Adresse und Schlüssel ändern …" },
        { "Category rules …", "Regeln für Kategorien …" },
        { "Close", "Schließen" }
    };

    public static string T(string english, params object[] values)
    {
        string text;
        if (!IsGerman || !German.TryGetValue(english, out text)) text = english;
        return values.Length == 0 ? text : string.Format(Numbers, text, values);
    }
}
