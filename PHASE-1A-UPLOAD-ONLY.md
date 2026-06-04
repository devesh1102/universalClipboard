# Phase 1A - Upload-only Redis clipboard prototype

## Goal

Build only the upload path first:

```text
Copy plain text inside a Windows VM
-> local WinForms tray/status app detects clipboard change
-> app uploads the text JSON to one Azure Redis sorted set
-> manually inspect the Redis sorted-set member in Azure
```

No cross-VM paste UI yet. No download/sync loop yet. No hotkey yet. No history popup yet.

This phase proves the most basic pipeline:

```text
Windows clipboard event -> Redis ZADD -> count trim -> data visible in Azure Redis
```

Phase 1A is plain text only. Ignore images, files, HTML, rich text, and every other non-text clipboard format.

## What is intentionally excluded

Phase 1A does not build:

- `Ctrl+Shift+V` popup
- paste into active window
- download from Redis
- polling
- pub/sub
- multi-device merge logic
- images/files/HTML/rich text or any non-text clipboard format
- broker API
- Entra ID auth
- enterprise per-user isolation
- local persistent history
- sensitive-content detection
- Redis-side deduplication
- TTL/time-based clip retention
- a logging sink
- a full setup wizard

These are later-phase candidates only.

## Azure resource

Use one Azure Redis instance.

Recommended prototype setup:

```text
Service: Azure Cache for Redis or Azure Managed Redis
Tier: smallest dev/test tier
TLS: enabled
Public network: acceptable for prototype
Persistence: disabled
High availability: disabled
Retention: fixed sorted-set count trim to latest 100, not TTL
```

Security note:

For Phase 1A, the app can use the Redis access key directly. This is acceptable only for a local/dev prototype. Store the key using Windows Credential Manager or DPAPI CurrentUser, never in source code or plaintext config.

Recommended prototype hardening:

```text
Disable non-TLS port 6379.
Use TLS port 6380 only.
Add Azure Redis firewall rules for known VM public IPs when using a public endpoint.
Use a least-privilege Redis ACL user if the selected Redis service/SKU supports it.
Allow only required commands and the uc:{syncNamespace}:clips key pattern.
Do not use allowAdmin=true.
```

## Minimal local app

Use a small Windows desktop app:

```text
.NET 8
WinForms
StackExchange.Redis
System.Windows.Forms.Clipboard
User32 AddClipboardFormatListener
```

For upload-only, the app can be extremely small:

```text
Starts manually
Shows tray icon or simple status window
Listens for clipboard updates
Reads only Unicode/plain text clipboard content
Ignores images/files/HTML/rich text and other non-text formats
Uploads text clips to Redis from a background task, not from the WinForms UI thread
Shows non-sensitive local status, but never clipboard content or Redis secrets
```

Auto-start can wait until a later phase.

## First-run configuration

Use a minimal single configuration dialog for Phase 1A, not a multi-step setup wizard.

The dialog should collect:

```text
Redis hostname or full Redis connection string
TLS port, default 6380
Redis access key
Sync namespace
Optional device label
```

Do not ask for retention TTL in Phase 1A. Clip retention is fixed count-based trimming to the latest 100 sorted-set entries.

Field labels:

```text
Redis hostname: example.redis.cache.windows.net
TLS port: 6380
Primary access key: pasted from Azure portal
Sync namespace: devesh-dev
Device label: VM-Dev-01
```

Validation rules:

```text
Redis hostname:
  Strip https://, trailing slash, and :6380 if pasted.
  Prefer *.redis.cache.windows.net for Azure Redis.

TLS port:
  Default and recommended value is 6380.
  Warn or reject port 6379 because it is non-TLS.

Access key:
  Required.
  Trim whitespace and newlines around the pasted key only.
  Never display it after save.
  Never log it.

Sync namespace:
  Lowercase before save.
  Allow only [a-z0-9-].
  Length 1-64 characters.
  Use this same value on every VM that should share clipboard history.

Max clip size:
  Validate copied text by UTF-8 byte count, not character count.
  Default 64 KB.
```

Connection-string handling:

```text
Use StackExchange.Redis ConfigurationOptions.Parse.
Do not hand-roll parsing.
Extract password/access key into the secret store.
Persist only non-secret host, port, TLS, timeouts, namespace, and device settings.
Never save the full pasted connection string.
Force ssl=true.
Force allowAdmin=false.
Use abortConnect=false.
Reject or warn on non-TLS options.
Do not disable certificate validation.
```

After the user enters the values, the app should:

