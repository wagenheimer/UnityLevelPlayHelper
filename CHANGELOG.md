# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [3.11.0] - 2026-12-28

### Added
- keep trying to start LevelPlay, report why it stalls and recover expired ads

### Fixed
- keep the reward on a double tap and stop reporting device-side ad init stalls as errors

## [Unreleased]

### Added
- **LevelPlay init never gives up**: `LevelPlay.Init()` is called again after growing waits (30 s up to 5 min of play time) for the
  whole session, and at once when the network changes, the app resumes or `Initialize()` is called. Before, a stalled init was
  retried once and ads stayed off until the game was restarted (`LevelPlayHelper.Initialization.cs`).
- **Cause of a stalled init**: `ConnectivityProbe` checks the internet and the LevelPlay server, and `OnInitProblem`,
  `InitProblem`, the report and the overlay say if the player is offline, without internet, behind an ad blocker or if the SDK
  is stuck. No player data is sent. Turn it off with `checkConnectionWhenInitFails`.
- **Sentry reports**: with `io.sentry.unity` 4+ the cause is sent as a warning grouped by cause, and as an error only when the
  developer has to act (`Runtime/Sentry`). Opt out with `LEVELPLAYHELPER_DISABLE_SENTRY`.
- **Old ads are replaced** after `maxAdAgeMinutes` (55) without being shown, and on resume, so a player who leaves the game open
  for hours does not hit "Ad expired" (Unity Ads 52200, LevelPlay 628).
- **Expired rewarded ads recover**: another ad is loaded and shown within 8 s and the reward is kept, once per tap.
- Tests for all of the above (`Tests/Runtime`).

### Changed
- `OnAdClosed` for a rewarded ad waits up to 1 s when no reward arrived yet. Ads that paid the reward are not delayed.
- Loads go on every ~5 min after ten failures, and start over when the network changes, instead of stopping.
- Expired and capped ads are logged as warnings, and a capped ad (524, 530) is kept instead of being marked as failed.
- The console no longer logs an error after eight init failures; `OnInitProblem` covers it.
- `package.json` declares the built-in `com.unity.modules.unitywebrequest`.

### Fixed
- **Lost rewards**: a reward that arrived after `OnAdClosed`, or after a show timeout, was dropped. A second `ShowAd()` refused with
  630 also dropped the reward of the ad on screen.
- A rewarded request made inside `OnAdDisplayFailed` lost its callback.
- "Displayed" arriving after "closed" muted the game for up to 2 minutes.
- Time in the background counted as waiting for the SDK, and two init watchdogs could overlap and mark a fresh attempt as stalled.
- A double tap on a rewarded button dropped the reward (5770e2e).

## [3.10.1] - 2026-12-27

