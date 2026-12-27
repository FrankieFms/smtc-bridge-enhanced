# SMTC Bridge Enhanced

> [!IMPORTANT]
> **nutty's widget shows "Waiting for SMTC Bridge" in OBS 33 or newer? This app won't fix that.**
>
> OBS 33 updated its built-in browser to a Chromium version with *Local Network Access*: a public website, such as `widgets.nutty.gg`, may not read from your own PC (`127.0.0.1`) unless the browser grants permission. A normal browser asks you once; OBS has no way to ask, so it blocks the request. The request never reaches SMTC Bridge, so neither this app nor the original can do anything about it.
>
> What works for now:
> - The widget in a normal browser, after allowing the permission it asks for.
> - OBS 32 or older.
> - Widgets served from your own PC (a `http://127.0.0.1/...` address), which this block doesn't apply to.
>
> OBS tracks the problem in [obs-browser#545](https://github.com/obsproject/obs-browser/issues/545).

A C# port of nutty's [SMTC Bridge](https://github.com/nuttylmao/smtc-bridge), with fixes and quality-of-life changes. Its endpoints and JSON match the original, so widgets made for SMTC Bridge work with it unchanged. See [Changes from SMTC Bridge](#changes-from-smtc-bridge). The original Python version is kept in [`python/`](python/).

SMTC Bridge is a lightweight system tray application that exposes Windows ***System Media Transport Controls (SMTC)*** as a clean REST API.

This tool allows developers to easily create their own "Now Playing" widgets that work with anything supported by SMTC, bypassing the complex API limitations imposed by streaming platforms (fuck you Spotify).

Simply run the application, and a local web server will run in the background. By default, it can be accessed here after running the application:<br>
[http://127.0.0.1:5000/now-playing/](http://127.0.0.1:5000/now-playing/)

A ready-to-use "Now Playing" widget utilizing SMTC Bridge is available to try here:<br>
**[https://widgets.nutty.gg/now-playing/settings/](https://widgets.nutty.gg/now-playing/settings/)**

## Quick Start
1. Download the latest `.exe` from the [Releases page](https://github.com/FrankieFms/smtc-bridge-enhanced/releases). Nothing else needs installing.
2. Quit the original SMTC Bridge if it is running: both use port 5000.
3. Run the application — a tray icon will appear.
4. Right-click the icon to view the API.

## Local music players

The bridge reads the sessions that players publish to Windows. For players that publish none, or leave out the progress, it also asks some players directly (see `nativeplayers`, `beefwebport` and `vlcpassword` under [Settings](#settings)). A player read both ways still shows up once. Start playback and check [the sessions page](http://127.0.0.1:5000/sessions). Adding a name to `preferredapps` only changes which existing session the bridge picks.

| Player tested | What worked | Filter name |
| --- | --- | --- |
| foobar2000 2.26.4 | Title, artist and artwork out of the box. For album and progress, add [Beefweb](https://github.com/hyperblast/beefweb) (the bridge finds it by itself) or [foo_mediacontrol](https://github.com/dumbie/foo_mediacontrol/releases/tag/release) | `foobar2000` |
| AIMP 5.40.2731 | Out of the box, read directly: title, artist, album, artwork, progress | `aimp` |
| AIMP 6.00.3102 RC 2 | Out of the box in this prerelease | `aimp` |
| Winamp 5.9.2 | Out of the box, read directly: title, artist and progress, including seeks. Add [gen_smtcinterop 1.0](https://github.com/laszlolukacs/gen_smtcinterop/releases/tag/v1.0) for artwork | `winamp` |
| WACUP 1.99.59.25734 x86 and x64 | Out of the box, read directly: title, artist and progress, including seeks. For artwork, clear **Only enable when WACUP is not the active program** in **Preferences → General → Windows 10 \| 11** | `wacup` |
| iTunes 12.13.12 | Out of the box, read directly: title, artist, album, artwork, progress, including seeks. Tested with the version from Apple's website, not the Microsoft Store one | `itunes` |
| Media Player 11.2610 (Windows 11) | Out of the box: title, artist, album, artwork and progress, including seeks (`mediaplayer` in `nativeplayers`) | `zunemusic` |
| Windows Media Player Legacy | Read directly: title, artist, album, progress. No artwork | `wmplayer` |
| VLC 3.0.24 | Turn on VLC's web interface and set `vlcpassword` (see below), or add [Windows SMTC integration](https://github.com/spmn/vlc-win10smtc) | `vlc` |
| MusicBee 3.6.9202 | Needs a plugin. [HenryPDT's Media Control plugin](https://github.com/HenryPDT/mb_MediaControl/releases/tag/1.0) also supplies progress | `musicbee` |
| [MPC-HC 2.8.6](https://github.com/clsid2/mpc-hc/releases/tag/2.8.6) | Enable **Options → Player → User Interface → Control via Windows UI (SMTC)** and restart. Progress and seeking worked | `mpc-hc` |
| [Dopamine 3.0.12](https://github.com/digimezzo/dopamine/releases/tag/v3.0.12) | Out of the box, including progress and seeking | `dopamine` |
| [mpv 0.42.0](https://github.com/mpv-player/mpv/releases/tag/v0.42.0) | Out of the box: title, artist, album, artwork, progress, including seeks and playback speed. A file without a cover gets a file icon as its artwork | `mpv` |

All of these reported title, artist, pause and track changes. They were tested in Windows Sandbox, except Media Player, which was tested on a normal PC. See the [plugin instructions, detailed results and Windows Sandbox test guide](docs/player-testing.md). For more players, browsers and streaming services, see [nutty's compatibility list](https://nuttylmao.notion.site/38f19969b23780359d57e0173c382266?v=38f19969b23780358036000c8cb21800).

**VLC's web interface:** in VLC, open **Tools → Preferences**, choose **All** at the bottom left, then **Interface → Main interfaces**: tick **Web**. Under **Main interfaces → Lua**, set a **Lua HTTP password**. Save and restart VLC, then put the same password in `vlcpassword`. Anyone who can reach this PC on port 8080 and knows that password can then control VLC, so use a password you don't use anywhere else.

## Browsers and streaming

| Tested | What worked | Filter name |
| --- | --- | --- |
| Chrome 159, Brave 159, Opera 142, Opera GX 142 | Title, artist, album, artwork, progress | `chrome`, `brave`, `opera` |
| Edge 159 | The same without the album, which Edge doesn't give Windows | `edge` |
| Firefox 162 (installed, Store and unpacked versions), Zen 1.28 | The same without the album, which Firefox doesn't give Windows | `firefox`, `zen` |
| Spotify 1.2.87 for Windows | Title, artist, album, artwork, progress | `spotify` |
| [Pear Desktop 3.12.1](https://github.com/pear-devs/pear-desktop) (YouTube Music) | Title, artist, album, artwork, progress | `pear` |
| [YTMDesktop 2.1.0](https://github.com/ytmdesktop/ytmdesktop) (YouTube Music) | Title, artist, album, artwork, progress | `ytmdesktop` |

YouTube, YouTube Music, Twitch, SoundCloud's embedded player and SomaFM's radio player gave their title, artist and artwork. Bandcamp and Spotify's embedded player give only the page title. While an advert plays, YouTube reports the advert as the track, and widgets show it.

A browser shows Windows one tab at a time. See the [detailed results](docs/player-testing.md#browsers-and-streaming-sites).

## Settings

`settings.ini` sits next to the exe. The original's file works as it is; the new settings are added to it on the first start. Change it with **Edit settings** in the tray menu. Changes apply as soon as the file is saved, without restarting.

```ini
[SERVER]
host = 127.0.0.1
port = 5000
allowedorigins = https://widgets.nutty.gg
ignoredapps =
preferredapps =
startupnotification = true
nativeplayers = aimp, winamp, wacup, wmplayer, itunes, mediaplayer
beefwebport = 8880
beefwebuser =
beefwebpassword =
vlcport = 8080
vlcpassword =
```

- `host`: `127.0.0.1` lets only this PC connect. `0.0.0.0` lets other PCs on the network connect too; the tray menu then offers **Copy network address**.
- `port`: the port the server listens on.
- `allowedorigins`: the websites allowed to read what is playing, separated by commas. Requests that don't come from a web page, such as OBS opening the URL itself or a browser tab, are always answered.
  - `*` allows every website, as the original did. Any website you visit could then read what you are playing.
  - `null` allows a widget opened from a file on disk.
- `ignoredapps`: apps never sent to widgets, separated by commas, such as `discord, chrome`. Part of the name is enough, and case doesn't matter. The `/sessions` page lists the names of the apps playing now. `firefox` works too, although Firefox's own id is a code such as `308046B0AF4A39CB` that differs between PCs. Widgets still get that code, so a filter inside a widget needs the code. The same goes for `pear` (Pear Desktop) and `ytmdesktop` (YTMDesktop), whose ids both contain `youtube-music`.
- `preferredapps`: apps that become the current session whenever they are playing, most wanted first, such as `spotify, foobar2000`. Otherwise Windows picks the current session, as in the original.
- `startupnotification`: `false` hides the notification shown when the app starts. The tray menu has the same switch.
- `nativeplayers`: players the bridge asks directly while a widget is open, for those that tell Windows little or nothing. Remove a name to stop it, or leave it empty for none.
- `beefwebport`, `beefwebuser`, `beefwebpassword`: where foobar2000's Beefweb component answers, checked only while foobar2000 runs. The user name and password are only needed if you turned on authentication in Beefweb. `0` turns this off.
- `vlcport`, `vlcpassword`: VLC's web interface. It's only used once a password is set; see [VLC's web interface](#local-music-players).

Passwords in `settings.ini` are stored as plain text. The bridge never shows them on its pages or in its logs, and only sends them to players on this PC.

If a new `host` or `port` can't be used, the app keeps listening where it was and shows a notification saying why.

## Changes from SMTC Bridge

- Runs as one self-contained exe, without Python. It starts at once instead of unpacking itself to a temp folder on every launch.
- Reads the media sessions only when they change, and only while a widget is asking. The original read every session and its cover again on every request.
- Large covers are scaled down before they are sent. The data URL names the cover's real format instead of always JPEG.
- Only websites in `allowedorigins` can read the data. The original allowed every website.
- Refuses requests addressed to a domain name other than localhost or this PC's name, which blocks DNS rebinding attacks.
- `/now-playing/` and `/sessions/` work with a trailing slash; in the original they returned 404.
- If the port is taken, a message says so. The original wrote `error.txt` and kept running without a server.
- Starting it a second time says it is already running. The original recorded that as a crash, and allowed two different versions to run at once.
- Crash logs go in a `logs` folder next to the exe, not in whatever folder the app was started from. `logs\smtc-bridge.log` records what the app did.
- "Start with Windows" works when the exe's path contains an apostrophe. It is only ticked when Windows starts this app; if the original SMTC Bridge is set to start instead, turning it on replaces that.
- `os` reports `Windows 11` on Windows 11.
- App names on the `/sessions` page are HTML-escaped.
- Firefox, Pear Desktop and YTMDesktop are shown by name on the bridge's own pages and in the tray, not only by their ids. When Firefox moves from a song to a page without artwork, the old cover it leaves behind is dropped.
- `ignoredapps` and `preferredapps` choose which app widgets show, when Windows picks the wrong one (a Discord call, a browser tab, a game).
- Settings apply when `settings.ini` is saved; no restart.
- The startup notification can be turned off.
- Hovering the tray icon shows the track widgets get, with the app and whether it is playing.
- [http://127.0.0.1:5000/](http://127.0.0.1:5000/) shows a status page: what is playing, the endpoints and the settings in use. The original answered 404 there.
- New tray items: **Edit settings**, **Open logs folder**, **Copy network address** and **Show startup notification**. Clicking the title opens the status page.
- Follows seeks in Windows 11's Media Player within about a second. The player itself only reports its position about every six seconds.
- Reads AIMP 5, Winamp, WACUP, iTunes and Windows Media Player Legacy directly, and foobar2000 through Beefweb and VLC through its web interface when they're set up. Widgets get these players without plugins, and get the progress some plugins leave out, in the same JSON as before.

## Build

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer, then run `build.bat`. The exe is written to `dist\SMTC-Bridge.exe`. The source is in `src\SMTCBridge`.

### Endpoints

| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `GET` | `/now-playing` | Returns the current media state as JSON. |
| `GET` | `/sessions` | Returns a list of all active media sessions. |
| `GET` | `/` | A status page for people: what is playing, the endpoints and the settings in use. |

### Schema
The `/now-playing` endpoint provides a real-time snapshot of your active media sessions. Developers can integrate this into their own web widgets using the following JSON structure:

```json
{
  "app_version": "string",
  "os": "string",
  "current_session_id": "string",
  "sessions": [
    {
      "source_app_id": "string",
      "media_properties": {
        "Title": "string",
        "Artist": "string",
        "AlbumTitle": "string",
        "AlbumArtist": "string",
        "Thumbnail": "string (base64)",
        "AlbumTrackCount": "integer",
        "TrackNumber": "integer",
        "Genres": "array of strings",
        "Subtitle": "string"
      },
      "playback_info": {
        "PlaybackStatus": "integer",
        "PlaybackType": "integer",
        "PlaybackRate": "number or null",
        "IsShuffleActive": "boolean",
        "AutoRepeatMode": "integer"
      },
      "timeline_properties": {
        "Position": "integer (ms)",
        "StartTime": "integer (ms)",
        "EndTime": "integer (ms)",
        "MinSeekTime": "integer (ms)",
        "MaxSeekTime": "integer (ms)",
        "LastUpdatedTime": "string (ISO 8601)"
      }
    }
  ]
}
```

### Enums

#### Playback Status
| Value | Status | Description |
| :--- | :--- | :--- |
| `0` | `CLOSED` | Engine uninitialized or empty |
| `1` | `OPENED` | Pipeline loaded but idling |
| `2` | `CHANGING` | Buffering, track skipping, or seeking |
| `3` | `STOPPED` | Track queued but fully stopped |
| `4` | `PLAYING` | Audio actively streaming |
| `5` | `PAUSED` | Audio frozen |

#### Playback Type
| Value | Type | Description |
| :--- | :--- | :--- |
| `0` | `UNKNOWN` | Generic audio wrapper |
| `1` | `MUSIC` | Pure audio pipeline (Spotify, iTunes, etc.) |
| `2` | `VIDEO` | Visual media feed (YouTube, Twitch, etc.) |
| `3` | `IMAGE` | Static slideshow presentation hook |

#### Auto Repeat Mode
| Value | Mode | Description |
| :--- | :--- | :--- |
| `0` | `NONE` | Plays queue through and terminates |
| `1` | `TRACK` | Single active song looping |
| `2` | `LIST` | Parent playlist/album looping |

## Credits
SMTC Bridge was built by **nutty**. [Check out nutty's other stream widgets here!](https://nutty.gg/)

The C# port and its changes are by FrankieFms.
