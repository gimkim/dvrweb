# Motion Service สำหรับ DVRWeb

DVRWeb เก็บไฟล์ต้นฉบับ คิวงาน และผลตรวจไว้บน NAS เมื่อเปิดใช้บริการ ระบบจะส่งไฟล์ที่บันทึกเสร็จแล้วทั้งคลิป (MKV หรือ MP4 รวมเสียงถ้ามี) ผ่าน HTTPS ไปยังเครื่องที่กำหนด โดยไม่ส่งข้อมูลเข้าสู่ระบบกล้องหรือ path บน NAS ให้เลือกเครื่องที่เชื่อถือได้และจำกัดการเข้าถึงเฉพาะ NAS

## ติดตั้งบนเครื่องประมวลผล Windows

1. ใช้ .NET 10 และ FFmpeg เตรียม runtime จากโฟลเดอร์ repo ด้วย PowerShell สคริปต์ใช้ Python launcher พร้อม Python 3.10 และ pip เพื่อติดตั้งแพ็กเกจสำหรับ embedded Python 3.11 แยกต่างหาก
2. สร้างโฟลเดอร์ข้อมูลนอกเว็บ จำกัดสิทธิ์ให้บัญชีบริการและผู้ดูแล สร้าง service.json ตามตัวอย่างด้านล่าง เปลี่ยน ApiKey เป็นคีย์สุ่มใหม่ เช่น ผลจากคำสั่ง PowerShell 7 นี้ เก็บคีย์ไว้ใช้ตอนตั้งค่า Admin
3. Publish แล้วเปิดผ่าน IIS ที่มี .NET 10 Hosting Bundle และใบรับรอง HTTPS ที่ NAS เชื่อถือ หรือใช้ Kestrel ที่ตั้งค่า HTTPS แล้ว กำหนด Motion__DataRoot ใน environment ของ process ก่อนเริ่มบริการให้ตรงกับโฟลเดอร์ที่มี service.json

```powershell
dotnet publish src/MotionService -c Release -o C:\Apps\MotionService
.\deployment\Prepare-MotionRuntime.ps1 -Destination C:\DvrData\MotionService\runtime -Ffmpeg C:\Tools\ffmpeg.exe
[Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

ตัวอย่าง C:\DvrData\MotionService\service.json

```json
{
  "Motion": {
    "ApiKey": "REPLACE_WITH_RANDOM_KEY",
    "DataRoot": "C:/DvrData/MotionService",
    "Device": "CUDA",
    "Decoder": "cuda"
  }
}
```

ตัวอย่างเริ่ม Kestrel ใน PowerShell เมื่อกำหนดใบรับรองไว้แล้ว

```powershell
$env:Motion__DataRoot = 'C:\DvrData\MotionService'
dotnet C:\Apps\MotionService\MotionService.dll --urls https://0.0.0.0:7443
```

## เปิดใช้งานบน NAS

อัปเดต GimDvr และ GimDvr.Worker ถ้าใช้ worker แยก ทั้งสองต้องใช้ฐานข้อมูลและโฟลเดอร์ keys เดียวกัน เก็บ runtime ตรวจจับของ NAS ไว้สำหรับสำรอง

ใน **Admin → ระบบและกิจกรรม → ตรวจ Motion / Human** กรอก URL เช่น `https://motion.example.lan:7443` หรือ `https://host/MotionService` สำหรับ IIS โดยไม่ต่อท้าย /health หรือ /analyze กรอก API Key ที่ตรงกับเครื่องประมวลผล ตั้งงานพร้อมกัน 1–16 งาน (เริ่มต้น 1) และเวลาลองใหม่ 1–3600 วินาที (เริ่มต้น 15) แล้วบันทึก ค่าจำนวนงานและความเร็วอ่านบน NAS ใช้แยกกัน การเปลี่ยนจำนวนงานมีผลกับงานถัดไป

เว้นช่องคีย์ว่างเพื่อใช้คีย์เดิมกับ URL เดิม เมื่อเปลี่ยน URL ให้ใส่คีย์อีกครั้ง ล้าง URL แล้วบันทึกเพื่อกลับไปตรวจบน NAS เท่านั้นและลบคีย์ออกจากการตั้งค่า ระบบเก็บคีย์ด้วย ASP.NET Data Protection ไม่ส่งคืนจาก API และไม่ใช้ URL จากไฟล์ detection-remote.json เก่า

## Routing and limits

