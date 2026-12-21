# Divi

A Dynamic Island for Windows. A small pill at the top of the screen shows the time, your music and short alerts, and opens into a control center when you click it.

## Download

Get `Divi-<version>.zip` from the [latest release](../../releases/latest), extract the whole ZIP and open `Divi.exe`. Nothing needs to be installed. Windows may say "Windows protected your PC" because the app isn't signed: click "More info", then "Run anyway".

## What it does

- Music: a big cover with its colours moving behind it, playback buttons, lyrics in English letters (also for Japanese, Korean, Chinese, Thai and Indian languages) and bars that follow the sound
  - Full-screen lyrics: the song's cover softly fills the screen behind the lyrics, with the cover, playback buttons and a seek bar beside them. Esc, or the arrows at the top right, closes it
- Calendar, and a timer you type like on a phone
- Controls: the Wi-Fi network and Bluetooth device in use, second screen, microphone, dark mode and more. Volume and brightness sit beside the island
- Processor, memory, storage and network at a glance
- Alerts for the charger, low battery, headphones and USB devices
- Integrations: Discord, WhatsApp, Claude Code, Codex, VS Code and Antigravity
- Claude and Codex usage: tokens, limits and when they reset
- Four designs, with size, transparency and outline settings
- Opens with a click, or when you rest the mouse on it if you like. Auto-hide, or always present
- Its own taskbar in four looks (Glass, Trio, Facet, Notch), off until you turn it on. The Windows taskbar comes back when you switch it off or quit
  - Drag apps to move them, right-click menus, auto-hide, a show desktop corner, app names and three sizes
  - Full width from edge to edge: opaque, translucent or transparent
  - Battery in five styles, and switches for the media player, time and date
  - The arrow opens the hidden icons of other programs; Wi-Fi, sound, battery, clock and bell open the Windows panels
  - Click the song cover to open the music page in the island, or switch the island off and use only the taskbar
  - Over a fullscreen app or game, the Windows key and search still bring the taskbar up, and it hides again after
- Steps aside while a game fills the screen

## Build and run

Needs Windows 10 (2004) or newer and the .NET 10 SDK.

    dotnet run -c Release

To make the single-file `Divi.exe` that goes in the ZIP:

    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish

Click the pill to open it and use the arrows or scroll on it to switch pages. The icon next to the Windows clock opens the Divi app with all settings.

## Privacy

Divi has no account, no tracking and no server of its own. Settings stay in `%APPDATA%\Divi`. Integrations are off until you turn them on and never show what people or agents write. Two things go online, and both are off until you turn them on: Discord, to ask for permission, and lyrics, which are looked up on lrclib.net by song and artist. With Claude Code turned on, the usage page also has Claude Code look up its own limits. Divi never sees that sign-in.

Uses Phosphor Icons, see `THIRD-PARTY.txt`.
