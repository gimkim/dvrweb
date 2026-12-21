# Restore production live streams

Recorded 2026-12-11 18:20:30 +07:00 in Asia/Bangkok. The user asked to restore live video following [the library-update investigation](2026-12-11_18-14-22_live-missing-after-library-update.md). The pre-restart Control API had zero registered camera paths.

Restarted only the GimDVR IIS application in C:\Users\tatsa\web\dvrcam using a newly created app_offline.htm at 18:17:12 +07:00. Waited for the previous gateway PID 13860 to exit and removed the owned marker at 18:17:25. New IIS worker PID 8948 launched MediaMTX PID 17148 and new FFmpeg readers for all cameras. No code, binaries, dependencies, configuration, camera settings, or external files were edited. No deployment or Git push occurred.

IIS HTTPS health through the NAS LAN binding returned HTTP 200 and version 1.14.0. MediaMTX reported all three camera paths ready with H.264 and G.711 and increasing input byte counters. A loopback WHEP signaling probe returned HTTP 201 for each path with H.264 and PCMA in the answers, and all probe sessions were deleted. Subsequently, three real production WebRTC read sessions were present concurrently, one per path, each with an established peer connection and increasing outbound bytes over two samples around 18:20 +07:00. No browser UI or visual decode was opened during the verification.

After the restart, staging MOV files and manifests advanced for each camera. The recorder heartbeat still showed its pre-restart value around 18:20 +07:00, and finalized MKV output under the fresh sessions had not yet been confirmed. Earlier worklogs document that the startup scan can delay the heartbeat; the current finalization status is recorded from files below, without inferring it from that explanation. This action restores streams for the current gateway process; automatic publisher recovery code is unchanged.

garage finalized MKV observed at 18:19:41 +07:00.

No finalized MKV was visible in the newest front-door session at 18:20:32 +07:00.

side finalized MKV observed at 18:20:29 +07:00.

Final check at 18:20:41 +07:00 confirmed a fresh recorder heartbeat and finalized MKVs from all three post-restart camera sessions at 18:20:39–40. Three WebRTC app sessions were still active.
