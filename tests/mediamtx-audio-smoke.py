"""Pinned gateway + synthetic media integration; no browser, camera, or production traffic."""
import json
import re
import shutil
import socket
import subprocess
import sys
import time
import urllib.request
import urllib.error
from pathlib import Path

gateway_root = Path(sys.argv[1] if len(sys.argv) > 1 else "artifacts/mediamtx").resolve()
root = Path("artifacts") / ("mediamtx-audio-" + time.strftime("%Y%m%d-%H%M%S"))
root.mkdir(parents=True)
ffmpeg = shutil.which("ffmpeg")
assert ffmpeg, "FFmpeg is required"


def port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


api_port, http_port, peer_port, rtsp_port = [port() for _ in range(4)]
api = f"http://127.0.0.1:{api_port}"
whep = f"http://127.0.0.1:{http_port}"
config = {
    "logLevel": "warn", "api": True, "apiAddress": f"127.0.0.1:{api_port}",
    "rtsp": True, "rtspAddress": f"127.0.0.1:{rtsp_port}", "rtspTransports": ["tcp"], "rtmp": False, "hls": False, "srt": False, "moq": False,
    "webrtc": True, "webrtcAddress": f"127.0.0.1:{http_port}",
    "webrtcLocalUDPAddress": f"127.0.0.1:{peer_port}", "webrtcLocalTCPAddress": f"127.0.0.1:{peer_port}",
    "webrtcIPsFromInterfaces": False, "webrtcAdditionalHosts": ["127.0.0.1"],
    "authInternalUsers": [{"user": "any", "pass": "", "ips": ["127.0.0.1"], "permissions": [{"action": "read", "path": ""}, {"action": "api", "path": ""}, {"action": "publish", "path": "~^camera-[0-9]+$"}]}],
    "paths": {"~^camera-[0-9]+$": {}},
}
config_dir = root / "gateway-config"
config_dir.mkdir()
config_file = config_dir / "mediamtx.json"
config_file.write_text(json.dumps(config))


def request(url, method="GET", body=None, content_type="application/json"):
    return urllib.request.urlopen(urllib.request.Request(url, data=body, method=method, headers={"Content-Type": content_type}), timeout=15)


def ready_tracks(name):
    for _ in range(100):
        with request(api + "/v3/paths/list") as response:
            paths = json.load(response)["items"]
        found = next((p for p in paths if p["name"] == name and p.get("ready")), None)
        if found:
            return found
        time.sleep(.1)
    raise RuntimeError("Synthetic input not ready: " + name)


def offer():
    session = ["v=0", "o=- 1 1 IN IP4 127.0.0.1", "s=-", "t=0 0", "a=group:BUNDLE 0 1"]
    shared = ["c=IN IP4 0.0.0.0", "a=recvonly", "a=rtcp-mux", "a=ice-ufrag:test1234", "a=ice-pwd:testPasswordForSynthetic123456", "a=fingerprint:sha-256 " + ":".join(["AA"] * 32), "a=setup:actpass"]
    video = ["m=video 9 UDP/TLS/RTP/SAVPF 96", "a=mid:0"] + shared + ["a=rtpmap:96 H264/90000", "a=fmtp:96 packetization-mode=1;profile-level-id=42e01f;level-asymmetry-allowed=1", "a=rtcp-fb:96 nack", "a=rtcp-fb:96 nack pli"]
    audio = ["m=audio 9 UDP/TLS/RTP/SAVPF 111 0 8", "a=mid:1"] + shared + ["a=rtpmap:111 opus/48000/2", "a=fmtp:111 minptime=10;useinbandfec=1", "a=rtpmap:0 PCMU/8000", "a=rtpmap:8 PCMA/8000"]
    return "\r\n".join(session + video + audio + [""]).encode()


