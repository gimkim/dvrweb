package net.gimgim.nativeplayer;

import android.content.Context;
import android.graphics.Bitmap;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.widget.FrameLayout;
import java.io.ByteArrayOutputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.atomic.AtomicBoolean;
import org.webrtc.*;

/** Receive-only native renderer. Signaling/authentication remains with the C# API client. */
public final class RtcView extends FrameLayout {
    private final Handler main = new Handler(Looper.getMainLooper());
    private final SurfaceViewRenderer renderer;
    private RtcListener listener;
    private PeerConnection peer;
    private VideoTrack video;
    private AudioTrack audio;
    private boolean acquired, rendererReady, closed, listening, audioPresent, offerSent, localReady;
    private int generation;
    private long lastFrames, lastFrameAt;
    private final AtomicBoolean snapshotPending = new AtomicBoolean(false);
    private EglRenderer.FrameListener snapshotListener;

    private static final class Shared {
        static PeerConnectionFactory factory;
        static EglBase egl;
        static int references;
        static boolean initialized;
        static synchronized void acquire(Context context) {
            if (factory == null) {
                if (!initialized) {
                    PeerConnectionFactory.initialize(PeerConnectionFactory.InitializationOptions.builder(context.getApplicationContext()).setEnableInternalTracer(false).createInitializationOptions());
                    initialized = true;
                }
                egl = EglBase.create();
                try {
                    factory = PeerConnectionFactory.builder()
                        .setVideoDecoderFactory(new DefaultVideoDecoderFactory(egl.getEglBaseContext()))
                        .setVideoEncoderFactory(new DefaultVideoEncoderFactory(egl.getEglBaseContext(), true, true))
                        .createPeerConnectionFactory();
                } catch (RuntimeException error) { egl.release(); egl = null; throw error; }
            }
            references++;
        }
        static synchronized void release() {
            if (--references == 0) {
                factory.dispose(); factory = null;
                egl.release(); egl = null;
            }
        }
    }

