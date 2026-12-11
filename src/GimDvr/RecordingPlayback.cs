using System.Diagnostics;
using System.Text.Json;

namespace GimDvr;

// MP4 video and G.711 packets are separate for players that cannot demux G.711 in Matroska.
public sealed class RecordingPlayback(Paths paths)
{
    readonly SemaphoreSlim videoSlots = new(2, 2);
    readonly SemaphoreSlim audioSlots = new(2, 2);
    const long MaxVideoBytes = 192 * 1024 * 1024;
    const int MaxAudioBytes = 2 * 1024 * 1024;

    public static bool IsMkv(Recording row) => Path.GetExtension(row.Path).Equals(".mkv", StringComparison.OrdinalIgnoreCase);
    public static string Mime(Recording row) => IsMkv(row) ? "video/x-matroska" : "video/mp4";
    public static string Extension(Recording row) => IsMkv(row) ? "mkv" : "mp4";

    public async Task<IResult> Video(Recording row, CancellationToken ct)
    {
        if (!File.Exists(row.Path)) return Results.NotFound();
        if (!IsMkv(row)) return Results.File(row.Path, "video/mp4", enableRangeProcessing: true);
        await videoSlots.WaitAsync(ct);
        var directory = Path.Combine(paths.Data, "playback-spool", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(directory, "video.mp4");
        FileStream? output = null;
        try
        {
            Directory.CreateDirectory(directory);
            await Convert(paths.Ffmpeg,
                ["-i", row.Path, "-map", "0:v:0", "-c:v", "copy", "-an",
                 "-fs", (MaxVideoBytes + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                 "-movflags", "+faststart", "-f", "mp4", file],
                Stream.Null, 16384, ct, expectOutput: false);
            if (new FileInfo(file).Length is <= 0 or >= MaxVideoBytes) throw new IOException("คลิปใหญ่เกินขนาดที่รองรับ");
            output = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete, 65536,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            return new SpoolResult(output, directory, videoSlots);
        }
        catch
        {
            if (output is not null) await output.DisposeAsync();
            DeleteSpool(directory);
            videoSlots.Release();
            throw;
        }
    }

    sealed class SpoolResult(FileStream stream, string directory, SemaphoreSlim slots) : IResult
    {
        public async Task ExecuteAsync(HttpContext context)
        {
            try { await Results.File(stream, "video/mp4", enableRangeProcessing: true).ExecuteAsync(context); }
            finally
            {
                try { await stream.DisposeAsync(); DeleteSpool(directory); }
                finally { slots.Release(); }
            }
        }
    }

    static void DeleteSpool(string directory)
    {
        try
        {
            File.Delete(Path.Combine(directory, "video.mp4"));
            Directory.Delete(directory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public async Task<IResult> Audio(Recording row, CancellationToken ct)
    {
        if (!IsMkv(row) || !File.Exists(row.Path)) return Results.NotFound();
        await audioSlots.WaitAsync(ct);
        try
        {
            using var metadata = new MemoryStream();
            await Convert(paths.Ffprobe,
                ["-i", row.Path, "-select_streams", "a:0", "-show_entries", "stream=codec_name,sample_rate,channels,start_time:format=start_time", "-of", "json"],
                metadata, 16384, ct);
            using var json = JsonDocument.Parse(metadata.ToArray());
            var streams = json.RootElement.GetProperty("streams");
            if (streams.GetArrayLength() == 0) return Results.NoContent();
            var track = streams[0];
            var codec = track.GetProperty("codec_name").GetString();
            var format = codec switch { "pcm_alaw" => "alaw", "pcm_mulaw" => "mulaw", _ => null };
            if (format is null || track.GetProperty("channels").GetInt32() != 1 ||
                track.GetProperty("sample_rate").GetString() != "8000")
                return Results.StatusCode(422);
            using var audio = new MemoryStream();
            await Convert(paths.Ffmpeg, ["-i", row.Path, "-map", "0:a:0", "-c:a", "copy", "-f", format, "pipe:1"],
                audio, MaxAudioBytes, ct);
            // JSON keeps the format and samples together for both clients. No audio encoder is run.
            static double Start(JsonElement element) => element.TryGetProperty("start_time", out var value) &&
                double.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var start)
                && double.IsFinite(start) ? start : 0;
            return Results.Json(new { format, rate = 8000, offset = Start(track) - Start(json.RootElement.GetProperty("format")), data = audio.ToArray() });
        }
        finally { audioSlots.Release(); }
    }

    static async Task Convert(string executable, string[] arguments, Stream output, long limit, CancellationToken ct, bool expectOutput = true)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        var token = deadline.Token;
        using var process = new Process { StartInfo = new(executable) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }};
        foreach (var argument in new[] { "-v", "error", "-protocol_whitelist", "file,pipe" }.Concat(arguments))
            process.StartInfo.ArgumentList.Add(argument);
        token.ThrowIfCancellationRequested();
        if (!process.Start()) throw new IOException("เปิดตัวอ่านคลิปไม่สำเร็จ");
        try
        {
            using var job = ProcessJob.Attach(process);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            var buffer = new byte[65536];
            long total = 0;
            while (true)
            {
                var read = await process.StandardOutput.BaseStream.ReadAsync(buffer, token);
                if (read == 0) break;
                if ((total += read) > limit) throw new IOException("คลิปใหญ่เกินขนาดที่รองรับ");
                await output.WriteAsync(buffer.AsMemory(0, read), token);
            }
            await Task.WhenAll(errors, process.WaitForExitAsync(token));
            if (process.ExitCode != 0 || (expectOutput && total == 0)) throw new IOException("อ่านคลิปไม่สำเร็จ");
        }
        finally
        {
            if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
        }
    }
}
