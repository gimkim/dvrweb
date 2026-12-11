# VStarcam / Eye4 browser talk bridge

GimDVR keeps camera credentials and the proprietary camera transport on the server. A browser microphone sends signed PCM16 little-endian, mono, 8000 Hz through an authenticated same-origin HTTPS talk session. A short-lived x86 sidecar uses the owner's installed Eye4 native runtime to authenticate the camera and send its native ADPCM talk packets. Camera listening is a separate receive path; it does not grant microphone access.

## Evidence and transport boundary

The installed Windows Eye4 runtime under `C:\Program Files (x86)\Eye4\925` was statically inspected on 2026-11-10. It is x86; the x64 IIS process must not load these DLLs. The new `src/GimDvr.TalkBridge` process is published self-contained for `win-x86`, so the NAS does not require a separate x86 .NET installation.

The official local H5 SDK has a localhost helper WebSocket at `ws://127.0.0.1:880`. Its `LST`/`LNO` commands start/stop listening and `TST`/`TNO` start/stop talk. Those commands make the desktop helper capture its own microphone; they do not upload arbitrary browser microphone PCM to a remote server. GimDVR therefore does not call that browser helper.

The provisionally decompiled Android sample uses `CustomAudioRecorder` with `AudioRecord(...,8000,CHANNEL_IN_MONO,ENCODING_PCM_16BIT,...)`. `AudioRecordData` calls `PPPPTalkAudioData(uid,bytes,count)`. The UI calls `PPPPStartTalk2(uid,listenFlag)` and separate `PPPPStartAudio`/`PPPPStopAudio`. Its publisher authenticity remains unverified as documented in [the earlier Eye4 investigation](eye4-protocol-findings.md); the deployed ABI and codec checks use the installed Windows binaries independently.

The Windows SDK identifies cameras by UID. UIDs with seven consecutive decimal digits select a resolver path containing `https://vuid.eye4.cn/?vuid=%s`; it also imports PPCS/XQP2P rendezvous transports. A LAN-only host/port override was not established. The camera path originates on the NAS, but the native SDK can contact vendor rendezvous/relay services. `host`, HTTP port and RTSP port in the private handshake identify the configured camera and are validated; they are not claimed to force a LAN connection. No new cloud account credentials are used or exposed to a browser.

