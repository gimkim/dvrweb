## ดัชนีรวมย้อนหลัง 6 แชท (2026-11-12)

ดู [worklog ระดับ sysdiag](../../worklog/README.md) และ [บันทึกรอบจัดเอกสาร](../../worklog/2026-11-12_04-30-04_six-chat-worklog-backfill.md) สำหรับประวัติทั้งหกแชทแยก turn รวม Windows และ N100 งาน GimDVR ครั้งต่อไปยังเก็บโฟลเดอร์นี้ได้ บันทึกเดิมด้านล่างคงไว้ รอบนี้ไม่มี deploy

# Worklog index

บันทึก GimDVR แยกหนึ่งไฟล์ต่อ session/request เวลา Asia/Bangkok (+07:00) อ่าน [agent notes](../AGENT_NOTES.md) และ [กติกา](../AGENTS.md) ใช้ [_template.md](_template.md) สำหรับไฟล์ใหม่

## งานล่าสุด

- [2026-09-28_21-50-50_admin-stream-buffer-settings.md](2026-09-28_21-50-50_admin-stream-buffer-settings.md) —150ms fragments/300ms buffers, persisted admin settings across web/Android

- [2026-09-28_21-41-00_motion-service-activation-check.md](2026-09-28_21-41-00_motion-service-activation-check.md) — IIS activation and actual NAS-to-CUDA completed jobs confirmed

- [2026-09-28_20-38-06_remote-motion-service.md](2026-09-28_20-38-06_remote-motion-service.md) — CUDA/CPU MotionService, NAS remote polling/fallback; IIS UAC activation pending

- [2026-09-28_20-34-45_detection-log-recheck.md](2026-09-28_20-34-45_detection-log-recheck.md) — worker continuing, recent aggregate3.61x, six exhausted historical errors

- [2026-09-28_20-25-29_detection-results-refresh.md](2026-09-28_20-25-29_detection-results-refresh.md) — worker still progressing; refresh web/Android detection results without interrupting playback

- [2026-09-28_20-19-59_detection-log-review.md](2026-09-28_20-19-59_detection-log-review.md) — passive NAS log review: GPU confirmed, approximately 3.01x throughput with limited margin

- [2026-09-28_20-10-23_nas-detection-diagnostics.md](2026-09-28_20-10-23_nas-detection-diagnostics.md) — persistent NAS timing/throughput/queue JSONL diagnostics

- [2026-09-28_20-07-24_detection-throughput-boundary.md](2026-09-28_20-07-24_detection-throughput-boundary.md) — three-camera throughput threshold and pending NAS initialization

- [2026-09-28_19-50-36_nas-detection-compact-recordings.md](2026-09-28_19-50-36_nas-detection-compact-recordings.md) — NAS motion/person worker, SQLite results, compact web/app badges

- [2026-09-28_19-47-25_nas-detection-feasibility.md](2026-09-28_19-47-25_nas-detection-feasibility.md) — low-load NAS motion/person detection design and limits

- [2026-09-28_19-20-49_eye4-reverse-engineering.md](2026-09-28_19-20-49_eye4-reverse-engineering.md) — Eye4 static protocol research, local/cloud/SD alarm sources

- [2026-09-28_19-10-18_mobile-recordings-detection-review.md](2026-09-28_19-10-18_mobile-recordings-detection-review.md) — mobile recordings navigation/layout; vendor event capability review

- [2026-09-28_19-08-32_fullscreen-direct-back.md](2026-09-28_19-08-32_fullscreen-direct-back.md) — one-tap fullscreen back to overview on web/app

- [2026-09-28_19-01-36_pan-header-mobile-landscape.md](2026-09-28_19-01-36_pan-header-mobile-landscape.md) — shared pan header/up row; mobile single-view fullscreen landscape

- [2026-09-28_18-59-10_compact-mobile-controls.md](2026-09-28_18-59-10_compact-mobile-controls.md) — compact borderless floating controls on mobile/web/app

- [2026-09-28_18-57-21_minimal-live-status-web-android.md](2026-09-28_18-57-21_minimal-live-status-web-android.md) — live/buffering only on web and Android

- [2026-09-28_18-56-18_mobile-power-icon-svg.md](2026-09-28_18-56-18_mobile-power-icon-svg.md) — SVG viewing switch icon independent of mobile fonts

- [2026-09-28_18-54-37_web-apk-download-link.md](2026-09-28_18-54-37_web-apk-download-link.md) — APK download links on login and signed-in header

