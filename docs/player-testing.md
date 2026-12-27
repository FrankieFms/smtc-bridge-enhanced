# Testing local players in Windows Sandbox

## What worked

Tested on 16 December 2026 with SMTC Bridge Enhanced 1.1.0, Windows 11 Sandbox and two tagged three-minute MP3s. The bridge and players ran inside the same sandbox. Each working setup reported the title, artist, artwork and the transition from playing to paused to playing a second track.

| Player | Windows session ID | Album | Position and duration |
| --- | --- | --- | --- |
| foobar2000 2.26.4 x64 | `foobar2000.exe` | Empty | Zero |
| Same foobar2000 build with foo_mediacontrol 1.4.1.0 | `foobar2000.exe` | Yes | Yes |
| WACUP Preview 1.99.59.25734 x86 and x64 | `wacup.exe` | Yes | Timestamped position and duration, see seek caveat below |
| VLC 3.0.24 x64 with vlc-win10smtc 5.0.0 | `vlc.exe` | Yes | Yes |
| MusicBee Portable 3.6.9202.37404 with Steven's Media Control Overlay | `MusicBee.exe` | Yes | Zero |
| Same MusicBee build with HenryPDT's mb_MediaControl 1.0 | `MusicBee.exe` | Yes | Yes |
| AIMP 5.40.2731 x64 portable with Windows 10 Media Control 2.0.4 | `AIMP.exe` | Empty | Zero |
| AIMP 6.00.3102 RC 2 x64 | `AIMP` | Empty | Yes |
| MPC-HC 2.8.6 x64 with Windows controls enabled | `mpc-hc64.exe` | Yes | Yes, including seeks |
| Dopamine 3.0.12 | `com.digimezzo.dopamine` | Empty | Yes, including seeks |
| Winamp 5.9.2 build 10042 with gen_smtcinterop 1.0 | `winamp.exe` | Empty | Zero |

Stock VLC, MusicBee, AIMP 5 and Winamp played the files without publishing a session in these tests. MPC-HC published a session after enabling its built-in option. Results are specific to these builds and plugins. A widget should hide the progress bar when `EndTime` is zero. The bridge reads [Windows media sessions](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager) and passes through the data each player provides.

## Player setup

Close each player before adding its plugin, then restart it and play a file. Install plugins in the player's folder inside Sandbox. The bridge itself needs no plugin.

