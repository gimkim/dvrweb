using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace GimDvr;

public sealed record RecordingExportInput(string Camera, DateTimeOffset From, DateTimeOffset To, string[] RecordingIds);
public sealed record RecordingExportStatus(string Id, string State, int Files, int CheckedFiles, int Percent, long Bytes, string? Error, DateTimeOffset? Expires);

// Private, short-lived exports. Only catalogue IDs cross the API boundary; originals are read-only.
public sealed class RecordingExportService(Store store, Paths paths, ILogger<RecordingExportService> logger) : BackgroundService
{
    sealed class Job(string owner, RecordingExportInput input)
    {
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly string Owner = owner;
        public readonly RecordingExportInput Input = input;
        public readonly CancellationTokenSource Cancellation = new();
        public string State = "queued";
        public int Checked, Percent;
        public long Bytes;
        public string? Error;
        public DateTimeOffset? Expires;
    }
    readonly object gate = new();
    readonly Dictionary<string, Job> jobs = new();
    readonly Channel<Job> queue = Channel.CreateBounded<Job>(4);
    readonly string directory = Path.Combine(paths.Data, "recording-exports");
    string Folder(Job job) => Path.Combine(directory, job.Id);
    string Output(Job job) => Path.Combine(Folder(job), "recordings.mkv");
    static RecordingExportStatus Status(Job job) => new(job.Id, job.State, job.Input.RecordingIds.Length, job.Checked, job.Percent, job.Bytes, job.Error, job.Expires);
    Job Owned(string id, string owner) => jobs.TryGetValue(id, out var job) && job.Owner == owner && !(job.Expires <= DateTimeOffset.UtcNow)
        ? job : throw new KeyNotFoundException("ไม่พบไฟล์ที่เตรียมไว้ หรือไฟล์หมดอายุแล้ว กรุณาเตรียมใหม่");