log = open(root / "gateway.log", "w")
gateway = subprocess.Popen([str(gateway_root / "mediamtx.exe"), str(config_file.resolve())], stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW)
sources, sessions = [], []
try:
    for _ in range(60):
        try:
            with request(api + "/v3/config/global/get") as response:
                assert response.status == 200
            break
        except Exception:
            time.sleep(.1)
    else:
        raise RuntimeError("Gateway did not start")
    print("PASS isolated pinned MediaMTX starts with loopback-only signaling/control", flush=True)
    # An in-memory change would be lost if sibling status writes reload the file.
    with request(api + "/v3/config/global/patch", "PATCH", b'{"logLevel":"info"}') as response:
        assert response.status in (200, 204)
    for _ in range(8):
        temp = root / "camera.json.tmp"
        temp.write_text("{}")
        temp.replace(root / "camera.json")
        time.sleep(.15)
    with request(api + "/v3/config/global/get") as response:
        assert json.load(response)["logLevel"] == "info"
    print("PASS status writes outside the gateway directory do not reload configuration", flush=True)
    for name, audio in [("camera-1", True), ("camera-2", False)]:
        fixture = root / (name + ".mkv")
        args = [ffmpeg, "-hide_banner", "-loglevel", "warning", "-re", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=15"]
        if audio:
            args += ["-re", "-f", "lavfi", "-i", "sine=frequency=700:sample_rate=8000"]
        args += ["-map", "0:v:0"]
        if audio:
            args += ["-map", "1:a:0"]
        args += ["-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-tune", "zerolatency", "-profile:v", "baseline", "-bf", "0", "-g", "15", "-c:a", "pcm_alaw", str(fixture)]
        subprocess.run(args, stdout=log, stderr=log, check=True, timeout=15)
        url = f"rtsp://127.0.0.1:{rtsp_port}/{name}"
        publish = ["-map", "0:v:0", "-map", "0:a:0?", "-c", "copy", "-f", "fifo", "-fifo_format", "rtsp",
                   "-format_opts", "rtsp_transport=tcp:pkt_size=1200", "-queue_size", "120",
                   "-drop_pkts_on_overflow", "1", "-attempt_recovery", "1", "-recover_any_error", "1",
                   "-recovery_wait_time", "1", "-restart_with_keyframe", "1", url]
        sources.append(subprocess.Popen([ffmpeg, "-v", "error", "-re", "-stream_loop", "-1", "-i", str(fixture), *publish],
                                        stdout=log, stderr=log, creationflags=subprocess.CREATE_NO_WINDOW))
        info = ready_tracks(name)
        (root / (name + "-path.json")).write_text(json.dumps(info, indent=2))
        assert "H264" in info["tracks"], info
        assert ("G711" in info["tracks"]) == audio, info
        try:
            with request(whep + "/" + name + "/whep", "POST", offer(), "application/sdp") as response:
                answer = response.read().decode()
                assert response.status == 201 and "H264/90000" in answer, answer
                sessions.append(whep + response.headers["Location"])
        except urllib.error.HTTPError as error:
            raise RuntimeError(name + " WHEP rejected: " + error.read().decode()) from error
        (root / (name + "-answer.sdp")).write_text(answer)
        audio_section = next(("m=" + s for s in answer.split("m=") if s.startswith("audio ")), "")
        if audio:
            assert re.search(r"(?m)^m=audio [1-9]\d* ", audio_section) and "PCMA/8000" in audio_section and "a=sendonly" in audio_section, answer
            print("PASS original G.711 A-law publishes by RTSP copy and negotiates WebRTC PCMA", flush=True)
        else:
            # Pinned MediaMTX inserts an empty PCMU track for browser compatibility.
            # Keeping PCMU in the offer avoids rejecting otherwise valid video.
            assert "PCMU/8000" in audio_section and "opus/48000/2" not in audio_section, answer
            print("PASS source with no audio still negotiates H264 plus gateway compatibility track", flush=True)
    for url in sessions:
        with request(url, "DELETE") as response:
            assert response.status == 200
    sessions.clear()
    print("PASS both allocated WHEP sessions close; evidence: " + str(root), flush=True)
finally:
    for url in sessions:
        try:
            request(url, "DELETE").close()
        except Exception:
            pass
    for source in sources:
        source.terminate()
        source.wait(timeout=5)
    gateway.terminate()
    gateway.wait(timeout=5)
    log.close()