- **foobar2000** supplied title, artist and artwork on a clean install. We saw a brief `Unknown` during startup with error `0x80070015`. The correct track appeared on the next sample without skipping a song. For album and progress, install [foo_mediacontrol](https://github.com/dumbie/foo_mediacontrol/releases/tag/release) as a foobar2000 component and restart the player. We tested the x64 DLL without Beefweb or Playback Statistics. The bridge reported one session, a 180-second duration and position updates in one-second steps. The position held during pause and reset on the next track.
- **WACUP** ships with Windows media controls in both the [x86](https://getwacup.com/preview/) and [x64](https://getwacup.com/preview_x64/) previews. In **Preferences → General → Windows 10 | 11**, leave **Enable On-Screen Media Controls (aka SMTC)** checked and clear **Only enable when WACUP is not the active program**. With the default [background-only option](https://getwacup.com/changelog/beta_1_0_19_7070.html), bringing WACUP to the front can make it disappear from the bridge. The offline x86 test skipped the optional Winamp download.
- **VLC** needs the [Visual C++ runtime](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) and [vlc-win10smtc](https://github.com/spmn/vlc-win10smtc/releases/tag/v5.0.0) matching VLC's architecture. Put `libwin10smtc_plugin.dll` in VLC's `plugins\misc`. In Preferences select **All → Interface → Control interfaces**, enable **Windows SMTC integration**, save and restart. For the test we enabled it for one launch with `--extraintf=win10smtc --reset-plugins-cache`.
- **MusicBee** needs one plugin. For progress, use [HenryPDT's mb_MediaControl 1.0](https://github.com/HenryPDT/mb_MediaControl/releases/tag/1.0). [Steven's Windows 10 Media Control Overlay](https://getmusicbee.com/addons/plugins/98/windows-10-media-control-overlay/) worked for metadata and playback status. Both use the same filename. With MusicBee closed, put the chosen `mb_MediaControl.dll` in its `Plugins` folder. Back up an existing copy outside that folder before switching.
- **AIMP 5 x64** needs [Windows 10 Media Control 2.0.4](https://aimp.ru/?do=catalog&rec_id=1097). Extract the plugin folder under `AIMP\Plugins`. Copy the DLL from the plugin's `x64` subfolder over the one in the plugin folder. The final path must be `AIMP\Plugins\aimp_win10_mediacontrol\aimp_win10_mediacontrol.dll`. Simply extracting the ZIP left the 32-bit DLL in that location and produced no session. Check **Preferences → Plugins** if needed.
- **AIMP 6 RC 2** includes [Windows media controls](https://aimp.ru/?do=changelog&os=windows&s=1645). We tested this prerelease separately with no plugin.
- **[MPC-HC 2.8.6](https://github.com/clsid2/mpc-hc/releases/tag/2.8.6)** has a built-in switch. Press **O** and select **Player → User Interface**. Under **Windows Integration**, check **Control via Windows UI (SMTC)**, click **OK** and restart MPC-HC. The bridge tracked a seek from 16 to 100 seconds and held the position while paused.
- **[Dopamine 3.0.12](https://github.com/digimezzo/dopamine/releases/tag/v3.0.12)** worked after first-run setup without changing any media settings. The bridge tracked a seek from 13 to 122 seconds. Both covers arrived at 150 × 150 pixels. The album appeared in the player but the session's album field was empty.
- **Winamp 5.9.2** needs [gen_smtcinterop 1.0](https://github.com/laszlolukacs/gen_smtcinterop). Close Winamp, extract `gen_smtcinterop.dll` into its `Plugins` folder and restart. In a clean x64 sandbox we installed the [x86 Visual C++ runtime](https://aka.ms/vs/17/release/vc_redist.x86.exe) before the 32-bit player. Both 200 × 200 covers came through, but the session reported zero position and duration even after seeking.

**Windows Media Player Legacy** no longer supports skins (it says so when you open one); its small Now Playing window works. It played both files without publishing an SMTC session. The sandbox lacked the optional feature and its installation metadata. For this limited test we staged copies of the host's Windows player components in the disposable guest. The result covers that setup only. A standard installation of the optional feature still needs verification. Windows Sandbox doesn't include the modern Media Player app, and Windows refuses to sideload a copy of the Store package, so we tested version 11.2610.5.0 on a normal PC. It published a complete session (`Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic`) with both covers, pause and track changes. It only gives Windows a new position about every six seconds, so Windows' value was up to four seconds late after a seek. Its on-screen seek slider moves at once, so the bridge reads that through UI Automation. About a second after seeks to 120, 20 and 90 seconds, the bridge had the right position, also with the player minimised. Pause, a 16-second pause while minimised, resuming and a track change worked too.

**[mpv 0.42.0](https://github.com/mpv-player/mpv/releases/tag/v0.42.0)**, tested on 27 December 2026, publishes the session `mpv.exe` without any setup. Title, artist, album and artwork came through. Position matched mpv's own clock after a seek while playing and while paused, at 1.5 times speed, and after moving between tracks. For a file without tags or a cover, the title is the file name and the artwork is a blank file icon, which Windows supplies.

## Direct player access experiments

These began as separate sandbox probes and are now built into the bridge (`DirectPlayers.cs`, `NativePlayers.cs`, `LegacyPlayer.cs`, `ITunesPlayer.cs`, `MediaPlayerSlider.cs`, `HttpPlayer.cs`). While a widget is asking, the bridge polls them once a second on a thread of their own. It merges what they report into the player's Windows session, or adds a session when the player has none:

- Where the Windows session has the same track, its title and artwork are kept. The direct reading only fills in an empty album, artist, cover, or progress (`EndTime` 0).
- WACUP's progress always comes from WACUP itself, because of the seek caveat below.
- A direct reading of a different track from the Windows session is ignored, so a skip between two samples can't put one song's position on another.

Results in Windows Sandbox on 16 December 2026, with WACUP x86 and iTunes added on 24 December:

| Player | Session | What came through |
| --- | --- | --- |
| AIMP 5.40 portable, no plugin | `AIMP.exe`, added | Both tracks, album, artwork, pause, progress |
| foobar2000 2.26.4 with Beefweb | `foobar2000.exe`, one session | Progress and a 180-second duration added. Turning Beefweb off returned the timeline to `0/0` |
| Winamp 5.9.2, no plugin | `winamp.exe`, added | Title and artist from the window title, progress, a seek to 90 seconds |
| Winamp 5.9.2 with gen_smtcinterop | `winamp.exe`, one session | The plugin's artwork with Winamp's own 180-second duration |
| WACUP 1.99.59.25734 x64, default settings | `wacup.exe`, added | Progress after seeks to 120 and back to 20 seconds, pause. No artwork while WACUP's own session is off |
| WACUP 1.99.59.25734 x86, default settings | `wacup.exe`, added | The same, plus resume, track change and stop. No album or artwork, even with WACUP minimised |
| WACUP 1.99.59.25734 x86, background-only option cleared | `wacup.exe`, one session | WACUP's own album and artwork, which changed with the track, with correct progress after the same seeks, pause |
| iTunes 12.13.12.3 x64, no plugin | `iTunes.exe`, added | Both tracks, album, artwork, progress after seeks to 120 and back to 20 seconds, pause, resume. iTunes publishes no Windows session |
| Windows Media Player Legacy (staged components, see above) | `wmplayer.exe`, added | Title, artist, album, progress, track change. No artwork |
| VLC 3.0.24, web interface with a password, no plugin | `vlc.exe`, added | Title, artist, album, artwork, a seek to 100 seconds, pause, track change |

`ignoredapps` hides these sessions too. After a quiet spell, the first request waits up to 1.5 seconds for the first direct reading. On a cold start in a fresh sandbox, that wasn't enough for WACUP, which appeared from the next request on.

**Closing iTunes.** iTunes asks "One or more applications are using the iTunes scripting interface" when it closes with a program attached. Attaching again for each reading avoided that, but in our tests asking for the COM object while iTunes was closing started a second, hidden iTunes. The bridge attaches once per iTunes process and lets go when iTunes sends `OnAboutToPromptUserToQuitEvent` or `OnQuittingEvent`. Three closes with a widget polling showed no prompt and no second iTunes. A small gap remains if iTunes is closed at the very moment the bridge first attaches. We didn't manage to test an open iTunes dialog, or iTunes from the Microsoft Store.

The earlier probes:

| Player | Result outside SMTC |
| --- | --- |
| AIMP 5 | The [AIMP SDK](https://aimp.ru/?do=download&os=windows&cat=sdk) documents a local interface in `apiRemote.h`. The stock portable player exposed title, artist, album and genre through `AIMP2_RemoteInfo`. Its window reported playing, paused, elapsed milliseconds and a 180,000 ms duration. The album art request returned the expected orange 200 × 200 image on track 2. No player setup or network listener was needed. |
| VLC 3 | With the built-in HTTP interface explicitly enabled on `127.0.0.1` and a [password set](https://mailman.videolan.org/pipermail/vlc-commits/2022-January/066101.html), a .NET 10 client read metadata, time and duration from `/requests/status.json` and JPEG data from `/art`. VLC reused the blue cover across two tracks with the same artist and album. Changing the album tag produced the expected orange cover. |
| foobar2000 | The clean install, [Playback Statistics](https://www.foobar2000.org/components/view/foo_playcount) alone, Beefweb alone and both together all reported zero position and duration via SMTC. With Beefweb installed, [its separate API](https://github.com/hyperblast/beefweb/blob/master/docs/player-api.yml) returned album, position and a duration of 180 seconds from `GET /api/player`. Playback Statistics was unnecessary for this. |
| MusicBee | Stock playback produced no session. The [documented player API](https://getmusicbee.com/help/api/) is for plugins. The timeline-capable plugin above worked with the existing bridge. |
| Winamp 5.9.2 | The built-in Winamp interface reported playback state, position in milliseconds and duration in seconds. With and without the plugin, `IPC_GETOUTPUTTIME` returned a 180-second duration and about 92 seconds shortly after seeking to 90 seconds. This could supply missing progress for the plugin's session. |
| Windows Media Player Legacy 12.0.26100.10248 | A separate [Windows Media Player remoting](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/wmp/remoting-the-windows-media-player-control) test confirmed `isRemote` and read title, artist, album, playback state, position and duration from the running player. Position followed a seek, pause and track change. The API identified an embedded JPEG, but we did not verify retrieval of its image bytes. |

**WACUP seek caveat.** A widget can estimate progress using `Position` and `LastUpdatedTime` during playback. Both builds kept a stale Windows position after seeking. On x86, clicking back to 20 seconds left the bridge reporting 95 seconds. On x64, after seeking to 90 seconds, both Windows and the bridge still reported the original 519 ms sample. The Winamp-compatible `IPC_GETOUTPUTTIME` query returned the new position in both builds. Pausing refreshed the Windows sample.

## Browsers and streaming sites

Tested on 26 December 2026 in Windows Sandbox with internet access and nobody signed in. Opera, Pear Desktop and YTMDesktop were added on 27 December. A script compared the page's own player with what the bridge reported. Spotify was tested on a normal PC.

| App | Session | Album |
| --- | --- | --- |
| Chrome 159.0.8154.113 | `Chrome` | Yes |
| Edge 159.0.4402.78 | `MSEdge` | Empty |
| Edge Dev 161.0.4465.0 | `MSEdgeDev` | Empty |
| Firefox 162.0.2 | `308046B0AF4A39CB` in the default folder, another code in any other folder | Empty |
| Firefox 162.0.2, Store package | `Mozilla.MozillaFirefox_jag0gd4e3s9p2!App` | Empty |
| Zen 1.28b | `F0DC299D809B9700` | Empty |
| Brave 159.1.101.68 | `Brave.` and a code | Yes |
| Opera GX 142.0.6098.68 | `OperaSoftware.OperaGXWebBrowser.` and a number | Yes |
| Opera 142.0.6098.63 | `OperaSoftware.OperaWebBrowser.` and a number | Yes |
| Pear Desktop 3.12.1, portable version | `com.github.th-ch.youtube-music` | Yes, except on the first song, where the page gave none |
| YTMDesktop 2.1.0 | `com.squirrel.youtube_music_desktop_app.youtube-music-desktop-app` | Yes |
| A site installed as an app from Chrome | `Chrome._crx_` and a code | Yes |
| A site installed as an app from Edge | The site's address and a code, without "Edge" | Empty |
| Spotify 1.2.87.415 | `Spotify.exe` | Yes |

- **Progress** in Chrome, Edge and Firefox was within about 0.4 seconds of the page after seeks, pauses and track changes. One read came out 3.5 seconds ahead, while Firefox was still loading after a seek.
- **Album:** [Firefox's code](https://github.com/mozilla-firefox/firefox/blob/main/widget/windows/WindowsSMTCProvider.cpp) sends Windows only the artist and title. Chrome's album support is from May 2026. Edge left the album empty with its own media features switched off too.
- **Firefox's code** is a hash of its install folder. The installer records it under `Software\Mozilla\Firefox\TaskBarIDs`, where the bridge finds the name. Zen uses the same key.
- **Leftover artwork:** Firefox keeps the last cover when a page gives none. The bridge drops it if the page gives no artist either. If the page does give an artist, the old cover stays.
- **Tabs:** each browser publishes one session. The newest tab wins, and stays shown when paused, even if another tab is playing.
- **Private windows** give "A site is playing media" (Chrome, Edge) or "Firefox is playing media".

| Site | Result |
| --- | --- |
| YouTube | Title, channel, thumbnail, progress. Adverts appear as tracks |
| YouTube live | Title, channel, thumbnail. Chrome and Edge reported no end time; Firefox reported the stream's length so far |
| YouTube Music | Title, artist, artwork, progress. Album in Chrome, Opera, Pear Desktop and YTMDesktop, not in Edge or Firefox. Adverts appear as tracks |
| Twitch live | Stream title, channel, artwork, no end time |
| SoundCloud embedded player | Title, artist, artwork, progress. The normal page asked for an account |
| SomaFM radio | Current song, artist, artwork, no end time (Chrome and Edge) |
| Bandcamp, Spotify embedded player | Page title and progress only |

We couldn't start playback on Mixcloud or in the Apple Music and Deezer embedded players. Services that need an account were not tested in the browser.

**Opera, Pear Desktop and YTMDesktop** were within about 0.2 seconds of the page after seeks, pauses and track changes. After a restart, YTMDesktop loaded a song opened by its address without playing it, and the bridge reported it as stopped until it was played.

**Spotify for Windows** reacted to skips, seeks and pauses sent through Windows after up to about 2.5 seconds, and sometimes later just after starting. The bridge followed Spotify's own data within a second.

## Repeat the test

On the host, enable [Windows Sandbox](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file) and have the .NET 10 SDK or newer and FFmpeg with libmp3lame on PATH. From PowerShell in the repository root, pass individual installers and plugin archives to the launcher. Replace these example paths with your own.

```powershell
.\tools\Start-PlayerSandbox.ps1 -PlayerFile 'D:\Downloads\player.exe','D:\Downloads\plugin.zip'
```

The launcher publishes a self-contained debug build, generates silent MP3s and creates a timestamped folder under `build\player-sandbox`. Double-click its `Players.wsb` to repeat the run from a fresh sandbox. Rerun the script to test a newer bridge build. Player installers are copied as files. Only run them inside Sandbox.

- By default the sandbox has no network, clipboard or microphone access. The staged input is read-only. The guest copies it to **Desktop → Bridge Test**, starts the bridge and samples `/now-playing` once a second.
- Use `-Networking` to download players inside the guest instead of supplying files. Use `-PrepareOnly` to generate the configuration without launching it.
- Use `-SaveResults` to give the guest write access to a fresh `Results` folder alongside the configuration. It saves changed snapshots as JSON lines with track details and an artwork flag. Treat files written there as untrusted. Otherwise the report stays inside the guest. Debug logs stay in the guest's `Bridge Test\logs` folder.

1. Inside Sandbox, install or extract one player from **Bridge Test → Players**. Open `test1.mp3` in that player. Look for **Sandbox Track 1** by **Bridge Test**, with a blue cover at [the guest's status page](http://127.0.0.1:5000/).
2. Pause and check that `status` changes from 4 to 5. Play `test2.mp3` and check for status 4, **Sandbox Track 2** and an orange cover. Exit the player and check that its session disappears.
3. For a missing session, check [the guest's sessions page](http://127.0.0.1:5000/sessions) and the player setup above. An ignored player still appears on that page.
4. For a multi-player check, play both VLC and foobar2000. Set `preferredapps = vlc, foobar2000` in the guest's `settings.ini`. VLC should become current. Then set `ignoredapps = vlc`. Only foobar2000 should remain in the widget response. Both checks passed in the sandbox.

If Windows reports that an Application Control policy blocked a file, Smart App Control is on inside the guest. It blocked the unsigned WACUP x86 installer. We turned it off in the disposable guest for that test.

The WACUP x86 installer also asks for an internet connection to fetch Winamp files. Choose **Ignore** to install without them.

Close the sandbox to discard the guest installations. The generated folder on the host retains the build, sample files, any supplied packages and any exported reports until you delete it.
