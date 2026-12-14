## UI Toolkit: leading-icon text
Never put an emoji/symbol inline at the start of a `Button.text` (or a lone `Label`) — on Windows the fallback glyph draws wider than it measures and the following text overlaps the icon. Use `LevelPlayUIStyle.ApplyIconText(button, text)` (and `CreateIconLabel` for title labels) so the icon gets its own reserved box.

## Firebase Analytics is part of the Unity Ads setup
`com.google.firebase.analytics` is the GA4 property Unity Ads uses to optimize delivery, so treat it as required for a game that serves Unity Ads on Android/iOS. Do not remove the Firebase packages from a game that uses this package, and do not add game code that calls Firebase: `FirebaseAnalyticsConsent` (assembly `Wagenheimer.LevelPlayHelper.Firebase`) already starts it and ties it to `ConsentGate`.
- Platforms: built only for Android, iOS and the Editor; never for Windows/macOS/Linux players. A Firebase call in a sandboxed macOS app aborts the process at launch ("Firebase failed to create semaphore"), which try/catch cannot stop. Never widen `includePlatforms` of that asmdef.
- Config files: `Assets/google-services.json` (Android) and `Assets/GoogleService-Info.plist` (iOS). Without them Firebase is unavailable and analytics stay off.
- Opt out with the scripting define `LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT`.
- The setup checklist (`SetupChecklistView.CheckFirebaseAnalytics`, section Privacy & consent) verifies package, config files and the define; keep it in step if the bridge changes.

## Startup modals (consent / create player / rate)
Never call ConsentGate.ShowDialog() (or any other startup modal) from Start()/Awake() in game code: enqueue it on StartupModalCoordinator (Runtime/Startup/) so it shows only after the loading screen is gone and never on top of another modal. The game reports the loading window with AppModalState.SetScreenBusy(true/false) (the LoadingScreen does it) and may link its own dialog stack with StartupModalCoordinator.ExternalModalOpen.
One consent only: use ConsentGate (privacy/terms links + gates LevelPlay init). Do not add a second privacy/terms dialog; legacy TermsPrivacyAccepted is migrated to UserConsent by ConsentGate.
ATT is owned by com.wagenheimer.tracking - do not request tracking here.
Keep the setup checklist (SetupChecklistView.Consent.cs) in step: it checks the gate localization, links, fonts, SDK gating, coordinator deferral (deferToCoordinator) and flags any remaining TermsPrivacyAccepted usage.

## com.wagenheimer.tracking e' obrigatorio com LevelPlay
Nunca remova `com.wagenheimer.tracking` de um jogo que usa este pacote: ele e' dono do ATT/`NSUserTrackingUsageDescription` e o `LevelPlay.Init()` espera `TrackingConsent.IsResolved`. O `TrackingPackageInstaller` instala sozinho (v0.11.2) quando falta; o `TrackingBuildGuard` falha o build iOS se faltar; a checklist marca Fail.