Official SDK distribution reference: [VStarcam SDK download](https://www.vstarcam.com/business/sdk-download). The current page advertises a Windows Web helper, ActiveX, mobile SDKs, and model-dependent standard protocols; it does not document an RTSP talk-back extension for these installed devices.

## Verified native ABI

The following signatures were derived from the installed x86 exports, stack cleanup, and call sites. Public `P2PAPI_*` functions and callbacks use **cdecl**:

```c
int P2PAPI_Initial(void);
int P2PAPI_CreateInstance(int *handle);
int P2PAPI_SetMessageCallBack(int handle, void *callback, void *user);
int P2PAPI_Connect(int handle, const char *uid, const char *user,
                   const char *password, int flags);
void MessageCallback(int handle, int messageType, void *payload,
                     int payloadLength, void *user);
int P2PAPI_SendMessage(int handle, int messageType, void *payload, int length);
int P2PAPI_StartTalk(int handle);
int P2PAPI_TalkData(int handle, void *encoded, int encodedLength);
int P2PAPI_StopTalk(int handle);
int P2PAPI_Close(int handle);
int P2PAPI_DestroyInstance(int handle);
int P2PAPI_DeInitial(void);
```

The installed `DevDll_925.dll` encoder uses **stdcall** and the first pointer is unused by this implementation:

```c
int dev_EncodeAudio(void *unused, void *pcm, int pcmBytes, int reset,
                    void *encoded, int *encodedBytes,
                    int *predictor, int *stepIndex);
```

Relevant static addresses, relative to the installed DLL preferred base `0x10000000`, are recorded for reproducibility rather than used as executable entry points:

- `P2PAPI_CreateInstance` at VA `0x10005520`; `Connect` at `0x100056f0`; `StartTalk` at `0x10005cd0`; `TalkData` at `0x10005e00`; callback setters at `0x100060a0`/`0x100060e0`.
- `DevDll_925` `dev_EncodeAudio` at VA `0x100058f0` has `ret 0x20`, confirming eight stdcall arguments. Its internal encoder at `0x10001000` packs the first nibble into the high half of each byte and maintains predictor/index state.
- `dev_GetTalkAudioFmt` at `0x10005220` delegates to `0x10002470`, which writes PCM format1, one channel, 8000 Hz, 16000 bytes/second, block alignment2, 16 bits, and a1024-byte buffer size field.
- The native `TalkData` implementations at `P2PAPI` VA `0x100080b0` / `0x1000bc00` forward only a256-byte encoded block. Treating each320-byte browser frame as an independent80-byte ADPCM packet would silently fail.
- The installed DevDll status callback at `0x10007400` treats messageType0/status2 as connected, setting its online state and notifying its consumer. The bridge additionally requires a factory-parameter response and successful `StartTalk()==0` before it reports ready.

All native identifier and credential strings are bounded to63 printable ASCII bytes and reject NUL, avoiding fixed-buffer overflows in either native identifier implementation. Invalid values fail before initializing or connecting the SDK.

## Codec negotiation and packet boundaries

After native status2, the bridge follows the installed Eye4 capability exchange:

1. `P2PAPI_SendMessage(handle,0x40,buffer,128)` with a zero-padded `get_factory_param.cgi?` string. This reads device capabilities.
2. The messageType `0x41` response contains `support_adpcm_version=`. The installed DevDll parser defaults to0 for older devices that omit the field. The bridge supports the inspected0–3 modes and requires the entire scalar value: malformed, overflowing, duplicate or unknown declarations fail. An absent field permits legacy0 only if the authenticated factory response contains another recognizable valid factory-capability declaration; empty replies, HTML/error responses and arbitrary text fail.
3. `P2PAPI_SendMessage(handle,0x42,&version,4)` selects the native SDK's local ADPCM framing mode. This is the same local transport setting used by the installed DevDll.
4. `P2PAPI_StartTalk(handle)` must return0. A missing response, timeout or native failure never produces a ready reply.

Browser audio arrives as320-byte20-ms chunks. The sidecar accumulates1024 PCM bytes (512 samples,64 ms), preserving byte order across chunk boundaries, then uses the installed encoder to produce256 bytes of native4-bit ADPCM. It allocates264 bytes and appends32-bit little-endian predictor and step-index state at offsets256 and260, exactly as Eye4's wrapper does for version3. **The length passed to `P2PAPI_TalkData` remains256**, because that native implementation reads the optional state beyond the encoded-length boundary.

Mode0 resets the encoder for every1024-byte PCM block. Other inspected modes preserve state after the first block. The initial block always resets. The encoder and state are process-local, so simultaneous cameras use separate sidecars. A partial trailing block is discarded on release/EOF instead of transmitting stale microphone samples.

The inspected native `TalkData` path constructs a zero-initialized32-byte audio header, fills the command/length and optional ADPCM state, then writes the header and payload immediately onPPCS channel3. That path has no observed timestamp/sample-counter clock, `GetTickCount` call or audio pacing delay; its queue check merely suppresses sends when the transport buffer reaches8192 bytes. The bridge therefore uses a monotonic64-ms cadence per1024-byte PCM block, with one64-ms initial reserve once the first complete block arrives. After input or native-write stalls, the next deadline follows the actual send start, so overdue blocks do not replay in a catchup burst. Cancellation interrupts pacing before another block is sent. This bounds burst behavior but does not claim to correct camera/network stalls or prove audible output.

## Private parent/sidecar protocol

Only a random local pipe name and the native runtime directory appear in command-line arguments. The IIS parent creates a `CurrentUserOnly` named pipe with one connection; the child connects to that pipe on the same machine.

The first message is a4-byte little-endian length followed by UTF-8 JSON containing `host`, `httpPort`, `rtspPort`, `uid`, `username`, `password`, and a random `nonce`. It is limited to8192 bytes in the child. The reply is the same length-prefixed JSON format:

```json
{"ready":true,"nonce":"same-parent-nonce","sampleRate":8000}
```

Errors contain only a fixed sanitized error code and nonce. After readiness, the pipe carries raw PCM with no additional per-frame header. EOF ends the session; the child sends native StopTalk, unregisters callbacks, closes/destroys the instance and deinitializes the SDK. The parent also owns the sidecar through a Windows Job Object and reclaims a hung native process. The sidecar independently limits total lifetime to120 seconds.

The parent enforces authentication, operator/admin permission, same-origin requests, one speaker per camera, PCM message bounds/rate, idle timeout, account/camera revalidation and application shutdown. Browser microphone tracks must stop on release, cancel, disconnect, navigation or suspension. Runtime readiness is not evidence that a physical camera speaker emitted audible sound.

## HTTPS compatibility and session ownership

The current NAS lacks the IIS WebSocket module. The default advertised transport is therefore `http`, using ordinary HTTPS requests through the existing authenticated application. It does not require an operating-system feature installation. The WebSocket endpoint remains optional for hosts that support upgrading connections.

| Method / route | Purpose |
| --- | --- |
| GET /api/cameras/{id}/talk-capability | Server runtime availability and chosen transport |
| POST /api/cameras/{id}/talk-sessions | Open native channel; return opaque session only after readiness |
| PUT /api/talk-sessions/{session} | Forward an ordered PCM batch |
| DELETE /api/talk-sessions/{session} | Stop and reclaim the owner's channel |

Mutations require the exact current origin, `X-DVR-Request: 1` and operator/admin authorization. Uploads use `application/octet-stream`, sequence0 upwards in `X-DVR-Sequence`, and320–3200 bytes in multiples of320. The browser batches approximately100ms of speech, with only one request in flight and a bounded queue. An uncertain, failed, duplicated or out-of-order upload is never retried as speech. Sessions are owner/stamp-scoped; changing another user's opaque ID does not grant access. Idleness, maximum lifetime, revocation and shutdown close the native channel even if a browser's final DELETE is lost.

## Native runtime files and hashes

Do not commit the vendor binaries or private runtime to the public repository. The deployment copies the owner's installed files to the external private runtime, normally `C:\Users\tatsa\web-tools\vstarcam-talk\native`, beside the self-contained sidecar directory. Every file is SHA256-checked before loading; unknown binaries fail closed. The current required dependency closure is:

| File | SHA256 |
| --- | --- |
| P2PAPI.dll | b4cff45231993fbd6f0f3b1960a87069d9e9d00508285b2fdde66b8f7aefa712 |
| DevDll_925.dll | 0a7dd5321c9b9f65af337746c1585796cb968c7be1c3437b12eb7db0274188f1 |
| PPCS_API.dll | a7292f1d4ff35c269440258d2142ee330ac54a508bd57189e5f38ccf1687b0e4 |
| XqP2P_API.dll | 544783a5d161a0e9ba1da275935929d43aa5063b65a682f0992ce66563d93f80 |
| libfaad2.dll | c9ffeb08dbdc37737692fefd45015746e014d17212a0b1fa15176ff3947d4af3 |
| avcodec-58.dll | 8819ed2a3e1ddd04ffccd41fe011d9735bc888234b8bced65961230c39c056c4 |
| avutil-56.dll | 56fa0bd88df75c1ba320a532344172e280e2b15612208aedcec1f56df337db6c |
| swscale-5.dll | 7c8e3ee8974d4629e8901346eebdb3e2a49236e277a3979fdb172b0b4183d0b3 |
| swresample-3.dll | 37bf763d62ed4581d2fe8c5e052c418b448ec16b29c66ba22a22aed93066cbd8 |

The FFmpeg libraries are loader dependencies of DevDll_925; the bridge uses only its audio encoder and does not start another video decoder or encoder.

## Validation and limits

`dotnet run --project src/GimDvr.TalkBridge -c Release -- --self-test` checks private-address/native-string limits, fragmented handshake input, message allocation bounds, PCM aggregation/byte preservation, EOF behavior, pipe-name bounds, ADPCM capability parsing, deterministic64-ms cadence, stall recovery without catchup bursts and cancellation during pacing. These tests do not initialize the native SDK or access a camera/network.

The self-contained x86 executable's `--probe-native-codec --native-dir <installed Eye4/925>` loads the pinned runtime but calls only `dev_EncodeAudio`: three deterministic signal blocks match an independent reference byte-for-byte, including predictor/index state, and an explicit reset matches silence. It never calls P2PAPI Initial, CreateInstance, Connect or StartTalk. Four actual native encoder ABI checks passed locally.

The initial bridge implementation is code/ABI-tested and deployed separately by the parent task. No microphone capture, live camera talk transmission, physical speaker listening, or real browser/Android microphone-permission test is implied by these checks. Hardware-specific authentication/rendezvous/firewall behavior and actual audibility require an explicitly authorized real-device test.
