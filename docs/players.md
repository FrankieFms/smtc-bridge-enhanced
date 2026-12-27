# Players and browsers

Use the filter names in `ignoredapps` and `preferredapps`, see [Settings](settings.md).

## Local music players

The bridge reads the sessions that players publish to Windows. For players that publish none, or leave out the progress, it also asks some players directly (see `nativeplayers`, `beefwebport` and `vlcpassword` in [Settings](settings.md)). A player read both ways still shows up once. Start playback and check [the sessions page](http://127.0.0.1:5000/sessions). Adding a name to `preferredapps` only changes which existing session the bridge picks.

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
| VLC 3.0.24 | Turn on VLC's web interface and set `vlcpassword` ([how](#vlcs-web-interface)), or add [Windows SMTC integration](https://github.com/spmn/vlc-win10smtc) | `vlc` |
| MusicBee 3.6.9202 | Needs a plugin. [HenryPDT's Media Control plugin](https://github.com/HenryPDT/mb_MediaControl/releases/tag/1.0) also supplies progress | `musicbee` |
| [MPC-HC 2.8.6](https://github.com/clsid2/mpc-hc/releases/tag/2.8.6) | Enable **Options → Player → User Interface → Control via Windows UI (SMTC)** and restart. Progress and seeking worked | `mpc-hc` |
| [Dopamine 3.0.12](https://github.com/digimezzo/dopamine/releases/tag/v3.0.12) | Out of the box, including progress and seeking | `dopamine` |
| [mpv 0.42.0](https://github.com/mpv-player/mpv/releases/tag/v0.42.0) | Out of the box: title, artist, album, artwork, progress, including seeks and playback speed. A file without a cover gets a file icon as its artwork | `mpv` |

All of these reported title, artist, pause and track changes. They were tested in Windows Sandbox, except Media Player, which was tested on a normal PC. See the [plugin instructions, detailed results and Windows Sandbox test guide](player-testing.md). For more players, browsers and streaming services, see [nutty's compatibility list](https://nuttylmao.notion.site/38f19969b23780359d57e0173c382266?v=38f19969b23780358036000c8cb21800).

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

A browser shows Windows one tab at a time. See the [detailed results](player-testing.md#browsers-and-streaming-sites).

## VLC's web interface

In VLC, open **Tools → Preferences**, choose **All** at the bottom left, then **Interface → Main interfaces**: tick **Web**. Under **Main interfaces → Lua**, set a **Lua HTTP password**. Save and restart VLC, then put the same password in `vlcpassword`. Anyone who can reach this PC on port 8080 and knows that password can then control VLC, so use a password you don't use anywhere else.
