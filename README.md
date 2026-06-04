# Universal VM Clipboard - Redis-first phased plan

## 1. Goal

Build a lightweight Windows clipboard history app that works across multiple VMs where built-in Windows clipboard sync is unavailable in remote sessions.

The first implementation milestone is deliberately smaller than the full shared-clipboard experience:

```text
Phase 1A = upload-only Redis prototype
```

Phase 1A supports only:

- Plain text clipboard items (`text/plain` / Unicode text).
- A dedicated .NET WinForms app running in the logged-in Windows user session.
- Clipboard-change detection and upload to Azure Redis.
- Manual inspection of Redis to prove upload worked.

Phase 1A explicitly ignores images, files, HTML, rich text, and every other non-text clipboard format.

Phase 1A does not include cross-VM paste, download/sync polling, a history popup, a global hotkey, auto-start, a full setup wizard, sensitive-content detection, or a logging sink. Those are later-phase items.

## 2. Resolved Phase 1A decisions

The authoritative Phase 1A design is:

- Store clips in exactly one Redis sorted set: `uc:{syncNamespace}:clips`.
- Sorted-set score is the timestamp parsed from the timestamp-based `clipId`.
- Sorted-set member is the full clip JSON.
- Trim by count only: keep the latest 100 entries and remove the oldest/lowest-score entries first.
- Do not create separate clip keys, a separate history sorted set, or Redis dedup keys.
- Do not use TTL or time-based clip retention in Phase 1A.
- Deduplicate only in local process memory against the last successfully uploaded exact-text hash.
- Do not scan Redis for duplicates.
- Exact-text dedup means no trimming, case folding, whitespace normalization, or newline normalization.
- Clip IDs are timestamp-based and include a same-millisecond monotonic suffix.
- Redis upload work must run off the WinForms UI thread.
- Clipboard reads must use a brief retry/backoff because other processes can temporarily lock the clipboard.
- Status and error messages must never expose clipboard content, Redis secrets, or full connection strings.
- Only one app instance should run per user session; launching the EXE again exits without creating a second tray icon.

## 3. Phase 1A architecture

```text
Windows VM
----------
WinForms tray/status app
Clipboard watcher
Plain-text reader with short retry
Background Redis uploader  ---- TLS ---->  Azure Redis
                                           uc:{syncNamespace}:clips
                                           sorted-set member = clip JSON
```

The app is a normal Windows desktop app, not a Windows service. It runs in the logged-in user session because clipboard access requires an interactive desktop.

Later phases can add polling, a quick-paste popup, hotkeys, and paste injection.

## 4. Azure resources for Phase 1A

Minimum:

```text
Azure Cache for Redis or Azure Managed Redis
TLS enabled
One Redis database
One access key used by the prototype client
```

Recommended prototype settings:

```text
Region: same region as most VMs
Tier: smallest dev/test tier
TLS: required
Public endpoint: acceptable for a personal/dev prototype if the key is protected
Private endpoint: later unless needed immediately
Persistence: not required for clipboard history
High availability: not required for prototype
Retention: handled by sorted-set count trim, not TTL
```

If the project moves beyond personal/dev usage, revisit Private Endpoint, VNet integration, no public access, a broker API, Entra ID authentication, per-user isolation, audit logging, and central revocation.

## 5. App type for Phase 1A

Recommended:

```text
.NET 8
WinForms
StackExchange.Redis
System.Windows.Forms.Clipboard
User32 AddClipboardFormatListener
```

The Phase 1A app should:

- Start manually.
- Show a tray icon or simple status window.
- Listen for clipboard updates only after configuration, a Redis secret, and upload consent exist.
- Read only Unicode/plain text clipboard content.
- Ignore non-text clipboard formats.
- Upload valid text clips to Redis from a background task, not from the WinForms UI thread.
- Allow tray pause/resume of uploads.
- Show non-sensitive connection/upload status.

## 6. Redis data model for Phase 1A

