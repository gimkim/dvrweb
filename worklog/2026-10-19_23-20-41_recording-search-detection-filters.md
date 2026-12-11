# Motion/Human filters beside recording date/time

Deployment 2026-10-19 23:20:41 +07:00; recorded 23:21 +07:00 (Asia/Bangkok). User requests Motion and Human filters beside recording date/time, selectable before results arrive.

Moved checkboxes from the generated results summary into the date/time search fieldset in `src/GimDvr/wwwroot/app.js`. Bind change handlers when rendering the search form. Selecting a camera reveals/enables date/time and detection filters together. Selections survive search, date resets, camera changes and empty results. Changing filters during a pending request applies the latest choice when results arrive. Existing client-side positive-evidence filtering, OR semantics, metadata refresh and filtered playlist navigation remain. Desktop uses the shared wrapping time toolbar; narrow screens keep both checkboxes together in a full-width group. Updated `app.css` for compact checkbox sizing and touch targets.

Validation: JavaScript syntax passed; all 11 code-only recording UI checks passed. Extended `tests/recording-ui-checks.cjs` covers availability before results, changes during pending search, filtering returned results and persistence across search/date resets. Existing checks cover unknown exclusion, OR semantics, downloads, filtered playback and stale refresh cancellation. `git diff --check` passed. No backend build needed. No real browser, device or production HTTP testing under the established policy; rendered layout remains unverified.

Deployed only `wwwroot/app.js` and `wwwroot/app.css` to `\\gimkim-nas\C\Users\tatsa\web\dvrcam`. Verified deployed files matched committed source baseline before editing. Backup: `\\gimkim-nas\C\Users\tatsa\web-setup\GimDvr\backup-recording-search-filters-20261019-232041`. Source/deployed SHA256 matched:

- app.js: `50E13A266E04774D0876D7D1DE2BDC0978086C685F78495A1183058B5ED9CEF8`
- app.css: `CD84DC6498629E24195CF05A27BE26978CD99AD0BFFA37A7FA40D6FBCBF12F6C`

No app restart, backend/worker/APK rebuild, camera changes, database access or external configuration changes. AssetVersions content hashes refresh shared web/Android assets on page reload. No remaining implementation work; browser/device behavior untested. Updated AGENT_NOTES.md and worklog/README.md. Source changes remain uncommitted.

Related: [progressive search](2026-09-28_22-03-05_progressive-recording-search.md), [filters/downloads](2026-09-28_21-57-51_recording-filters-download.md).