- [2026-09-28_18-51-04_android-shared-web-stream.md](2026-09-28_18-51-04_android-shared-web-stream.md) — Android1.0.1 shared web streaming player, signed APK update

- [2026-09-28_18-48-54_preserve-live-layout-sessions.md](2026-09-28_18-48-54_preserve-live-layout-sessions.md) — preserve players and background streams across live layouts

- [2026-09-28_18-42-33_unified-copy-controls-100ms.md](2026-09-28_18-42-33_unified-copy-controls-100ms.md) — shared copy stream for all viewing modes, overview controls,100ms fragments /200ms buffers

- [2026-09-28_18-41-08_overview-buffer-200ms.md](2026-09-28_18-41-08_overview-buffer-200ms.md) — overview startup/rebuffer/live target set to200ms; static deployment

- [2026-09-28_18-39-26_buffer-latency-explanation.md](2026-09-28_18-39-26_buffer-latency-explanation.md) — current buffer settings and latency limits; explanation only, no deployment

- [2026-09-28_18-37-37_copy-stream-empty-avcc-fix.md](2026-09-28_18-37-37_copy-stream-empty-avcc-fix.md) — repair empty H.264 initialization from in-band SPS/PPS, version1.6.1

- [2026-09-28_18-28-23_continuous-copy-fmp4.md](2026-09-28_18-28-23_continuous-copy-fmp4.md) — continuous copy-only fMP4 overview 1.6.0; local functional tests and NAS file deployment

- [2026-09-28_18-12-29_keyframe-start-latency-design.md](2026-09-28_18-12-29_keyframe-start-latency-design.md) — keyframe startup versus steady latency; explanation only

- [2026-09-28_18-11-23_reduce-overview-player-delay.md](2026-09-28_18-11-23_reduce-overview-player-delay.md) — reduce copy-only overview target delay; code tests only

- [2026-09-28_18-05-36_code-tests-only-policy.md](2026-09-28_18-05-36_code-tests-only-policy.md) — user policy: code smoke/functional tests only

- [2026-09-28_18-04-54_overview-copy-and-focus-qsv.md](2026-09-28_18-04-54_overview-copy-and-focus-qsv.md) — overview video copy and single-camera low-latency QSV 1.5.0

- [2026-09-28_17-23-45_android-and-per-camera-viewing.md](2026-09-28_17-23-45_android-and-per-camera-viewing.md) — Android APK 1.0.0 and per-camera viewing, web 1.4.0

- [2026-09-28_17-04-19_public-github-dvrweb.md](2026-09-28_17-04-19_public-github-dvrweb.md) — public GitHub repository
- [2026-09-28_17-02-13_automatic-asset-url-versioning.md](2026-09-28_17-02-13_automatic-asset-url-versioning.md) — automatic asset URL versioning 1.3.4
- [2026-09-28_16-58-45_live-video-minimal-controls.md](2026-09-28_16-58-45_live-video-minimal-controls.md) — live UI controls; static deployment
- [2026-09-28_16-56-27_agent-notes-worklog-backfill.md](2026-09-28_16-56-27_agent-notes-worklog-backfill.md) — documentation; ไม่มี deploy

## บันทึกย้อนหลัง 2026-09-28

คัดแยกจาก [archive เดิม](../worklogs/2026-09-28.md) เมื่อ 2026-09-28T16:56:27+07:00 ครบ14หัวข้อ ไม่แก้ archive รายการเรียงตามต้นฉบับซึ่งเวลาอาจไม่เรียงและบางงานไม่ระบุเวลา ไม่ใช่การตรวจยืนยันใหม่

