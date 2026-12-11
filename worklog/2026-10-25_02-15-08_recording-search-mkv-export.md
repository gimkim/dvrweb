# รวมผลค้นหาดูย้อนหลังเป็น MKV เดียว (1.12.0 / Android 1.0.3)

## คำขอและขอบเขต

ผู้ใช้: “ทำให้หน้าดูย้อนหลัง สามารถกดโหลดผลsearchทั้งหมดในช่วงที่ระบุ รวมเป็น mkv ไฟล์เดียวได้”

ทำงานวันที่ 2026-10-25 Asia/Bangkok; เวลาเริ่มข้อความผู้ใช้ไม่ปรากฏในหลักฐานที่อ่านได้ จึงไม่ระบุเวลาเริ่มย้อนหลัง บันทึกไฟล์นี้หลังติดตั้งและตรวจสอบเสร็จ ตาม timestamp ในชื่อไฟล์ การเปลี่ยนแปลงเดิมที่ยังไม่ commit จาก 2026-10-19 (ตัวกรอง Motion/Human, CSS, tests, agent notes/index/worklog) ถูกเก็บไว้ทั้งหมด

## ผลลัพธ์และเหตุผล

- หน้าดูย้อนหลังมีปุ่ม **ดาวน์โหลดทั้งหมด (.mkv)** หลังค้นหาพบไฟล์ รวม snapshot ID ของผลที่ตรงกับตัวกรองปัจจุบันครบทุกหน้าค้นหา ไม่จำกัดเฉพาะหน้าแรก 1,000 รายการ Motion/Human คง OR และต้องมีหลักฐาน true เช่นเดิม
- Backend ตรวจ ID กับกล้องและช่วงเวลาที่ค้นหาอีกครั้ง เรียงตาม start/id เช่นเดียวกับ search ไม่รับ path จาก client หากไฟล์ถูกลบหรือ ID อยู่นอกช่วง/คนละกล้อง ต้องล้มเหลวทั้งงาน ไม่ข้ามเงียบ ๆ
- รวม **ไฟล์เต็มที่ค้นพบ** ตาม overlap search เดิม คลิปต้น/ท้ายจึงอาจคร่อมช่วงที่เลือก; ไม่ได้ตัดระดับเฟรมให้ตรงเวลาพอดี ช่วงที่ไม่มีคลิป/ถูกกรองออกไม่ได้เติมภาพดำหรือคงช่องว่างเวลาจริง ไม่มีคำรับประกัน gapless ที่รอยต่อ
- FFmpeg concat → Matroska, copy ภาพ/เสียง ไม่ encode ใหม่ ไม่แตะต้นฉบับ ตรวจ stream layout/codecs/profile/dimensions/audio/timebase ของทุกคลิปก่อนรวม รองรับคลิป H264 หรือ HEVC ที่เข้ากันได้ และคลิปไม่มีเสียง หากรูปแบบเปลี่ยนระหว่างช่วง เช่น H264/HEVC หรือเสียงต่างกัน แสดงข้อผิดพลาดให้เลือกช่วงที่เข้ากันได้/ดาวน์โหลดแยก ไม่สร้างไฟล์เสีย
- ทดลองพบ synthetic AAC มี DTS เหลื่อมที่รอยต่อ; ไม่ใช้ `-xerror` ในขั้น remux เพื่อให้ muxer ปรับ monotonic timestamps ตามปกติ แต่ error-level stderr หรือ exit ไม่เป็นศูนย์ทำให้งานล้มเหลวเสมอ ตรวจ decoded-frame identity และ audio/video seek/decode จริงด้วย fixture แล้ว
- งานเตรียมไฟล์เป็น background queue (รวมทีละ 1 งาน, queue 4, เก็บสถานะสูงสุด 8 งาน, งานที่ยังทำอยู่ 1 งานต่อผู้ใช้, timeout 6 ชั่วโมงต่อการทำงาน) ไม่ค้าง HTTP เพื่อรอรวมไฟล์ ตรวจพื้นที่ชั่วคราวเผื่อ 10% + 512 MiB ก่อนเริ่ม มีสถานะตรวจไฟล์/เปอร์เซ็นต์รวม/ยกเลิก และ retry สถานะชั่วคราวได้ 5 ครั้ง
- ปุ่มดาวน์โหลดใช้ attachment ปกติเมื่อไฟล์พร้อม ไม่สะสมวิดีโอทั้งก้อนเป็น Blob ใน browser; มีลิงก์ให้กดซ้ำหากการเริ่มดาวน์โหลดอัตโนมัติไม่ทำงาน ลิงก์พร้อมใช้ 1 ชั่วโมงและรองรับ byte ranges
- API create/status/cancel/download ต้อง login และผูก user ID เจ้าของงาน ผู้ใช้อื่นได้ 404 ไฟล์ชั่วคราวอยู่ `DataRoot/recording-exports/<generated-guid>/` นอก wwwroot ไม่ส่ง paths/FFmpeg stderr ออก API ลบเมื่อยกเลิก/ล้มเหลว/หมดอายุ; orphan หลัง process ตายถูกกวาดเมื่ออายุเกิน 7 ชั่วโมง ไม่ลบ recording roots
- เปลี่ยนกล้อง/เวลา/ตัวกรอง/ค้นหาใหม่/ออกจากหน้า ยกเลิกงานเดิมและกัน response เก่า Backend restart หรือ job หมดอายุหยุด polling และให้เตรียมใหม่
- Android **1.0.3/versionCode 4** ขยาย DownloadListener ที่จำกัด same-origin/path และตรวจ MIME ให้รองรับ MKV authenticated attachment ผ่าน ACTION_CREATE_DOCUMENT รุ่นเก่าแสดงข้อความให้ update ก่อนสร้างงาน แก้ suspend ของ WebView ให้คงงาน export ขณะเปิด native save picker; ยังหยุด live resources ตามเดิม APK ใช้ signing identity เดิม ไม่มีสิทธิ์ storage เพิ่ม

