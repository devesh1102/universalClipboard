# universalClipboard

Windows tray app for sharing plain-text clipboard history across machines through Azure Redis.

universalClipboard watches local clipboard text, uploads it to Redis, and gives you a fast `Alt+V` history picker that can paste Redis-backed clipboard items into the app you were typing in.

## Features

- Windows tray app built with .NET 8 WinForms.
- Azure Redis-backed clipboard history.
- Plain-text clipboard upload with local duplicate suppression.
- Configurable Redis endpoint, sync namespace, access key, and history hotkey.
- Redis read/write connection checks from the settings dialog.
- Global history hotkey, default `Alt+V`.
- Modern dark history picker with search.
- Single-click paste from the picker.
- Best-effort picker placement near the text caret, with mouse-position fallback.
- Best-effort automatic paste into the previously focused window.
- In-memory history cache for instant picker open.
- Manual history refresh from tray menu.
- Start-with-Windows toggle using the current user's Windows startup registry entry.
- Secret-safe design: Redis access key is stored in Windows Credential Manager with DPAPI fallback, not in source code or plaintext JSON.

## Requirements

- Windows 10/11.
- .NET 8 SDK for building from source.
- Azure Cache for Redis or Azure Managed Redis with TLS enabled.
- A Redis access key or compatible connection string.

## Quick start

1. Build the app:

   ```powershell
   dotnet build .\UniversalClipboard.sln
   ```

2. Run the tray app:

   ```powershell
   .\src\UniversalClipboard\bin\Debug\net8.0-windows\UniversalClipboard.exe
   ```

3. Right-click the UniversalClipboard tray icon and choose **Configure Redis...**.

4. Enter:

   - **Sync namespace**: any shared namespace, for example `devesh-dev`.
   - **Redis endpoint**: for example `your-cache.redis.cache.windows.net:6380`.
   - **Redis access key**: primary/secondary Redis key or compatible password.
   - **History hotkey**: default is `Alt+V`.

5. Use **Check read** and **Check write** to verify connectivity.

6. Save the configuration.

7. Copy text on one configured machine, then press `Alt+V` on another configured machine and click an item to paste.

## How to use

### Tray menu

Right-click the UniversalClipboard tray icon near the Windows clock.

The tray menu includes:

- Write status.
- History/cache status.
- Open clipboard history.
- Refresh history.
- Pause/resume uploads.
- Start with Windows toggle.
- Configure Redis.
- Configure hotkey.
- Exit.

### History picker

Press `Alt+V` by default.

- Click an item once to paste it.
- Type in the search box to filter history.
- Press `Enter` to paste the selected item.
- Press `Esc` to close.

The picker tries to open near the active text caret. Some modern apps do not expose their caret through classic Windows APIs, so universalClipboard falls back to the mouse position.

### Automatic paste behavior

When you open the picker, universalClipboard remembers the current foreground window. When you select an item, it:

1. Copies the item to the local clipboard.
2. Closes the picker.
3. Restores the previous window.
4. Sends `Ctrl+V` if the previous window is foreground again.

If Windows blocks focus or paste, the item remains copied to the clipboard and you can paste manually with `Ctrl+V`.

### Start with Windows

Use the tray menu item **Start with Windows: On/Off**.

This writes the current EXE path to:

```text
HKCU\Software\Microsoft\Windows\CurrentVersion\Run
```

It does not require administrator rights.

## Redis data model

Clips are stored in one sorted set:

```text
uc:{syncNamespace}:clips
```

- Sorted-set score: clip timestamp.
- Sorted-set member: full clip JSON.
- Retention: latest 100 clips.
- Content type: `text/plain`.

No Redis-side duplicate keys or plaintext secret keys are created by the app.

## Configuration and secrets

Non-secret configuration is stored under the current user's local app data folder:

```text
%LOCALAPPDATA%\UniversalClipboard\config.json
```

Redis access keys are stored using Windows Credential Manager. If Credential Manager is unavailable, the app uses a DPAPI CurrentUser-protected fallback file under the current user's local app data directory.

Do not commit local config files, Redis keys, certificates, `.pfx`, `.pem`, `.key`, or other secret files.

## Build and test

Restore, build, and test:

```powershell
dotnet restore .\UniversalClipboard.sln
dotnet build .\UniversalClipboard.sln
dotnet test .\UniversalClipboard.sln --no-build --nologo
```

Run the app:

```powershell
.\src\UniversalClipboard\bin\Debug\net8.0-windows\UniversalClipboard.exe
```

## Project structure

```text
src\UniversalClipboard\        WinForms tray app
tests\UniversalClipboard.Tests\ xUnit tests
PHASE-1A-UPLOAD-ONLY.md        Original phase plan and design notes
```

## Security notes

- The app is plain-text only today.
- Clipboard content is intentionally not written to logs.
- Status and error messages avoid exposing clipboard content and Redis secrets.
- Redis keys are never stored in source code.
- Public Redis endpoints are acceptable for personal/dev testing only; use firewall rules, private networking, or a broker service for production use.

## Current limitations

- Text-only clipboard content.
- Automatic paste is best-effort and can be blocked by elevated/protected windows.
- Caret positioning may fall back to mouse position in Chromium/Electron/WPF/WinUI apps.
- No durable local history database; the local cache is in-memory.
- No Redis Pub/Sub/Streams real-time listener yet.

## Roadmap ideas

- Redis Pub/Sub or Streams for near-real-time cache updates.
- Persistent encrypted local history.
- HTML/rich-text clipboard support.
- Better installer and signed release build.
- Full settings window.
- Device identity and per-device filtering.
