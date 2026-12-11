'use strict';

// G.711 decoding occurs at playback, like the browser's own decoder for MP4.
function g711Sample(byte, format) {
 const code = byte ^ (format === 'alaw' ? 0x55 : 0xff);
 const exponent = (code >> 4) & 7;
 const low = code & 15;
 if (format === 'alaw') {
  const magnitude = exponent === 0 ? low * 16 + 8 : (low * 16 + 264) << (exponent - 1);
  return code & 128 ? magnitude : -magnitude;
 }
 const magnitude = ((low * 8 + 132) << exponent) - 132;
 return code & 128 ? -magnitude : magnitude;
}

function startRecordingAudio(video, id, onError) {
 const controller = new AbortController();
 let context, buffer, sound, gain, timer, atMedia, atAudio;
 const halt = () => { if (sound) { sound.stop(); sound.disconnect(); sound = null; } };
 const volume = () => { if (gain) gain.gain.value = video.muted ? 0 : video.volume; };
 const sync = () => {
  if (!buffer || video.paused || video.seeking || video.readyState < 3) { halt(); return; }
  if (context.state !== 'running') { context.resume().catch(() => {}); return; }
  const offset = video.currentTime - buffer.offset;
  if (offset >= buffer.audio.duration) { halt(); return; }
  const expected = atMedia + (context.currentTime - atAudio) * video.playbackRate;
  if (sound && Math.abs(expected - video.currentTime) < .18) return;
  halt();
  sound = context.createBufferSource();
  sound.buffer = buffer.audio;
  sound.playbackRate.value = video.playbackRate;
  sound.connect(gain);
  const delay = Math.max(0, -offset / video.playbackRate);
  atMedia = video.currentTime;
  atAudio = context.currentTime;
  sound.start(atAudio + delay, Math.max(0, offset));
 };
 const events = { playing: sync, pause: halt, waiting: halt, seeking: halt, seeked: sync,
  ratechange: () => { halt(); sync(); }, volumechange: volume, ended: halt };
 Object.entries(events).forEach(([event, handler]) => video.addEventListener(event, handler));
 (async () => {
  context = new AudioContext();
  context.resume().catch(() => {});
  gain = context.createGain();
  gain.connect(context.destination);
  volume();
  const response = await fetch('api/recordings/' + encodeURIComponent(id) + '/audio', { signal: controller.signal });
  if (response.status === 204 || controller.signal.aborted) return;
  if (!response.ok) throw Error('audio ' + response.status);
  const payload = await response.json();
  if (controller.signal.aborted) return;
  if (!['alaw','mulaw'].includes(payload.format) || payload.rate !== 8000 ||
      !Number.isFinite(payload.offset) || typeof payload.data !== 'string' || payload.data.length > 2800000)
   throw Error('invalid audio');
  const bytes = atob(payload.data);
  if (!bytes.length) return;
  const audio = context.createBuffer(1, bytes.length, payload.rate);
  const samples = audio.getChannelData(0);
  for (let i = 0; i < bytes.length; i++) samples[i] = g711Sample(bytes.charCodeAt(i), payload.format) / 32768;
  buffer = { audio, offset: payload.offset };
  sync();
  timer = setInterval(sync, 150);
 })().catch(() => { if (!controller.signal.aborted) onError(); });
 return () => {
  controller.abort();
  clearInterval(timer);
  halt();
  Object.entries(events).forEach(([event, handler]) => video.removeEventListener(event, handler));
  context?.close().catch(() => {});
 };
}
if (typeof module !== 'undefined') module.exports = { g711Sample };
