# Android remembered session until revoke/signout

- Recorded 2026-11-14 07:16:10 +07:00 (Asia/Bangkok), during the current request. Investigation began around 07:11; this is not an invented user-message time.
- Request: native Android loses login after about one day; retain it until revoked or explicitly signed out.

## Findings and change

Native2.0.0 already sends rememberDevice=true; the old server issues a 10-year ticket for that flag and a 14-day sliding ticket otherwise. Code alone does not prove why this phone lost login after one day. No phone, account ticket, camera or production auth flow was inspected. Do not describe the report as a proven one-day expiry setting.

Server1.13.1 uses a persistent remembered ticket with ExpiresUtc=DateTimeOffset.MaxValue (year9999) and AllowRefresh=false, avoiding any idle/day cutoff and MaxValue sliding arithmetic overflow. Remember marker is added without removing the existing account stamp; the existing per-request enabled/account/stamp validation still rejects revocation, password/role changes or disabled/deleted accounts. Ordinary web login retains its existing14-day/sliding policy. Signout clears the client cookie as before; this is not a new per-device token registry.

Authenticated POST /api/session/remember upgrades an existing valid ticket, so the native app can migrate without saving or requesting a password. Already-remembered tickets are left alone. Invalid/revoked tickets cannot use the upgrade endpoint. Native2.0.1/code7 calls it after /me on restore and stores any replacement ticket in the existing Android Keystore AES-GCM vault. New login still requests rememberDevice. SharedPreferences Commit replaces asynchronous Apply for ticket writes/removal: persistence must finish before the operation succeeds. Connectivity failures preserve the saved ticket;401 clears it and signout clears it even on network failure. Existing authEpoch race guards remain.

Files: src/GimDvr/RememberedSession.cs, Program.cs; Android DvrApi.cs, SessionVault.cs, csproj; NativeCoreChecks plus new SessionChecks; README/index APK link and agent notes. Package/signing identity unchanged. Existing unrelated audio/export/native changes were preserved.

## Validation before deployment

-108 native core checks passed, including existing401/403/auth-generation races, remembering flag, ticket migration across a fresh API instance and offline restore preservation. Early fixture failures came from the new authenticated remember call; fixture handlers were updated to allow that call while preserving their actual denial cases.
-10 checks using actual ASP.NET cookie middleware on a loopback-only synthetic server passed: year9999 cookie, no sliding renewal, retained stamp, validity after1/30/365/additional10950 days, rejected revoked principal, signout deletion and signed-out401. No production or camera connection.
- Release server publish and signed Android build passed. Final APK/package/hash and NAS scoped deployment evidence will be appended after checks.

## Boundaries

No physical Android/emulator/browser/production API session flow run. Simulated clock tests establish middleware policy, not actual phone persistence over elapsed days. Existing expired/revoked sessions require one login after update; a valid saved ticket can upgrade automatically. Clearing app data, uninstalling, losing its Keystore or deleting server Data Protection keys can still require login. No passwords or real session cookies/tokens were read or recorded; no live NAS SQLite over SMB.

## Final package and NAS file deployment

Signed APK2.0.1/code7: 29,560,170 bytes; SHA256 `13A06B0C226215EFF058495736AF9F3689368EADB3E3C4389718CD3662C12E5A`. Existing certificate SHA256 `992eba9d4164190f04f805a60e30770c16e29987628ae667a08cde9f230a341b` retained; apksigner v2/v3 verification passed. Package net.gimgim.gimdvr, min API26, all3 ABIs and upstream license assets retained. zipalign16KiB and every PT_LOAD in22 packaged64-bit native libraries passed. Android build log has no warning/error lines. Evidence: artifacts/android-session-build.log and native-session-apk-verification.json.

NAS deployment began2026-11-14 07:17:34.876 +07, owned app_offline07:17:35.128, copied07:17:48.780, removed owned marker07:17:48.792. Backup: `\\gimkim-nas\C\Users\tatsa\web-setup\GimDvr\backup-persistent-session-20261114-071733`. Only GimDvr.dll/PDB, wwwroot/index.html and new wwwroot/downloads/GimDVR-2.0.1.apk were copied; old APKs retained. Every copied file hash verified. New server DLL SHA256 `5E57F4AB6EFDCADF9C57165EFF642DCC6578424316743DE87621CF933695BA21`; index SHA256 `D7BF03CAD0601044E631C7F8751310228D810068D95799A8E4974B6701B334F5`. Index differed only by APK version from NAS baseline before deployment. Production appsettings and web.config hashes unchanged. No direct DB/keys/config/recording/camera-setting writes. App stop/restart was bounded for DLL replacement; no camera restart. Receipt: artifacts/session-deployment-result.json, backup/source baselines in session-deployment-plan.json.

Native108 checks and actual-cookie-middleware10 checks passed;118 total. Server Release publish passed. No production auth/HTTP/browser flow or physical phone execution was used to verify deployment. Download file was verified on NAS, not through an authenticated phone install. Agent notes/root notes and download links updated; old worklogs retained. No commit/push performed.
