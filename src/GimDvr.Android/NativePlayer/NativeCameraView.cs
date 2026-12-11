using Android.Content;
using Android.OS;
using Android.Widget;
using GimDvr.NativeRtc;

namespace GimDvr.AndroidApp;

// Native Android SurfaceViewRenderer; never creates or loads a WebView.
public sealed class NativeCameraView:FrameLayout
{
    readonly RtcView renderer;
    readonly Listener listener;
    bool released;
    public bool HasAudio { get; private set; }
    public event Action<string>? OfferCreated,StateChanged,Error;
    public event Action<byte[]>? SnapshotCreated;
    public event Action<bool>? AudioAvailable;
    public NativeCameraView(Context context):base(context)
    {
        renderer=new RtcView(context);listener=new Listener(this);renderer.BindListener(listener);
        AddView(renderer,new LayoutParams(LayoutParams.MatchParent,LayoutParams.MatchParent));
    }
    void OnUi(Action action){if(released)return;if(Looper.MyLooper()==Looper.MainLooper)action();else Post(()=>{if(!released)action();});}
    public void Connect()=>OnUi(renderer.StartPeer);
    public void SetAnswer(string sdp,bool audio)=>OnUi(()=>renderer.ApplyAnswer(sdp,audio));
    public void SetListening(bool listening)=>OnUi(()=>renderer.Listen(listening));
    public void RequestSnapshot()=>OnUi(renderer.CaptureJpeg);
    public void Release()
    {
        if(released)return;
        void Close(){if(released)return;released=true;renderer.ClosePeer();HasAudio=false;}
        if(Looper.MyLooper()==Looper.MainLooper)Close();else Post(Close);
    }
    sealed class Listener(NativeCameraView owner):Java.Lang.Object,IRtcListener
    {
        public void OnOffer(string? sdp){if(!owner.released&&sdp is not null)owner.OfferCreated?.Invoke(sdp);}
        public void OnState(string? state){if(!owner.released&&state is not null)owner.StateChanged?.Invoke(state);}
        public void OnFailure(string? message){if(!owner.released)owner.Error?.Invoke(message??"เปิดภาพสดไม่สำเร็จ");}
        public void OnAudio(bool available){if(owner.released)return;owner.HasAudio=available;owner.AudioAvailable?.Invoke(available);}
        public void OnSnapshot(byte[]? jpeg){if(!owner.released&&jpeg is not null)owner.SnapshotCreated?.Invoke(jpeg);}
    }
}
