# FFmpeg process roles and NAS CPU

Recorded 2026-12-09 at 14:49:40 +07:00. User asked what the multiple FFmpeg processes do and whether they use much CPU.

- Deployed GimDvr.dll SHA256 matched the 1.13.1 deployment receipt. Read the existing NAS runtime state and detection logs over SMB. At 14:49:36 +07:00 the recorder reported Frontdoor PID 7852, Garage PID 1144 and Side PID 4016 with recording enabled and encoder set to none. These are process state reports, not playback checks.
- MediaService starts one shared FFmpeg reader per active camera. It reads RTSP, copies video packets to recording and relay outputs and encodes optional audio as AAC for recording and Opus for WebRTC. The recording segment target is 60 seconds. One additional viewer does not start another RTSP reader or video encoder. MediaMTX is a separate executable.
- At 14:49:29 +07:00 the detection summary reported three configured lanes, two active clip jobs and readRate 0 (uncapped). Each active clip decode uses an FFmpeg child process while reading the file. The 12 recent successful clips used D3D11VA decoding and GPU detection. The process count therefore commonly exceeds the three persistent readers. Detection speed and clip wall times are not CPU usage.
- Code also starts temporary FFmpeg jobs for JPEG snapshots and MKV exports. MKV concatenation uses stream copy. The legacy focus HLS encoder needs a focus lease and the sampled camera states showed no such encoder.
- Remote CIM returned access denied. Remote typeperf reported no valid counters and Get-Counter returned c0000bb8. Remote tasklist and .NET process enumeration also failed. No NAS CPU percentage or full process census was obtained. Video copy should cost substantially less CPU than video encoding, while audio conversion, muxing and detection still do work.
- Code/source and read-only NAS state inspection only. No build, deploy, live web UI, camera requests, DB access or service/config changes. Added this worklog and an index entry.
