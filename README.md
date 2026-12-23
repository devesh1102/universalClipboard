# universalClipboard

Windows tray app for sharing clipboard history across machines through Azure Redis, with optional image storage in Azure Blob Storage.

universalClipboard watches local clipboard text, uploads it to Redis, and gives you a fast `Alt+V` history picker. Optional image sync stores image data in Azure Blob Storage and image history metadata in Redis.

## Features

- Windows tray app built with .NET 8 WinForms.
- Azure Redis-backed clipboard history.
- Plain-text clipboard upload with local duplicate suppression.
- Optional PNG and JPEG clipboard image and image-file sync through Azure Blob Storage.
- Configurable Redis endpoint, sync namespace, access key, and history hotkey.
- Redis read/write connection checks from the settings dialog.
- Global history hotkey, default `Alt+V`.
- Modern dark history picker with search.
- Single-click paste from the picker.
- Best-effort picker placement near the text caret, with mouse-position fallback.
- Best-effort automatic paste into the previously focused window.
- In-memory history cache for instant picker open.
- Manual history refresh from tray menu.
- Optional sync into the Windows system clipboard so synced clips appear in `Win+V` history.
- Start-with-Windows toggle using the current user's Windows startup registry entry.
- Startup and crash diagnostics written to `%LocalAppData%\UniversalClipboard\logs\startup.log`.
- Secret-safe design: Redis access key is stored in Windows Credential Manager with DPAPI fallback, not in source code or plaintext JSON.

## Requirements

- Windows 10/11.
- Azure Cache for Redis or Azure Managed Redis with TLS enabled.
- A Redis access key or compatible connection string.
- For image sync: an HTTPS Azure Storage connection string, or a private Azure Blob container with a container SAS URL.
- .NET 8 SDK only if you want to build from source.

## Display scaling

The picker and settings follow each monitor's Windows display scaling, not its resolution. A 4K monitor at 200% should show a similar-sized UI to a physically equal-sized 1080p monitor at 100%, with sharper rendering. Windows are kept within the monitor's working area, and settings scroll when space is limited while keeping the action buttons visible.

The installer and uninstaller use Inno Setup's own DPI handling, with an explicit base size and preserved aspect ratio; they do not inherit the application's per-monitor DPI policy.

## Download installer

