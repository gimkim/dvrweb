# Deploy Motion Service routing on the NAS

Recorded 2026-12-21 18:06:40 +07:00 Bangkok. The user requested a pull and deployment of updated components. Main fast-forwarded from 0bccf86 to 271702d. The new [routing change](2026-12-21_17-57-22_motion-service-routing.md) adds optional HTTPS Motion/Human analysis and local fallback. The installed dependency updates were on a separate branch. Built an isolated archive of main with GimDvr.csproj and WebRtcService.cs from c1dde17 to retain the installed SQLite packages and MediaMTX version reporting. No tracked application source edits.

SDK 10.0.405 published the web, MotionService and worker under artifacts/nas-271702d. The worker used a separate intermediate directory after concurrent test restore interfered with RID assets. Core passed 83 checks and Node passed syntax and four admin checks. RemoteChecks passed 11 handler checks and two HTTPS integration checks on the final unmodified run. Earlier integration attempts hit the 35-second fixture deadline and the short cooldown assertion.

Backed up six files in C:\Users\tatsa\web-setup\GimDvr\backup-271702d-20261221. Deployed GimDvr.dll, PDB, static asset manifest, wwwroot/app.js and its gzip and Brotli variants to C:\Users\tatsa\web\dvrcam using app_offline.htm from 18:05:11 to 18:05:24 Bangkok. Verified all six SHA256 hashes. DLL SHA256 B33214AACF4EBC2616FDF6864F2463F6B958CA60E361F6A4DAD45D9C695499B6. The restart may interrupt recording. IIS HTTPS health returned 200 and 1.14.0. MediaMTX reported three ready H.264/G.711 paths. No browser or device test.

The NAS runs the IIS recorder. The optional worker and separate MotionService builds are staged only. No remote target or credentials were supplied and no remote processing was configured. No Git push.

The user subsequently confirmed configuring the service and requested stopping tests. Three post-restart sessions had advancing MOV segments. MKV finalization was still pending at the last observation. See [2026-12-21_18-09-24_motion-routing-status.md](2026-12-21_18-09-24_motion-routing-status.md).
