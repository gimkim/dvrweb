# Eye4/VStarcam browser talk and listening1.13.0

- Recorded: 2026-11-10 17:01:27 +07:00 (Asia/Bangkok)
- User request: investigate Eye4/VStarcam audio protocol, implement browser microphone talk and camera listening on/off, then Deploy.
- Existing uncommitted export/filter/Android/diagnostic work is preserved. No commit/push requested.

## Implementation and protocol

Listening maps optional camera audio from the same sharedRTSP input to monoOpus48kHz/24kbps/20ms for the pinnedMediaMTX1.21.1 gateway. Video remains copied. Recordings retain their previous copied video/AAC audio. Viewer-side listening toggles start muted and keep the same stream/session. PCMU remains offered for the gateway's silent-camera compatibility track; dummyPCMU is not advertised as real camera audio.

Talking is a same-origin authenticated WebSocket restricted to operators/admins. Browser PCM16LE mono8kHz/160samples per20ms is forwarded only after explicit user permission and native channel readiness. Per-camera exclusivity,320byte messages, realtime burst limits,5s idle timeout,120s maximum, continuous user/stamp/camera revalidation, shutdown and startup/disconnect cleanup bound each session. Credentials travel only over a current-user private named pipe, never browser responses/command-line arguments/logs.

An isolated self-containedx86 sidecar loads9 hash-pinned files from the owner's installedEye4/925 outside the served website. It performs native UID authorization/status2, authenticated factory capability query0x40/0x41, ADPCM version selection0x42, andStartTalk acceptance before readiness. Every1024PCM bytes become256ADPCM bytes with8extra predictor/index allocation; version0 resets eachblock, versions1–3 retain state. Malformed/unsupported factory responses fail closed. EOF stops talk and closes native resources, with a parent WindowsJob/kill fallback.

The nativeUID path can contact VStarcam/Eye4 rendezvous/relay servers. It is server-side, but NOT established as LAN-only. No cloud account credentials are added. Native API success does not establish physical speaker audibility.

Android1.0.4/versionCode5 adds RECORD_AUDIO and a permission bridge restricted to the exact HTTPSGimDVR origin, current allowed document and audio-capture resource. Background/navigation/late-permission races fail closed. Browser/Android microphone lifecycle is fixture/static-checked; no physical permission dialog was exercised.

## Files

New CameraTalkService.cs,VstarcamTalkTransport.cs and src/GimDvr.TalkBridge; DI/routes/health1.13.0 inProgram.cs andDetectionLog version. MediaService optionalOpus relay. Shared app.js/live-controls.js/webrtc-stream.js/talk-worklet.js/app.css/index.html. AndroidMicrophone.cs,MainActivity,manifest,csproj1.0.4. NewTalkChecks/audio-client/MediaMTX tests and enhancedexistingstream/WebRTC checks. deployment/Install-TalkRuntime.ps1,docs/listening-audio.md,docs/vstarcam-talk.md,README/agentnotes/index.

## Validation completed before deployment

- Main78 checks and Stream36 checks passed, including real8kHzG711→Opus, non-silent decode and identical copiedH264 frames.
- PinnedMediaMTX synthetic audio/video and video-only compatibility:4PASS.
- Talk backend fixtures:65PASS with real loopbackKestrel and signedcookies, fake camera transport. Covers roles/origin/binary/fragmentedPCM/bounds/rate/exclusivity/idle/timeout/stamp/camera revocation whilePCMcontinues, startup error delivery, abort+graceful pre-ready cancellation and exactly-once lateOpen cleanup.
- Sidecar32 protocol/IPC/capability parser checks and4 actualx86 native encoderABI/reference checks passed. The codec probe does NOT callSDKInit/Create/Connect/StartTalk or transmit sound.
- Audio client18,WebRTC17,live-session7,live-layout3,mobile-fullscreen5,live-mode4,live-snapshot5,recording-ui11,recording-export10,stream-settings3 passed. JSsyntax checks passed.
- Release webpublish passed. Published DLL isolatedInitializeOnly passed: recording was not started.
- Android1.0.4 build/sign passed with original certificateSHA256992eba9d4164190f04f805a60e30770c16e29987628ae667a08cde9f230a341b;v2/v3 verified. zipalign16KiB check passed. APK SHA256AF3CDF9688703D5DC38981C836F0BE4ABEE7AB3DC21C937F879A9433A7FB19B7.
- NAS FFmpeg haslibopus. Native dependency read-only audit finds requiredVC80x86 WinSxS runtime/publisher policy and other system imports present. NAS native execution is not yet verified by this audit.

