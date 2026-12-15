## UI Toolkit: leading-icon text
Never put an emoji/symbol inline at the start of a `Button.text` (or a lone `Label`) — on Windows the fallback glyph draws wider than it measures and the following text overlaps the icon. Use `LevelPlayUIStyle.ApplyIconText(button, text)` (and `CreateIconLabel` for title labels) so the icon gets its own reserved box.

## Firebase Analytics is part of the Unity Ads setup
`com.google.firebase.analytics` is the GA4 property Unity Ads uses to optimize delivery, so treat it as required for a game that serves Unity Ads on Android/iOS. Do not remove the Firebase packages from a game that uses this package, and do not add game code that calls Firebase: `FirebaseAnalyticsConsent` (assembly `Wagenheimer.LevelPlayHelper.Firebase`) already starts it and ties it to `ConsentGate`.
- Platforms: built only for Android, iOS and the Editor; never for Windows/macOS/Linux players. A Firebase call in a sandboxed macOS app aborts the process at launch ("Firebase failed to create semaphore"), which try/catch cannot stop. Never widen `includePlatforms` of that asmdef.
- Config files: `Assets/google-services.json` (Android) and `Assets/GoogleService-Info.plist` (iOS). Without them Firebase is unavailable and analytics stay off.
- Opt out with the scripting define `LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT`.
- The setup checklist (`SetupChecklistView.CheckFirebaseAnalytics`, section Privacy & consent) verifies package, config files and the define; keep it in step if the bridge changes.

## Startup sequence (consent -> ATT -> game): mandatory, read docs/STARTUP_SEQUENCE.md
Every game that uses this package gets one fixed sequence, run by `StartupModalCoordinator` with no game code: the `ConsentGate` dialog first, then the ATT alert (iOS, released by `StartupSequence` through `TrackingConsent.ReleasePrompt`), then the game's own modals. One at a time, never on loading, never over another modal. "Safe moment" is detected automatically (`AppModalState`: startup scenes, scene changes, focus); the game only feeds hooks for state the package cannot see (`ExternalModalOpen`, `SafeMomentProvider`, `AppModalState.SetScreenBusy`).
- Never write a privacy/terms/consent/ATT dialog in a game; never call `ConsentGate.ShowDialog()`/`ConsentDialog.Show()` to show the startup dialog (only the Options "change my choice" button, in a script marked `startup-sequence: allow-manual-consent`); never turn off `showDialogOnStart`, `deferToCoordinator` or `gateSdkInitialization`; never request ATT from the game.
- `formTermsPrivacy` / `formPrivacy` / `TermsPrivacyAccepted` are obsolete (ConsentGate covers them and migrates the old answer). Retire them with the steps in docs/STARTUP_SEQUENCE.md.
- `Editor/StartupSequenceAudit.cs` is the single source of these rules. The Setup Checker (`CheckStartupSequence` in SetupChecklistView.Consent.cs) shows its findings and `StartupSequenceBuildGuard` throws `BuildFailedException` on any Fail for Android/iOS. When you add a rule, add it to the audit (with HOW TO FIX text for people and AI agents) and to the table in docs/STARTUP_SEQUENCE.md.
- ATT stays owned by `com.wagenheimer.tracking` (it sends the alert); this package decides WHEN (`TrackingConsent.DeferPromptToHost`). Do not request tracking from here.

## com.wagenheimer.tracking e' obrigatorio com LevelPlay
Nunca remova `com.wagenheimer.tracking` de um jogo que usa este pacote: ele e' dono do ATT/`NSUserTrackingUsageDescription` e o `LevelPlay.Init()` espera `TrackingConsent.IsResolved`. O `TrackingPackageInstaller` instala sozinho (v0.11.2) quando falta; o `TrackingBuildGuard` falha o build iOS se faltar; a checklist marca Fail.
