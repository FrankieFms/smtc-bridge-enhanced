# "Waiting for SMTC Bridge" in OBS 33 or newer

This app can't fix that message. OBS 33 updated its built-in browser to a Chromium version with *Local Network Access*: a public website, such as `widgets.nutty.gg`, may not read from your own PC (`127.0.0.1`) unless the browser grants permission. A normal browser asks you once; OBS has no way to ask, so it blocks the request. The request never reaches SMTC Bridge, so neither this app nor the original can do anything about it.

What works for now:
- The widget in a normal browser, after allowing the permission it asks for.
- OBS 32 or older.
- Widgets served from your own PC (a `http://127.0.0.1/...` address), which this block doesn't apply to.

OBS tracks the problem in [obs-browser#545](https://github.com/obsproject/obs-browser/issues/545).