## Deployment

Pending at this initial record; actual deployment evidence will be appended below. Preserve productionconfig/web.config, externalSQLite/keys/users/recordings/detection settings. Never open liveNAS SQLite overSMB. Vendor binaries remain private external runtime and ignored artifacts, neverGit.

## Limits

No real browser UI, microphone capture, camera talk transmission, physical loudspeaker listening or Android device test was performed under the established code-only testing policy. Source/build/fixture/signing/hash checks must not be presented as those outcomes.

## Related documentation

- [Listening transport](../docs/listening-audio.md)
- [Talk protocol/runtime](../docs/vstarcam-talk.md)
- [Previous export release](2026-10-25_02-15-08_recording-search-mkv-export.md)
## IIS compatibility correction (before web activation)

The NAS does not have C:\Windows\System32\inetsrv\iiswsock.dll. Reading protected applicationHost.config was denied; no privileged configuration read/write or OS feature installation was attempted. To satisfy deployment without that feature, the default browser talk path is being changed to authenticated same-origin HTTPS create/orderedPCM-upload/delete sessions. The optional WebSocket API and its65 fixture checks remain. HTTPS sessions share the same per-camera gate, role/stamp/camera revalidation, native transport, PCM/rate bounds, idle and absolute lifetime. This supersedes the initial WebSocket-only description above. Added compatibility fixtures will be recorded with deployment results.

Native runtime installation completed:200 files copied/hash-verified to the private web-tools/vstarcam-talk directory, outside wwwroot. The original9Eye4 DLLs match the compiled pins. Inherited IIS_IUSRS ReadAndExecute was verified. Native dependency audit found the required x86VC80CRT WinSxS version/publisher redirect and all other system imports. No real native camera initialization or transmission was performed.
## Final source, user clarification and verification

The user clarified: default camera listening OFF, with its toggle besideControl. The rendered video has muted by default; the listening button now directly followsControl in overview and single/fullscreen actions. Viewer-only access still permits listening. A rendered fixture verifies defaultmute, adjacency and role behavior; this is not real visual/browser QA.

The defaultHTTP path is complete and shares native transport, auth, exclusivity and cleanup with the optionalWS path. It uses owner/stamp-scoped opaque sessions, exactOrigin/X-DVR-Request, ordered sequence0+,320–3200byte PCM batches, one upload in flight and no voice replay on errors. Client queue+inflight is capped6400bytes; normal100ms batches expand to200ms when delayed responses produce backlog. Native1024PCM blocks are paced monotonically at64ms with initial64ms reserve; delayed sends reset scheduling instead of bursting catchup.

Found and fixed a CSP bootstrap issue before activation: the previous dynamicassetUrl bootstrap was inline although script-src permits self only. It is now served by a same-origin no-storeasset-versions.js endpoint and loaded as an external script before deferredapp.js. Dynamictalk-worklet URLs remain content-hashed. No unsafe-inline policy was added.

Final additional checks:

