# Apple Music RPC

Show the song playing in Apple Music on your Discord profile.

**[Download for Windows](https://github.com/t4dzh1k/apple-music-discord-rpc/releases/latest/download/AppleMusicRPC.exe)** | [Portable ZIP](https://github.com/t4dzh1k/apple-music-discord-rpc/releases/latest/download/AppleMusicRPC-win-x64.zip)

![Apple Music RPC](docs/images/app.png)

## Quick start

1. Download **AppleMusicRPC.exe** and double-click it.
2. Open the Apple Music and Discord desktop apps.
3. Play a song. Your Discord activity updates automatically.

Requires **Windows 10 version 2004 or later / Windows 11, x64**. No installer or separate .NET download is needed.

If you use the ZIP, extract it first, then open **AppleMusicRPC.exe**.

If the activity does not appear, enable activity sharing in Discord's **Activity Privacy** settings and click **Start broadcasting** in the app.

## Features

- Current track, artist, artwork and playback time in Discord.
- Custom activity text and Playing, Listening, Watching or Competing modes.
- Up to two buttons with Apple Music or custom links.
- Optional hiding while paused and hiding album names for singles.
- System tray support and optional startup with Windows.

To quit completely, choose **Exit** from the tray menu. To update, exit the app and replace the old EXE; your settings are kept.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test -Publish
```

Ready-to-run files are written to `artifacts`.

Unofficial project, not affiliated with Apple or Discord.