### Fixed
- missing ConsentGate check counts only foreground play time (#2)

## [3.10.0] - 2026-12-22

### Added
- `PrivacyChoiceButton`: drop it on the Options/Extras "Change my privacy choice" button. It reopens the consent dialog
  where ads are served and opens a fallback URL elsewhere, with no game code and no build-guard marker.

## Upgrading to 3.0.0 (breaking)

`com.wagenheimer.tracking` is now required and owns App Tracking Transparency; the helper's own ATT option is gone.

- **Removed:** `TrackingConfiguration`, the `trackingConfig` field and `LevelPlayHelper.TrackingConfig`
  (`requestAuthorization`, `usageDescription`), `LevelPlayHelper.PreTrackingPrompt`, `TrackingPackageBridge`, the
  helper's ATT request, its `NSUserTrackingUsageDescription` build processor (`LevelPlayTrackingBuildProcessor`) and
  the "App Tracking Transparency (iOS)" card in LevelPlay Manager > Ads & Privacy.
- **Auto-install:** an editor bootstrap adds `https://github.com/wagenheimer/UnityTracking.git#v0.8.0` when the
  package is missing or older than 0.5.0. The setup checker fails in that case and offers Install/Update.
- **Always gated:** `LevelPlay.Init()` waits for `TrackingConsent.IsResolved`; `InitializationGate` chaining with
  `ConsentGate` and project gates is unchanged. `TrackingState` / `OnTrackingAuthorizationCompleted` remain, read-only.
- **Migrate:** delete code that sets `TrackingConfig` or `PreTrackingPrompt` (no replacement in the helper); set the
  purpose string and when to ask in the tracking package (its settings asset and Tracking Checker). Re-save the `LevelPlayHelper` prefab
  so it drops the stale `trackingConfig` block (harmless if left).

## [3.9.1] - 2026-12-22

### Fixed
- log 'render process killed by the system' ad failures as warnings

## [3.9.0] - 2026-12-17

### Added
- checker reports paid mobile profiles without LEVELPLAYHELPER_NO_ADS
- LEVELPLAYHELPER_NO_ADS define for paid editions without ads

## [3.8.2] - 2026-12-15

### Fixed
- startup audit skips Editor-only scripts

## [3.8.1] - 2026-12-15

### Fixed
- startup audit ignores comments that mention retired dialogs

## [3.8.0] - 2026-12-15

### Added
- mandatory startup sequence (consent -> ATT), auto safe-moment, audit + build guard, AI rules

## [3.7.2] - 2026-12-14

## [3.7.1] - 2026-12-14

## [3.7.0] - 2026-12-14

### Added
- StartupModalCoordinator + StartupModalRequest + AppModalState (Runtime/Startup): one queue for startup modals (consent, terms, create player, rate) with priority, one at a time, only when no screen is loading (AppModalState.IsScreenBusy) and no other modal is open (AppModalState.IsModalOpen / ExternalModalOpen). Auto-created before the first scene (RuntimeInitializeOnLoadMethod).
- ConsentGate.deferToCoordinator (default on): the gate enqueues the consent dialog on the coordinator instead of opening it in Start(); falls back to the old behaviour when the coordinator is unavailable or the flag is off.
- Legacy migration: TermsPrivacyAccepted = 1 -> UserConsent = 1 on ConsentGate.Awake(), so players who accepted an old game-specific privacy dialog are not asked again.
- Setup checklist: "Consent gate waits for the startup coordinator" (fix turns deferToCoordinator on) and "Legacy terms/privacy dialog detected" (flags remaining TermsPrivacyAccepted usage).
## [3.6.2] - 2026-12-13

### Fixed
- retry a stalled SDK init once before reporting an error

### Changed
- docs: point Buy Me a Coffee link to profile

## [3.6.1] - 2026-12-12

### Changed
- docs: add Buy Me a Coffee link

## [3.6.0] - 2026-12-11

### Added
- show the debug overlay through the shared Debug Kit

## [3.5.1] - 2026-12-11

### Fixed
- debug overlay swallowed taps while rebuilding and threw with the new Input System only

## [3.5.0] - 2026-12-11

### Added
- several LevelPlay accounts per machine, each project linked to its own

## [3.4.1] - 2026-12-10

### Fixed
- avoid UIDocument assertion when the debug overlay is destroyed

## [3.4.0] - 2026-12-09

## [3.3.1] - 2026-12-09

### Added
- Setup checklist item "Firebase Analytics (Unity Ads optimization)" in Privacy & consent: reports whether
  `com.google.firebase.analytics` is installed, whether `Assets/google-services.json` and `Assets/GoogleService-Info.plist`
  exist, whether `LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT` is set, and lists the platforms that use Firebase (Android, iOS,
  Editor) and the ones that never do (Windows, macOS, Linux players).

## [3.3.0] - 2026-12-08

### Added
- Firebase Analytics consent bridge, never built for desktop players

## [Unreleased]

### Added
- Firebase Analytics consent bridge (`FirebaseAnalyticsConsent`, assembly `Wagenheimer.LevelPlayHelper.Firebase`): when
  `com.google.firebase.analytics` is installed it starts Firebase and keeps analytics collection off until
  `ConsentGate` has a "yes", and turns it off again on opt-out. Built only for iOS, Android and the Editor, so desktop
  players never call Firebase: on a sandboxed macOS app without an App Group, any Firebase call aborts the app at launch
  ("Firebase failed to create semaphore"). Turn it off with the `LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT` define.

## [3.2.1] - 2026-12-07

### Fixed
- compile without com.wagenheimer.tracking and install it instead of breaking the project

## [3.2.0] - 2026-12-07

### Added
- pause game audio while a full-screen ad is shown

## [3.1.3] - 2026-12-07

### Fixed
- log when LevelPlay replaces a loaded ad with another network

## [3.1.2] - 2026-12-07

### Fixed
- SDK init still missing while offline is a warning, not an error

## [3.1.1] - 2026-12-06

### Fixed
- skip the consent gate on platforms without ads

## [3.1.0] - 2026-12-05

### Added
- hide this debug overlay with the shared Wagenheimer switch

## [3.0.0] - 2026-12-04

### Added
- require com.wagenheimer.tracking and drop the helper's own ATT option

## [2.26.0] - 2026-12-03

### Added
- verify and one-click set up Unity Ads alongside ironSource

## [Unreleased]

### Added
- Unity Ads verification in the setup checker (Overview *Dashboard cross-check* and the LevelPlay Account tab): every
  rewarded/interstitial ad unit needs a live `unityAds` instance with a numeric Monetization Game ID (UUIDs and `8002xxxxx`
  MMP ids are errors), the same Game ID as the prefab, the `BP_<Format>_<Platform>` placement, and membership in the ad
  unit's mediation group; empty mediation groups are flagged too
- `androidUnityAdsGameId` / `iosUnityAdsGameId` on `LevelPlayHelper` (editor-only data) with a field in the Ad Units tab
- **Set up Unity Ads...**: plans, confirms, then fixes the Game ID on all Unity Ads instances in one PUT, creates the
  missing `UnityAds_Rewarded` / `UnityAds_Interstitial` bidders and adds ironSource + Unity Ads to the mediation groups
- `LevelPlayUnityAdsCommands.CheckAsync` / `PlanAsync` (dry run) / `SetupAsync` for `unity command script eval`
- API client: mediation groups (GET/PUT `levelPlay/groups/v4`), `appConfig1` / `instanceConfig1` / `groups` on instances

### Removed
- "Turn on ironSource + Unity Ads" and its eCPM rate field: it created non-bidding `LevelPlayHelper-<network>` instances
  without a Game ID or placement

## [2.25.0] - 2026-12-02

### Added
- one-click consent gate with built-in translations

## [2.24.0] - 2026-12-02

### Added
- redesign LevelPlay Manager around what is done, missing and next

## [2.23.0] - 2026-12-01

### Added
- hand ATT to the tracking package and re-find the helper after it is created

## [2.22.1] - 2026-11-28

### Changed
- chore: re-slot menu under Tools/Wagenheimer

## [Unreleased]

### Changed
- menu: the package's items now sit on a fixed alphabetical slot under **Tools ▸ Wagenheimer** (Package Hub first, Check for Updates last); internal order unchanged

## [2.22.0] - 2026-11-22

### Added
- per-network stats and test tools in the ads debug overlay

## [2.21.0] - 2026-11-21

## [2.20.0] - 2026-11-21

### Added
- iOS build step that writes the SKAdNetwork ids of Unity Ads, ironSource and the networks they bid with (82 ids) into
  `Info.plist` automatically. The list is compiled in (no build-time download, safe on offline build agents) and ids
  already present, for example from LevelPlay's own processor, are never duplicated

## [2.19.0] - 2026-11-21

### Added
- Show watchdog: if `ShowAd()` yields no displayed / failed / closed callback within 50 s of foreground time, the helper
  logs a full snapshot, raises `OnAdShowTimeout(format, report)` then `OnAdDisplayFailed(format, "show timeout")`
- Load watchdog: a load with no callback for 45 s is abandoned and retried (the loading flag no longer sticks forever)
- App lifecycle: retries stop while paused; resume restarts loading and the retry budget
- Offline handling: loads wait for network without burning the retry budget
- Per-format timeline (requested / displayed / closed, display latency, show/load timeouts, retries exhausted) and
  environment info (network, memory, app state) in `BuildDiagnosticReport(int logLines = 60)`

### Changed
- Load failures (no fill 509 included) are now **warnings**, not errors, so they stop flooding crash reporters
- Retry backoff is exponential with jitter (2 s .. 120 s) and capped at 10 attempts; after that loading pauses until a
  show request, app resume or `ForceReloadAds()`. SDK init and banner retries are bounded too
- LevelPlay error 629 (load while showing) no longer counts as a failure
- Rewarded/Interstitial/Banner callbacks tolerate null errors; every public event is raised through an isolated
  `Raise` so a throwing subscriber cannot skip the reload after close or the reward bookkeeping
- `IsAdReady()` / `ShowAd()` / `LoadAd()` native exceptions are caught and reported
- Rewarded ad object is destroyed with the helper (was only done for the interstitial)

## [2.18.0] - 2026-11-15

### Added
- OnAdLoadingChanged event while a full-screen ad is on its way

## [2.17.2] - 2026-11-15

### Fixed
- do not load ads while a full-screen ad is showing (LevelPlay error 629)

## [2.17.1] - 2026-11-12

### Changed
- chore: ignore Git Bash crash dumps (*.stackdump)

## [2.17.0] - 2026-10-29

## [2.16.0] - 2026-10-29

### Added
- `ConsentGate` component: persists the ad-consent answer in `PlayerPrefs`
  (`UserConsent`), pushes it to `SetUserConsent` and keeps `InitializationGate` closed
  until the player answers.
- `ConsentLocalization` asset with one entry per language and a required-language list.
- Standard runtime consent dialog built with UI Toolkit (no prefab, no localization
  package dependency): Accept / Decline plus optional privacy-policy and terms links.
  Every string comes from the localization asset, with English fallbacks.
- Setup checklist now finds the consent gate and fails when a required language is
  missing or has empty mandatory fields.
- Runtime debug overlay: new **CONSENT GATE** card with resolved/consent/stored state,
  `InitializationGate` status, localization asset + resolved language, missing
  translations, Grant / Deny / Reset / Show dialog, one-click preview of every
  language and a copyable consent report.

## [2.15.2] - 2026-10-29

### Changed
- docs: update install pin and version badge to the current release

## [2.15.1] - 2026-10-27

### Fixed
- keep the debug pill out of UI Toolkit navigation

## [2.15.0] - 2026-10-25

### Added
- pause-friendly ad close event and external consent gate

## [2.14.2] - 2026-10-23

### Fixed
- correct ATT meta files for the Unity YAML parser

## [2.14.1] - 2026-10-23

### Fixed
- add meta files for the ATT runtime and build processor scripts

## [2.14.0] - 2026-10-23

## [2.13.0] - 2026-10-22

### Added
- Built-in App Tracking Transparency handling on iOS: the helper resolves ATT before `LevelPlay.Init()` and exposes `TrackingState` / `OnTrackingAuthorizationCompleted`.
- Optional `LevelPlayHelper.PreTrackingPrompt` coroutine hook for project-side, localized pre-prompts (single Continue/Next action).
- Build postprocessor writes `NSUserTrackingUsageDescription` from the new `TrackingConfiguration` inspector fields.
- Setup checklist validates built-in ATT and the purpose string instead of scanning project sources.

### Changed
- `Initialize()` now runs as a coroutine so ATT can complete before the SDK init; `IsSdkInitialized` and the init events are unchanged.

## [2.12.2] - 2026-10-06

### Changed
- chore: add missing AGENTS.md meta file

## [2.12.1] - 2026-10-06

### Fixed
- separate leading icons from button text

## [2.12.0] - 2026-09-23

## [2.11.0] - 2026-09-23

### Added
- Complete UI Toolkit redesign with native USS design system (`LevelPlayCommon.uss`)
- Native `SerializedObject` two-way data-binding with Undo/Redo (Ctrl+Z) and prefab override tracking
- Structured 4-hub information architecture: Credentials, Rules & Privacy, Testing, Diagnostics
- Unified `LevelPlayDashboardView` shared seamlessly between Custom Inspector and standalone Manager window
- Real-time credential format validation badges (Android & iOS)
- Integrated ad pacing (AdsConfiguration) and privacy/consent (GDPR, CCPA, COPPA) panel
- Embedded Editor mock ads mode switch in Testing panel
- Comprehensive Unity Ads & ironSource demand diagnostics with real-time instance verification
- In-UI step-by-step interactive setup guide with direct links for Unity Cloud and LevelPlay Next dashboards
- Updated all links and actions to the modern LevelPlay Next dashboard (`/partners/next/`)

## [2.10.0] - 2026-09-22

### Added
- Testing tab (Test Suite one-click) and rename the menu to LevelPlay Manager

## [2.9.0] - 2026-09-22

### Added
- one-click Verify configuration (API) + reorganized Cloud tab

## [2.8.2] - 2026-09-22

### Fixed
- instance rate is mandatory (ERR-1216) + detailed activity log

## [2.8.1] - 2026-09-22

### Fixed
- disambiguate PackageInfo (UnityEditor vs PackageManager)

## [2.8.0] - 2026-09-22

### Added
- show the helper and SDK versions in the setup window header

## [2.7.0] - 2026-09-22

### Added
- dashboard cross-check in the checklist + README refresh

## [2.6.2] - 2026-09-22

### Fixed
- only show Create application when there is no app; ensure networks instead of duplicating

## [2.6.1] - 2026-09-22

### Fixed
- add missing using System for Action in the credentials panel

## [2.6.0] - 2026-09-22

### Added
- fix setup tab layout, add credential check and network guidance

## [2.5.0] - 2026-09-22

### Added
- create application from the Cloud tab

## [2.4.1] - 2026-09-22

### Fixed
- compile fixes for the Cloud tab

## [2.4.0] - 2026-09-22

### Added
- Cloud (API) tab - fetch/apply apps, ad units and networks

## [2.3.1] - 2026-09-22

### Changed
- chore(editor): English-only strings in the setup UI

## [2.3.0] - 2026-09-22

### Added
- single LevelPlay Setup & Config window (credentials + checklist)

## [2.2.1] - 2026-09-22

### Fixed
- add missing CredentialValidation.cs.meta

## [2.2.0] - 2026-09-22

### Added
- always flag missing/invalid credentials in the helper inspector

## [2.1.0] - 2026-09-22

### Added
- **Inline credential checker in the `LevelPlayHelper` inspector**: shows a red warning (with instructions and buttons for the LevelPlay Dashboard / Ad Units / full checklist) when the App Key or Ad Unit IDs for the active build target are missing, an amber warning when partially configured, plus a per-platform status matrix (App Key + Interstitial/Rewarded/Banner) so the whole state is visible without opening the checklist window.

## [2.0.2] - 2026-09-22

### Fixed
- unify the Tools menu and harden credential/ad-unit checks

## [2.0.1] - 2026-09-22

### Fixed
- add missing Runtime/UI.meta so the debug overlay is not ignored

## [2.0.0] - 2026-09-22

### Changed (breaking)
- Minimum Unity version is now **2022.3 LTS** (was 2021.3): the debug overlay is built with runtime UI Toolkit and uses `IStyle.translate`.
- `LevelPlayDebugOverlay` was rewritten from IMGUI to runtime UI Toolkit (`UIDocument` + `PanelSettings` created in code). It no longer uses `OnGUI`, so nothing is clipped, the log scrolls/filters and diagnostics can be copied to the clipboard. Toggle key, floating button and `CreateOverlay()` are unchanged.

### Fixed
- **Ads could silently never load**: ad objects were only created inside `LevelPlay.OnInitSuccess`, which does not fire in every SDK configuration in the Editor. A watchdog now creates them anyway after 6s in the Editor (mock ads work without the callback) and reports the stall instead of leaving an empty log.
- **Duplicate SDK event subscriptions**: a failed init retried via `Invoke(Initialize)` and re-subscribed the static `OnInitSuccess`/`OnInitFailed` handlers every attempt, so callbacks (and ad object creation) fired N times. Subscriptions are now remove-then-add and ad objects are created once.
- **The overlay contradicted the runtime in the Editor**: it reported the raw Inspector fields while the helper actually used Editor mock credentials, so a working mock setup showed "NO APP KEY" / "NOT CONFIGURED" and the Show buttons were disabled. Diagnostics are now mock-aware (`EffectiveHas*`, `UsesMock*`).
- Banner ads now work in Play mode too: an Editor mock banner Ad Unit ID is used when the Inspector banner ID is empty.

### Added
- Central diagnostic log on `LevelPlayHelper` (500 entries, thread-safe, mirrored to the console) with `AdLogLevel`, `SnapshotLog()`, `ClearLog()` and the `OnDiagnosticLog` event.
- `SdkInitState` / `AdFormatState` state machines and `AdFormatDiagnostics` per format: loading duration, last error code + message, retry attempt, next-retry countdown, last network/placement/revenue.
- `LevelPlayHelper.Diagnose()` — a one-line "why are ads not loading?" explanation, surfaced as a banner at the top of the overlay.
- `LevelPlayHelper.BuildDiagnosticReport()` and `CopyDiagnosticReportToClipboard()` for bug reports; the overlay also has Copy Log / filter / per-level colors.
- Overlay: safe-area aware, screen-clamped, maximizable, runtime scale (A- / A+), no emoji glyphs (they rendered as tofu in the default GUI font).
## [1.9.1] - 2026-09-21

### Changed
- chore(deps): bump PackageHub bootstrap to v1.0.5

## [1.9.0] - 2026-09-21

## [1.8.0] - 2026-09-20

### Added
- In-game `LevelPlayDebugOverlay` (Runtime/UI) that auto-attaches in the Editor and Development Builds when `enableDebugOverlay` is on: SDK/consent state, per-format readiness with retries, manual triggers (init, force reload, show each format, test suite, consent) and a live ad lifecycle event log. Toggle with F8 or the "ADS DBG" button.
- Ad lifecycle events on `LevelPlayHelper`: `OnSdkInitializeFailed`, `OnAdLoaded`, `OnAdLoadFailed`, `OnAdDisplayed`, `OnAdDisplayFailed`.
- Read-only diagnostics for the overlay: loading flags, retry counters, per-platform configuration and resolved IDs.
- `ForceReloadAds()` and `LaunchTestSuite()` public helpers.
- Setup checklist: "Fix all" (runs every safe one-click fix at once) and "Copy report" (whole checklist as Markdown), plus an in-game debug overlay check with a one-click enable.

### Fixed
- Setup checklist: the Android native dependencies check no longer reports the same status for both branches (dead ternary); it now distinguishes a partial from a missing resolve.

## [1.7.0] - 2026-09-19

## [1.6.0] - 2026-09-19

### Added
- Auto-installs `com.wagenheimer.packagehub` via git if missing, using a zero-dependency Editor bootstrap assembly (`PackageHubBootstrap`). Installing this package now pulls in PackageHub automatically, with no manual manifest edits or scoped registry required.

### Fixed
- Removed `com.wagenheimer.packagehub` from `dependencies` in package.json: UPM does not support a git URL as a dependency version, which made this package fail to resolve/update (or fail to compile once PackageHub was needed but never installed) in any consuming project. The git-based auto-bootstrap replaces this declaration.

## [1.5.0] - 2026-09-18

## [1.4.2] - 2026-09-18

### Changed
- **Centralized Update Management**: Replaced standalone update checker with dependency on `com.wagenheimer.packagehub` (`UnityPackageHub`). Updates, changelogs, and package management are now handled centrally through the unified Wagenheimer Package Hub.

## [1.4.1] - 2026-09-17

### Fixed
- stop counting method declarations as ad format usage

## [1.4.0] - 2026-09-17

### Added
- add one-click fixes and AI prompts to the setup checklist

## [1.3.2] - 2026-09-17

### Fixed
- grant the Editor mock reward when the ad closes without a callback

## [1.3.1] - 2026-09-17

### Fixed
- add the missing meta file for the editor test mode script

## [1.3.0] - 2026-09-17

### Added
- test ads and IAP in Play mode without touching Player Settings

## [1.2.1] - 2026-09-17

### Fixed
- stop chaining Facts.Add so the setup checklist compiles

## [1.2.0] - 2026-09-17

### Added
- rebuild the setup checklist on UI Toolkit with full LevelPlay coverage

## [1.1.1] - 2026-08-22

### Fixed
- add missing .meta files, fix impression AdUnitId, add setup checklist and docs

## [1.1.0] - 2026-08-22

### Added
- initial release of Level Play Helper - LevelPlay ads manager with init, consent, interstitial/rewarded/banner lifecycle, retries and ILRD events

