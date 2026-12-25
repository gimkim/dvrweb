# All three live streams unavailable

Recorded 2026-12-22 14:13:14 +07:00 in Bangkok. User requested live restoration for all three cameras. Read the [previous gateway investigation](2026-12-11_18-14-22_live-missing-after-library-update.md) and [last deployment](2026-12-21_18-43-03_motion-v2-sampling.md).

On GIMKIM-NAS the latest nonempty recording manifests led to finalized MKVs at 07:40:54 for Garage, 07:41:02 for Side and 13:17:36 for Front door on 22 December. Intel I226-V reported link down at 13:17:01 and repeatedly through the restart. Host started 14:05:43, link up at 14:05:51. MediaMTX started 14:08:21. At 14:11–14:13 the gateway was ready with zero inputs, while the recorder resumed its heartbeat and retried readers. Windows could not resolve any of the three camera addresses at layer 2. TCP checks to the saved camera addresses failed and VStarcam discovery on the camera LAN received no reply. The gateway router was reachable. MotionService status also showed timeout and paused detection.

No code or production configuration changes, deployment, service restart, browser or device playback test. Only this log and worklog/README.md changed. Requested a check of shared camera network and power. Recovery requires the cameras to reappear on the NAS network. Verify incoming counters and recording output after connectivity returns.
