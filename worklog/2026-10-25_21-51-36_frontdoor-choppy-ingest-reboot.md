# Frontdoor choppy source: packet timing and camera reboot

- Recorded: 2026-10-25 21:51:36 +07:00 (Asia/Bangkok)
- User correction: the returned image is choppy and intermittent.
- Status: source reception returned, but smooth/stable recovery is NOT established.

## Investigation evidence

The previous image-return verification established completed files, not smooth playback. This user update requires investigating cadence instead of treating an alive reader or recording as proof of recovery.

The deployed reader copies H264 video without video transcoding. The external arrival-clock allowlist includes all three cameras, so packet timestamp gaps in completed recordings expose irregularities in the NAS ingest/timestamp path before browser playback. Historical WebRtcClockFps=15 remains present externally but is ignored by current source1.10.7+; no FPS-clock override or browser buffer adjustment was made.

Read-only ffprobe packet analysis at21:43:27-28+07:

| Camera / completed clip | Packets | Max video PTS gap | Gaps over0.5s | Gaps over1s |
| --- | ---: | ---: | ---: | ---: |
| Frontdoor21:39:48 |860|0.924s|12|0|
| Frontdoor21:40:46 |900|1.681s|18|5|
| Frontdoor21:41:49 |737|5.253s|20|9|
| Garage21:41:53 |900|0.117s|0|0|
| Side21:41:54 |900|0.109s|0|0|

All inspected clips wereH2641920x1080. ffprobe emitted no parsing warnings. These are packet timeline measurements, not a frame-display, Wi-FiRSSI, bandwidth-capacity, or root-cause measurement. The interruption is already visible in received media, so this evidence cannot be explained solely by the user's browser. It does not distinguish camera firmware/power/Wi-Fi/AP/network/per-reader scheduling.

## Targeted recovery action

A new bounded helper attempt started21:44:23.460+07. The previous attempt had ended without a reboot. At21:45:04.936 the helper verified the expected FrontdoorUID and actualARP MAC at192.168.1.21, discovered CGIport35170, and successfully read camera status. It then sent exactly one authenticated reboot.cgi request. The camera explicitly acknowledged result=ok at21:45:05.959+07. No timed-out movement/control request was replayed, and Garage/Side were not rebooted.

After reboot, Frontdoor was reachable byARP and NAS started readerPID4440/session20261025T144609-a453397f. A completed post-reboot52.542750s clip remainedH2641920x1080 with805packets. It still had a1.944s maximum PTS gap,10gaps over0.5s and4over1s. The reader then restarted, including sessions14:47:31,14:47:53 and14:48:41UTC. This disproves stable recovery from that reboot.

At21:50:05-06+07, subsequent completed post-reboot clips still showed:

- Frontdoor21:48:02:15.592625s,212packets,maxgap2.099s,9gaps over0.5s,2over1s.
- Frontdoor21:48:43:61.942222s,900packets,maxgap2.125s,26gaps over0.5s,6over1s.
- Garage/Side contemporaneous samples had no gap over0.5s. Their original readerPIDs9756/12552 remained unchanged.

Gateway warnings also recorded Frontdoor input timeouts after reboot. Current gateway and source may report ready/running again while intermittent delivery persists; these flags alone must not be described as smooth playback.

A separate READ-ONLY inspection21:48:23-51 verified FrontdoorUID/MAC and its new CGIport60866 but the status request failed with HttpRequestException; a laterARP attempt also failed. No second reboot was sent. The helper's generic end label says no_reboot_acknowledgement even in inspect mode; inspect=true and rebootAttempted=false explicitly distinguish it from a reboot attempt. No Wi-FiRSSI was obtained and no RSSI value is inferred.

## Access limits and next investigation

NAS WinRM was unavailable through the existing default authentication/trust configuration; DCOM management access was denied. No trust/firewall/authentication settings were changed. The accessible gateway192.168.1.1 returned only aLogin page; this does not identify whichAP serves the camera or grant access to its client statistics.

Asked the user for the AP/router model and managementIP to inspect signal/link events remotely, since physical access is currently unavailable. That information was still pending at the time of writing. Wi-Fi/power/firmware remain possibilities, not established causes. No AP/router restart or network configuration write was attempted.

## Changes, checks and preservation

- No production application source change, deployment, IIS/service restart, codec/resolution/bitrate/retention/buffer change, or commit/push.
- One acknowledged Frontdoor camera reboot; existing reconnect and recording created new sessions. Completed recordings were preserved.
- Never opened or copied liveNAS SQLite overSMB. Helper credentials came only from the closed localOctober1 snapshot and existing DataProtection keys, with no secrets printed or added to logs.
- Private ignored artifacts/frontdoor-recovery-20261025 holds helper source, sanitized attempt.jsonl, ffprobe packetJSON, aggregate analysis and runtime/hash snapshots. No camera footage was copied toGit or displayed.
- Helper Release builds passed with zero warnings/errors. Packet inspection used ffprobe only on completed app recordings. No real browser/harness/Android test was performed; the user's reported stutter is separate observed evidence.
- Deployed DLL/configuration hashes remain unchanged. git diff --check passed with existing line-ending warnings. Existing uncommitted work was retained.
- Both bounded helpers exited; no ongoing monitor or automation was created.

## Related entries

- [Initial outage](2026-10-25_21-37-44_frontdoor-intermittent-offline.md)
- [Image return and bounded recording verification](2026-10-25_21-42-01_frontdoor-returned-verification.md)
- [Received-frame timing policy](2026-09-29_15-57-58_live-follow-received-frame-timing.md)