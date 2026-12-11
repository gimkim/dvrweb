using GimDvr;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;

// Synthetic media and a loopback-only backend. Never opens production or a browser.
var root = Path.GetFullPath(Path.Combine("artifacts", "export-checks-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
Directory.CreateDirectory(root);
var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Dvr:DataRoot"] = Path.Combine(root, "data") }).Build();
var paths = new Paths(config, new Env(root));
var store = new Store(paths, DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(paths.Data, "keys"))));
store.SaveCamera(new Camera { Id = "export", Name = "Fixture", Host = "192.168.255.254", Enabled = false }, "fixture-only");
store.SaveCamera(new Camera { Id = "other", Name = "Other", Host = "192.168.255.253", Enabled = false }, "fixture-only");
store.SaveUser(null, new("export-one", "viewer", true, "fixture-one"));
store.SaveUser(null, new("export-two", "viewer", true, "fixture-two"));
int passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
async Task<string> Run(string executable, params string[] arguments)
{
    using var p = new Process { StartInfo = new(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true } };
    foreach (var a in arguments) p.StartInfo.ArgumentList.Add(a);
    p.Start(); var output = p.StandardOutput.ReadToEndAsync(); var errors = p.StandardError.ReadToEndAsync();
    await p.WaitForExitAsync(); if (p.ExitCode != 0) throw new Exception(await errors); return await output;
}
var originals = Path.Combine(root, "clips 'ไทย"); Directory.CreateDirectory(originals);
var start = DateTimeOffset.Parse("2026-10-25T10:00:00+07:00");
List<string> sources = [];
for (int i = 0; i < 3; i++)
{
    var file = Path.Combine(originals, $"{i} clip's.mp4"); sources.Add(file);
    await Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", $"color=c={new[] { "red", "green", "blue" }[i]}:size=160x90:rate=10", "-f", "lavfi", "-i", $"sine=frequency={440 + i * 100}:sample_rate=16000", "-t", "1", "-c:v", "libx264", "-preset", "ultrafast", "-g", "10", "-c:a", "aac", "-y", file);
    store.AddRecording(new("clip-" + i, "export", "Fixture", file, start.AddMinutes(i), 1, new FileInfo(file).Length));
}
var hashes = sources.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
for (int i = 0; i < 1001; i++)
{
    var file = Path.Combine(originals, "page-" + i.ToString("D4") + ".mp4"); File.Copy(sources[0], file);
    store.AddRecording(new("page-" + i.ToString("D4"), "export", "Fixture", file, start.AddHours(1).AddSeconds(i), 1, 100));
}
var foreign = Path.Combine(originals, "foreign.mp4"); File.Copy(sources[0], foreign);
store.AddRecording(new("foreign", "other", "Other", foreign, start, 1, 100));
var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
using var server = new Process { StartInfo = new("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
foreach (var a in new[] { typeof(Store).Assembly.Location, "--urls", $"http://127.0.0.1:{port}", "--environment", "Development", "--contentRoot", root, "--Dvr:DataRoot", paths.Data, "--Dvr:MediaOwner", "worker", "--Dvr:Ffmpeg", "ffmpeg", "--Dvr:Ffprobe", "ffprobe" }) server.StartInfo.ArgumentList.Add(a);
server.Start(); var serverLog = server.StandardOutput.ReadToEndAsync(); var serverErrors = server.StandardError.ReadToEndAsync();
HttpClient Client() { var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/gimdvr/"), Timeout = TimeSpan.FromSeconds(30) }; c.DefaultRequestHeaders.Add("X-DVR-Request", "1"); return c; }
using var one = Client(); using var two = Client(); using var anonymous = Client();
try
{
    for (int i = 0; ; i++)
    {
        try { using var health = await one.GetAsync("health"); if (health.IsSuccessStatusCode) break; } catch (HttpRequestException) { }
        if (i > 100 || server.HasExited) throw new Exception("Fixture server failed: " + (server.HasExited ? await serverLog + await serverErrors : "startup timeout"));
        await Task.Delay(100);
    }
    foreach (var (client, username, password) in new[] { (one, "export-one", "fixture-one"), (two, "export-two", "fixture-two") })
    { using var login = await client.PostAsJsonAsync("api/login", new { username, password }); login.EnsureSuccessStatusCode(); }
    var input = new RecordingExportInput("export", start.AddSeconds(-1), start.AddMinutes(3), ["clip-2", "clip-0", "clip-1", "clip-1"]);
    foreach (var request in new[] { new HttpRequestMessage(HttpMethod.Post, "api/recording-exports") { Content = JsonContent.Create(input) }, new HttpRequestMessage(HttpMethod.Get, "api/recording-exports/unknown"), new HttpRequestMessage(HttpMethod.Delete, "api/recording-exports/unknown"), new HttpRequestMessage(HttpMethod.Get, "api/recording-exports/unknown/download") })
    { using var response = await anonymous.SendAsync(request); Check(response.StatusCode == HttpStatusCode.Unauthorized, "anonymous " + request.Method + " export rejected"); }
    async Task<RecordingExportStatus> Create(RecordingExportInput value)
    { using var response = await one.PostAsJsonAsync("api/recording-exports", value); response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<RecordingExportStatus>())!; }
    async Task<RecordingExportStatus> Finish(string id)
    {
        for (int i = 0; i < 600; i++)
        { var status = (await one.GetFromJsonAsync<RecordingExportStatus>("api/recording-exports/" + id))!; if (status.State is "ready" or "error") return status; await Task.Delay(50); }
        throw new Exception("Export timed out");
    }
    var created = await Create(input);
    foreach (var request in new[] { new HttpRequestMessage(HttpMethod.Get, "api/recording-exports/" + created.Id), new HttpRequestMessage(HttpMethod.Get, "api/recording-exports/" + created.Id + "/download"), new HttpRequestMessage(HttpMethod.Delete, "api/recording-exports/" + created.Id) })
    { using var response = await two.SendAsync(request); Check(response.StatusCode == HttpStatusCode.NotFound, "another user cannot " + request.Method + " owned export"); }
    var ready = await Finish(created.Id); if (ready.State != "ready") Console.WriteLine(JsonSerializer.Serialize(ready)); Check(ready.State == "ready" && ready.Files == 3 && ready.CheckedFiles == 3 && ready.Percent == 100, "complete export deduplicates IDs and becomes ready");
    var merged = Path.Combine(root, "merged.mkv");
    using (var response = await one.GetAsync("api/recording-exports/" + created.Id + "/download"))
    { response.EnsureSuccessStatusCode(); Check(response.Content.Headers.ContentType?.MediaType == "video/x-matroska" && response.Content.Headers.ContentDisposition!.ToString().Contains(".mkv"), "download is an MKV attachment"); await File.WriteAllBytesAsync(merged, await response.Content.ReadAsByteArrayAsync()); }
    using (var request = new HttpRequestMessage(HttpMethod.Get, "api/recording-exports/" + created.Id + "/download"))
    { request.Headers.Range = new(0, 31); using var response = await one.SendAsync(request); Check(response.StatusCode == HttpStatusCode.PartialContent && (await response.Content.ReadAsByteArrayAsync()).Length == 32, "ready MKV supports byte-range downloads"); }
    using var probe = JsonDocument.Parse(await Run("ffprobe", "-v", "error", "-show_streams", "-show_format", "-of", "json", merged));
    Check(probe.RootElement.GetProperty("format").GetProperty("format_name").GetString()!.Contains("matroska") && probe.RootElement.GetProperty("streams").GetArrayLength() == 2, "real output contains Matroska video and audio");
    string[] FrameHashes(string output) => output.Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(',')[^1].Trim()).ToArray();
    List<string> expected = [];
    foreach (var file in sources) expected.AddRange(FrameHashes(await Run("ffmpeg", "-v", "error", "-i", file, "-map", "0:v", "-f", "framemd5", "-")));
    var actual = FrameHashes(await Run("ffmpeg", "-v", "error", "-i", merged, "-map", "0:v", "-f", "framemd5", "-"));
    Check(expected.SequenceEqual(actual) && actual.Length == 30, "all decoded frames match originals in chronological order, including timestamp gaps");
    await Run("ffmpeg", "-v", "error", "-xerror", "-ss", "1.5", "-i", merged, "-t", "0.5", "-f", "null", "-");
    Check(true, "merged audio/video decodes and seeks across clip boundaries");
    Check(sources.Select((f, i) => hashes[i].SequenceEqual(SHA256.HashData(File.ReadAllBytes(f)))).All(x => x), "source media hashes remain unchanged");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + created.Id)) cancel.EnsureSuccessStatusCode();
    Check(!Directory.Exists(Path.Combine(paths.Data, "recording-exports", created.Id)), "deleting ready export removes only its temporary directory");
    var paged = await Create(input with { From = start.AddHours(1), To = start.AddHours(2), RecordingIds = ["page-0000", "page-1000"] });
    var pageStatus = await Finish(paged.Id); if (pageStatus.State != "ready") Console.WriteLine(JsonSerializer.Serialize(pageStatus)); Check(pageStatus.State == "ready", "backend resolves selected results beyond the first 1000 rows");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + paged.Id)) cancel.EnsureSuccessStatusCode();
    foreach (var bad in new[] { input with { RecordingIds = ["foreign"] }, input with { RecordingIds = ["not-present"] }, input with { From = start.AddDays(1), To = start.AddDays(2) } })
    { var job = await Create(bad); Check((await Finish(job.Id)).State == "error", "wrong camera, missing ID or out-of-range recording fails without partial download"); using var cancel = await one.DeleteAsync("api/recording-exports/" + job.Id); }
    var badVideo = Path.Combine(originals, "different.mp4");
    await Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "color=size=320x180:rate=10", "-t", "1", "-c:v", "libx264", "-y", badVideo);
    store.AddRecording(new("different", "export", "Fixture", badVideo, start.AddMinutes(2), 1, 100));
    var mixed = await Create(input with { RecordingIds = ["clip-0", "different"] }); var failed = await Finish(mixed.Id);
    Check(failed.State == "error" && failed.Error!.Contains("ไม่ตรงกัน") && !Directory.Exists(Path.Combine(paths.Data, "recording-exports", mixed.Id)), "incompatible streams report an honest error and remove partial work");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + mixed.Id)) cancel.EnsureSuccessStatusCode();
    var silent = await Create(input with { RecordingIds = ["different"] });
    Check((await Finish(silent.Id)).State == "ready", "video-only recordings export without requiring an audio track");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + silent.Id)) cancel.EnsureSuccessStatusCode();
    var hevc = Path.Combine(originals, "hevc.mp4");
    await Run("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "color=size=160x90:rate=10", "-t", "1", "-c:v", "libx265", "-x265-params", "log-level=error:pools=1", "-y", hevc);
    var hevc2 = Path.Combine(originals, "hevc2.mp4"); File.Copy(hevc, hevc2);
    store.AddRecording(new("hevc", "export", "Fixture", hevc, start, 1, 100)); store.AddRecording(new("hevc2", "export", "Fixture", hevc2, start.AddMinutes(1), 1, 100));
    var hevcJob = await Create(input with { RecordingIds = ["hevc2", "hevc"] });
    Check((await Finish(hevcJob.Id)).State == "ready", "historical HEVC recordings can be combined with compatible HEVC clips");
    var hevcOutput = Path.Combine(root, "hevc.mkv"); await File.WriteAllBytesAsync(hevcOutput, await one.GetByteArrayAsync("api/recording-exports/" + hevcJob.Id + "/download"));
    using (var hevcProbe = JsonDocument.Parse(await Run("ffprobe", "-v", "error", "-show_streams", "-of", "json", hevcOutput)))
        Check(hevcProbe.RootElement.GetProperty("streams")[0].GetProperty("codec_name").GetString() == "hevc", "HEVC export preserves the original codec");
    await Run("ffmpeg", "-v", "error", "-xerror", "-i", hevcOutput, "-f", "null", "-");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + hevcJob.Id)) cancel.EnsureSuccessStatusCode();
    var broken = Path.Combine(originals, "broken.mp4"); await File.WriteAllTextAsync(broken, "not a recording");
    store.AddRecording(new("broken", "export", "Fixture", broken, start, 1, 15));
    var brokenJob = await Create(input with { RecordingIds = ["clip-0", "broken"] });
    Check((await Finish(brokenJob.Id)).State == "error" && !Directory.Exists(Path.Combine(paths.Data, "recording-exports", brokenJob.Id)), "corrupt input never exposes a partial success download");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + brokenJob.Id)) cancel.EnsureSuccessStatusCode();
    store.AddRecording(new("missing-file", "export", "Fixture", Path.Combine(originals, "absent.mp4"), start, 1, 100));
    var absent = await Create(input with { RecordingIds = ["missing-file"] });
    Check((await Finish(absent.Id)).Error!.Contains("ต้นฉบับ"), "retained catalogue row with missing source fails clearly");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + absent.Id)) cancel.EnsureSuccessStatusCode();
    var longJob = await Create(input with { From = start.AddHours(1), To = start.AddHours(2), RecordingIds = Enumerable.Range(0, 1001).Select(i => "page-" + i.ToString("D4")).ToArray() });
    using (var duplicate = await one.PostAsJsonAsync("api/recording-exports", input)) Check(duplicate.StatusCode == HttpStatusCode.BadRequest, "one pending export per user bounds resource use");
    using (var cancel = await one.DeleteAsync("api/recording-exports/" + longJob.Id)) cancel.EnsureSuccessStatusCode();
    for (int i = 0; i < 100 && Directory.Exists(Path.Combine(paths.Data, "recording-exports", longJob.Id)); i++) await Task.Delay(50);
    using (var response = await one.GetAsync("api/recording-exports/" + longJob.Id)) Check(response.StatusCode == HttpStatusCode.NotFound && !Directory.Exists(Path.Combine(paths.Data, "recording-exports", longJob.Id)), "cancellation terminates active work and removes private temporary files");
    foreach (var invalid in new[] { input with { To = input.From }, input with { RecordingIds = [] } })
    { using var response = await one.PostAsJsonAsync("api/recording-exports", invalid); Check(response.StatusCode == HttpStatusCode.BadRequest, "invalid export request rejected"); }
    Console.WriteLine($"{passed} export checks passed. Evidence: {root}");
}
finally { if (!server.HasExited) { server.Kill(true); await server.WaitForExitAsync(); } await File.WriteAllTextAsync(Path.Combine(root, "server.log"), await serverLog + await serverErrors); }

sealed class Env(string root) : IWebHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development"; public string ApplicationName { get; set; } = "ExportChecks";
    public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot"); public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = root; public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
