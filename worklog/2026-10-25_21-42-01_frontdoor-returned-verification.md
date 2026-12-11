# Frontdoor image returned: backend verification

- Recorded: 2026-10-25 21:42:01 +07:00 (Asia/Bangkok)
- User update: image has returned.
- Production1.12.0 unchanged. Investigation / verification only.

## Findings and scope

The user reports visible image recovery. This is user-observed playback evidence; the agent did not open a browser or Android device.

At21:40:49 NAS runtime had Frontdoor readerPID7360,session20261025T143733-31c25d9f,Recording=true, and gatewayready=true with3active sessions. The same reader/session remained at the final check. The startup time alone does not prove continuous media receipt, so the completed manifest and active playlist were inspected separately.

That session completed three files beginning21:37:47,21:39:10,and21:39:48. ffprobe reports all threeH2641920x1080, with container durations80.963500,42.041000,and57.445188seconds (approximately180.45seconds total). The manifest timeline extends to180.292733seconds. The active HLS playlist also advanced between reads. This establishes renewed camera media receipt and completed recording for this bounded interval; it does not establish indefinite smoothness or resolve the original link fault.

Runtime still contains the generic stream-error field; it is not proof that the current image is absent, and the observations do not establish that all packet errors have ceased. The last stored gateway warning is from21:37:22, before this recovered session. Network diagnostics still list192.168.1.21 and the same MAC; no recorded IP recovery occurred.

A fresh local TCP10554 test still timed out with no localARP entry even while theNAS was receiving media. Therefore local-PC reachability cannot be treated as equivalent to NAS-camera reachability. The previous session's measurements support intermittent camera/network-path loss and input timeouts, but do not establish that the camera was unreachable from everyLAN host, nor distinguish Wi-Fi/power/firmware/AP causes.

## Changes and evidence

New append-only worklog and index entry only. Private ignored artifacts/frontdoor-returned-20261025 holds runtime snapshots, a completed-recording CSV and playlist text. No private footage was copied, displayed or committed. No camera control request, reboot, codec/settings change, NAS/service restart, deployment, productionSQLite access, or commit/push occurred. Recovery happened through the existing automatic reconnect flow; it is not attributed to a new code fix.

The bounded recovery helper from the earlier session had already stopped before this user update and sent no reboot. No ongoing monitor was created. All pre-existing uncommitted changes were preserved. git diff --check passed with existing line-ending warnings.

If interruptions recur, the camera's Wi-Fi/power and the different LAN paths remain the next diagnostics. No immediate reboot is needed merely to investigate a currently returned image.

- [Earlier outage investigation](2026-10-25_21-37-44_frontdoor-intermittent-offline.md)
- [Operating principles](../AGENT_NOTES.md)