- [2026-09-28 — Initial implementation](2026-09-28_time-unknown_initial-implementation.md)
- [Final verification and deployment — 2026-09-28](2026-09-28_time-unknown_initial-verification-deployment.md)
- [2026-09-28 15:58 +07 — version 1.1 controls, PTZ, shared media worker](2026-09-28_15-58_controls-ptz-shared-worker-1.1.md)
- [2026-09-28 15:55:58 +07 — remove password length policy](2026-09-28_15-55-58_password-policy-1.1.1.md)
- [2026-09-28 15:59:30 +07 — snapshot fix 1.1.2](2026-09-28_15-59-30_snapshot-1.1.2.md)
- [2026-09-28 16:01:39 +07 — live video stream copy 1.1.3](2026-09-28_16-01-39_video-copy-1.1.3.md)
- [2026-09-28 16:11:39 +07 — on-demand shared low-latency video 1.2.0](2026-09-28_16-11-39_low-latency-1.2.0.md)
- [2026-09-28 16:18:32 +07 — damaged recorded MP4 repair 1.2.1](2026-09-28_16-18-32_recording-repair-1.2.1.md)
- [2026-09-28 16:22:03 +07 — Intel Quick Sync live encoding 1.2.2](2026-09-28_16-22-03_quick-sync-1.2.2.md)
- [2026-09-28 16:26:19 +07 — camera/time-range playback 1.2.3](2026-09-28_16-26-19_playback-range-1.2.3.md)
- [2026-09-28 16:33:25 +07:00 — Quick Sync browser initialization fix 1.2.4](2026-09-28_16-33-25_aac-browser-fix-1.2.4.md)
- [2026-09-28 16:39:38 +07:00 — QSV pacing investigation and CPU mitigation 1.2.5](2026-09-28_16-39-38_pacing-cpu-mitigation-1.2.5.md)
- [2026-09-28 16:44:15 +07:00 — buffering instead of aggressive latency chasing 1.2.6](2026-09-28_16-44-15_player-buffer-1.2.6.md)
- [2026-09-28 16:51:40 +07:00 — restore HLS with on-demand speed-focused Quick Sync 1.3.2](2026-09-28_16-51-40_hls-on-demand-qsv-1.3.2.md)

## วิธีเพิ่มงานครั้งต่อไป

สร้าง YYYY-MM-DD_HH-mm-ss_topic.md ใหม่ทุกงาน ไม่รวมเป็นไฟล์รายวัน เพิ่มลิงก์ในงานล่าสุด บันทึกคำขอ/การแก้ไข หลักฐาน deployment และสิ่งที่ยังไม่ยืนยัน การแก้ข้อมูลเก่าเป็น entry ใหม่อ้างไฟล์เดิม

- [2026-09-28_19-14-56-camera-stream-options.md](2026-09-28_19-14-56-camera-stream-options.md) — camera main/substream options and current copy-stream clarification

- [2026-09-28_21-57-51_recording-filters-download.md](2026-09-28_21-57-51_recording-filters-download.md) — Motion/Human result filters and recording downloads

- [2026-09-28_21-59-28_live-only-status.md](2026-09-28_21-59-28_live-only-status.md) — show only live status

- [2026-09-28_22-03-05_progressive-recording-search.md](2026-09-28_22-03-05_progressive-recording-search.md) — progressive camera then time selection

- [2026-09-28_22-26-11_live-rebuffer-reserve-fix.md](2026-09-28_22-26-11_live-rebuffer-reserve-fix.md) — enforce actual rebuffer reserves and preserve continuous playback

- [2026-09-28_22-26-56_live-transport-options.md](2026-09-28_22-26-56_live-transport-options.md) — advisory WebRTC alternative to fMP4

- [2026-09-28_22-42-05_webrtc-live-transport.md](2026-09-28_22-42-05_webrtc-live-transport.md) — WebRTC-first shared live streams with fMP4 fallback

- [2026-09-28_23-20-00_webrtc-firewall-clock-playback.md](2026-09-28_23-20-00_webrtc-firewall-clock-playback.md) � firewall confirmation, camera timestamp correction and actual WebRTC playback tests

- [2026-09-28_23-28-40_fmp4-fallback-clock.md](2026-09-28_23-28-40_fmp4-fallback-clock.md) — regularize fallback fMP4 frame timestamps

- [2026-09-28_23-29-19_webrtc-port443-options.md](2026-09-28_23-29-19_webrtc-port443-options.md) — WebRTC443/path proxy feasibility

- [2026-09-29_00-32-13_recording-storage-estimate.md](2026-09-29_00-32-13_recording-storage-estimate.md) — current per-camera recording storage estimate

- [2026-09-29_01-03-05_live-snapshot-button.md](2026-09-29_01-03-05_live-snapshot-button.md) — save displayed live frame in both layouts

- [2026-09-29_01-04-44_snapshot-next-to-controls.md](2026-09-29_01-04-44_snapshot-next-to-controls.md) — snapshot beside controls

- [2026-09-29_01-55-45_live-startup-graphic.md](2026-09-29_01-55-45_live-startup-graphic.md) — initial live loading graphic