```text
1. Build a Redis TLS connection string.
2. Attempt to connect to Redis.
3. Run PING.
4. Write a short setup-test key.
5. Read the setup-test key back.
6. Delete the setup-test key.
7. Save configuration only if the test succeeds.
```

Test key:

```text
uc:{syncNamespace}:setup-test:{deviceId}:{nonce}
```

The setup-test value should include a random nonce so the app can confirm it read back the value from the current test run. The setup-test key is only for connection validation; it is not clip storage or clip retention.

Do not start clipboard monitoring until configuration succeeds and the user enables upload.

First-run consent:

```text
Show a clear notice that copied plain text will be uploaded to Redis.
Start in paused mode until the user clicks Enable clipboard upload.
```

Helpful Azure portal guidance in the dialog:

```text
Find hostname:
  Azure portal -> Redis resource -> Overview -> Host name

Find access key:
  Azure portal -> Redis resource -> Authentication or Access keys -> Primary key

If connection fails:
  Azure portal -> Redis resource -> Networking -> Firewall rules
  Add the VM public IP if using a public endpoint.
```

## Configuration storage

Store non-secret settings in:

```text
%LOCALAPPDATA%\UniversalClipboard\config.json
```

Example:

```json
{
  "schemaVersion": 1,
  "syncNamespace": "devesh-dev",
  "redisHost": "example.redis.cache.windows.net",
  "redisPort": 6380,
  "useTls": true,
  "maxTextBytes": 65536,
  "deviceId": "generated-stable-guid",
  "deviceLabel": "VM-Dev-01",
  "connectTimeoutMs": 5000
}
```

Save `config.json` atomically:

```text
Write to temporary file in the app data directory.
Flush.
Rename/replace config.json.
Keep a backup of the previous valid config.
If config.json is corrupt, show the configuration dialog with valid fields pre-populated from backup when possible.
```

Store the Redis access key separately, not in `config.json`.

Recommended Phase 1A secret storage:

```text
Windows Credential Manager
Target name: UniversalClipboard:RedisAccessKey:{syncNamespace}
Username: redis
Password: Redis access key
Credential type: Generic
Persistence: local machine only for the current user profile
```

Alternative:

```text
DPAPI CurrentUser-protected local secret file
Optional entropy: per-install random value from config.json
Path: %LOCALAPPDATA%\UniversalClipboard\secret.dat
NTFS ACL: current user only
```

Do not:

- hardcode the Redis key
- commit the Redis key
- print the Redis key in status/errors/logs
- store the Redis key in plaintext JSON
- store the Redis key machine-wide on shared/multi-user VMs
- use DPAPI LocalMachine scope
- use a Credential Manager persistence mode that roams secrets to other machines
- keep both Credential Manager and DPAPI copies after key rotation

Use one secret source of truth. Prefer Credential Manager. Use DPAPI only if Credential Manager is unavailable, and delete any stale secret from the other store during key rotation.

Startup validation:

```text
config.json missing:
  show configuration dialog.

config.json corrupt or incomplete:
  show "Configuration is corrupt or incomplete. Please reconfigure."
  open dialog with any valid recovered fields.

Credential Manager entry missing:
  show "Redis access key not found. Re-enter your access key."
  ask only for the key, then test connection.

Redis unreachable:
  do not block normal Windows clipboard usage.
  show tray warning "Not connected to Redis."
  allow Retry and Settings.

Redis auth rejected:
  show "Redis rejected the access key. It may have been rotated."
  open Update access key flow.
```

Connection test error messages should be specific but non-sensitive:

```text
DNS failure:
  Could not find Redis server. Verify the hostname.

Wrong key:
  Redis rejected the access key. Verify the primary access key.

Firewall or blocked port:
  Connection refused on port 6380. Check Redis networking/firewall rules.

Timeout:
  Connection timed out. Redis may be unreachable from this VM.

Write denied:
  Connected, but write failed. Check Redis ACL permissions.

TLS failure:
  TLS handshake failed. Verify TLS is enabled and the hostname is correct.
```

Do not include clipboard content, Redis keys containing secrets, access keys, or full connection strings in status/errors.

Settings beyond minimal connection/configuration, such as a full settings UI, retention controls, clear shared history, and key-rotation UX, are later-phase items.

## Redis key design

Use one Redis sorted set only:

```text
uc:{syncNamespace}:clips
```

Type:

```text
Sorted set
```

Score:

```text
Timestamp in milliseconds parsed from the timestamp-based clipId
```

Member:

```text
Clip JSON
```

Example member:

```json
{
  "clipId": "1762111800123-000",
  "createdAtUtc": "2026-06-03T16:50:00.123Z",
  "sourceDeviceId": "generated-stable-guid",
  "sourceMachineName": "DEVVM01",
  "contentType": "text/plain",
  "text": "hello from VM1",
  "length": 14,
  "utf8ByteLength": 14
}
```

