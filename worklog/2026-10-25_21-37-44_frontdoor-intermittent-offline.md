# Frontdoor intermittently disappears from LAN

- Recorded: 2026-10-25 21:37:44 +07:00 (Asia/Bangkok)
- Type: investigation / bounded remote recovery attempt
- Production version: 1.12.0 before and after; no application source change or deployment.

## User request and updates

Investigate and fix missing frontdoor camera image. User cannot physically access the camera now and observed the image return briefly before disappearing again.

## Verified findings

- Frontdoor is configured at 192.168.1.21. NAS runtime repeatedly created a new front-door reader, unlike Garage PID9756 and Side PID12552, which remained unchanged through the investigation.
- At 21:29 the gateway was ready with two active sessions and reported a front-door MPEG-TS UDP input timeout. These are backend observations, not browser playback verification.
- Direct LAN tests: Garage192.168.1.20 and Side192.168.1.22 accepted TCP10554; Frontdoor192.168.1.21 timed out on TCP10554 and its last discovered CGI port36407. Ping produced timeouts / local destination-host-unreachable, with no ARP entry for .21. TCP554 was initially checked before confirming the installation uses10554; no diagnosis relies on554.
- VStarcam UDP8600 broadcast discovery returned Garage and Side with their expected UIDs, but no Frontdoor. The subsequent recovery helper used both .21 unicast and .255 broadcast, requiring the exact frontdoor UID plus expected WindowsARP MAC before any control operation.
- Today's recent frontdoor manifests contain clips of64.778956s beginning21:23:05,55.810678s beginning21:26:56, and9.902622s beginning21:31:20. The last observation matches the user's report that an image appeared briefly.
- ffprobe of the original21:31:20 completed recording reports H2641920x1080,duration9.902623s,size730713bytes. The NAS detection log records successful completion at21:31:59.206+07 with no decoding error. This verifies receipt and processing of that brief source interval, not continuous live playback.
- At21:36:40 NAS runtime again reported frontdoorRunning=false with the retry error. The supervisor continues trying automatically; Running=true during FFmpeg startup alone does not establish that media arrived.

## Recovery attempt and result

A private, local .NET helper waited from21:33:24.575 to21:36:25.222+07 (45 discovery rounds). It was prepared to read camera status and send exactly one authenticated reboot after verifying both UID and MAC. It received zero frontdoor discovery candidates and ended with rebootAttempted=false. No reboot request was sent, and recovery was NOT achieved. No process remains monitoring after this bounded attempt.

The unavailable camera/LAN path is confirmed. Wi-Fi quality, camera firmware hang, power adapter failure, or another physical/link cause cannot be distinguished from this evidence. Do not attribute the outage to the earlier MKV deployment or declare a codec failure. Physical power cycling and checking frontdoor Wi-Fi/power are required next when the user can access the device; no router/AP configuration changes were attempted.

## Files and validation

- New worklog and appended index entry only in tracked project documentation.
- Private ignored artifacts/frontdoor-recovery-20261025/: helper source/project, attempt.jsonl, runtime snapshots, final-status.json, and brief-recording-probe.json. No footage was copied into Git or displayed.
- Helper Release build succeeded: zero warnings/errors. This is diagnostic-helper build evidence, not a production fix.
- git diff --check passed, with existing line-ending warnings.
- No browser, browser harness, Android device, or production user-flow testing.

## Data and deployment

No deployment, IIS/service restart, camera codec/settings write, or camera reboot occurred. Existing recording/configuration state was preserved. Live NAS SQLite was never opened or copied over SMB. For preparing camera authentication only, the helper read the closed local October1 offline snapshot and the existing Data Protection keys; credentials were never printed or stored in new logs. Discovery never reached the point of authenticating to the offline camera.

Deployed DLL SHA256 stayed98CFC38487555D7010939A9C4D0F0F9A1D179EF2244B998724C93B75FB484CA2; production config stayedFF332E178B36E77FDCE2BEA1E789EC1A1E3FBB10A70F58161BE6241BAE55E0EB. Pre-existing uncommitted work was retained. No commit/push.

## Follow-up

When accessible, disconnect frontdoor power for15seconds, reconnect, and recheck LAN identity, source reception, and completed recordings over a meaningful interval. If the dropouts recur, inspect its Wi-Fi signal/link and power supply. The current session did not restore stable video.

## Related documentation

- [Current operating principles](../AGENT_NOTES.md)
- [MAC-based network recovery](2026-10-01_15-02-30_hevc-mac-address-recovery.md)
- [Latest camera codec choice](2026-10-01_20-00-29_all-cameras-h264.md)