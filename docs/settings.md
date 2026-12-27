# Settings

`settings.ini` sits next to the exe. The original's file works as it is; the new settings are added to it on the first start. Change it with **Edit settings** in the tray menu. Changes apply as soon as the file is saved, without restarting.

```ini
[SERVER]
host = 127.0.0.1
port = 5000
allowedorigins = https://widgets.nutty.gg
ignoredapps =
preferredapps =
startupnotification = true
checkforupdates = true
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
- `checkforupdates`: `false` stops the app from asking GitHub for a new version, a minute after it starts and then once a day. It never installs anything by itself. The tray menu has the same switch.
- `nativeplayers`: players the bridge asks directly while a widget is open, for those that tell Windows little or nothing. Remove a name to stop it, or leave it empty for none.
- `beefwebport`, `beefwebuser`, `beefwebpassword`: where foobar2000's Beefweb component answers, checked only while foobar2000 runs. The user name and password are only needed if you turned on authentication in Beefweb. `0` turns this off.
- `vlcport`, `vlcpassword`: VLC's web interface. It's only used once a password is set; see [VLC's web interface](players.md#vlcs-web-interface).

Passwords in `settings.ini` are stored as plain text. The bridge never shows them on its pages or in its logs, and only sends them to players on this PC.

If a new `host` or `port` can't be used, the app keeps listening where it was and shows a notification saying why.