The owner checks authenticated /health on activation (3 s timeout, ready protocol 1). A request failure, timeout or incomplete response sends the same clip to local analysis. While offline, one background check retries at the configured interval with one-second scheduling resolution. New work returns to the service after recovery. If both runtimes are unavailable, jobs stay pending. Shutdown cancellation leaves interrupted recordings pending.

Up to 16 concurrent jobs share one persistent Python process and one YOLOX session. Each active clip owns an FFmpeg subprocess and separate motion and sampling state. The single inference thread accepts at most one outstanding frame per clip. The deployed ONNX model has a fixed batch size of one. CUDA decoding still uses temporary GPU memory per active decoder. Excess uploads receive 429. Each job streams into a generated temporary file outside the web root, removed after processing. FFmpeg identifies the container from its contents. Limits are 256 MiB, 180 seconds of declared video, 110 seconds on the service and 120 seconds on the client. All endpoints require a bearer key. The client disables redirects and uses normal TLS validation unless Dvr:DetectionRemoteCertificateSha256 explicitly pins an unexpired certificate. Update the pin when rotating a pinned certificate.

## CUDA and CPU

Remote person detection uses the official YOLOX-tiny ONNX model (COCO person class0), BGR CHW416x416 letterbox input, objectness*person score, two consecutive scores>=0.60. Motion algorithm,2fps frame sampling,1fps active/5second idle inference are shared with NAS. ONNX Runtime1.23.2 tries CUDA, including a warm inference; startup or inference failure retries CPU. CPU inference uses2threads. Remote FFmpeg tries CUDA decoding, then single-thread software decode if no frames are produced. No artificial4x read pacing on remote; NAS fallback retains its4x cap. `Motion:Device=CPU` and `Motion:Decoder=cpu` can force all-CPU operation for diagnostics.

Remote results carry `remote-yolox-tiny-v1`; NAS results retain `nas-person-v1` (Intel person-detection-retail-0013). These are different models and scores/accuracy need not agree. Existing detections are not overwritten or reclassified. Device/decoder/version remain in SQLite and logs. Sampling/negative labels retain the previous limitations; human accuracy has not been validated against private footage.

Primary model/runtime references: [YOLOX ONNX model and input contract](https://github.com/Megvii-BaseDetection/YOLOX/tree/main/demo/ONNXRuntime), [ONNX Runtime CUDA loading and compatibility](https://onnxruntime.ai/docs/execution-providers/CUDA-ExecutionProvider.html). Model SHA256: `427CC366D34E27FF7A03E2899B5E3671425C262EA2291F88BB942BC1CC70B0F7`.

NAS logs include remote_status, remote_complete and remote_fallback to existing detection JSONL. MotionService logs engine readiness/device, process lifecycle, job result and total elapsed time under DataRoot/logs, with the same bounded rotation. No upload bytes, paths or secrets in diagnostic entries.

## Code-only validation

`tests/GimDvr.RemoteChecks`: injected HTTP handlers exercise readiness, upload, failure, recovery, cancellation, incomplete output and TLS pinning. `tests/motion-service-integration.py <runtime>` launches separate loopback fixtures with synthetic footage, actual CUDA and forced CPU/software decoding, authentication/type/size/duration guards, invalid clip handling and temporary-file cleanup. Run `dotnet publish src/MotionService -o artifacts/motion-release` and `dotnet run --project tests/GimDvr.RemoteChecks -- artifacts/motion-release/MotionService.dll` on Windows to test the actual HTTPS host, shared process and SQLite queue with simulated detector responses. None of these checks contacts the production service/cameras. NAS local fallback pipeline is covered by existing DetectionChecks. Performance from synthetic blank video is not a real-camera capacity benchmark.

## การอัปเดตรุ่นตรวจคลิปเก่า

หลัง publish ให้อัปเดต MotionService.dll, Detection/detect.py, Detection/shared_detector.py และ Detection/onnx_person.py จากชุดเดียวกัน แล้วเริ่มบริการใหม่ เว็บจะอ่านค่า capacity และ analysisRevision จาก /health ที่ยืนยันตัวตนแล้ว รุ่นเดิมส่งได้สูงสุด 4 งาน รุ่นใหม่รองรับ 16 งานตามจำนวนที่ผู้ดูแลตั้งไว้และทรัพยากรของเครื่อง ตัวตรวจบน NAS ยังตั้งได้ 1–4 งาน

เมื่อพบ analysisRevision 2 ครั้งแรก ระบบให้คลิปที่ตรวจไม่ครบและเคยลองครบจำนวนแล้วอีกหนึ่งครั้ง คลิปที่ข้อมูลภาพขาดหายหรือมีเฟรมไม่พอยังคงแสดงผลไม่ครบ
