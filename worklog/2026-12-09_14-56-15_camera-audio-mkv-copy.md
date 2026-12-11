# Camera audio and MKV stream copy

The user asked what audio the cameras send, why GimDVR converts it and whether MKV can store it as received.

- [Prior source inspection](../../worklog/2026-09-28_15-59-37_backfill-camera-dvr-01a0e73d.md) reported G.711 A-law (pcm_alaw / PCMA) in the RTSP streams of all three cameras. That is historical evidence. No new RTSP connection was opened.
- MediaService.cs copies video and encodes optional audio as mono AAC at 16 kHz / 48 kbps for the MP4 recordings, and mono Opus at 48 kHz / 24 kbps for live WebRTC via MPEG-TS and MediaMTX. AAC fits the existing MP4 playback path. The current live relay was validated with Opus. WebRTC itself also supports G.711 per RFC 7874, but preserving PCMA end to end requires verifying the ingest transport and client negotiation.
- Tested with local FFmpeg and synthetic H.264 and 8 kHz mono G.711 fixtures in artifacts/audio-copy-20261209-145533. Matroska muxing with -c copy succeeded for both A-law and mu-law. FFprobe reported the original audio codecs, both files decoded, and SHA-256 of the audio payload matched before and after muxing for each. No production or device playback was exercised.
- Existing MKV export already copies tracks from recorded clips and therefore retains their AAC. It cannot recover source A-law from past AAC recordings. Recording new MKVs directly would require changes in file indexing/retention, API content types and client playback, plus handling old/new audio codecs in the combined export.
- Investigation and documentation only. No code, configuration, recordings or deployment changes.
