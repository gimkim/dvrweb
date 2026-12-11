package net.gimgim.nativeplayer;

public interface RtcListener {
    void onOffer(String sdp);
    void onState(String state);
    void onFailure(String message);
    void onAudio(boolean available);
    void onSnapshot(byte[] jpeg);
}
