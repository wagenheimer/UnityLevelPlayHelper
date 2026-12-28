# Startup sequence: consent, ATT, then the game

Mandatory for every game that uses `com.wagenheimer.levelplayhelper`. The package runs it by itself; the game does not
show, time or order any privacy dialog. Android and iOS builds fail when the project breaks these rules.

## The sequence (one at a time, in this order)

| Order | Step | Owner | Priority | Platforms |
|---|---|---|---|---|
| 1 | Privacy and ads consent dialog (accept / decline, privacy policy and terms links) | `ConsentGate` + `ConsentDialog` | `PriorityConsent` 100 | Android, iOS, Editor |
| 2 | App Tracking Transparency system alert | `com.wagenheimer.tracking` released by `StartupSequence` | `StartupSequence.PriorityAtt` 80 | iOS only |
| 3 | Everything else the game wants to show at startup (create player, rate...) | the game, through `StartupModalCoordinator.Enqueue` | lower | all |

Ads and analytics stay closed until step 1 and step 2 are answered (`LevelPlayHelper.InitializationGate`).
Required before any ad is requested and before any in-app purchase flow that shares data, not at second zero of the app.

### Builds without ads (paid edition in the same project)

When one project ships a Free edition with ads and a paid edition without them, add the scripting define
`LEVELPLAYHELPER_NO_ADS` to the paid profiles. Those builds behave like desktop: no consent step, no ATT in the queue,
no "No ConsentGate found" error, and `StartupSequence.IsBusy` only waits for the game's own modals. ATT is then up to
`com.wagenheimer.tracking` alone: a build that does not declare tracking (no `NSUserTrackingUsageDescription`) never
asks. Do not initialize LevelPlay in those builds.

## When is it safe to show? (automatic, no command from the game)

`StartupModalCoordinator` shows the next modal only when **all** of these hold for `CalmSeconds` (1 s):

1. `AppModalState.IsScreenBusy` is false. This is detected **automatically**: not in a startup scene
   (`AppModalState.StartupSceneNames`: bootstrap, preloading, loading, splash...), at least `AutoSettleSeconds` (1.5 s)
   since the last scene load or switch, and the app is focused.
2. No modal is open: `AppModalState.IsModalOpen` is false and `StartupModalCoordinator.ExternalModalOpen` (if set) returns false.
3. `StartupModalCoordinator.SafeMomentProvider` (if set) returns true.

So a game with only scenes and no custom dialog system needs **no code at all**. The game adds hooks only for state the
package cannot see. Set them once, at startup:

```csharp
// The game's own dialog system (so nothing opens over an open dialog)
StartupModalCoordinator.ExternalModalOpen = () => Dialogs.Modals.Count > 0;

// A rule of the game: never before a player profile exists (that is when Create Player is on screen)
StartupModalCoordinator.SafeMomentProvider = () => HasPlayerProfile();

// A loading/fade screen that is not a scene change
AppModalState.SetScreenBusy(true);   // when it starts
AppModalState.SetScreenBusy(false);  // when it ends
```

Do not add timers, `WaitForSeconds` or scene-name checks in the game to "pick the moment". The setup checker warns when
none of these hooks exists in `Assets/` (`hooks-missing`); it is a warning because a simple game may not need them.

## Rules for AI agents (read before touching a game that uses LevelPlayHelper)

- **Never** write a privacy / terms / consent / ATT dialog in a game. The `ConsentGate` is the only one.
- **Never** call `ConsentGate.Instance.ShowDialog()`, `ConsentDialog.Show(...)` or `TrackingConsent.RequestAgain()` to show the
  startup dialogs. The queue does it. The single exception is the Options button "Change my privacy choice": add the
  `PrivacyChoiceButton` component (this package) to that button. It wires itself (no code, no `onClick` entry), reopens the
  dialog where ads are served and opens its `fallbackUrl` (privacy policy) elsewhere. Only if you really need your own
  script, put the call in it with the comment `startup-sequence: allow-manual-consent`.
- **Never** turn off `showDialogOnStart`, `deferToCoordinator` or `gateSdkInitialization` on the `ConsentGate`.
- **Never** request ATT yourself and never set `TrackingSettings.requestOnBoot` expecting to control the moment; the queue
  releases the alert (`TrackingConsent.DeferPromptToHost`).
