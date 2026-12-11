# GimDVR native Android2.0.0 compact mobile UI

- Recorded: 2026-11-10 18:27:01 +07:00 (Asia/Bangkok)
- First timestamped investigation evidence:2026-11-10 17:33:37+07 (not an invented user-message timestamp).
- User request: rebuild mobile app as Androidnative and compactmobile UI. Preserve latestdefaultmute and sound-button-next-toControl preference.

## Implementation

Replaced the WebView activity/JavaScript bridge with native AndroidWidgets/Views and nativeSurfaceViewRenderer/WebRTC. Retained package net.gimgim.gimdvr and signingidentity; newversion2.0.0/code6. Native48dpheader/52dpbottomnavigation,16:9cards and44dpactions; Control→soundtoggle adjacent; mutedinitially. Fullscreen reparents the sameplayer/peer andcontrols openonlyontap. Per-userviewpreferences, native account/login/admincamera/users/detection/audit forms and foreground-generation guards.

Direct HTTPS API client authenticates only to fixedGimDVR origin, with Origin/X-DVR headers, boundedresponses, redirectsdisabled, strictURLguards and all-method401handling. Stores only sessionticket inAES-GCMAndroidKeystore, neveraccountpasswords. Authgeneration rejects staleSetCookie/GetMe/401/logout responses afterlogout/newlogin. Nativeuserstorage is separatefrom oldWebViewcookies; a firstnative-login may be needed. Serveraccount data remains unchanged.

Native live uses sharedNAS WHEP offers/ownedleases, H264decoder andOpus/PCMU compatibility, per-trackmute, boundedretry/framewatchdog andnativeJPEGsnapshot. No directclient-to-cameraRTSP/credentials. Pinnedopen-sourceWebRTC150.7871.04 AARSHA2561872DDA4E3BF7D6EA6F7C6E11861332081C57081A1E62FC82FAB72415C69C84C, narrowJavafacade/C#binding, licenseassetsincluded. SDKmaynotbeusedthroughWebView; noWebViewUI isconstructed.

NativePTZhold sends180msrenewals andstops onrelease/PointerUp/cancel/focusloss/background; server650msstop remains. Capability-gatedIR/mic/speaker/Motion/Humanframe/tracking readback; missingreadback displaysunknown. Microphonepermission onlyonexplicitTalk, latepermissionguarded, nativeAudioRecord ratefallback8/16/48/44.1k→PCM16mono8k, orderedboundedHTTPSbatches withno replay. Per-runqueueownership preventsoldcancel/dataaffectingnewtalk. Audiofocus/routing stopsmic/listen oninterruption andrespectsconnectedexternaloutputs; restorespreviousroute/mode.

Native recordings camera/date/time/positive-OR Motion/Humanfilters, paginatedsearch, virtualizedrows, authenticatedVideoView playback/next/previous/autonext/rangeoffsets,MP4save and all-filteredMKVexportprogress/cancel. Owner-specificexportIDpersisted; background/pickercanceldoesnotdeletepreparedjob. SAFsnapshots/downloads, foregrounddataSyncservice progress/cancel/MIME+originbounds/partialcleanup, old-accountdownloads canceledonlogout/401. Nativepermissions are scoped; no broadstorage/camerapermission.

## Files

NativeMainActivity, NativeUiTheme/Policy/Settings/Controls, DvrApi(+Androidctor), NativeModels, SessionVault, NativeLiveSession, NativeAudioRoute, NativeTalk/PCM, NativeRecordingsLogic/View/Player, Downloads/NativeDownloadService; newGimDvr.WebRtc.Android binding andNativePlayerJava/C#; Prepare-NativeWebRtc.ps1/dependencychecks anddocs/native-webrtc-player.md. Removed obsoleteWebViewMicrophonepartial. Originalserver/audio/export changes preserved.

## Validation so far

- IntegratedAndroidRelease build passed0warnings/errors beforefinalsmallguard/routingfixes; finalsignedbuild isbeingchecked separately below.
- NativeCoreChecks104PASS: realportableAPIheaders/cookies/sessiongeneration/login/logout/401/403/MIME/responsebounds/cancel/URI/audioPUT, actualresamplerbyteidentity/fragmentation/8/16/44.1/48/192k1secframes/frequency/RMS/DC.
- NativeRecordingChecks33PASS: OR/unknown/overlap/range/pagination/order/snapshot/export/pathguards.
- NativeUiChecks22PASS: foreground/stalecallback/permissiongeneration/role/knownstate/PTZtokenstop/idempotence.
- Nativeplayerdependencychecks12PASS. Isolatedarm64APK packaging passedD8/no duplicateclasses andincludescodec+licenses; noAndroidruntimeexecution.
- Upstreamarm64/x64ELFloads16KiB aligned; legacyarmv7uses4KiB. FinalAPKallnative64-bitentries/zipalign/signature/manifest willbecheckedbelow.
- Oneconcurrentappbuild attempt failedwithmissinglinkedDLLoutputs becausemultipleagentsbuiltthesameobj simultaneously. Serializedbuildownershipresolvedit; no source/data deletion orruntime inference.