- [2026-09-29_02-19-01_detection-concurrency-readrate.md](2026-09-29_02-19-01_detection-concurrency-readrate.md) — bounded concurrent detection and uncapped input

- [2026-09-29_02-22-20_admin-detection-settings.md](2026-09-29_02-22-20_admin-detection-settings.md) — admin detection speed and worker settings

- [2026-09-29_11-15-41_local-only-detection.md](2026-09-29_11-15-41_local-only-detection.md) — remove DVR remote detection/polling

- [2026-09-29_15-30-01_camera-control-port-discovery.md](2026-09-29_15-30-01_camera-control-port-discovery.md) — VStarcam dynamic HTTP port discovery restores control endpoint routing

- [2026-09-29_15-53-44_camera-input-resolution-diagnostics.md](2026-09-29_15-53-44_camera-input-resolution-diagnostics.md) — measured1080p input, recording gaps and stale15fps live clock

- [2026-09-29_15-57-58_live-follow-received-frame-timing.md](2026-09-29_15-57-58_live-follow-received-frame-timing.md) — live WebRTC/fMP4 follow received timing instead of fixed15fps

- [2026-09-29_21-08-36_android-image-recording-downloads.md](2026-09-29_21-08-36_android-image-recording-downloads.md) — Android native snapshot and authenticated clip saves

- [2026-09-30_01-02-30_camera-native-detection-controls.md](2026-09-30_01-02-30_camera-native-detection-controls.md) — camera motion, human frame and tracking controls with readback

- [2026-09-30_15-54-24_git-worklog-verification.md](2026-09-30_15-54-24_git-worklog-verification.md) — verify Git synchronization and worklog continuity

- [2026-09-30_15-56-29_daily-recording-storage.md](2026-09-30_15-56-29_daily-recording-storage.md) — per-camera daily storage from latest24hours

- [2026-09-30_15-59-27_camera-h265-capability-check.md](2026-09-30_15-59-27_camera-h265-capability-check.md) — all three advertise H.264/H.265 switching; current stream H.264

- [2026-09-30_16-07-33_h265-live-trial-and-rollback.md](2026-09-30_16-07-33_h265-live-trial-and-rollback.md) — actual HEVC recording/detection pass, playback pipeline fails; restored H264

- [2026-09-30_16-22-59_hevc-webrtc-only.md](2026-09-30_16-22-59_hevc-webrtc-only.md) — all cameras HEVC; WebRTC only and no fMP4 fallback

- [2026-09-30_16-31-14_garage-restart-diagnostics.md](2026-09-30_16-31-14_garage-restart-diagnostics.md) — reboot Garage, reconnect its reader and report camera addresses

- [2026-09-30_16-49-49_garage-source-timeouts-webrtc-recovery.md](2026-09-30_16-49-49_garage-source-timeouts-webrtc-recovery.md) — Garage source timeouts and automatic HEVC reconnection

- [2026-09-30_16-49-49_garage-sd-disable-attempt.md](2026-09-30_16-49-49_garage-sd-disable-attempt.md) — SD recording disable attempt blocked by camera control timeouts

- [2026-09-30_16-56-38_garage-h264-recovery.md](2026-09-30_16-56-38_garage-h264-recovery.md) — Garage H264 recovery and mixed-codec WebRTC support

- [2026-09-30_17-08-16_disable-garage-reader.md](2026-09-30_17-08-16_disable-garage-reader.md) — Garage disabled; source reader stopped and verified

- [2026-09-30_17-13-19_resume-garage-hevc.md](2026-09-30_17-13-19_resume-garage-hevc.md) — user-authorized Garage re-enable; HEVC source verified

- [2026-09-30_17-20-28_repair-recording-search-catalog.md](2026-09-30_17-20-28_repair-recording-search-catalog.md) — rebuild corrupt catalog; recording search functional checks pass

- [2026-09-30_17-43-50_hevc-recording-storage.md](2026-09-30_17-43-50_hevc-recording-storage.md) — HEVC actual file sizes and short-sample daily estimates

- [2026-10-01_14-50-23_all-cameras-h264-1080p.md](2026-10-01_14-50-23_all-cameras-h264-1080p.md) — all cameras H2641080p, UID-verified new IPs, app restarted

- [2026-10-01_15-02-30_hevc-mac-address-recovery.md](2026-10-01_15-02-30_hevc-mac-address-recovery.md) — restoreHEVC, MAC identity discovery, reservedIP recovery verified