For normal installation, download the latest setup executable from [GitHub Releases](https://github.com/devesh1102/universalClipboard/releases/latest).

Download `UniversalClipboard-Setup-<version>.exe`, run it, and approve the Windows administrator prompt. The installer places the app under `C:\Program Files\UniversalClipboard`, creates the Start Menu shortcut and uninstaller, then launches the tray app.

Release binaries are intentionally published as GitHub Release assets instead of being committed into the source repository.

### Publishing a release

Push a version tag on the commit you want to release:

```powershell
git tag v1.0.10
git push origin v1.0.10
```

The Release workflow runs the tests, builds the self-contained Windows x64 installer, and publishes it to GitHub Releases with generated release notes. The tag supplies the application and installer version. Use a new version for each release; tags such as `v1.1.0-beta.1` publish a prerelease instead. Ordinary branch pushes run CI without publishing a release.

## Build and run from source

Use these steps only if you want to build the app locally instead of installing a release build.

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

## Install layout

For a machine-wide install, the installer can place the app binaries under:

```text
C:\Program Files\UniversalClipboard\
```

Keep that install folder read-only at runtime. UniversalClipboard stores writable, per-user data under `%LocalAppData%\UniversalClipboard\` so startup, config, logs, and secret fallback files work without admin permissions.

## Build the installer

UniversalClipboard uses an Inno Setup installer for machine-wide installs. Install [Inno Setup 6.6 or newer](https://jrsoftware.org/isinfo.php), then run:

```powershell
.\build\package-installer.ps1
```

When `-Version` is omitted, the package script automatically selects the next patch version for the current major/minor line by looking at the project version and existing installers in `artifacts\installer`. For example, if `UniversalClipboard-Setup-1.0.1.exe` exists, the next default build is `UniversalClipboard-Setup-1.0.2.exe`.

Pass `-Version` to force a specific release version. The package script stamps the .NET assembly version, the executable file version, the installer version, and the output setup file name. Pre-release labels are allowed, for example:

```powershell
.\build\package-installer.ps1 -Version 1.1.0-beta.1
```

The installer is written to:

```text
artifacts\installer\UniversalClipboard-Setup-1.0.0.exe
```

To install UniversalClipboard on a machine, run the generated setup executable:

```powershell
.\artifacts\installer\UniversalClipboard-Setup-1.0.0.exe
```

You can also double-click `UniversalClipboard-Setup-1.0.0.exe` in File Explorer. The installer prompts for administrator approval because it installs the app under `C:\Program Files\UniversalClipboard`.

The installer copies the app binaries to `C:\Program Files\UniversalClipboard`, creates a Start Menu shortcut, registers an uninstaller, and launches UniversalClipboard as the original logged-in user after install. During install you can select **Keep Windows clipboard updated from synced clips** to enable automatic writes into the Windows clipboard; the same setting is available later from the tray menu. It does not write the current user's startup registry entry during install; launch the app and use the tray menu's **Start with Windows** toggle so startup registration is written by the logged-in user. The installer also does not remove that startup entry during upgrades, so your startup preference is preserved.

## Uninstall and reinstall behavior

Uninstall UniversalClipboard from **Windows Settings > Apps > Installed apps**, or run:

```powershell
& "C:\Program Files\UniversalClipboard\unins000.exe"
```

The uninstaller removes the installed app files under `C:\Program Files\UniversalClipboard`, but it intentionally preserves current-user data under `%LocalAppData%\UniversalClipboard` and the Windows Credential Manager entry `UniversalClipboard:RedisAccessKey`. This lets a reinstall reuse your Redis configuration and access key.

The **Start with Windows** setting is also owned by the running app instead of the installer. If you want to remove the current user's startup registry entry before uninstalling, use the tray menu to turn **Start with Windows** off first.

For a completely fresh setup, remove the preserved current-user data after uninstall:

```powershell
Remove-Item "$env:LocalAppData\UniversalClipboard" -Recurse -Force
cmdkey /delete:UniversalClipboard:RedisAccessKey
```

## Startup diagnostics

UniversalClipboard writes startup and unhandled-exception diagnostics to:

```text
%LocalAppData%\UniversalClipboard\logs\startup.log
```

Runtime logs are stored under the current user's local application data instead of `Program Files`, because Windows normally treats `Program Files` as an install location and blocks non-admin apps from writing there. If the app does not appear after a restart, check this log first, then verify that the `UniversalClipboard` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` points to an existing `.exe`.

The diagnostics log is privacy-safe: it records startup paths, lifecycle events, exception types, HRESULTs, and stack traces, but it does not log clipboard text or exception messages that might contain copied content.

## How to use

### Tray menu

Right-click the UniversalClipboard tray icon near the Windows clock.

The tray menu includes:

- Write status.
- History/cache status.
- Open clipboard history.
- Refresh history.
- Sync to Windows clipboard toggle.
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
- Use **All**, **Text**, or **Images** to filter. Use an image's three-dot menu for additional actions.

The picker tries to open near the active text caret. Some modern apps do not expose their caret through classic Windows APIs, so universalClipboard falls back to the mouse position.

### Image sync

Image sync is disabled by default and requires configuration on each upgraded machine:

1. Obtain the storage account connection string. Alternatively, use an HTTPS container SAS URL with read, create, write, and delete permissions.
2. In the tray menu, choose **Configure image sync...**, enter the connection string, enable image sync, and save. Leave the container name blank to use the private `universalclipboard-images` container, which the app creates if needed; the credential must allow container creation. Alternatively, enter the name of an existing container. For a container SAS URL, enter the URL in the connection-string field; the container name is optional. Use the same container, Redis sync namespace, and image limits on each machine: a lower history limit on any uploading client trims the shared image history.
3. Configure a lifecycle policy for the container's `images/` prefix to delete blobs after a period at least as long as the longest retention configured on any client. For the maximum configurable retention, use at least 365 days. This policy is required to eventually remove orphaned blobs if a client crashes or cleanup fails.

The connection string or SAS URL is stored in Windows Credential Manager, with a separate DPAPI fallback file, not in Redis or JSON. Storage account keys generally grant broader access than a container-scoped SAS; use a dedicated account or appropriately scoped, expiring credentials. Avoid copying credentials while clipboard uploads are active. The image settings are kept separately from the original application configuration so older versions can still read their configuration.

Copied image pixels are encoded as PNG. PNG and JPEG files copied in Explorer retain their original bytes and filename. In history, click an image or press Enter to paste its default representation: pixels for screenshots or a file reference for copied image files. Use the image's three-dot menu, right-click, or the keyboard context-menu key to access **Paste image**, **Paste file** (for file entries), **Paste temporary path**, and **Save as...**.

**Paste path** points to a per-user local cache, not a path on other machines. Cached files older than seven days are cleaned up on application startup; use **Save as...** for a permanent copy. Automatic Windows clipboard polling remains text-only.

The defaults are five image history entries per namespace, 10 MiB per image, and 30-day history expiry. Images are also limited to 32 million pixels. Trimmed or expired blobs are deleted best-effort when history is trimmed or refreshed; Azure lifecycle cleanup is still required for failures and orphans. Soft-delete or versioning can increase storage usage. The picker downloads images for thumbnails and when an image action is selected.

Older versions continue syncing text but cannot see images. An older client with Windows clipboard sync enabled may replace a local image with synced text; disable that setting on older machines or upgrade them.

### Automatic paste behavior

When you open the picker, universalClipboard remembers the current foreground window. When you select an item, it:

1. Copies the item to the local clipboard.
2. Closes the picker.
3. Restores the previous window.
4. Sends `Ctrl+V` if the previous window is foreground again.

If Windows blocks focus or paste, the item remains copied to the clipboard and you can paste manually with `Ctrl+V`.

### Sync to Windows clipboard / Win+V

Use the tray menu item **Sync to Windows clipboard: On/Off** to control whether UniversalClipboard periodically reads the newest Redis clip and writes it to the local Windows clipboard. When Windows Clipboard History is enabled in Windows settings, those writes also appear in `Win+V`.

The default polling interval is 5 seconds. Use the tray menu item **Clipboard sync interval** to choose 5, 10, 15, 30, or 60 seconds. Lower intervals feel faster but make more Redis reads: at 5 seconds, each enabled machine performs about 12 Redis history reads per minute. Azure Redis is usually billed by provisioned capacity rather than per command, but frequent polling still uses Redis CPU/network and should be increased if many machines are connected.

This setting is off by default unless you select the installer task. UniversalClipboard suppresses re-upload of clips it writes locally and skips rewriting text it already saw from your local clipboard.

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

Optional image metadata is stored separately in `uc:{syncNamespace}:image-clips`. Image bytes are stored in the configured Blob container. The existing text sorted set remains compatible with older clients.

No plaintext secret keys are created in Redis by the app.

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

- Clipboard text, image metadata and filenames are stored in Redis; image bytes are stored in the configured Blob container. Restrict access to both services.
- Clipboard content is intentionally not written to logs.
- Status and error messages avoid exposing clipboard content and Redis secrets.
- Redis keys are never stored in source code.
- Public Redis endpoints are acceptable for personal/dev testing only; use firewall rules, private networking, or a broker service for production use.

## Current limitations

- Explorer file sync is limited to PNG and JPEG image files; directories and other file types are not synced.
- Automatic paste is best-effort and can be blocked by elevated/protected windows.
- Caret positioning may fall back to mouse position in Chromium/Electron/WPF/WinUI apps.
- No durable local history database; the local cache is in-memory.
- No Redis Pub/Sub/Streams real-time listener yet.

## Roadmap ideas

- Redis Pub/Sub or Streams for near-real-time cache updates.
- Persistent encrypted local history.
- Support more file types and richer image formats.
- HTML/rich-text clipboard support.
- Better installer and signed release build.
- Full settings window.
- Device identity and per-device filtering.