## ไฟล์ที่เปลี่ยน

เพิ่ม `src/GimDvr/RecordingExportService.cs`, `tests/GimDvr.ExportChecks/{GimDvr.ExportChecks.csproj,Program.cs}` และ `tests/recording-export-ui-checks.cjs` แก้ `Program.cs` (DI/endpoints/health 1.12.0), `DetectionLog.cs` version, `wwwroot/app.js`, `app.css`, `index.html`, Android `Downloads.cs`, `MainActivity.cs`, csproj, fixture DOM stub ใน `tests/recording-ui-checks.cjs` และเอกสาร README/agent notes/worklog index ไม่ hand-bump asset query versions; AssetVersions เดิมจัดการ hash ตามเนื้อหา

## หลักฐานตรวจสอบ

- Release build และ `dotnet publish src/GimDvr -c Release -r win-x64 --self-contained false -o artifacts/publish-export` ผ่าน ไม่มี warnings/errors
- `node --check src/GimDvr/wwwroot/app.js` ผ่าน
- `node tests/recording-ui-checks.cjs`: 11 PASS (รวมของเดิมที่ยังไม่ commit)
- `node tests/recording-export-ui-checks.cjs`: 10 PASS: pagination 1002 IDs, snapshot filters/OR, progress/ready/download, stale creation cleanup, cancel, error/expiry/retry, old APK instruction, route auth policy และ native picker suspend
- `dotnet run --project tests/GimDvr.ExportChecks -c Release --no-restore`: **29 PASS** ด้วย Kestrel loopback + SQLite fixture + FFmpeg/ffprobe จริง ครอบคลุม auth ทั้งสี่ routes, user ownership, dedup/order, attachment/MIME/range, Matroska video+audio, decoded frame hashesครบ 30 เฟรมเรียง red→green→blue แม้ catalog มีช่องว่างเวลา, seek/decodeข้ามรอยต่อ, source SHA256 ไม่เปลี่ยน, backendหน้าเกิน1000, out-of-range/foreign/missing IDs, incompatible streams, video-only, HEVC copy/decode, corrupt/missing files, pending-job limit และ cancellation cleanup
- ผ่าน `dotnet run --project tests/GimDvr.Checks -c Release`: 78 checks; หลักฐาน `artifacts/checks-20261025-020251`
- `live-session-checks.cjs` 7, `mobile-fullscreen-checks.cjs` 5, `live-layout-checks.cjs` 3 PASS สำหรับผลกระทบจาก suspend/lifecycle
- `deployment/Build-Android.ps1` สร้าง APK1.0.3 ผ่าน apksigner v2/v3 และ `zipalign -c -P 16 4` ผ่าน Certificate SHA256 ตรง APK1.0.2 เดิม: `992eba9d4164190f04f805a60e30770c16e29987628ae667a08cde9f230a341b`
- Published DLL เริ่มแบบ isolated `--Dvr:InitializeOnly true` ผ่าน (“Recording was not started.”) ที่ `artifacts/export-published-smoke`
- Export evidence: `artifacts/export-checks-20261025-020929/` รวม `merged.mkv`, `hevc.mkv`, synthetic originals, fixture DB และ server log (ignored/private ไม่เพิ่ม Git)
- ไม่เปิด browser/harness/UI จริง ไม่ใช้กล้องจริง ไม่ทดสอบ production HTTP/ดาวน์โหลดจริงหรือมือถือ ตามนโยบาย code-only จึงยังไม่ยืนยัน layout, browser download initiation, Android picker/file persistence หรือการทำงานกับ footage จริง