- [2026-10-01_15-08-17_recording-gap-and-ip-timeline.md](2026-10-01_15-08-17_recording-gap-and-ip-timeline.md) — actual recording gaps; DHCP change time not proven

- [2026-10-01_15-10-26_unattended-recording-risk-review.md](2026-10-01_15-10-26_unattended-recording-risk-review.md) — unattended recording failure review and proposed watchdog/alerts

- [2026-10-01_20-00-29_all-cameras-h264.md](2026-10-01_20-00-29_all-cameras-h264.md) — latest H2641080p choice; all3 source and completed recordings verified; shared player deployed

- [2026-10-03_12-27-38_manual-fullscreen-controls.md](2026-10-03_12-27-38_manual-fullscreen-controls.md) — fullscreen/single view keeps controls hidden until explicitly opened; shared web/Android static deployment

- [2026-10-19_23-20-41_recording-search-detection-filters.md](2026-10-19_23-20-41_recording-search-detection-filters.md) - Motion/Human beside date/time, selectable before results; shared web/Android assets deployed

- [2026-10-25_02-15-08_recording-search-mkv-export.md](2026-10-25_02-15-08_recording-search-mkv-export.md) - 1.12.0 all-search MKV export, progress/cancel/owner auth, Android1.0.3; fixture checks and NAS file hashes passed

- [2026-10-25_21-37-44_frontdoor-intermittent-offline.md](2026-10-25_21-37-44_frontdoor-intermittent-offline.md) - Frontdoor intermittent LAN outage; source evidence, bounded reboot attempt could not reach camera; no deployment or recovery

- [2026-10-25_21-42-01_frontdoor-returned-verification.md](2026-10-25_21-42-01_frontdoor-returned-verification.md) - Frontdoor returned; same reader and H2641080p completed recordings verified; local-vs-NAS network evidence distinguished

- [2026-10-25_21-51-36_frontdoor-choppy-ingest-reboot.md](2026-10-25_21-51-36_frontdoor-choppy-ingest-reboot.md) - Frontdoor ingest gaps up to5.25s; one acknowledged camera reboot, stutter and reconnects persist; AP diagnostics pending

- [2026-11-10_17-01-27_eye4-browser-talk-listening.md](2026-11-10_17-01-27_eye4-browser-talk-listening.md) -1.13.0 browser talk via privateEye4 bridge, WebRTC listening and Android1.0.4; fixtures and deployment evidence

- [2026-11-10_18-27-01_android-native-compact.md](2026-11-10_18-27-01_android-native-compact.md) - Android2.0.0 nativecompactUI/WebRTC/recordings/audio; signedAPK and scopeddistribution evidence

- [2026-11-14_07-16-10_native-persistent-session.md](2026-11-14_07-16-10_native-persistent-session.md) — Android2.0.1/server1.13.1 remembered sessions until revoke/signout; policy/migration/persistence checks and deployment evidence

- [2026-12-09_14-49-40_ffmpeg-process-cpu.md](2026-12-09_14-49-40_ffmpeg-process-cpu.md) — NAS FFmpeg readers, detection jobs and CPU measurement boundary

- [2026-12-09_14-56-15_camera-audio-mkv-copy.md](2026-12-09_14-56-15_camera-audio-mkv-copy.md) — camera G.711, live/recording audio conversion and byte-identical MKV fixture

- [2026-12-09_15-11-56_camera-audio-stream-copy.md](2026-12-09_15-11-56_camera-audio-stream-copy.md) — original audio for WebRTC and MKV plus local G.711 playback

- [2026-12-09_15-20-55_mp4-g711-compatibility.md](2026-12-09_15-20-55_mp4-g711-compatibility.md) — MP4 versus MKV for original camera audio

- [2026-12-09_15-22-15_camera-mkv-production.md](2026-12-09_15-22-15_camera-mkv-production.md) — verified H.264/G.711 stream copy in production MKV and reduced recorder overhead

- [2026-12-11_16-21-46_verify-mkv-worklog.md](2026-12-11_16-21-46_verify-mkv-worklog.md) — verified MKV release documentation

- [2026-12-11_16-23-11_publish-source-and-worklogs.md](2026-12-11_16-23-11_publish-source-and-worklogs.md) — Git publication of the current source and worklogs


- [Dependency security review](2026-12-11_16-23-30_dependency-security-review.md) — advisory triage and runtime/dependency follow-ups.

