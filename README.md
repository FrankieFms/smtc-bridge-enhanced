# SMTC Bridge Enhanced

A small Windows tray app that tells stream widgets what you're listening to. It works with Spotify, browsers and most music players, and doesn't need access to your accounts. It gets the song from Windows' own media controls (System Media Transport Controls, or SMTC).

It's a C# port of [nutty's SMTC Bridge](https://github.com/nuttylmao/smtc-bridge) with fixes and extra features. Widgets made for the original work with it unchanged.

<img src="docs/status-page.png" width="560" alt="The app's status page, showing the current song with its cover, the endpoints and the settings in use">

> [!IMPORTANT]
> In OBS 33 or newer, nutty's widget stays on "Waiting for SMTC Bridge". OBS itself blocks the connection, so neither this app nor the original can fix it. See [why, and what works for now](docs/obs.md).

## Quick start

1. Download the setup from the [Releases page](https://github.com/FrankieFms/smtc-bridge-enhanced/releases) and run it. It also installs the .NET 10 Desktop Runtime if you don't have it.
2. If you use the original SMTC Bridge, quit it first. Both use port 5000.
3. Start **SMTC Bridge Enhanced**. An icon appears in the tray.
4. Play a song and open [http://127.0.0.1:5000](http://127.0.0.1:5000). You should see the song there.
5. Set up [nutty's Now Playing widget](https://widgets.nutty.gg/now-playing/settings/) and add its link to OBS as a browser source.

The app isn't signed, so Windows may warn about an unknown publisher. Smart App Control can block it.

## Supported players

| What you get | Players |
| --- | --- |
| Title, artist, album, cover and progress | Spotify, Chrome, Brave, Opera, Opera GX, Pear Desktop, YTMDesktop, AIMP 5, iTunes, mpv, Media Player (Windows 11) |
| The same without the album | Edge, Firefox, Zen, Dopamine, AIMP 6 |
| The same without the cover | Windows Media Player Legacy |
| Title, artist and progress; the cover needs setup | Winamp, WACUP |
| Title, artist and cover; album and progress need setup | foobar2000 |
| Works after setup | VLC, MusicBee, MPC-HC |

The versions tested and the setup steps are in [Players and browsers](docs/players.md). Other apps that show up in Windows' media controls should work too.

## Settings

Right-click the tray icon and choose **Edit settings**. Changes apply as soon as you save the file. The ones you're most likely to need:

- `ignoredapps`: apps widgets should never show, such as `discord, chrome`.
- `preferredapps`: apps to show first when several are playing, such as `spotify, foobar2000`.
- `port`: change it if another program uses 5000. Widgets need the new port too.

See [all settings](docs/settings.md).

## Updates

Once a day, the app asks GitHub whether there's a new version and tells you if there is. It doesn't download or install anything. GitHub sees your IP address and the app's version, but not what you're playing. To turn it off, untick **Check for updates** in the tray menu.

## What's different from the original

- Reads AIMP, Winamp, WACUP, iTunes and Windows Media Player directly, without plugins.
- Lets you choose which apps widgets show.
- Only the websites you allow can see what you're playing.
- Only checks for songs while a widget is open.
- Has a status page and more tray options, and tells you about new versions.
- Doesn't need Python.

See [every change](docs/changes.md).

## For developers

- [API](docs/api.md): the endpoints and JSON, for making your own widget.
- **Build:** install the [.NET 10 SDK](https://dotnet.microsoft.com/download) or newer and run `build.bat`. It writes `dist\SMTC-Bridge.exe`, which runs without the .NET runtime. `build-installer.bat` builds the setup and also needs [Inno Setup](https://jrsoftware.org/isdl.php) 6.3 or newer.
- [Test results](docs/player-testing.md) for each player, and how to repeat them in Windows Sandbox.

## Credits

SMTC Bridge was built by **nutty**. [Check out nutty's other stream widgets](https://nutty.gg/). The original Python version and its README are in [`python/`](python/).

The C# port and its changes are by FrankieFms.
