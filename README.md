# Apple Music RPC

Show the song playing in Apple Music on your Discord profile.

### [Download for Windows — AppleMusicRPC.exe](../../releases/latest/download/AppleMusicRPC.exe)

1. Download **AppleMusicRPC.exe** from [Releases](../../releases/latest).
2. Double-click it. No installation, administrator access or .NET download is needed.
3. Open desktop Apple Music and Discord, then play a song.

**Windows 10 version 2004 or later / Windows 11, x64.**

![Apple Music RPC screenshot](docs/images/app.png)

Prefer a ZIP? [Download the portable ZIP](../../releases/latest/download/AppleMusicRPC-win-x64.zip), extract it, then open **AppleMusicRPC.exe** or **Start.cmd**. The ready-to-run downloads are under Releases; GitHub's **Code → Download ZIP** contains the source project.

If the activity does not appear, enable sharing in Discord's **Activity Privacy** settings and click **Start broadcasting** in the app's **Broadcast** tab.

To update, exit the app from its tray menu and replace the old EXE. Your preferences are kept.

All users share Discord application **1544367526690029629**. No application ID, bot token, client secret or account sign-in is required. Old saved application IDs are ignored; other preferences are preserved.

By default, the close button sends the app to the system tray. Choose **Exit** from the tray menu to quit. Launching the executable again brings the existing window forward.

## Features

