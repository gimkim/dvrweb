using Android.Content;
using Android.Media;

namespace GimDvr.AndroidApp;

// All native peers and microphone sessions share one transient communication route.
static class NativeAudioRoute
{
    static readonly object Gate=new();
    static readonly HashSet<string> Owners=[];
    static AudioManager? manager;
    static AudioFocusRequestClass? request;
    static FocusListener? listener;
    static Mode previousMode;
    static bool previousSpeaker;
    static AudioDeviceInfo? previousDevice;
    public static event Action? Lost;
    public static bool Acquire(Context context,string owner)
    {
        lock(Gate)
        {
            if(Owners.Contains(owner))return true;
            if(Owners.Count==0)
            {
                manager=(AudioManager?)context.ApplicationContext!.GetSystemService(Context.AudioService);
                if(manager is null)return false;
                listener=new();
                using var attributes=new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.VoiceCommunication)!.SetContentType(AudioContentType.Speech)!.Build();
                request=new AudioFocusRequestClass.Builder(AudioFocus.GainTransient).SetAudioAttributes(attributes!)!.SetOnAudioFocusChangeListener(listener)!.SetAcceptsDelayedFocusGain(false)!.Build();
                if(manager.RequestAudioFocus(request!)!=AudioFocusRequest.Granted){request?.Dispose();request=null;listener.Dispose();listener=null;return false;}
                previousMode=manager.Mode;
                var external=manager.GetDevices(GetDevicesTargets.Outputs)?.Any(d=>d.Type is AudioDeviceType.WiredHeadset or AudioDeviceType.WiredHeadphones or AudioDeviceType.UsbHeadset or AudioDeviceType.UsbDevice or AudioDeviceType.BluetoothA2dp or AudioDeviceType.BluetoothSco)==true;
                if(OperatingSystem.IsAndroidVersionAtLeast(31))
                {
                    previousDevice=manager.CommunicationDevice;
                    manager.Mode=Mode.InCommunication;
                    var speaker=manager.AvailableCommunicationDevices?.FirstOrDefault(d=>d.Type==AudioDeviceType.BuiltinSpeaker);
                    if(!external&&speaker is not null&&(previousDevice is null||previousDevice.Type is AudioDeviceType.BuiltinEarpiece or AudioDeviceType.BuiltinSpeaker))manager.SetCommunicationDevice(speaker);
                }
                else{previousSpeaker=manager.SpeakerphoneOn;manager.Mode=Mode.InCommunication;if(!external)manager.SpeakerphoneOn=true;}
            }
            Owners.Add(owner);return true;
        }
    }
    public static void Release(string owner)
    {
        lock(Gate)
        {
            Owners.Remove(owner);if(Owners.Count!=0||manager is null)return;
            try
            {
                if(OperatingSystem.IsAndroidVersionAtLeast(31)){if(previousDevice is not null)manager.SetCommunicationDevice(previousDevice);else manager.ClearCommunicationDevice();previousDevice=null;}
                else manager.SpeakerphoneOn=previousSpeaker;
                manager.Mode=previousMode;if(request is not null)manager.AbandonAudioFocusRequest(request);
            }
            catch(Java.Lang.Exception){}
            request?.Dispose();request=null;listener?.Dispose();listener=null;manager=null;
        }
    }
    sealed class FocusListener:Java.Lang.Object,AudioManager.IOnAudioFocusChangeListener
    {
        public void OnAudioFocusChange(AudioFocus focusChange)
        {
            if(focusChange is not (AudioFocus.Loss or AudioFocus.LossTransient or AudioFocus.LossTransientCanDuck))return;
            Lost?.Invoke();
        }
    }
}
