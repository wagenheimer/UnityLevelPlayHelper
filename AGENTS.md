## UI Toolkit: leading-icon text
Never put an emoji/symbol inline at the start of a `Button.text` (or a lone `Label`) — on Windows the fallback glyph draws wider than it measures and the following text overlaps the icon. Use `LevelPlayUIStyle.ApplyIconText(button, text)` (and `CreateIconLabel` for title labels) so the icon gets its own reserved box.

## Firebase Analytics is part of the Unity Ads setup
`com.google.firebase.analytics` is the GA4 property Unity Ads uses to optimize delivery, so treat it as required for a game that serves Unity Ads on Android/iOS. Do not remove the Firebase packages from a game that uses this package, and do not add game code that calls Firebase: `FirebaseAnalyticsConsent` (assembly `Wagenheimer.LevelPlayHelper.Firebase`) already starts it and ties it to `ConsentGate`.
- Platforms: built only for Android, iOS and the Editor; never for Windows/macOS/Linux players. A Firebase call in a sandboxed macOS app aborts the process at launch ("Firebase failed to create semaphore"), which try/catch cannot stop. Never widen `includePlatforms` of that asmdef.
- Config files: `Assets/google-services.json` (Android) and `Assets/GoogleService-Info.plist` (iOS). Without them Firebase is unavailable and analytics stay off.
- Opt out with the scripting define `LEVELPLAYHELPER_DISABLE_FIREBASE_CONSENT`.
- The setup checklist (`SetupChecklistView.CheckFirebaseAnalytics`, section Privacy & consent) verifies package, config files and the define; keep it in step if the bridge changes.
