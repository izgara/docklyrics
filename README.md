# DockLyrics

![DockLyrics showing synced lyrics in the rustyfiles Dock, in its Clean, Glass, Solid, Accent and Blur looks](assets/showcase.gif)

The line being sung, in the empty part of [rustyfiles](https://github.com/gelenmedya/rustyfiles)' Dock, between the apps and the
tray. For Spotify, TIDAL and Apple Music on Windows.

**It needs rustyfiles' Dock** (Settings › Dock and shell: rustyfiles as the shell's Dock in place of the Windows taskbar). The
lyrics are drawn in that Dock's gap; with the Windows taskbar, or rustyfiles as a file manager only, nothing is shown.

It is a rustyfiles add-on: a small program of its own (about 100 KB, .NET Framework 4.8, which every Windows 10 and 11 has), not
code loaded into rustyfiles.

## What it does

- Reads what is playing, and where in the song, from Windows' media session (the one the volume flyout shows).
- Looks the song's synced lyrics up on [LRCLIB](https://lrclib.net) and keeps them on disk. **Only the song's artist, title, album
  and length are sent, and only to lrclib.net.** Nothing else leaves the PC.
- Shows the current line in the gap between the Dock's middle and right island, follows the islands as they grow and shrink, hides
  with the Dock and while a program is full screen, and never takes a click.
- Four themes: **Clean** (text only), **Glass** (a see-through pill like the islands), **Solid** and **Accent**; or your own:
  background style, colour, opacity, corners, width, font, size, colour, shadow, position, one or two lines.
- The strip follows rustyfiles' look (`look.json`): light, dark or black, the accent colour, the interface font and the text
  size. Without rustyfiles' file it follows Windows. The settings window does too, in rustyfiles' language where there is
  one (English and Turkish so far); both can be fixed in the settings (always dark, English or Turkish).
- Light on memory: the strip and the tray icon are drawn with Windows' own GDI+ (about 20 MB). The settings window is a second
  process of the same program that runs only while it is open.
- The **Shadow** switch gives the line a dark outline and a soft shadow, so it stays readable over any wallpaper.

## Use

Install it from rustyfiles' Settings › Add-ons and press Open, or run `docklyrics.exe`. The first start opens its settings; later,
Open (or the tray icon) opens them again. Play a song.

| Argument | |
|---|---|
| `--settings` | open the settings window |
| `--background` | start without a window (what "Start with Windows" uses) |
| `--quit` | end the running copy |
| `--uninstall` | remove the start-with-Windows entry and end (rustyfiles runs it before Remove) |

`DOCKLYRICS_DIR=<folder>` (environment) runs a test copy beside the real one, with its own settings, log and names; it never
touches the start-with-Windows entry.

Settings are in `%APPDATA%\DockLyrics\settings.json`; the lyrics cache, a log and `status.txt` (what it is doing right now) are in
`%LOCALAPPDATA%\DockLyrics`. It starts with Windows only if you turn that on, and it never updates itself.

## Limits

- Only with rustyfiles' Dock: there is no version for the Windows taskbar yet.
- The Dock is found by looking for rustyfiles' island windows; there is no interface for it. A Dock at a side of the screen, or a
  gap narrower than 160 px, shows nothing.
- Songs without synced lyrics on LRCLIB show nothing.
- The **Blur** background is Windows' acrylic. Windows only blurs a rectangle with its own small corners, and not at all while
  "Transparency effects" are off; it is not rustyfiles' HyperGlass.
- A player that does not publish its position to Windows is timed from the moment the song changes, so a seek puts the lyrics out
  of step until the next song.

## Build

    dotnet build src/docklyrics.csproj -c Release -o dist

Releases are built by `.github/workflows/release.yml` from a `vX.Y.Z` tag.

## Licence

MIT No Attribution (MIT-0): use it for anything, no credit needed. Lyrics belong to their owners and come from LRCLIB.