Upload commands:

```text
ZADD uc:{syncNamespace}:clips <timestampFromClipIdMs> <clipJson>
ZREMRANGEBYRANK uc:{syncNamespace}:clips 0 -101
```

`ZREMRANGEBYRANK 0 -101` keeps the latest 100 highest-score entries and removes older/lower-score entries first.

Do not create these in Phase 1A:

```text
uc:{syncNamespace}:clip:{clipId}
uc:{syncNamespace}:history
uc:{syncNamespace}:dedup:{sha256}
```

Do not set TTL/EXPIRE for clip retention in Phase 1A.

## Clip IDs

Clip IDs are timestamp-based and sortable. They include a same-millisecond monotonic suffix so more than one clip can be uploaded in the same millisecond without collisions.

Example format:

```text
{unixTimeMilliseconds}-{sameMillisecondSequence:D3}
1762111800123-000
1762111800123-001
1762111800124-000
```

The sorted-set score must come from the timestamp portion of the `clipId`, not from a separate later clock read.

## Deduplication

Phase 1A deduplication is local-only and in memory.

Keep only:

```text
lastSuccessfullyUploadedExactTextHash
```

Rules:

- Hash the exact clipboard text as read.
- Do not trim text before hashing.
- Do not lowercase or uppercase text before hashing.
- Do not normalize spaces, tabs, carriage returns, or newlines before hashing.
- Compare only with the last successfully uploaded hash in the current process.
- Update the stored hash only after Redis `ZADD` and trim complete successfully.
- Clear the value when the app exits.

Do not scan Redis for duplicates. Do not create a Redis dedup key.

## Upload algorithm

```text
1. Receive Windows clipboard-change event.
2. Wait 150-300 ms debounce.
3. Check for Unicode/plain text clipboard content; ignore all other formats.
4. Read clipboard text on the WinForms STA/UI thread with brief retry/backoff for transient locks.
5. Ignore null or empty text.
6. Validate max size by UTF-8 byte count.
7. Compute SHA-256 hash of the exact text with no normalization.
8. If the hash equals the in-memory lastSuccessfullyUploadedExactTextHash, skip upload.
9. Generate timestamp-based clipId with same-millisecond monotonic suffix.
10. Parse the sorted-set score from the clipId timestamp.
11. Build clip JSON.
12. Upload with ZADD to uc:{syncNamespace}:clips from a background task/thread, not the UI thread.
13. Trim with ZREMRANGEBYRANK 0 -101 to keep latest 100.
14. After successful Redis upload and trim, update lastSuccessfullyUploadedExactTextHash.
15. Show non-sensitive status; never show clipboard content or Redis secrets.
```

Recommended defaults:

```text
Sync namespace: devesh-dev
Max text size: 64 KB UTF-8
Sorted-set size: latest 100
Debounce: 250 ms
```

No sensitive-content detection runs in Phase 1A. Private keys, tokens, passwords, client secrets, and cloud connection strings are not blocked or warned on until a later safety phase.

Clipboard API reliability:

```text
Run clipboard reads on the WinForms STA/UI thread.
Use short retry/backoff because another process can temporarily lock the clipboard.
If the clipboard remains unavailable, skip that event and show status instead of crashing.
Never block normal Ctrl+C/Ctrl+V if upload fails.
Run Redis upload work off the WinForms UI thread.
```

## Pseudo-code

```csharp
async Task HandleClipboardChangedAsync()
{
    await Task.Delay(TimeSpan.FromMilliseconds(250));

    var text = TryReadUnicodeTextWithBriefRetryOnUiThread();
    if (text is null)
        return;

    if (text.Length == 0)
        return;

    var utf8ByteLength = Encoding.UTF8.GetByteCount(text);
    if (utf8ByteLength > 64 * 1024)
        return;

    var exactTextHash = Sha256Hex(text);
    if (exactTextHash == _lastSuccessfullyUploadedExactTextHash)
        return;

    var clipId = _clipIdFactory.CreateTimestampIdWithMonotonicSuffix();
    var score = ParseUnixMillisecondsFromClipId(clipId);
    var createdAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(score);

    var payload = JsonSerializer.Serialize(new
    {
        clipId,
        createdAtUtc,
        sourceDeviceId,
        sourceMachineName = Environment.MachineName,
        contentType = "text/plain",
        text,
        length = text.Length,
        utf8ByteLength
    });

    await Task.Run(async () =>
    {
        var clipsKey = $"uc:{syncNamespace}:clips";

        await redis.SortedSetAddAsync(
            clipsKey,
            payload,
            score);

        await redis.SortedSetRemoveRangeByRankAsync(
            clipsKey,
            0,
            -101);
    });

    _lastSuccessfullyUploadedExactTextHash = exactTextHash;
}
```