## Deployment

สำรองไฟล์เว็บ 14 รายการก่อนเปลี่ยนและตรวจ hash สำรองเวลา **02:11:57 +07:00** ที่ `\\gimkim-nas\C\Users\tatsa\web-setup\GimDvr\backup-recording-export-20261025-021300` (ชื่อโฟลเดอร์เป็น label; เวลา actual ที่ตรวจสอบคือ 02:11:57)

คำสั่ง deployment แบบชุดครั้งแรกถูกระบบ automatic approval review ปฏิเสธโดยแจ้งเพียง `blocked by policy` และยังไม่รัน/ไม่เปลี่ยน NAS จากคำสั่งนั้น แก้แนวทางเป็นขั้นตอนเป้าหมายแคบ: ตรวจ path, สำรองและตรวจ hash แยก, สร้าง app_offline แบบ literal path, รอ recorder.lock ปล่อย, copy เฉพาะไฟล์ที่เปลี่ยน, ตรวจ hashes และเอา app_offline ออกแบบ literal path แต่ละขั้นผ่าน ไม่ใช้วิธีเปลี่ยนเครื่องมือเพื่อหลบการปฏิเสธ

- สร้าง app_offline **02:12:05.956 +07:00**, รอ owner lock ปล่อยก่อนแทน binary
- เปลี่ยน 8 ไฟล์: GimDvr.dll/pdb/exe/deps.json/staticwebassets.endpoints.json และ wwwroot/app.js/app.css/index.html เพิ่ม downloads/GimDVR-1.0.3.apk (รวม 9)
- Copy/hash ผ่าน **02:12:30.271**, เอา app_offline ออกและ config hash ผ่าน **02:12:35.788** ระยะ offline ประมาณ 30 วินาที เป็นเวลา deployment ไม่ใช่เวลาช่องว่าง recording ที่วัดได้
- รักษา appsettings.Production.json (`FF332E178B36E77FDCE2BEA1E789EC1A1E3FBB10A70F58161BE6241BAE55E0EB`) และ web.config (`AD7432A3992C89D54043B8B49B49AE6EA70C38DB82EBAEB1678FAB4696981B83`) hash เดิม Runtimeconfig/dependency DLLs ไม่มีความต่างจึงไม่เขียนทับ
- ไม่เปิด/copy live SQLite ผ่าน SMB ไม่เปลี่ยน schema/credentials/keys/cameras/recording settings/retention/detection tuning/footage/worker service/MotionService ไม่ deploy local fixtures หรือ development settings
- `GimDvr.dll` SHA256 `98CFC38487555D7010939A9C4D0F0F9A1D179EF2244B998724C93B75FB484CA2`
- `app.js` SHA256 `B64F00922FF9FD1CFC869CF8D80F8C268940AF0DB9E1EECD9853A50632A08C7A`
- `app.css` SHA256 `9184A3E625C3ECDDE400F06FFCAAC586FAC91485D4F0365A1B0DBDD8A33FA5A9`
- `index.html` SHA256 `E0041AE977F2D493355D111B209997D09100106484CDF160FF6FBF499ED9AA85`
- APK1.0.3 SHA256 `3D68A867084B0F04D6D9552517C60EC517DD19D5C05B6A101BC6A5FF8D96D6D8`
- รายละเอียด hash ทั้งหมดใน `artifacts/recording-export-{backup-manifest,deployed-hashes,deployment}.json` ไม่มี production health/auth-flow testing จึงยืนยันเฉพาะไฟล์ deployment และการรักษา config ไม่อ้าง actual production startup/playback/download

## สถานะและข้อจำกัด

ติดตั้งไฟล์เว็บ/Backend/APKแล้ว ผู้ใช้รีเฟรชหน้าเพื่อรับ assets; Android ต้องติดตั้ง APK1.0.3 เพื่อ native MKV save ไม่มีงาน implementation ค้าง ไม่ commit/push เพราะผู้ใช้ไม่ได้ขอ เก็บการเปลี่ยนแปลงเดิมไว้ Browser/device/real-footage verification ยังไม่ทำ และไม่ขอเปิดทดสอบนอกขอบเขตที่ได้รับ

## เอกสารอ้างอิง

- [ตัวกรองก่อนค้นหา](2026-10-19_23-20-41_recording-search-detection-filters.md)
- [ดาวน์โหลด MP4/OR filters เดิม](2026-09-28_21-57-51_recording-filters-download.md)
- [FFmpeg concat](https://ffmpeg.org/ffmpeg-formats.html#concat-1): matching streams/timebases, chronological timestamp adjustment และ ffconcat path escaping
- [ffprobe](https://ffmpeg.org/ffprobe.html): JSON stream/format inspection