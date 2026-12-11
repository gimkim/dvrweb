# Native Android camera renderer

The Android client uses an Android `SurfaceViewRenderer` backed by native libwebrtc. It does not load the website or use a WebView for video. The small C# `NativeCameraView` wraps a narrow Java facade; signaling, cookies, server session ownership and viewing leases remain with the native API client.

## Dependency and build

The pinned dependency is `io.github.webrtc-sdk:android:150.7871.04` from [Maven Central metadata](https://repo.maven.apache.org/maven2/io/github/webrtc-sdk/android/maven-metadata.xml), SHA256 `1872DDA4E3BF7D6EA6F7C6E11861332081C57081A1E62FC82FAB72415C69C84C`. The [publisher's repository](https://github.com/webrtc-sdk/android) documents the Maven distribution. `deployment/Prepare-NativeWebRtc.ps1` restores and hash-checks the AAR plus pinned upstream notices, then compiles the Java facade with the installed Android36/JDK17 toolchain. Binary dependencies/build output stay ignored under `artifacts/native-android-deps`.

`GimDvr.WebRtc.Android` packages the upstream AAR and full implementation jar without generating their C# bindings. It binds only `RtcView` and `RtcListener` via a two-class API jar with `Pack=false`; the actual implementation is packaged once. This follows the [AndroidLibrary Bind/Pack behavior](https://learn.microsoft.com/dotnet/android/building-apps/build-items). The app needs this project reference and must exclude `NativePlayer/Java/**/*.java` from its own automatic `AndroidJavaSource` item to avoid compiling/binding the facade twice.

The dependency adds no CAMERA or RECORD_AUDIO permission. The receiver creates no local camera, microphone source or sender track. The app supplies INTERNET/ACCESS_NETWORK_STATE and uses its separate explicit microphone action for talking.

The arm64-v8a and x86_64 native libraries have every ELF PT_LOAD segment aligned for16KiB pages. The armeabi-v7a library retains4KiB alignment for older32-bit devices. Android's [page-size guidance](https://developer.android.com/guide/practices/page-sizes) specifies the64-bit requirement and checks arm64/x86_64 libraries. Final APK ZIP alignment is a separate packaging check; ELF validation does not prove execution on a16KiB device.

The upstream third-party notices and distribution license are bundled as `webrtc-NOTICES.txt` and `webrtc-sdk-LICENSE.txt` Android assets. They are downloaded from pinned commit `1d6a68a74162d3f218f9681d49c6b5eef8f02800` and SHA256-checked during dependency preparation.

## Behavior and lifecycle

- Receive-only video/audio transceivers. Video preferences include nativeH264 decoder formats; audio retains defaultOpus andPCMU for the gateway's silent-source compatibility.
- Listening starts off. An Opus answer marks actual camera audio available; a dummyPCMU track does not. Each audio track is muted synchronously in its signaling callback before UI dispatch; later toggles affect that track only. The view deliberately avoids `PeerConnection.setAudioPlayout`, which controls factory-global audio state and could mute another camera. Android routing/focus belongs to the app coordinator.
- ICE gathers until complete or2.5seconds, then emits one local offer. The native client posts it to the existing authenticated GimDVR WebRTC endpoint and applies the returned answer.
- Renderer, decoder factory and EGL are shared/retained while changing layout. `Connect()` replaces a peer while retaining the view; `Release()` is terminal and closes peer/tracks/renderer plus the final shared factory/EGL reference.
- First-frame and periodic inbound decoded-frame checks report live progress. A connected peer without new decoded frames for10seconds reports failure for the owning client to reconnect.
- A one-shot renderer frame listener compresses the current native frame asJPEG. It is removed on completion, timeout, retry or release. No extra camera request or recording decoder is started for a snapshot.
- Callback delivery is posted to Android's UI thread and guarded by a generation token so late native signaling cannot modify a released/replaced view.

## Verification boundary

`py -3 tests/native-player-dependency-checks.py` checks the exact AAR hash, ELF ABI/alignment, manifest permissions, narrow binding surface, implementation packaging and license pins. A separate compile-only Android project verifies that the C# wrapper consumes the generated binding without warnings/errors. No emulator, phone, camera connection, media playback, speaker or native snapshot was exercised for these checks.
