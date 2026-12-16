# Divi

A Dynamic Island for Windows. A small pill at the top of the screen shows the time, your music and short alerts, and opens into a control center when you click it.

## What it does

- Music: a big cover with its colours moving behind it, playback buttons, lyrics in English letters (also for Japanese, Korean, Chinese, Thai and Indian languages) and bars that follow the sound
- Calendar, and a timer you type like on a phone
- Controls: the Wi-Fi network and Bluetooth device in use, second screen, microphone, dark mode and more. Volume and brightness sit beside the island
- Processor, memory, storage and network at a glance
- Alerts for the charger, low battery, headphones and USB devices
- Integrations: Discord, WhatsApp, Claude Code, Codex, VS Code and Antigravity
- Claude and Codex usage: tokens, limits and when they reset
- Four designs, with size, transparency and outline settings
- Steps aside while a game fills the screen

## Build and run

Needs Windows 10 (2004) or newer and the .NET 10 SDK.

    dotnet run -c Release

Click the pill to open it and use the arrows or scroll on it to switch pages. The icon next to the Windows clock opens the Divi app with all settings.

## Privacy

Divi has no account, no tracking and no server of its own. Settings stay in `%APPDATA%\Divi`. Integrations are off until you turn them on and never show what people or agents write. Two things go online, and both are off until you turn them on: Discord, to ask for permission, and lyrics, which are looked up on lrclib.net by song and artist. With Claude Code turned on, the usage page also has Claude Code look up its own limits. Divi never sees that sign-in.

Uses Phosphor Icons, see `THIRD-PARTY.txt`.