- Reads track title, artist, album, playback position and duration from Windows Media Session.
- Supports Playing, Listening, Watching and Competing activity types; reconnects after Discord restarts.
- Updates track changes and seeks, and hides presence while paused by default.
- Lets you configure artwork, timers, up to two buttons, a small image, startup, tray behavior and automatic connection.
- Offers English labels, messages, tray menus, placeholders and diagnostics. Actual song metadata and user-authored templates are kept as supplied.
- Displays connection state, the acknowledged activity name, confirmed button count and recent events in **Diagnostics**.
- Includes a **Credits** tab with `made with <3 by t4dzh1k & Codex`, a clickable [repository link](https://github.com/t4dzh1k/apple-music-discord-rpc), and the app version in the bottom-right corner.
- Hides the album text for single releases by default. Turn off **Hide album name for singles** in Settings to show it again.
- Scrolling over a closed dropdown scrolls the page without changing its selected value.

The window is fixed at **780 x 560**. There are no minimize or maximize buttons, and Tab / Shift+Tab / Ctrl+Tab do nothing inside the app. Long settings forms scroll. Dropdown menus have rounded corners. The main area has no bottom status strip or fixed bottom padding that covers scrolling content. Connection status sits at the bottom of the sidebar. The Broadcast tab contains connection controls and connection status only.

## Appearance

Choose **Appearance**, select an activity type, and configure the name shown after Playing / Listening to / Watching / Competing in. Each text field supports a preset, **Hidden / no text**, or **Custom text / template**. Example: `{artist} - {title} ({release_year})`.

Click **Apply appearance** to save and publish changes. Changing a control alone does not publish an unsaved draft.

**Hide album name for singles** is enabled by default, including when loading settings from older versions. With it enabled, `{album}` is empty for releases such as `Song - Single`; a field containing only `{album}` is omitted from the Discord card. Turning it off restores the original album text. A real album name remains visible even when the artwork lookup finds a separate single.

| Placeholder | Value |
| --- | --- |
| `{title}` | Track title |
| `{artist}` | Artist |
| `{album}` | Album reported by the player |
| `{release_date}` / `{release_year}` | Catalog release date (DD.MM.YYYY) / year |
| `{genre}` / `{track_number}` | Catalog genre / track number |
| `{duration}` | Duration |
| `{position}` / `{remaining}` | Playback position / time remaining |
| `{status}` | Playing / Paused |

Discord controls the activity verb and translates it to its own client language. Its current card layouts use these fields:

| Type | Bold line | Second line | Third line | Artwork hover text |
| --- | --- | --- | --- | --- |
| Playing | Name | Details | State | Independent field |
| Listening / Watching / Competing | Details | State | Artwork text | Same field as the third line |

Choose **Playing** for independent third-line and artwork hover text. Its activity name is also the first bold line. Field labels explain this mapping and change when you select another type. See [Discord's Rich Presence documentation](https://docs.discord.com/developers/discord-social-sdk/development-guides/setting-rich-presence).

Text fields and hover text are limited to 128 characters; button labels are limited to 32. Long text is truncated without splitting emoji. Text-based time values update about every 20 seconds; Discord's native timer runs continuously. The member list can display the activity name, details or state.

## Artwork and links

The app searches for the exact song and artist using [Apple's iTunes Search API](https://performance-partners.apple.com/search-api). Streaming-only music missing from iTunes Store search uses Apple's public music search and the matched release page. This fallback does not require credentials, but depends on Apple's page format.

**Track / single artwork** prefers a separate single release. **Current release artwork** prefers the album reported by the player. A track with no separate artwork can share its album's image. The app does not invent a separate cover or substitute a different artist or song.

Change the catalog region in Appearance using a two-letter code such as US, PL, UA or GB. Release date, genre and track number describe the matched catalog release. Missing values are shown as an em dash. Public artwork URLs are sent directly to Discord; the app does not download or display artwork locally.

The first button automatically links to the matched Apple Music track unless a custom URL is entered. If no match exists, it opens Apple Music search instead. The second button needs both text and a URL. **Presence buttons** in Settings controls both buttons. A public small-image URL and its hover text can also be configured.

**Discord hides your own Rich Presence buttons from you.** Other users can see them. This is [Discord client behavior](https://docs.discord.com/developers/discord-social-sdk/development-guides/setting-rich-presence#setting-buttons). Diagnostics shows how many buttons were included in the presence update acknowledged by Discord.

## Data and startup

Preferences and a size-limited event log are stored in `%LOCALAPPDATA%\AppleMusicRPC`. Track titles and tokens are not logged. Catalog searches send the track title and artist to Apple; enabled broadcasting sends the selected text and image URLs to Discord. To disable Apple catalog lookup, turn off **Track artwork** and **Presence buttons**, and remove `{release_date}`, `{release_year}`, `{genre}` and `{track_number}` from every template.

Startup is disabled by default. Enabling **Start with Windows** writes to `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AppleMusicRPC`. After moving the portable executable, turn this setting off and on again.

The app reads media sessions from Apple Music for Windows; it also recognizes iTunes if it provides a session. The Apple Music web player is not supported. No Apple account, library or DRM audio access is used.

## Build and verify

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Uses WPF and `net10.0-windows10.0.19041.0`; there is no third-party Discord RPC library.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test -Publish
```

The build script uses `.tools/dotnet` if available, or the system SDK. Tests cover track metadata, timestamps, text templates, artwork matching, button payloads and an actual test Windows named pipe: handshake, fragmented frames, heartbeat, acknowledgment, clearing presence and Discord errors. Normal tests do not connect to your Discord account or alter its presence.

Ready-to-upload release files:

- `artifacts/AppleMusicRPC.exe` — standalone EXE with the .NET runtime and font license notices bundled.
- `artifacts/AppleMusicRPC-win-x64.zip` — EXE, optional launcher, short English guide and font licenses.
- `artifacts/SHA256SUMS.txt` — hashes of both downloads.

Run the distribution check after publishing:

```powershell
powershell -NoProfile -File .\packaging\Test-Package.ps1
```

It copies the EXE alone into a folder with spaces and Unicode, checks the ZIP's contents and hashes, and tests both direct EXE and ZIP launcher startup without the development SDK in PATH.

## Publish on GitHub

The download links above work after the first GitHub release has the matching assets. No repository URL needs to be hardcoded.

For the first release, upload this source project to [the repository](https://github.com/t4dzh1k/apple-music-discord-rpc), create a release tagged **v1.6.4**, and attach the three ready-to-upload files above. Keep the `.github` directory when uploading the source.

For later releases, `.github/workflows/windows-release.yml` builds and tests the app on Windows. Pushing a version tag matching the version in `AppleMusicRpc.csproj` creates a release with the tested EXE, ZIP and checksums:

```text
git tag v1.6.4
git push origin v1.6.4
```

Branch pushes, pull requests and **Actions → Windows build and release → Run workflow** also produce downloadable build artifacts without publishing a release. This workflow needs no personal access token; the release job uses GitHub's built-in token.

## Interface and fonts

The interface uses a blurple sidebar (`#5865F2`, opaque), graphite settings panels, Unbounded branding and navigation, and Manrope body text. Section headings use Unbounded 15 in Normal weight with grayscale antialiasing and light Gaussian edge smoothing (0.7 DIP). The selected navigation item's text and icon are white. The app, tray and executable icons use the provided `Frame.png`.

Both fonts are embedded and require no installation. Upstream fonts: [Unbounded](https://github.com/googlefonts/unbounded), [Manrope](https://github.com/googlefonts/manrope). Their SIL Open Font License notices are bundled into the EXE and included in the ZIP's `licenses` directory. The window uses per-monitor DPI awareness and native rounded corners.

To regenerate the Windows icon after changing `src/AppleMusicRpc/Assets/Frame.png`, run `powershell -NoProfile -File packaging/New-AppIcon.ps1`.

Optional live Apple catalog test:

```powershell
dotnet run --project tests/AppleMusicRpc.Tests -c Release -- --live-catalog
```

Local diagnostics and UI capture:

```powershell
.\artifacts\portable\AppleMusicRPC.exe --diagnose
.\artifacts\portable\AppleMusicRPC.exe --smoke-test
```

`--diagnose` writes `artifacts/media-diagnostics.json`. `--smoke-test` captures `artifacts/app-screenshot.png` and exits with broadcasting and tray disabled. These local reports are not uploaded or included in the portable ZIP.

Unofficial project, not affiliated with Apple or Discord.