- **Paid edition without ads in the same project** (Free + Full profiles): give every paid Android/iOS profile
  `LEVELPLAYHELPER_NO_ADS` and every Free one `'!LEVELPLAYHELPER_NO_ADS'`. Never remove the package or edit its code to
  silence the startup sequence in the paid build. See "Builds without ads" above.
- To show your own startup modal, enqueue it: `StartupModalCoordinator.Enqueue(new StartupModalRequest { Id, Priority, IsResolved, Show, IsOpen })`.
- After any change run **Tools > Wagenheimer > LevelPlay > Setup Checker** (section Privacy & consent). Every `Fail` must be
  fixed: it blocks the Android and iOS build. Each finding carries a `HOW TO FIX` text; follow it literally.
- Unity batch check: `StartupSequenceAudit.Run()` is also executed by the build guard (`StartupSequenceBuildGuard`), so a
  build attempt prints every problem with its fix.

## What the checker and the build guard verify

| Id | Severity | Meaning | Fix |
|---|---|---|---|
| `gate-missing` | Fail | No `ConsentGate` in prefabs or scenes | Checker button "Add consent gate" |
| `gate-no-show` | Fail | `showDialogOnStart` off | One-click fix (prefab) or set it in the scene |
| `gate-no-defer` | Fail | `deferToCoordinator` off | One-click fix (prefab) or set it in the scene |
| `gate-no-init-gate` | Fail | `gateSdkInitialization` off | One-click fix (prefab) or set it in the scene |
| `legacy-dialog` | Fail | `formTermsPrivacy`, `formPrivacy` or `TermsPrivacyAccepted` still in the project | See below |
| `manual-show` | Fail | Game code opens the consent dialog by itself | Delete the call and put `PrivacyChoiceButton` on the Options button (or add the allow marker for a custom script) |
| `hooks-missing` | Warning | The game never feeds `AppModalState` / `ExternalModalOpen` / `SafeMomentProvider` | Add the hooks above if the game has its own dialogs or loading screen |
| `paid-no-ads-define` | Warning | An Android/iOS profile with `isFullGame` in `ProjectBuildConfig.asset` lacks `LEVELPLAYHELPER_NO_ADS` | Add the define to the paid profiles and `'!LEVELPLAYHELPER_NO_ADS'` to the Free ones (ignore if the paid edition shows ads) |
| `free-no-ads` | Fail | A Free Android/iOS profile defines `LEVELPLAYHELPER_NO_ADS` | Replace it with `'!LEVELPLAYHELPER_NO_ADS'` |

At run time `StartupSequence.ValidateRuntime()` logs an error after 20 s of foreground play time (background and loading do not count) when there is no `ConsentGate` or it does not
defer to the coordinator, and `TrackingConsent` sends the ATT alert anyway after `HostWaitFailsafeSeconds` (180 s) if nobody
released it, so ads are never blocked forever.

## Retiring formTermsPrivacy / formPrivacy

The old per-game privacy dialog is obsolete: the `ConsentGate` shows the privacy policy and terms links, stores the answer and
migrates `TermsPrivacyAccepted = 1` to `UserConsent = 1`, so players who accepted the old dialog are not asked again.

1. Find every user: search `Assets/` for `TermsPrivacyAccepted`, `formTermsPrivacy`, `formPrivacy`, and prefabs/scenes with those names.
2. Delete the code that opens the dialog (usually in the main script, "first run" or "create player" flow) and the form class.
3. Delete the prefab and remove it from scenes, from the `Dialogs` list and from any "forms" registry.
4. Keep the `Privacy` and `Terms` buttons of the Extras/Options screen: they only open URLs.
5. If the game still needs "did the player accept?", read `ConsentGate.IsResolved` / `ConsentGate.HasConsent`.
6. Do not clear the old `TermsPrivacyAccepted` PlayerPrefs key: the migration reads it on the next launch of existing players.
7. Re-run the Setup Checker; `legacy-dialog` must disappear.
8. Add the legal links to the gate (`privacyPolicyUrl`, `termsUrl`): the checker pre-fills them from the game's code.
