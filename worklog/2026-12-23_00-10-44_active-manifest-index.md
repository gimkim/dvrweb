# Recording catalog stalled after 23:57

Recorded 2026-12-23 00:10:44 +07:00 Bangkok. User reported MOV captures only and missing web history since yesterday at 23:57. See [the earlier observation of stale sizes](2026-12-22_14-23-57_front-side-recovery.md).

At 00:07:01 on GIMKIM-NAS, all three cameras were running. Directory entries for the open FFmpeg CSVs showed 23:57 and lengths 26468, 12536 and 31112. Opening those files showed lengths 26954, 13022 and 31598, nine more finished rows each. The recorder skipped the files based on stale cached lengths. Reading them refreshed metadata and the running recorder remuxed the backlog. This was independent of date rollover.

Changed src/GimDvr/MediaService.cs to use the active writer's manifest path, check length on an open file handle every scan, and read only the newly appended snapshot up to a complete newline. Closed sessions keep the inexpensive directory check and full recovery scan. Existing remux, catalog insertion, staging cleanup and retention rules are unchanged. Added a stale FileInfo, open writer, interrupted row and repeat scan regression in tests/GimDvr.Checks/Program.cs. Core fixture passed 87 checks.

Published from c01106f plus the local fix using .NET SDK 10.0.405. Backed up DLL and PDB to C:\Users\tatsa\web-setup\GimDvr\backup-manifest-fix-20261223 and replaced only those files at C:\Users\tatsa\web\dvrcam from 00:10:07 to 00:10:18 +07. SHA256 E82CCDB820BB0D8A562E2F8A77890AF3AA3718651B22F6CAA8F79962CACCAE4F. Startup health HTTP 200. Camera inputs ready again at 00:10:26. Restart may have briefly interrupted recording. No browser or device playback test.

Read-only SQLite and file comparison at 00:10:26 found all 40 completed manifest entries from 23:57 in the original sessions present as MKVs and catalog paths (Garage 14, Side 13, Front door 13). No manual DB edits. New session checks do not read active CSVs so verification cannot refresh their metadata.

2026-12-23 00:13:40 +07:00 FFmpeg-inclusive fixture passed 91 checks. First startup scan finished around 00:13:11. At 00:13:34 all three cameras had three new MKVs each in the SQLite catalog without manual access to open CSVs. FFprobe on the third MKV from each confirmed H.264 and PCM A-law, durations 60.152, 60.682 and 60.115 seconds for Garage, Front door and Side. All three gateway paths ready with rising counters. No Git push.