- Main80PASS, including CSP-safe ordered bootstrap and dynamic worklet content invalidation (artifacts/checks-20261110-171452).
- FullTalkChecks136PASS after the final5s cleanup budget, including65existingWS plus71HTTP checks (artifacts/talk-checks-20261110-172304). Startup abort/graceful stop, exactly-once lateOpen cleanup, roles/ownership/sequence/bounds/rate/backpressure/revocation and hoststop are covered without real cameras.
- Native sidecar35protocol/pacing/parser checks plus4actualx86encoder checks. Deterministic pacing covers64/128/192ms and250ms-native-stall64/314/378ms, with cancellation. NoSDKInit/Connect/StartTalk during these probes.
- Frontend27audio-client,5live-mode and17WebRTC checks passed after the latest UI/defaultmute/adaptiveHTTP changes. Other earlier frontend/stream/gateway checks remain applicable; no further media-argument change occurred.
- Existing MKV export backend regression29PASS (artifacts/export-checks-20261110-171905), originalsynthetic media hashes preserved.
- LatestRelease publish and isolatedInitializeOnly smoke passed. Android1.0.4 was rebuilt AFTER paused/navigation permission hardening, v2/v3 signed with the original certificate,16KiBzipalign passed, finalAPK hash as listed below.

## Completed deployment evidence

Private native runtime:200files including self-containedwin-x86 runtime and9pinnedownerEye4 DLLs installed/hash-verified atNASweb-tools/vstarcam-talk. FinalbridgeDLL SHA256574837DDABB2C293F72B2A575623655511B2B08EB90671431F0008B7D0D0EA2F matches latest published pacing build. Prior private runtime was backed up on reinstall. This folder is outside the served website and inheritsIIS_IUSRS ReadAndExecute.

Web backup: \\gimkim-nas\C\Users\tatsa\web-setup\GimDvr\backup-camera-audio-20261110-170209

- app_offline created 11/10/2026 17:24:18.
- Copy/hashes completed 11/10/2026 17:24:31.
- Maintenance removed 11/10/2026 17:24:31.
- Offline duration 13.762seconds. This is measured maintenance duration, NOT a measured recording-gap duration.
-11web/backend/APK files changed. Every planned file hash matched after copy and in the final verification. No rollback was necessary.
- MainDLL SHA256D3AEDB39EDF1AB24D2F2014DBFA17A80F7933FBE184A0E11B74E8FF5741D2118.
- APK1.0.4 SHA256AF3CDF9688703D5DC38981C836F0BE4ABEE7AB3DC21C937F879A9433A7FB19B7.
- Productionappsettings hashFF332E178B36E77FDCE2BEA1E789EC1A1E3FBB10A70F58161BE6241BAE55E0EB andweb.config hashAD7432A3992C89D54043B8B49B49AE6EA70C38DB82EBAEB1678FAB4696981B83 preserved. Development settings/evidence/credentials/vendor binaries were not deployed into wwwroot.
- ExternalSQLite/keys/camera settings/users/recording roots/retention/detection tuning preserved; never opened or copied liveNAS SQLite overSMB. Existing completed footage was not modified.
- Passive startup evidence: detection logs identify1.13.0process13308; gatewayprocess13152 is ready with3sessions. NewCSV manifests exist/advance forGarage/front-door/Side sessions20261110T102457/58. SharedJSON/heartbeat may lag during startupmanifest reindexing, so those stale flags were not used as sole health proof. Frontdoor still has irregular short source intervals; no source-network recovery is claimed by this audio change.
- NASclock observed ahead of clientclock; deployment timestamps above come from the client+07 clock, passive NASlog timestamps are separate. No system/camera clock write occurred.
- No productionUI/browser/microphone/native camera connection or speaker-listening test was initiated by the agent. File installation, passive startup and simulated/native-encoder checks do not prove actual audible speech/listening or Android permission behavior.
- No OS/IIS feature installation, router/firewall change, camera configuration write, worker-service activation, commit or push. Existing uncommitted work retained.

Evidence manifests are private/ignored: artifacts/audio-deployment-plan.json, audio-deployment-result.json and audio-final-verification.json; runtimeinstalled-files.json stays outside the website. Users should reload to receive the versionedweb assets; Android microphone use requires the newAPK1.0.4. There is no remaining source/deployment implementation step in this request; physicalaudibility/browser/device verification remains unperformed under the stated testing policy.