    public RecordingExportStatus Create(string owner, RecordingExportInput input)
    {
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(input.Camera) || input.To <= input.From || input.RecordingIds is not { Length: > 0 }
            || input.RecordingIds.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("เลือกกล้อง ช่วงเวลา และผลค้นหาที่ต้องการดาวน์โหลด");
        store.Camera(input.Camera);
        input = input with { RecordingIds = input.RecordingIds.Distinct(StringComparer.Ordinal).ToArray() };
        lock (gate)
        {
            if (jobs.Values.Any(j => j.Owner == owner && j.State is "queued" or "checking" or "merging"))
                throw new InvalidOperationException("กำลังเตรียมไฟล์ก่อนหน้า กรุณารอหรือกดยกเลิก");
            if (jobs.Count >= 8) throw new InvalidOperationException("มีไฟล์ที่เตรียมไว้เต็มแล้ว กรุณายกเลิกไฟล์เดิมหรือลองใหม่ภายหลัง");
            var job = new Job(owner, input);
            if (!queue.Writer.TryWrite(job)) throw new InvalidOperationException("คิวเตรียมไฟล์เต็ม กรุณาลองใหม่ภายหลัง");
            jobs.Add(job.Id, job);
            return Status(job);
        }
    }
    public RecordingExportStatus Get(string id, string owner) { lock (gate) return Status(Owned(id, owner)); }
    public FileStream Open(string id, string owner)
    {
        lock (gate)
        {
            var job = Owned(id, owner);
            if (job.State != "ready") throw new InvalidOperationException("ไฟล์ยังไม่พร้อมดาวน์โหลด");
            return new FileStream(Output(job), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
    }
    public void Cancel(string id, string owner)
    {
        lock (gate)
        {
            var job = Owned(id, owner);
            jobs.Remove(id); job.Cancellation.Cancel();
            if (job.State is "ready" or "error") Delete(job);
        }
    }
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(Work(stoppingToken), Cleanup(stoppingToken));
    async Task Work(CancellationToken stoppingToken)
    {
        await foreach (var job in queue.Reader.ReadAllAsync(stoppingToken))
        {
            using var ct = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, job.Cancellation.Token);
            ct.CancelAfter(TimeSpan.FromHours(6));
            try
            {
                ct.Token.ThrowIfCancellationRequested();
                lock (gate) job.State = "checking";
                var selected = job.Input.RecordingIds.ToHashSet(StringComparer.Ordinal);
                List<Recording> files = [];
                // Read every result page, preserving the same oldest-first search order.
                for (int offset = 0; ; offset += 1000)
                {
                    ct.Token.ThrowIfCancellationRequested();
                    var batch = store.RecordingRange(job.Input.Camera, job.Input.From, job.Input.To, offset);
                    files.AddRange(batch.Where(r => selected.Contains(r.Id)));
                    if (batch.Count < 1000) break;
                }
                if (files.Count != selected.Count) throw new InvalidOperationException("ผลค้นหาบางไฟล์ถูกลบหรือไม่อยู่ในช่วงเวลานี้ กรุณาค้นหาใหม่");
                long sourceBytes = 0;
                foreach (var file in files)
                {
                    if (!File.Exists(file.Path)) throw new InvalidOperationException("ไม่พบไฟล์ต้นฉบับบางไฟล์ กรุณาค้นหาใหม่");
                    sourceBytes = checked(sourceBytes + new FileInfo(file.Path).Length);
                }
                Directory.CreateDirectory(Folder(job));
                var drive = new DriveInfo(Path.GetPathRoot(directory)!);
                if (drive.AvailableFreeSpace < sourceBytes * 1.1 + 512 * 1024 * 1024)
                    throw new InvalidOperationException("พื้นที่ชั่วคราวบนเซิร์ฟเวอร์ไม่พอสำหรับรวมไฟล์ กรุณาลดช่วงเวลา");
                string? signature = null; double seconds = 0;
                foreach (var file in files)
                {
                    var json = new StringBuilder();
                    await Run(paths.Ffprobe, ["-v", "error", "-protocol_whitelist", "file", "-show_entries", "stream=codec_type,codec_name,profile,width,height,pix_fmt,sample_rate,channels,channel_layout,time_base:format=duration", "-of", "json", file.Path], line => json.AppendLine(line), ct.Token);
                    using var probe = JsonDocument.Parse(json.ToString());
                    var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
                    if (streams.Count(s => s.GetProperty("codec_type").GetString() == "video") != 1 || streams.Any(s => s.GetProperty("codec_type").GetString() is not ("video" or "audio")))
                        throw new InvalidOperationException("รูปแบบไฟล์ต้นฉบับไม่รองรับการรวม กรุณาดาวน์โหลดแยกไฟล์");
                    var current = JsonSerializer.Serialize(streams);
                    if (signature is not null && signature != current)
                        throw new InvalidOperationException("ชนิดภาพหรือเสียงของคลิปไม่ตรงกัน กรุณาเลือกช่วงที่ใช้รูปแบบเดียวกัน หรือดาวน์โหลดแยกไฟล์");
                    signature = current;
                    var duration = double.Parse(probe.RootElement.GetProperty("format").GetProperty("duration").GetString()!, CultureInfo.InvariantCulture);
                    if (!double.IsFinite(duration) || duration <= 0) throw new InvalidOperationException("ไฟล์ต้นฉบับมีระยะเวลาไม่ถูกต้อง");
                    seconds += duration;
                    lock (gate) job.Checked++;
                }
                var manifest = Path.Combine(Folder(job), "input.ffconcat");
                await File.WriteAllTextAsync(manifest, "ffconcat version 1.0\n" + string.Concat(files.Select(r => "file " + QuotePath(r.Path) + "\n")), new UTF8Encoding(false), ct.Token);
                lock (gate) job.State = "merging";
                var partial = Path.Combine(Folder(job), "output.partial");
                await Run(paths.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-f", "concat", "-safe", "0", "-protocol_whitelist", "file", "-i", manifest,
                    "-map", "0:v:0", "-map", "0:a?", "-c", "copy", "-map_metadata", "-1", "-map_chapters", "-1", "-avoid_negative_ts", "make_zero", "-progress", "pipe:1", "-nostats", "-f", "matroska", partial], line =>
                {
                    if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line[12..], out var time))
                        lock (gate) job.Percent = Math.Clamp((int)(time / (seconds * 10000)), 0, 99);
                }, ct.Token);
                if (new FileInfo(partial).Length == 0) throw new InvalidOperationException("รวมไฟล์ไม่สำเร็จ");
                lock (gate)
                {
                    ct.Token.ThrowIfCancellationRequested();
                    File.Move(partial, Output(job));
                    job.Bytes = new FileInfo(Output(job)).Length;
                    job.State = "ready"; job.Percent = 100; job.Expires = DateTimeOffset.UtcNow.AddHours(1);
                }
            }
            catch (OperationCanceledException)
            {
                lock (gate) { job.State = "error"; job.Error = "ยกเลิกหรือหมดเวลาเตรียมไฟล์ กรุณาลองใหม่หรือลดช่วงเวลา"; job.Expires = DateTimeOffset.UtcNow.AddMinutes(10); }
            }
            catch (Exception e)
            {
                // Never expose FFmpeg stderr, filesystem paths, or private footage metadata.
                lock (gate) { job.State = "error"; job.Error = e is InvalidOperationException ? e.Message : "อ่านหรือรวมไฟล์ไม่สำเร็จ ตรวจสอบไฟล์ต้นฉบับ พื้นที่ว่าง และสิทธิ์บนเซิร์ฟเวอร์"; job.Expires = DateTimeOffset.UtcNow.AddMinutes(10); }
                logger.LogWarning("Recording export {Id} failed ({Type})", job.Id, e.GetType().Name);
            }
            finally { lock (gate) if (job.State != "ready") Delete(job); }
        }
    }
    public static string QuotePath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(['\r', '\n', '\0']) >= 0) throw new InvalidOperationException("เส้นทางไฟล์ต้นฉบับไม่รองรับการรวม");
        return "'" + path.Replace('\\', '/').Replace("'", "'\\''") + "'";
    }
    static async Task Run(string executable, string[] arguments, Action<string> output, CancellationToken ct)
    {
        using var process = new Process { StartInfo = new(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);
        ct.ThrowIfCancellationRequested(); process.Start();
        try
        {
            using var job = ProcessJob.Attach(process);
            using var cancel = ct.Register(() => { try { process.Kill(true); } catch { } });
            // Drain both pipes continuously, with bounded memory and no logging of private paths.
            // Error-level diagnostics invalidate the output even if FFmpeg returns success.
            // Normal AAC boundary DTS adjustments are warnings; let the muxer normalize them.
            var errors = Task.Run(async () => { var buffer = new char[4096]; bool any = false; while (await process.StandardError.ReadAsync(buffer, ct) > 0) any = true; return any; }, CancellationToken.None);
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line) output(line);
            await process.WaitForExitAsync(ct); var hasErrors = await errors;
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || hasErrors) throw new InvalidOperationException("อ่านหรือรวมวิดีโอไม่สำเร็จ อาจมีไฟล์เสียหรือไฟล์ถูกลบระหว่างเตรียม กรุณาค้นหาใหม่");
        }
        finally { try { if (!process.HasExited) process.Kill(true); } catch { } }
    }
    async Task Cleanup(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            lock (gate)
            {
                foreach (var job in jobs.Values.Where(j => j.Expires <= DateTimeOffset.UtcNow).ToArray()) { Delete(job); jobs.Remove(job.Id); job.Cancellation.Dispose(); }
                // Revisit orphan files after an abrupt IIS exit, including files too new at startup.
                try
                {
                    if (Directory.Exists(directory)) foreach (var folder in Directory.EnumerateDirectories(directory))
                        if (Guid.TryParseExact(Path.GetFileName(folder), "N", out _) && !jobs.ContainsKey(Path.GetFileName(folder)) && Directory.GetLastWriteTimeUtc(folder) < DateTime.UtcNow.AddHours(-7))
                            Directory.Delete(folder, true);
                }
                catch (IOException) { logger.LogWarning("Temporary recording export cleanup will be retried"); }
                catch (UnauthorizedAccessException) { logger.LogWarning("Temporary recording export cleanup denied"); }
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
    void Delete(Job job)
    {
        try { if (Directory.Exists(Folder(job))) Directory.Delete(Folder(job), true); }
        catch (IOException) { logger.LogWarning("Temporary export {Id} cleanup will be retried after restart", job.Id); }
        catch (UnauthorizedAccessException) { logger.LogWarning("Temporary export {Id} cleanup denied", job.Id); }
    }
}