## Deployment and testing boundary

PendingfinalAPK/sign/hashvalidation anddistribution; appendactualevidencebelow. No serverbinary/SQLite/keys/camera-settings/recording change is required. Source/unit/build/package checks do NOTestablish realdevice layout, permission/audio/video/seek/backgrounddownload behavior. Noemulator/device/browser/production API flow was launched undercode-onlypolicy. No commit/push requested.

## Final package and distribution evidence — 2026-11-10 18:32–18:34 +07:00

The final signed artifact was produced at 18:27:37 +07:00 after the external-audio-output route guard and nullable-device-list correction. `deployment/Build-Android.ps1` published the three-ABI Release APK and signed it with the existing private release identity. Final package inspection and `apksigner verify --verbose --print-certs` passed, including v2/v3 signatures. The APK is `artifacts/android/GimDVR-2.0.0.apk`, 29,560,170 bytes, SHA256 `E29601443C5B6B651667680D2606D13E0073CB6D971513C3CF6621F44C68A417`. Certificate SHA256 remains `992eba9d4164190f04f805a60e30770c16e29987628ae667a08cde9f230a341b`, package `net.gimgim.gimdvr`, versionName `2.0.0`, versionCode `6`, min API26 / target36.

`artifacts/check-native-apk.py` verified ZIP alignment with `zipalign -c -P 16 4`, all three WebRTC ABI libraries, both license assets and every PT_LOAD segment in all 22 packaged arm64/x86_64 native libraries for 16KiB alignment. Results are in `artifacts/native-apk-verification.json`. The helper initially expected aapt's old `sdkVersion` label; actual aapt36 emits `minSdkVersion`. Correcting that helper assertion required no app change or rebuild. Manifest inspection confirms no CAMERA, broad external-storage or location permissions; backup and cleartext are disabled; the foreground download service is not exported and has dataSync type.

Final portable checks were rerun against the actual shared source after the APK source was frozen: 104 core, 33 recording, 22 UI policy and 12 native dependency checks passed with zero failures. Evidence: `artifacts/native-release-{core,recordings,ui,player}.log`. These are fixture/code/package checks, not device execution.

Distribution completed from 18:32:17.238 to 18:32:17.880 +07:00. Added only `wwwroot/downloads/GimDVR-2.0.0.apk` and replaced `wwwroot/index.html` on `\\gimkim-nas\C\Users\tatsa\web\dvrcam`. Before copying, the entire local index was checked to equal the current NAS index with only `1.0.4` changed to `2.0.0`. Old APKs remain present. The previous index was backed up and hash-verified at `\\gimkim-nas\C\Users\tatsa\web-setup\GimDvr\backup-android-native-20261110-183217\wwwroot\index.html`. Source/destination APK SHA256 matched the value above. Final index SHA256 is `4CF74C1E60599C5C56FD6E75C52AE87F0BCF0CF863C04AA929B4C46B462D5410`; backup index SHA256 is `35BA1BAD648D7393912988E324E1070A2E9565A86C7676646ECCD4683C63C337`. Deployment receipt: `artifacts/native-android-deployment.json`.

Protected NAS files matched their predeployment hashes afterward: `GimDvr.dll` = `D3AEDB39EDF1AB24D2F2014DBFA17A80F7933FBE184A0E11B74E8FF5741D2118`; `appsettings.Production.json` = `FF332E178B36E77FDCE2BEA1E789EC1A1E3FBB10A70F58161BE6241BAE55E0EB`; `web.config` = `AD7432A3992C89D54043B8B49B49AE6EA70C38DB82EBAEB1678FAB4696981B83`. No server restart, app_offline, SQLite access, configuration/key/recording writes or camera changes occurred. README now describes the native client and its initial login requirement instead of the old WebView behavior. No commit or push was performed.

Download: https://gimgim.ddns.net/gimdvr/downloads/GimDVR-2.0.0.apk . Distribution was verified by NAS file hashes; HTTPS download, installation/update, mobile layout, native decoding, actual speaker/microphone, notifications, background downloads and runtime permissions remain untested on a physical phone or emulator under the repository's code-only testing policy.

Timestamp clarification: final package/distribution documentation and `git diff --check` completed at 18:33:10 +07:00. The preceding subsection's `18:32–18:34` heading was an imprecise range; the recorded deployment times and artifact timestamps above are the exact evidence.

Final independent read-only UI review found no material release blocker in compact native layout, initial mute/Control→sound adjacency, fullscreen peer reuse, role/session invalidation, tracked form cleanup, pending microphone/PTZ lifecycle stops and stale navigation guards. The review made no edits and ran no Android build, browser or device flow. A subsequent final `git diff --check` and NAS APK/index file-presence check passed.
