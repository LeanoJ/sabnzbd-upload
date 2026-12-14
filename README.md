# SABnzbd Upload

NZB-Datei doppelklicken, fertig: Das Programm übergibt sie an dein [SABnzbd](https://sabnzbd.org) und zeigt in einem kleinen Fenster, was gerade lädt. Für Windows, wenn SABnzbd auf einem anderen Gerät läuft, etwa auf einem NAS oder Server.

![Links die Bestätigung nach der Übergabe, rechts laufende Downloads](docs/screenshot.png)

## Was es kann

- Übergibt NZB-Dateien per Doppelklick, auch mehrere auf einmal.
- Bestätigt die Übergabe oder nennt den Grund, wenn sie nicht klappt.
- Zeigt die ganze Warteschlange live: Tempo, Restzeit, Fortschritt, Prüfen, Reparieren und Entpacken.
- Lässt sich frei verschieben und merkt sich die Stelle.
- Schließt sich 20 Sekunden nach dem letzten Download von selbst. Über das Menü (⋯) bleibt es auf Wunsch immer offen.
- Folgt dem hellen oder dunklen Design von Windows.

## Installieren

Du brauchst Windows 10 oder 11 mit .NET Framework 4.8 (ab Windows 10 Version 1903 enthalten). Adminrechte und zusätzliche Programme sind nicht nötig, der Compiler ist in Windows schon dabei.

1. Das Repo klonen oder als ZIP herunterladen und entpacken.
2. Im Ordner diesen Befehl ausführen. Er baut das Programm, installiert es nach `%LOCALAPPDATA%\SABnzbd-Upload` und verknüpft `.nzb` damit:

   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

3. Eine NZB-Datei doppelklicken und beim ersten Mal Adresse und API-Schlüssel eintragen. Den Schlüssel findest du in SABnzbd unter **Config → Allgemein**.

Ohne NZB-Datei öffnest du das Fenster im Startmenü über **SABnzbd Anzeige**.

## Welcher Schlüssel?

| Schlüssel | Übergeben | Live-Stand |
|---|---|---|
| API-Schlüssel | ja | ja |
| NZB-Schlüssel | ja | nein |

Der API-Schlüssel erlaubt vollen Zugriff auf SABnzbd, der NZB-Schlüssel nur das Hinzufügen von Downloads.

## Sicherheit und Datenschutz

- Der Schlüssel wird mit der Windows-Datenschutz-API (DPAPI) verschlüsselt und ist an dein Windows-Konto gebunden.
- Er wird nur im Inhalt der Anfrage gesendet, nie in der Adresse. So landet er nicht in den Zugriffslogs eines Proxys.
- Das Programm spricht nur mit der Adresse, die du einträgst. Läuft SABnzbd nicht auf demselben PC, nimm eine `https://`-Adresse, sonst geht der Schlüssel unverschlüsselt durchs Netz.
- `upload.log` im Installationsordner enthält Zeitpunkt, Dateiname und Ergebnis jeder Übergabe und bleibt auf deinem PC.

## Deinstallieren

Entfernt das Programm samt Schlüssel und stellt die vorherige `.nzb`-Verknüpfung wieder her:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\SABnzbd-Upload\uninstall.ps1"
```

## Aufbau

| Datei | Inhalt |
|---|---|
| `SabUpload.cs` | Programmstart, SABnzbd-API, Einrichtungsdialog |
| `Widget.cs` | Fenster mit Live-Stand |
| `build.ps1` | Erzeugt Icon und `SABnzbd-Upload.exe` |
| `install.ps1`, `uninstall.ps1` | Einrichten und Entfernen |

Entwickelt und getestet mit SABnzbd 5.1.3 unter Windows 11.

---

Inoffizielles Projekt, nicht mit SABnzbd verbunden.