- [2026-12-11_16-37-34_checkout-local-deployment.md](2026-12-11_16-37-34_checkout-local-deployment.md) — checkout and verification of the current GimDVR deployment paths.

- [2026-12-11_18-14-22_live-missing-after-library-update.md](2026-12-11_18-14-22_live-missing-after-library-update.md) — missing RTSP publishers after a MediaMTX restart, with isolated reproduction.

- [2026-12-11_18-20-30_restore-live-streams.md](2026-12-11_18-20-30_restore-live-streams.md) — restarted the IIS app and verified three live WebRTC sessions sending data.

- [2026-12-21_17-49-54_publish-live-stream-worklogs.md](2026-12-21_17-49-54_publish-live-stream-worklogs.md) — verified the latest Git revision and recorded the live-stream worklog publication.

- [2026-12-21_17-57-22_motion-service-routing.md](2026-12-21_17-57-22_motion-service-routing.md) — Optional Motion Service, admin limits and NAS fallback.

- [2026-12-21_18-03-14_motion-iis-publish.md](2026-12-21_18-03-14_motion-iis-publish.md) — Git publication and local MotionService IIS installation.

- [2026-12-21_18-06-40_deploy-motion-routing.md](2026-12-21_18-06-40_deploy-motion-routing.md) — NAS deployment of configurable Motion/Human analysis.

- [2026-12-21_18-09-24_motion-routing-status.md](2026-12-21_18-09-24_motion-routing-status.md) — passive MotionService routing check.

- [2026-12-21_18-16-15_motion-status-pause.md](2026-12-21_18-16-15_motion-status-pause.md) — live MotionService status, connection errors and offline policy.

- [2026-12-21_18-20-53_motion-tls.md](2026-12-21_18-20-53_motion-tls.md) — MotionService TLS diagnosis and certificate verification.

- [2026-12-21_18-24-14_motion-tls-recovery.md](2026-12-21_18-24-14_motion-tls-recovery.md) — confirmed certificate pin and CUDA processing on MotionService.

- [2026-12-21_18-32-29_retry-old-motion-clips.md](2026-12-21_18-32-29_retry-old-motion-clips.md) — retry old NAS detection failures on MotionService and index queue selection.

- [2026-12-21_18-43-03_motion-v2-sampling.md](2026-12-21_18-43-03_motion-v2-sampling.md) — MotionService concurrency and historical clip sampling.

- [2026-12-21_18-48-00_motion-v2-local-iis.md](2026-12-21_18-48-00_motion-v2-local-iis.md) — Local MotionService revision 2 deployment and checks.

- [2026-12-21_18-55-08_motion-idle-vram.md](2026-12-21_18-55-08_motion-idle-vram.md) — Measured idle GPU memory for the local detector pool.

- [2026-12-21_18-58-38_shared-motion-model.md](2026-12-21_18-58-38_shared-motion-model.md) — Shared GPU inference for concurrent MotionService jobs.

- [2026-12-21_19-15-27_verify-git-publish.md](2026-12-21_19-15-27_verify-git-publish.md) — Verified shared model commits on GitHub.
- [2026-12-22_14-13-14_camera-connectivity.md](2026-12-22_14-13-14_camera-connectivity.md) — three unavailable camera streams and NAS network evidence.
- [2026-12-22_14-16-23_camera-recheck.md](2026-12-22_14-16-23_camera-recheck.md) — Garage stream and recordings recovered, two cameras still unavailable.
- [2026-12-22_14-23-57_front-side-recovery.md](2026-12-22_14-23-57_front-side-recovery.md) — Front door and Side live streams and finalized recordings confirmed.
- [2026-12-23_00-10-44_active-manifest-index.md](2026-12-23_00-10-44_active-manifest-index.md) — active FFmpeg manifest indexing and recovery of missing recordings.
- [2026-12-25_09-58-14_mediamtx-cpu.md](2026-12-25_09-58-14_mediamtx-cpu.md) — MediaMTX CPU while no viewers are connected.
- [2026-12-25_10-06-07_isolate-mediamtx-config.md](2026-12-25_10-06-07_isolate-mediamtx-config.md) — isolate MediaMTX config from camera status updates.
- [2026-12-25_10-19-24_publish-recorder-gateway.md](2026-12-25_10-19-24_publish-recorder-gateway.md) — publish recording and gateway fixes alongside upstream MotionService changes.
