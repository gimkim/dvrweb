"""Offline artifact checks; no emulator, native initialization or camera/network access."""
from pathlib import Path
import hashlib
import struct
import zipfile

root = Path(__file__).resolve().parents[1]
dependencies = root / "artifacts" / "native-android-deps"
passed = 0
def check(value, name):
    global passed
    if not value:
        raise AssertionError(name)
    passed += 1
    print("PASS " + name)

aar = dependencies / "webrtc.aar"
check(hashlib.sha256(aar.read_bytes()).hexdigest() == "1872dda4e3bf7d6ea6f7c6e11861332081c57081a1e62fc82fab72415c69c84c", "WebRTC150.7871.04 exact Maven artifact SHA256")
with zipfile.ZipFile(aar) as archive:
    for abi, machine in (("arm64-v8a", 183), ("armeabi-v7a", 40), ("x86_64", 62)):
        data = archive.read("jni/" + abi + "/libjingle_peerconnection_so.so")
        check(data[:4] == b"\x7fELF" and data[5] == 1 and struct.unpack_from("<H", data, 18)[0] == machine, abi + " correct little-endian ELF machine")
        if data[4] == 2:
            offset = struct.unpack_from("<Q", data, 32)[0]
            size, count = struct.unpack_from("<HH", data, 54)
            headers = [struct.unpack_from("<IIQQQQQQ", data, offset + i*size) for i in range(count)]
            loads = [(p[2], p[3], p[7]) for p in headers if p[0] == 1]
        else:
            offset = struct.unpack_from("<I", data, 28)[0]
            size, count = struct.unpack_from("<HH", data, 42)
            headers = [struct.unpack_from("<IIIIIIII", data, offset + i*size) for i in range(count)]
            loads = [(p[1], p[2], p[7]) for p in headers if p[0] == 1]
        page_size = 16384 if data[4] == 2 else 4096
        check(loads and all(a >= page_size and (v-o) % page_size == 0 for o, v, a in loads), abi + " every PT_LOAD supports" + str(page_size//1024) + "KiB pages")
    manifest = archive.read("AndroidManifest.xml").decode()
    check('android:minSdkVersion="21"' in manifest and "uses-permission" not in manifest, "upstream manifest adds no camera/microphone permission")
with zipfile.ZipFile(dependencies / "gimdvr-rtc-api.jar") as archive:
    public_classes = {p for p in archive.namelist() if p.endswith(".class")}
    check(public_classes == {"net/gimgim/nativeplayer/RtcView.class", "net/gimgim/nativeplayer/RtcListener.class"}, "only narrow Android/string/byte-array API is bound")
with zipfile.ZipFile(dependencies / "gimdvr-rtc.jar") as archive:
    check("net/gimgim/nativeplayer/RtcView$Observer.class" in archive.namelist(), "full Java implementation is packaged separately")
for name, digest in (("webrtc-NOTICES.txt", "d1f9382c6878ac024155fd6d44a5977329108bb8b0a01cea40e4a2f1d7de252e"), ("webrtc-sdk-LICENSE.txt", "e6b282fe6c0fb353928923470457f31b44cbab203effd60c0cde4a5bb96c8aec")):
    check(hashlib.sha256((dependencies / name).read_bytes()).hexdigest() == digest, name + " pinned redistribution notices")
print(str(passed) + " native dependency checks passed.")
