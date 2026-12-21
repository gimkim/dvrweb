# Checkout and local deployment verification

Recorded at 2026-12-11 16:37:34 +07:00 in Asia/Bangkok. The user requested a checkout, a project explanation, and the deployment paths on this machine. The link label named WebGallery and its destination was gimkim/dvrweb. The workspace was an empty Git repository named DvrWeb, so the link destination was used for the checkout.

Configured origin as https://github.com/gimkim/dvrweb.git and checked out main tracking origin/main. Both refs resolved to 67aeedd0b52b606409761a7d26c855994f3cb9b7 before adding this worklog. The application code was not edited or rebuilt.

GIMKIM-NAS has the production web publish at C:\Users\tatsa\web\dvrcam. Its web.config loads GimDvr.dll in-process. The DLL SHA256, 2CDBD522C9FA69ACBBE096342C37D7D1AECAE019636F09130EA33DFD2CDC13E8, matches the corrected server 1.14.0 production receipt. DLL metadata identifies source commit f973541. The Android 2.1.0 APK is present under wwwroot\downloads. The documented IIS application path is /gimdvr and the pool is DVR. The current account was denied read access to IIS server configuration, so the binding and pool name were not independently enumerated.

Production configuration points to C:\Users\tatsa\web-data\GimDvr for SQLite, keys, and runtime state. IIS services and worker processes were live. A w3wp process was the parent of MediaMTX and of the FFmpeg processes identified in the three current camera status files. The heartbeat and camera statuses updated around 16:36 +07:00. The active manifests point to the three camera subfolders under O:\DVR. All three had finalized MKV files written at 16:36 +07:00. The recorder runs under IIS based on the process tree. Windows service GimDvrRecorder was not registered, although worker binaries are present at C:\Users\tatsa\web-workers\GimDvr. Deployment backups are located at C:\Users\tatsa\web-setup\GimDvr. The installed FFmpeg tools are under C:\Users\tatsa\web-tools.

The separate WebGallery publish was found at C:\Users\tatsa\web\imagegallery via WebGallery.dll and web.config. Its running state and IIS binding were not verified. No production web UI, playback or device test was performed. No deployment, service change, recording change, or Git push occurred. Only this worklog and its index entry were added to the checkout.

Related evidence is documented in [the MKV production worklog](2026-12-09_15-22-15_camera-mkv-production.md).