## Manual verification in Azure Redis

After copying text on the VM, verify Redis contains the clip.

### Option A - Azure portal console

If your Redis resource exposes a console in the Azure portal, run:

```text
ZRANGE uc:devesh-dev:clips 0 -1 REV WITHSCORES
ZCARD uc:devesh-dev:clips
```

Expected:

```text
ZRANGE returns JSON members containing copied text.
Scores are timestamp values parsed from each clipId.
ZCARD is at most 100 after trimming.
No clip TTL is expected.
```

### Option B - redis-cli

From a machine that can reach Redis:

```powershell
redis-cli -h <redis-hostname> -p 6380 --tls --askpass ZRANGE uc:devesh-dev:clips 0 -1 REV WITHSCORES
redis-cli -h <redis-hostname> -p 6380 --tls --askpass ZCARD uc:devesh-dev:clips
```

Enter the Redis access key only when prompted. Do not pass it with `-a` or paste it into commands that may be saved in shell history.

## Minimal configuration file

Non-secret values can be stored in:

```text
%LOCALAPPDATA%\UniversalClipboard\config.json
```

Example:

```json
{
  "schemaVersion": 1,
  "syncNamespace": "devesh-dev",
  "redisHost": "your-redis.redis.cache.windows.net",
  "redisPort": 6380,
  "useTls": true,
  "maxTextBytes": 65536,
  "deviceId": "generated-stable-guid",
  "deviceLabel": "VM-Dev-01",
  "connectTimeoutMs": 5000
}
```

The Redis access key should be stored separately:

```text
Windows Credential Manager target:
UniversalClipboard:RedisAccessKey:{syncNamespace}
```

This section is a compact summary only. The authoritative setup and storage rules are in the earlier First-run configuration and Configuration storage sections.

## Phase 1A acceptance criteria

The upload-only phase is complete when:

- The app starts manually on one VM.
- Launching the EXE a second time does not create another tray icon/process instance.
- Copying normal plain text creates one JSON member in `uc:{syncNamespace}:clips`.
- The sorted-set score is the timestamp parsed from the timestamp-based `clipId`.
- Clip IDs include a same-millisecond monotonic suffix.
- The sorted-set member contains the clip JSON.
- The sorted set is trimmed to the latest 100 entries by removing oldest/lowest-score entries first.
- No separate clip keys are created.
- No separate history sorted set is created.
- No Redis dedup key is created.
- No TTL/time-based retention is used for clips.
- Re-copying the same exact text is skipped only by local in-memory last-successful-upload hash comparison.
- Exact-text dedup does not trim, fold case, or normalize whitespace/newlines.
- Images, files, HTML, rich text, and other non-text formats are ignored.
- Sensitive-content detection does not run in Phase 1A.
- Redis upload runs off the WinForms UI thread.
- Clipboard reads use brief retry/backoff for transient clipboard locks.
- Status/errors never expose clipboard content, Redis access keys, or full connection strings.
- The Redis access key is not stored in source code.
- The Redis access key is stored in Credential Manager or DPAPI CurrentUser, not plaintext JSON.
- Connection-string parsing extracts the key into the secret store and persists only non-secret fields.

## Risks to watch during Phase 1A

- Some apps trigger multiple clipboard events for one copy action.
- Clipboard APIs require an interactive user session.
- RDP disconnect/reconnect can affect message loops.
- Redis public endpoint plus access key is not enterprise-grade.
- Copying secrets will upload secrets because Phase 1A has no sensitive-content detection.
- Azure portal may not provide a convenient key browser; `redis-cli` may be needed.
- Shared/multi-user RDP hosts require distinct sync namespaces, and preferably distinct Redis ACL users, per user.
- Deleting local credentials does not revoke server access if the Redis key has leaked; rotate the Azure Redis key.

## Later phases after upload works

Phase 1B can add:

- Reading latest JSON members from `uc:{syncNamespace}:clips`.
- A simple local list window.
- Manual "refresh from Redis" button.
- Then later `Ctrl+Shift+V` quick-paste behavior.

Later hardening can add:

- Auto-start.
- A full settings UI.
- Key rotation UX.
- Pause/resume controls.
- Clear shared history.
- Sensitive-content warning/blocking.
- Optional TTL/time-based retention if it is still needed.
- Broker API and Entra ID auth for enterprise use.
