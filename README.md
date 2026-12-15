# SABnzbd Upload

Double-click an NZB file and you're done: this program sends it to your [SABnzbd](https://sabnzbd.org) and shows what is downloading in a small window. For Windows PCs when SABnzbd runs on another device, such as a NAS or server.

![Left: confirmation after sending a file. Right: downloads in progress](docs/screenshot.png)

## What it does

- Sends NZB files on double-click, including several at once.
- Can pick the SABnzbd category from the file name, using rules you write yourself.
- Confirms each upload, or tells you why it failed.
- Shows the whole queue live: speed, time left, progress, verifying, repairing and unpacking.
- Can be moved anywhere and remembers its position.
- Closes by itself 20 seconds after the last download. The menu (⋯) has an option to always keep it open.
- Follows the light or dark mode of Windows.
- Available in English and German, based on your Windows display language.

## Install

You need Windows 10 or 11 with .NET Framework 4.8 (included since Windows 10 version 1903). No admin rights or extra tools are required, since the compiler ships with Windows.

1. Clone this repo, or download the ZIP and extract it.
2. Run this command in the folder. It builds the program, installs it to `%LOCALAPPDATA%\SABnzbd-Upload` and associates `.nzb` files with it:

   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

3. Double-click an NZB file. The first time, enter the address and API key. You'll find the key in SABnzbd under **Config → General**.

To open the window without an NZB file, use **SABnzbd Upload** in the Start menu.

## Which key?

| Key | Send files | Live status |
|---|---|---|
| API key | yes | yes |
| NZB key | yes | no |

The API key gives full access to SABnzbd. The NZB key can only add downloads.

## Categories by file name

The program can choose the SABnzbd category from the name of the NZB file. Open the menu (⋯) and choose **Category rules …**. This opens `rules.txt` in Notepad, with an explanation the first time.

One rule per line, `pattern = category`:

```
Ubuntu, Debian, Linux Mint = software
*.S??E??.* = tv
```

- A word like `Ubuntu` has to appear as a separate word: it matches `Ubuntu_24.04-Desktop`, but not `Kubuntu`. A pattern with several words matches no matter whether the name separates them with a space, dot, `_` or `-`.
- With `*` (any characters) and `?` (one character), the pattern has to cover the whole name, without `.nzb`.
- Separate several patterns for one category with commas. Upper and lower case don't matter.
- The first matching rule wins. If no rule matches, SABnzbd decides as before.
- The category has to exist in SABnzbd. If it doesn't, the file isn't sent and the window tells you why, so a typo can't send files to the wrong place. With the NZB key, SABnzbd may not list its categories. The category is then sent without this check.
- Changes apply from the next file on, without a restart.
- The window shows the category after sending, and `upload.log` records it.

## Security and privacy

- The key is encrypted with the Windows Data Protection API (DPAPI) and tied to your Windows account.
- It is only sent in the request body, never in the URL, so it doesn't end up in a proxy's access logs.
- The program only talks to the address you enter. If SABnzbd runs on another device, use an `https://` address. Otherwise the key crosses the network unencrypted.
- `upload.log` in the install folder records the time, file name and result of each upload. It stays on your PC.

## Uninstall

Removes the program and the stored key, and restores the previous `.nzb` association:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\SABnzbd-Upload\uninstall.ps1"
```

## Project layout

| File | Contents |
|---|---|
| `SabUpload.cs` | Startup, SABnzbd API, setup dialog |
| `Widget.cs` | Live status window |
| `Rules.cs` | Category rules from `rules.txt` |
| `Strings.cs` | German translation |
| `build.ps1` | Creates the icon and `SABnzbd-Upload.exe` |
| `install.ps1`, `uninstall.ps1` | Install and uninstall |
| `test.ps1`, `tests/Tests.cs` | Tests for the rules and the upload, against a simulated SABnzbd on your PC |

Run the tests with `powershell -ExecutionPolicy Bypass -File test.ps1`.

Developed and tested with SABnzbd 5.1.3 on Windows 11.

---

Unofficial project, not affiliated with SABnzbd.
