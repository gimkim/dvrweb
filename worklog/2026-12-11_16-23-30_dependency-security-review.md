# Dependency security review

2026-12-11 16:23:30 +07:00. Recorded the results of a read-only dependency audit. Track ASP.NET Core 10.0.16 servicing, MediaMTX fixes for GHSA-wfrm-qvx9-vhqc and CVE-2026-144967, patched FFmpeg builds including the CVE-2026-125211 fix, and patched native SQLite. The package audit did not flag the managed GimDVR project on the configured feed. Native tools require separate version and advisory checks.

After updating, validate live, finalized recording, playback, and export paths. No vulnerability reproduction, application patch, build, or deployment was performed for this review.