    public RtcView(Context context) {
        super(context);
        setBackgroundColor(0xff000000);
        renderer = new SurfaceViewRenderer(context);
        addView(renderer, new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT));
    }
    public void bindListener(RtcListener value) { listener = value; }
    private void dispatch(int gen, Runnable action) { main.post(() -> { if (!closed && gen == generation) action.run(); }); }
    private void state(String value) { if (listener != null) listener.onState(value); }
    private void failure(String value) { if (listener != null) listener.onFailure(value); }

    public void startPeer() {
        if (closed) return;
        disposePeer(); final int gen = generation;
        try {
            if (!acquired) { Shared.acquire(getContext()); acquired = true; }
            if (!rendererReady) {
                renderer.init(Shared.egl.getEglBaseContext(), new RendererCommon.RendererEvents() {
                    public void onFirstFrameRendered() { dispatch(generation, () -> { lastFrameAt = SystemClock.elapsedRealtime(); state("live"); }); }
                    public void onFrameResolutionChanged(int width, int height, int rotation) { }
                });
                renderer.setEnableHardwareScaler(true);
                renderer.setScalingType(RendererCommon.ScalingType.SCALE_ASPECT_FIT);
                renderer.setMirror(false); rendererReady = true;
            }
            PeerConnection.RTCConfiguration configuration = new PeerConnection.RTCConfiguration(Collections.emptyList());
            configuration.sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN;
            configuration.bundlePolicy = PeerConnection.BundlePolicy.MAXBUNDLE;
            configuration.continualGatheringPolicy = PeerConnection.ContinualGatheringPolicy.GATHER_ONCE;
            peer = Shared.factory.createPeerConnection(configuration, new Observer(gen));
            if (peer == null) throw new IllegalStateException();
            peer.setAudioRecording(false);
            RtpTransceiver videoReceiver = peer.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO, new RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.RECV_ONLY));
            ArrayList<RtpCapabilities.CodecCapability> h264 = new ArrayList<>();
            for (RtpCapabilities.CodecCapability codec : Shared.factory.getRtpReceiverCapabilities(MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO).codecs) {
                if ("video/h264".equalsIgnoreCase(codec.mimeType)) h264.add(codec);
            }
            if (h264.isEmpty()) { failure("อุปกรณ์นี้ไม่รองรับวิดีโอ H.264"); disposePeer(); return; }
            videoReceiver.setCodecPreferences(h264);
            // Keep Opus AND PCMU: MediaMTX uses a PCMU compatibility track for silent sources.
            peer.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_AUDIO, new RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.RECV_ONLY));
            state("connecting"); lastFrameAt = SystemClock.elapsedRealtime();
            peer.createOffer(new SdpAdapter() {
                public void onCreateSuccess(SessionDescription offer) { dispatch(gen, () -> {
                    if (peer == null) return;
                    peer.setLocalDescription(new SdpAdapter() {
                        public void onSetSuccess() { dispatch(gen, () -> { localReady = true; emitOffer(gen, false); main.postDelayed(() -> emitOffer(gen, true), 2500); }); }
                        public void onSetFailure(String error) { dispatch(gen, () -> failure("เตรียมการเชื่อมต่อภาพไม่สำเร็จ")); }
                    }, offer);
                }); }
                public void onCreateFailure(String error) { dispatch(gen, () -> failure("อุปกรณ์เตรียมภาพสดไม่สำเร็จ")); }
            }, new MediaConstraints());
            main.postDelayed(() -> checkFrames(gen), 3000);
        } catch (Exception error) { failure("เปิดตัวแสดงภาพสดไม่สำเร็จ"); disposePeer(); }
    }
    private void emitOffer(int gen, boolean force) {
        if (closed || gen != generation || peer == null || !localReady || offerSent) return;
        if (!force && peer.iceGatheringState() != PeerConnection.IceGatheringState.COMPLETE) return;
        SessionDescription description = peer.getLocalDescription();
        if (description == null) return;
        offerSent = true; if (listener != null) listener.onOffer(description.description);
    }
    public void applyAnswer(String sdp, boolean sourceAudio) {
        final int gen = generation;
        if (closed || peer == null || sdp == null || sdp.length() > 100000 || !sdp.startsWith("v=0")) { failure("ข้อมูลภาพสดไม่ถูกต้อง"); return; }
        audioPresent = sourceAudio;
        if (listener != null) listener.onAudio(audioPresent);
        peer.setRemoteDescription(new SdpAdapter() {
            public void onSetSuccess() { dispatch(gen, () -> updateAudio()); }
            public void onSetFailure(String error) { dispatch(gen, () -> failure("เชื่อมต่อภาพจากเซิร์ฟเวอร์ไม่สำเร็จ")); }
        }, new SessionDescription(SessionDescription.Type.ANSWER, sdp));
    }
    public void listen(boolean value) { listening = value; updateAudio(); }
    private void updateAudio() {
        boolean enabled = listening && audioPresent;
        if (audio != null) audio.setEnabled(enabled);
    }
    private void attach(MediaStreamTrack track) {
        if (track instanceof VideoTrack) {
            if (video == track) return;
            if (video != null) video.removeSink(renderer);
            video = (VideoTrack) track; video.addSink(renderer);
        } else if (track instanceof AudioTrack) { audio = (AudioTrack) track; updateAudio(); }
    }
    private void checkFrames(final int gen) {
        if (closed || gen != generation || peer == null) return;
        peer.getStats(report -> dispatch(gen, () -> {
            if (peer == null) return;
            long frames = 0;
            for (RTCStats stat : report.getStatsMap().values()) {
                Map<String,Object> fields = stat.getMembers();
                if ("inbound-rtp".equals(stat.getType()) && "video".equals(fields.get("kind")) && fields.get("framesDecoded") instanceof Number) frames += ((Number) fields.get("framesDecoded")).longValue();
            }
            if (frames > lastFrames) { lastFrames = frames; lastFrameAt = SystemClock.elapsedRealtime(); state("live"); }
            if ((peer.connectionState() == PeerConnection.PeerConnectionState.CONNECTED || peer.connectionState() == PeerConnection.PeerConnectionState.DISCONNECTED) && SystemClock.elapsedRealtime() - lastFrameAt > 10000) { failure("ภาพขาดการเชื่อมต่อ กำลังลองใหม่"); return; }
            main.postDelayed(() -> checkFrames(gen), 3000);
        }));
    }
    public void captureJpeg() {
        if (closed || !rendererReady || video == null) { failure("ยังไม่มีภาพให้บันทึก"); return; }
        if (!snapshotPending.compareAndSet(false, true)) return;
        final int gen = generation;
        final EglRenderer.FrameListener capture = new EglRenderer.FrameListener() {
            public void onFrame(Bitmap bitmap) {
                if (!snapshotPending.compareAndSet(true, false)) { if (bitmap != null) bitmap.recycle(); main.post(() -> { if (rendererReady) renderer.removeFrameListener(this); }); return; }
                byte[] result = null;
                try { if (bitmap != null) { ByteArrayOutputStream bytes = new ByteArrayOutputStream(); bitmap.compress(Bitmap.CompressFormat.JPEG, 92, bytes); result = bytes.toByteArray(); } }
                finally { if (bitmap != null) bitmap.recycle(); }
                final byte[] jpeg = result;
                main.post(() -> {
                    if (rendererReady) renderer.removeFrameListener(this);
                    if (snapshotListener == this) snapshotListener = null;
                    if (!closed && gen == generation) { if (jpeg != null && listener != null) listener.onSnapshot(jpeg); else failure("บันทึกภาพไม่สำเร็จ"); }
                });
            }
        };
        snapshotListener = capture;
        renderer.addFrameListener(capture, 1f);
        main.postDelayed(() -> { if (!closed && gen == generation && snapshotPending.compareAndSet(true, false)) { renderer.removeFrameListener(capture); if (snapshotListener == capture) snapshotListener = null; failure("รอภาพสำหรับบันทึกนานเกินไป"); } }, 5000);
    }
    private void disposePeer() {
        generation++; offerSent = localReady = audioPresent = false; lastFrames = 0; snapshotPending.set(false);
        if (snapshotListener != null && rendererReady) renderer.removeFrameListener(snapshotListener);
        snapshotListener = null;
        if (video != null) { video.removeSink(renderer); video = null; }
        audio = null;
        if (peer != null) { peer.close(); peer.dispose(); peer = null; }
        if (listener != null) listener.onAudio(false);
    }
    public void closePeer() {
        if (closed) return; closed = true; disposePeer(); main.removeCallbacksAndMessages(null);
        if (rendererReady) { renderer.release(); rendererReady = false; }
        if (acquired) { Shared.release(); acquired = false; }
        listener = null;
    }
    private static class SdpAdapter implements SdpObserver {
        public void onCreateSuccess(SessionDescription description) { }
        public void onSetSuccess() { }
        public void onCreateFailure(String error) { }
        public void onSetFailure(String error) { }
    }
    private final class Observer implements PeerConnection.Observer {
        final int gen;
        Observer(int value) { gen = value; }
        public void onSignalingChange(PeerConnection.SignalingState value) { }
        public void onIceConnectionChange(PeerConnection.IceConnectionState value) { }
        public void onIceConnectionReceivingChange(boolean value) { }
        public void onIceGatheringChange(PeerConnection.IceGatheringState value) { if (value == PeerConnection.IceGatheringState.COMPLETE) dispatch(gen, () -> emitOffer(gen, false)); }
        public void onIceCandidate(IceCandidate value) { }
        public void onIceCandidatesRemoved(IceCandidate[] value) { }
        public void onAddStream(MediaStream value) { }
        public void onRemoveStream(MediaStream value) { }
        public void onDataChannel(DataChannel value) { }
        public void onRenegotiationNeeded() { }
        private void incoming(MediaStreamTrack track) {
            // Mute each new track on the signaling callback before media starts.
            // PeerConnection.setAudioPlayout is factory-global and would mute other cameras.
            if (track instanceof AudioTrack) track.setEnabled(false);
            dispatch(gen, () -> attach(track));
        }
        public void onTrack(RtpTransceiver transceiver) { incoming(transceiver.getReceiver().track()); }
        public void onAddTrack(RtpReceiver receiver, MediaStream[] streams) { incoming(receiver.track()); }
        public void onConnectionChange(PeerConnection.PeerConnectionState value) { dispatch(gen, () -> {
            if (value == PeerConnection.PeerConnectionState.CONNECTED) { lastFrameAt = SystemClock.elapsedRealtime(); state("connected"); }
            else if (value == PeerConnection.PeerConnectionState.DISCONNECTED) state("disconnected");
            else if (value == PeerConnection.PeerConnectionState.FAILED) failure("ภาพสดเชื่อมต่อไม่สำเร็จ");
            else if (value == PeerConnection.PeerConnectionState.CLOSED) state("closed");
        }); }
    }
}
