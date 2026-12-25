# Front door and Side recovery check

Recorded 2026-12-22 14:23:57 +07:00 Bangkok. User requested a second check of both offline cameras following [the previous check](2026-12-22_14-16-23_camera-recheck.md).

14:23:13–14:23:51 on GIMKIM-NAS. Both addresses reachable. All three MediaMTX paths ready with rising input and output and established WebRTC peers. FFprobe found H.264 and PCM A-law in finalized Front door (14:22:00, 64.373 s) and Side (14:22:21, 62.431 s) MKVs. Garage also produced a new MKV. Directory enumeration initially showed stale CSV sizes. Reading manifests showed completed segments, followed by MKV finalization at 14:23:45–47. Longer-term indexing latency unknown.

Only this worklog and worklog/README.md changed. No code change, deployment, restart or browser/device playback test. This confirms the observed interval only.
