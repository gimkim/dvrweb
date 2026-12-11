using Android.Media;

namespace GimDvr.AndroidApp;

internal sealed class NativeRecordingAudio : IDisposable
{
    AudioTrack? track;
    int length;
    double offset;
    bool playing;

    public async Task Load(DvrApi api, string id, CancellationToken ct)
    {
        var payload = await api.Get("recordings/" + Uri.EscapeDataString(id) + "/audio", ct);
        ct.ThrowIfCancellationRequested();
        var format = payload.Text("format");
        if (format.Length == 0) return;
        if (format is not ("alaw" or "mulaw") || payload.Number("rate") != 8000)
            throw new IOException("รูปแบบเสียงคลิปไม่รองรับ");
        var bytes = Convert.FromBase64String(payload.Text("data"));
        if (bytes.Length == 0 || bytes.Length > 2 * 1024 * 1024) throw new IOException("ขนาดเสียงคลิปไม่ถูกต้อง");
        var samples = new short[bytes.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            var code = bytes[i] ^ (format == "alaw" ? 0x55 : 0xff);
            var exponent = (code >> 4) & 7;
            var low = code & 15;
            var magnitude = format == "alaw"
                ? exponent == 0 ? low * 16 + 8 : (low * 16 + 264) << (exponent - 1)
                : ((low * 8 + 132) << exponent) - 132;
            var positive = format == "alaw" ? (code & 128) != 0 : (code & 128) == 0;
            samples[i] = (short)(positive ? magnitude : -magnitude);
        }
        using var attributes = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Movie)!.Build();
        using var audioFormat = new AudioFormat.Builder().SetSampleRate(8000)!.SetEncoding(Encoding.Pcm16bit)!.SetChannelMask(ChannelOut.Mono)!.Build();
        var next = new AudioTrack(attributes!, audioFormat!, samples.Length * 2, AudioTrackMode.Static, 0);
        if (next.Write(samples, 0, samples.Length) != samples.Length)
        {
            next.Release();
            next.Dispose();
            throw new IOException("เปิดเสียงคลิปไม่ได้");
        }
        length = samples.Length;
        offset = payload.TryGetProperty("offset",out var start) && start.TryGetDouble(out var seconds) ? seconds : 0;
        track = next;
    }

    public void Sync(bool videoPlaying, int positionMs)
    {
        if (track is null) return;
        var desired = (positionMs / 1000d - offset) * 8000;
        if (!videoPlaying || desired < 0 || desired >= length)
        {
            if (playing) track.Pause();
            playing = false;
            return;
        }
        if (playing && Math.Abs(track.PlaybackHeadPosition - desired) < 1440) return;
        if (playing) track.Pause();
        track.SetPlaybackHeadPosition((int)desired);
        track.Play();
        playing = true;
    }

    public void Dispose()
    {
        track?.Release();
        track?.Dispose();
        track = null;
    }
}
