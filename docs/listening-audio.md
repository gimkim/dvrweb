# Camera listening over the shared WebRTC stream

The shared camera reader retains its one RTSP connection. Its existing live MPEG-TS output copies the camera video and maps the first optional audio stream. FFmpeg converts that audio to mono Opus at48kHz/24kbps with20ms frames, which the pinned MediaMTX1.21.1 can forward over WebRTC. Recordings keep their existing AAC16kHz mono48kbps output and original copied video.

Listening is a viewer-side mute control. It must not change the camera microphone volume, camera speaker volume, recording settings, or another viewer's playback. It requires no browser microphone access. Microphone capture belongs only to an explicit talk action.

The browser offers receive-only video and audio transceivers and preserves incoming tracks in the same MediaStream. Start muted. Keep PCMU in the offered audio codec list alongside Opus: pinned MediaMTX adds an empty PCMU compatibility track when a source has no audio. An Opus-only offer would reject an otherwise valid silent camera. This compatibility track is not evidence that camera audio is arriving.

The existing authenticated WHEP mediation and owned lease/revocation behavior apply to both tracks. No new public camera connection or unauthenticated audio endpoint is created. The media owner performs one Opus conversion per camera reader, shared by viewers. There is no video re-encoding or fixed FPS clock introduced.

## Verification

- `dotnet run --project tests/GimDvr.StreamChecks -c Release`: the real FFmpeg fixture converts an8kHz G711 A-law signal to mono48kHz Opus, verifies non-silent decoded audio over the fixture duration, and compares every copied H264 video frame. Existing video-only, HEVC and changing-cadence fixtures remain applicable.
- `py -3 tests/mediamtx-audio-smoke.py artifacts/mediamtx`: an isolated pinned gateway ingests synthetic H264/Opus and negotiates both tracks through WHEP. It separately negotiates a source with no audio using the PCMU compatibility track, then closes both sessions. Ports are dynamically allocated and signaling/control bind only to loopback.
- The actual deployed NAS FFmpeg binary reports `libopus` available. File/encoder checks do not establish physical camera audio, browser decoding, loudspeaker audibility, latency, or Android behavior.

Primary protocol references: [MediaMTX MPEG-TS sources](https://mediamtx.org/docs/static-sources/mpeg-ts), [MediaMTX WebRTC readers](https://mediamtx.org/docs/read/webrtc), and [pinned1.21.1 peer connection implementation](https://github.com/bluenviron/mediamtx/blob/v1.21.1/internal/protocols/webrtc/peer_connection.go) (PCMU compatibility track).