Redis keys are namespaced so multiple users or environments do not collide.

```text
syncNamespace = devesh-dev
```

Use exactly one Redis key for clips:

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
  "text": "copied text here",
  "length": 16,
  "utf8ByteLength": 16
}
```

On upload:

```text
ZADD uc:{syncNamespace}:clips <timestampFromClipIdMs> <clipJson>
ZREMRANGEBYRANK uc:{syncNamespace}:clips 0 -101
```

`ZREMRANGEBYRANK 0 -101` keeps the highest-score/latest 100 members and removes older/lower-score members first.

Do not use these in Phase 1A:

```text
uc:{syncNamespace}:clip:{clipId}
uc:{syncNamespace}:history
uc:{syncNamespace}:dedup:{sha256}
TTL / EXPIRE for clip retention
```

Separate clip keys, separate history indexes, Redis-side deduplication, and time-based retention can be reconsidered in later phases only if needed.

## 7. Clip IDs and deduplication

A Phase 1A `clipId` is timestamp-based and sortable. It must include a same-millisecond monotonic suffix so multiple clipboard events in one millisecond produce unique IDs while preserving order.

Example format:

```text
{unixTimeMilliseconds}-{sameMillisecondSequence:D3}
1762111800123-000
1762111800123-001
1762111800124-000
```

Deduplication is local-only:

```text
lastSuccessfullyUploadedExactTextHash
```

Rules:

- Hash the exact clipboard text as read.
- Do not trim leading/trailing whitespace before hashing.
- Do not lowercase or uppercase text before hashing.
- Do not normalize spaces, tabs, carriage returns, or newlines before hashing.
- Compare only with the last successfully uploaded hash held in memory.
- Update the stored hash only after the Redis upload and trim complete successfully.
- Clear the in-memory value when the app exits.

This avoids repeated uploads from duplicate clipboard events without creating Redis dedup keys or scanning Redis content.

## 8. Upload flow for Phase 1A

Upload should be event-based, not constant scanning.

```text
User copies text
Windows fires clipboard update event
App waits 150-300 ms debounce
App reads Unicode/plain text with short retry/backoff on the WinForms STA/UI thread
App ignores empty text and non-text formats
App validates max text size by UTF-8 byte count
App hashes the exact text for local-only last-upload dedup
App creates a timestamp-based clipId with same-ms monotonic suffix
App builds clip JSON
App uploads JSON to uc:{syncNamespace}:clips on a background thread/task
App trims the sorted set to the latest 100 entries
App updates lastSuccessfullyUploadedExactTextHash after successful Redis upload
App reports non-sensitive status only
```

Pseudo-code:

```csharp
async Task OnClipboardChangedAsync()
{
    await Task.Delay(250);

    var text = TryReadClipboardUnicodeTextWithBriefRetryOnUiThread();
    if (text is null)
        return;

    if (text.Length == 0)
        return;

    var utf8ByteLength = Encoding.UTF8.GetByteCount(text);
    if (utf8ByteLength > MaxTextBytes)
        return;

    var exactTextHash = Sha256Hex(text);
    if (exactTextHash == _lastSuccessfullyUploadedExactTextHash)
        return;

    var clipId = _clipIdFactory.CreateTimestampIdWithMonotonicSuffix();
    var score = ParseUnixMillisecondsFromClipId(clipId);

    var payload = JsonSerializer.Serialize(new
    {
        clipId,
        createdAtUtc = DateTimeOffset.FromUnixTimeMilliseconds(score),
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
        await redis.SortedSetAddAsync(clipsKey, payload, score);
        await redis.SortedSetRemoveRangeByRankAsync(clipsKey, 0, -101);
    });

    _lastSuccessfullyUploadedExactTextHash = exactTextHash;
}
```

No Redis-side dedup key, clip key, history key, or clip TTL is used.

## 9. Phase 1A configuration and secrets

Use a minimal single configuration dialog, not a full setup wizard.

The dialog should collect only what is needed to connect and upload:

```text
Redis host name or full Redis connection string
Redis TLS port, default 6380
Redis access key
Sync namespace
Optional device label
```

Do not ask for retention TTL in Phase 1A because retention is fixed count-based trim to 100 sorted-set members.

Important setup rules:

```text
Parse pasted Redis connection strings with StackExchange.Redis ConfigurationOptions.Parse.
Extract the access key into the secret store.
Never persist the full pasted connection string.
Force ssl=true and allowAdmin=false.
Use abortConnect=false for resilience.
Reject or warn on non-TLS port 6379.
Do not disable TLS certificate validation.
Validate sync namespace with [a-z0-9-], lowercase it, and keep it 1-64 characters.
Stay paused/not configured until non-secret config, the Redis access key, and upload-enabled consent exist.
```

Before saving, test the connection with `PING` and a short setup-test write/read/delete. The setup-test key is only for connection validation; it is not clip retention.

Non-secret config:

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

Store the Redis access key separately:

```text
Windows Credential Manager target:
UniversalClipboard:RedisAccessKey:{syncNamespace}
```

Alternative secret storage is a DPAPI CurrentUser-protected local secret file with current-user ACLs.

Do not hardcode, commit, log, display after save, or store the Redis key in plaintext JSON. Do not use DPAPI LocalMachine scope or a Credential Manager persistence mode that roams secrets to other machines.

## 10. Status, diagnostics, and safety

Phase 1A has no logging sink. Use tray/status-window state and non-disruptive error messages only.

Status and errors may include:

- Connected / disconnected.
- Last upload succeeded or failed.
- Redis unreachable.
- Redis authentication failed.
- Clipboard temporarily unavailable.
- Text skipped because it exceeded max size.

Status and errors must not include:

- Clipboard text.
- Redis access keys.
- Full Redis connection strings.
- Any secret-bearing command line.

Phase 1A does not perform sensitive-content detection. That means copied secrets will be uploaded if the user copies them while upload is enabled. Blocking/warning for private keys, tokens, passwords, client secrets, and cloud connection strings is postponed to a later safety phase.

## 11. Manual verification in Azure Redis

After copying text on the VM, verify Redis contains the clip.

Azure portal console or `redis-cli`:

```text
ZRANGE uc:devesh-dev:clips 0 -1 REV WITHSCORES
ZCARD uc:devesh-dev:clips
```

Expected:

- `ZRANGE` returns JSON sorted-set members containing copied text.
- Scores are timestamps parsed from the `clipId` values.
- `ZCARD` is at most 100 after trimming.
- There are no `uc:{syncNamespace}:clip:*`, `uc:{syncNamespace}:history`, or `uc:{syncNamespace}:dedup:*` keys created by Phase 1A.
- No clip TTL is expected because Phase 1A uses count-based retention only.

When using `redis-cli`, enter the Redis access key only when prompted. Do not pass it with `-a` or paste it into commands that may be saved in shell history.

## 12. Cost feasibility

Redis cost is mostly fixed monthly cost. For a few VMs and text-only clips, CPU and memory usage should be very low.

Phase 1A stores at most 100 clip JSON members per sync namespace. With a 64 KB max text size, worst-case raw text is about:

```text
100 * 64 KB = 6.4 MB per sync namespace
```

Real usage is likely much lower because most copied text is small.

## 13. Reliability rules

Phase 1A must handle:

- Redis temporarily unavailable.
- Duplicate clipboard events.
- Same text copied repeatedly.
- Very large text.
- Clipboard temporarily locked by another process.
- Clipboard access called from the wrong thread.
- App restart.
- RDP disconnect/reconnect.

Recommended behavior:

- Never block normal Ctrl+C/Ctrl+V if upload fails.
- Keep upload failures non-disruptive and visible in status.
- Retry clipboard reads briefly, then skip that event if the clipboard remains locked.
- Keep Redis I/O off the WinForms UI thread.

## 14. Phased roadmap

### Phase 1A - Upload-only Redis prototype

Deliverables:

- Manual-start WinForms tray/status app.
- Plain-text-only clipboard watcher.
- Short clipboard read retry for transient locks.
- One Redis sorted set: `uc:{syncNamespace}:clips`.
- Clip JSON stored as sorted-set member.
- Score from timestamp-based clip ID.
- Same-millisecond monotonic clip ID suffix.
- FIFO count trim to latest 100.
- Local-only exact-text dedup against the last successful upload.
- Minimal single configuration dialog.
- Full Redis connection string parsing that extracts the key into secure storage and saves only the sanitized endpoint.
- Redis key stored in Credential Manager or DPAPI CurrentUser.
- Safe tray pause/resume for uploads.
- Single-instance guard to avoid duplicate tray icons.
- Non-sensitive status/errors only; no logging sink.

Non-goals:

- Images, files, HTML, rich text, or any other non-text format.
- Download/sync polling.
- Quick paste popup.
- `Ctrl+Shift+V` hotkey.
- Auto-start.
- Separate clip keys or history sorted set.
- Redis-side dedup key or Redis dedup scan.
- TTL/time-based clip retention.
- Sensitive-content detection.
- Broker API, Entra ID auth, or enterprise per-user isolation.

### Phase 1B - Read/sync and simple history

Potential later deliverables:

- Poll Redis for latest sorted-set JSON members.
- Show a simple local list window.
- Manual refresh from Redis.
- Avoid automatically replacing the current clipboard when remote clips arrive.
- Then add `Ctrl+Shift+V` quick-paste behavior after manual read/sync works.

### Phase 2 - Hardened personal/dev version

Potential deliverables:

- Installer/MSIX.
- Auto-start on user login.
- Settings UI beyond the minimal config dialog.
- Key rotation UX.
- Clear shared history.
- Local cache for UI performance.
- Optional configurable limits.
- Better offline handling.
- Sensitive-content warnings or blocking.
- Content-free diagnostic logging/telemetry if needed.

### Phase 3 - Secure/enterprise version

Potential deliverables:

- Broker API in Azure.
- Entra ID user authentication.
- Per-user isolation enforced server-side.
- Redis key hidden from clients.
- Private networking.
- Audit logs.
- Role-based access.
- Central revocation.
- Optional app-layer encryption.
- DLP integration or stronger sensitive-content controls.

## 15. Phase 1A acceptance criteria

Phase 1A is complete when:

- The app starts manually on one Windows VM.
- Launching the EXE a second time does not create another tray icon/process instance.
- Copying normal plain text adds one JSON member to `uc:{syncNamespace}:clips`.
- Sorted-set score equals the timestamp from the timestamp-based `clipId`.
- The sorted set is trimmed to at most 100 members, removing oldest/lowest-score entries first.
- No separate clip keys, history sorted set, or Redis dedup keys are created.
- No clip TTL/time-based retention is used.
- Re-copying the same exact text immediately does not upload a duplicate while the last successful upload hash is in memory.
- Text comparison for dedup does not trim, change case, or normalize whitespace/newlines.
- Images, files, HTML, rich text, and other non-text formats are ignored.
- Redis upload runs off the WinForms UI thread.
- Clipboard reads retry briefly for transient locks and do not crash the app.
- Status/errors never expose clipboard content or Redis secrets.
- The Redis access key is not stored in source code or plaintext config.

## 16. Remaining decisions for later phases

Phase 1A decisions above are resolved. Later phases still need decisions on:

- Redis SKU for longer-term use.
- Public TLS endpoint vs Private Endpoint.
- WPF vs WinForms for a polished history popup.
- Hotkey default and customization.
- Whether to add TTL/time-based retention in addition to count trim.
- Sensitive text behavior: block, warn, upload anyway, or integrate DLP.
- Whether enterprise use requires a broker API before broader rollout.
