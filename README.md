# Level Play Helper

[![Unity](https://img.shields.io/badge/Unity-2022.3%2B-black?logo=unity)](https://unity.com)
[![LevelPlay SDK](https://img.shields.io/badge/Ads%20Mediation-9.5.1-blue)](https://docs.unity.com/en-us/grow/levelplay/)
[![Version](https://img.shields.io/github/v/tag/wagenheimer/UnityLevelPlayHelper?label=version&color=brightgreen)](https://github.com/wagenheimer/UnityLevelPlayHelper/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Install](https://img.shields.io/badge/install-Git%20URL-orange)](#installation-unity-package-manager---git-url)

A drop-in, production-ready manager for **Unity LevelPlay (Ads Mediation)**. Add one component, fill in your keys, and get SDK initialization, GDPR/CCPA/COPPA consent, interstitial/rewarded/banner lifecycle with exponential-backoff retries, impression-level revenue events (ILRD), deep **Unity Ads & ironSource demand diagnostics**, an in-editor **LevelPlay Manager window** built with modern **UI Toolkit**, and a unified custom inspector — all without writing mediation boilerplate in your game code.

---

## Table of Contents

- [Why this package](#why-this-package)
- [Installation](#installation-unity-package-manager---git-url)
- [Quick Start](#quick-start)
- [LevelPlay Manager (UI Toolkit Editor Tool)](#levelplay-manager-ui-toolkit-editor-tool)
  - [Overview](#overview-what-is-done-what-is-missing-what-to-click)
  - [Ad Units](#ad-units-the-game-next-to-your-levelplay-account)
  - [Ads & Privacy](#ads--privacy)
  - [Testing](#testing)
  - [LevelPlay Account](#levelplay-account)
- [Unity Ads & LevelPlay Step-by-Step Integration Guide](#unity-ads--levelplay-step-by-step-integration-guide)
- [Custom Inspector](#custom-inspector)
- [Configuration Reference](#configuration-reference)
- [API Reference](#api-reference)
- [Events](#events)
- [Fallback Behavior (Rewarded Ads)](#fallback-behavior-rewarded-ads)
- [Privacy & Consent (GDPR / CCPA / COPPA)](#privacy--consent-gdpr--ccpa--coppa)
- [App Tracking Transparency (iOS)](#app-tracking-transparency-ios)
  - [Consent gate (GDPR / CCPA / COPPA)](#consent-gate-gdpr--ccpa--coppa)
- [Impression-Level Revenue (ILRD) → Analytics](#impression-level-revenue-ilrd--analytics)
- [Extending: Game-Specific Subclass](#extending-game-specific-subclass)
- [Runtime Debug Overlay (F8)](#runtime-debug-overlay-f8)
- [Production Release Checklist](#production-release-checklist)
- [Architecture](#architecture)
- [Troubleshooting / FAQ](#troubleshooting--faq)
- [License](#license)

---

## Why this package

Integrating LevelPlay directly usually requires writing ~500 lines of lifecycle, error retry, threading, and consent plumbing into every project. Developers frequently encounter tricky edge cases:
- *What happens when a rewarded ad isn't ready when the player taps the button?*
- *Why is Unity Ads missing or failing to fill even though the adapter is installed?*
- *Did you turn off the Test Suite before shipping to Google Play or the App Store?*
- *Did you configure GDPR and CCPA before initializing the SDK?*

`LevelPlayHelper` centralizes all of this once, tested, and versioned — so your game only handles game-specific ad cadence and UI rewards.

---

## Installation (Unity Package Manager - Git URL)

1. Open **Window > Package Manager**
2. Click **+** > **Add package from git URL...**
3. Paste:

```
https://github.com/wagenheimer/UnityLevelPlayHelper.git
```

To pin a specific release:
```
https://github.com/wagenheimer/UnityLevelPlayHelper.git#vX.Y.Z
```

### Requirements

| Requirement | Version |
|---|---|
| Unity | 2022.3 LTS or newer (tested up to Unity 6) |
| Ads Mediation package (`com.unity.services.levelplay`) | 9.5.1 (stable UPM release) |
| Native dependency resolver | Mobile Dependency Resolver (MDR) or EDM4U |

---

## Quick Start

1. Add the `LevelPlayHelper` component to a persistent GameObject in your first scene (or use a prefab under `Resources`).
2. Open **Tools > Wagenheimer > Level Play Helper > LevelPlay Manager...** (or select the component Inspector).
3. Start on the **Overview** tab and follow **Next step**. Fill in the **App Key** and **Ad Unit IDs** in the **Ad Units** tab (or connect your account in the **LevelPlay Account** tab and press **Use all from the account**).
4. Press Play — mock ads load automatically in the Unity Editor for instant testing!

```csharp
// 1. Show an interstitial ad
LevelPlayHelper.Instance.ShowInterstitial();

// 2. Show a rewarded ad (reward callback only fires when earned)
LevelPlayHelper.Instance.ShowRewardedAd(() =>
{
    player.AddCoins(50);
});

// 3. Show a banner ad
LevelPlayHelper.Instance.ShowBanner();
```

---

## LevelPlay Manager (UI Toolkit Editor Tool)

Open **Tools > Wagenheimer > Level Play Helper > LevelPlay Manager...**. The same dashboard is the `LevelPlayHelper` Inspector. It has five tabs, ordered by what you do:

```
┌────────────────────────────────────────────────────────────────────────────┐
│  LevelPlay Manager  v2.x            [LevelPlay website] [Docs] [Refresh]   │
├────────────────────────────────────────────────────────────────────────────┤
│ [ Overview (2) ] [ Ad Units ] [ Ads & Privacy ] [ Testing ] [ LevelPlay Account ] │
└────────────────────────────────────────────────────────────────────────────┘
```

### Overview: what is done, what is missing, what to click
- **Status at the top**: *Ready*, *Almost ready: N items to review* or *N problems block ads or the build*, with the **next step** and its button.
- **To do**: every failure, then every warning. Each item has one obvious button: its one-click fix, the Manager tab where you fix it, or **Copy AI prompt** (a ready-to-paste task built from the item's evidence).
- **Fix all automatic**, **Copy to-do list as AI prompt** and **Copy full report** (Markdown).
- **All checks by area** (collapsed): SDK & packages, Account & ad units, Privacy & consent, Android & iOS build settings, Game code, Release flags, Testing in the Editor, Before you ship (manual).
- The tab title shows how many items are open, e.g. `Overview (2)`.

### Ad Units: the game next to your LevelPlay account
- One card per platform with the **App Key** and the **Rewarded / Interstitial / Banner** IDs stored on the helper prefab (editable, with Undo) next to the values of the matching app in your LevelPlay account.
- Different values are highlighted; **Use** copies one value, **Use all from the account** copies them all.
- The account app is picked from the App Key already on the prefab, then from the Player Settings bundle id, and can be changed in the **Account app** dropdown (useful when a build profile switches the bundle id, e.g. Free and paid apps in one project).
- Needs the LevelPlay account connected (LevelPlay Account tab). Loading only reads the account.

### Ads & Privacy
- **Ad pacing** (`AdsConfiguration`): initial interval, minimum interval and how fast it shrinks.
- **Privacy flags** (`ConsentConfiguration`): GDPR, CCPA/CPRA opt-out, COPPA.
- **App Tracking Transparency** (iOS): request toggle and `NSUserTrackingUsageDescription`.

### Testing
- **LevelPlay Test Suite** on device, **in-game debug overlay** (`ADS DBG` / `F8`), **Editor mock ads** (with *Block builds while enabled*) and a **Development Build** toggle.

### LevelPlay Account
1. **Connect** with the Secret Key and Refresh Token from *My Account > API* (saved in EditorPrefs only).
2. **Apps** and 3. **Ad units** in the account, with "Use this key/ID" buttons.
4. **Ad networks**: ironSource + Unity Ads status per ad unit, with the Unity Ads setup steps.
5. **Game vs account check** (the same result the Overview shows).

Reading never changes the account. Creating an app, ad units or network instances always asks first.

---

## Unity Ads & LevelPlay Step-by-Step Integration Guide

LevelPlay requires concurrent demand from both **ironSource** and **Unity Ads** to maximize auction competition and fill rates. 

Because Unity migrated to the new **Unity Cloud Dashboard**, follow these 4 steps in the **LevelPlay Account** tab:

```mermaid
flowchart LR
    A["1. Client Adapter<br/>(ISUnityAdsAdapter)"] --> B["2. SDK Networks<br/>(Link Org & Key)"]
    B --> C["3. App Instances<br/>(Game ID & Formats)"]
    C --> D["4. Live Verification<br/>(Fetch & Verify)"]
```

### Step 1: Install the Unity Ads Adapter (Client-Side)
- Open **Ads Mediation > Network Manager** in Unity.
- Verify `Unity Ads` adapter is installed (version `5.14.0+`).
- The helper will detect `ISUnityAdsAdapterDependencies.xml` automatically.

### Step 2: Link Unity Ads in the LevelPlay Dashboard (Account-Level)
1. In the helper, click **Open SDK Networks** (navigates to [`https://platform.ironsrc.com/partners/next/networks`](https://platform.ironsrc.com/partners/next/networks)).
2. Locate **Unity Ads** and enter:
   - **API Key**: Your Unity Ads API Key.
   - **Organization Core ID**: Your Unity Organization ID (e.g. `22730`).
3. ⚠️ **IMPORTANT**: Turn **OFF** the toggle for **Bidder auto-setup**. *(The new Unity Cloud dashboard uses manual instance mapping; keeping auto-setup on will produce an error).*
4. Click **Save**.

### Step 3: Configure App Instances & Placements (Per-App)
1. In the helper, click **Open Instances** (navigates to [`https://platform.ironsrc.com/partners/next/mediation/instances/`](https://platform.ironsrc.com/partners/next/mediation/instances/)).
2. Select your app (iOS or Android).
3. Enter your **Game ID** from the [Unity Cloud Dashboard](https://cloud.unity.com/) (**Monetization > Apps**).
4. Click **+ Add instance** for each ad format:
   - **Rewarded**: Name = `UnityAds_Rewarded` | Placement ID = `Rewarded_iOS` (or `Rewarded_Android`) | Status = **Active**.
   - **Interstitial**: Name = `UnityAds_Interstitial` | Placement ID = `Interstitial_iOS` (or `Interstitial_Android`) | Status = **Active**.
   - **Banner**: Name = `UnityAds_Banner` | Placement ID = `Banner_iOS` (or `Banner_Android`) | Status = **Active**.
5. Click **Save**.

### Step 4: Real-Time Live Verification
1. Return to the **LevelPlay Account** tab in Unity.
2. Click **Fetch & Verify Setup** (or **Load instances**).
3. The real-time table will audit all instances:
   - `ironSource: LIVE`
   - `Unity Ads: LIVE (UnityAds_Rewarded)`
   - `[✓ Synced to Prefab]`

---

## Custom Inspector

Selecting any `LevelPlayHelper` (or your custom subclass) in the Unity hierarchy or project assets displays the full **UI Toolkit** editor:

- **Quick Header**: Displays current package version, SDK status, and direct buttons for Manager Window, Dashboard, and Documentation.
- **Embedded Tabs**: The same Overview, Ad Units, Ads & Privacy, Testing and LevelPlay Account tabs, inside the Inspector (it opens on Ad Units).
- **Inspector Mode Adaptations**: Clean layout designed specifically for standard Inspector widths with full data-binding support.

---

## Configuration Reference

| Field | Type | Default | Description |
|---|---|---|---|
| `androidAppKey` / `iosAppKey` | string | `""` | App Key from LevelPlay dashboard per platform. |
| `androidInterstitialAdUnitId` / `iosInterstitialAdUnitId` | string | `""` | Interstitial Ad Unit ID (empty = disabled). |
| `androidRewardedAdUnitId` / `iosRewardedAdUnitId` | string | `""` | Rewarded Ad Unit ID (empty = disabled). |
| `androidBannerAdUnitId` / `iosBannerAdUnitId` | string | `""` | Banner Ad Unit ID (empty = disabled). |
| `bannerPosition` | `BannerPositionPreset` | `BottomCenter` | One of 9 standard LevelPlay banner positions. |
| `adsConfig` | `AdsConfiguration` | — | Cadence intervals and reduction thresholds. |
| `consentConfig` | `ConsentConfiguration` | - | GDPR, CCPA/CPRA, and COPPA compliance flags. |
| `trackingConfig` | `TrackingConfiguration` | - | ATT request toggle and the `NSUserTrackingUsageDescription` purpose string (iOS). |
| `enableTestSuite` | bool | `false` | Launches on-device LevelPlay Test Suite after init. |
| `enableDebugOverlay` | bool | `true` | Enables the runtime `ADS DBG` / `F8` diagnostic overlay. |

---

## API Reference

### Lifecycle
- `LevelPlayHelper.Instance`: Static singleton access.
- `LevelPlayHelper.Instance.Initialize()`: Applies privacy settings and initializes the SDK.
- `LevelPlayHelper.Instance.IsSdkInitialized`: True once initialization finishes.
- `LevelPlayHelper.Instance.TrackingState`: Current `TrackingAuthorizationState` (`NotSupported` outside iOS).
- `LevelPlayHelper.Instance.SetUserConsent(bool)`: Updates and persists GDPR consent in `PlayerPrefs`.

### Ad Display
- `ShowInterstitial()`: Displays interstitial ad if ready; initiates reload on failure.
- `IsInterstitialReady()`: Returns readiness state for interstitials.
- `ShowRewardedAd(Action onReward)`: Shows rewarded ad; invokes `onReward` callback only when earned.
- `IsRewardedAdReady()`: Returns readiness state for rewarded ads.
- `TryShowAd(Action onReward)`: Fallback method prioritizing rewarded ads over interstitials.
- `ShowBanner()` / `HideBanner()` / `DestroyBanner()`: Controls banner display and memory lifecycle.

---

## Events

All events are **static**, allowing subscription from any system without holding instance references:

```csharp
LevelPlayHelper.OnSdkInitialized      += config => { /* SDK ready */ };
LevelPlayHelper.OnInterstitialClosed  += () => { /* Resume gameplay */ };
LevelPlayHelper.OnRewardedAdGranted   += () => { /* Reward granted */ };
LevelPlayHelper.OnAdDisplayed         += format => { /* Pause game audio */ };
LevelPlayHelper.OnAdClosed            += format => { /* Resume game audio */ };
LevelPlayHelper.OnAdRevenuePaid       += (adUnitId, revenue) => { /* ILRD analytics */ };
LevelPlayHelper.OnImpressionDataReady += data => { /* Raw SDK payload (background thread) */ };
LevelPlayHelper.OnTrackingAuthorizationCompleted += state => { /* ATT resolved (iOS) */ };
```

`OnAdClosed` fires for both `"Interstitial"` and `"Rewarded"` (including a skipped rewarded),
so it is the right hook to restore anything paused when the ad opened:

```csharp
LevelPlayHelper.OnAdDisplayed += format =>
{
    if (format != "Banner") AdAudioPause.Pause(); // e.g. AudioListener.pause = true
};
LevelPlayHelper.OnAdClosed += format =>
{
    if (format != "Banner") AdAudioPause.Resume();
};
```

---

## App Tracking Transparency (iOS)

`LevelPlayHelper` resolves ATT **before** `LevelPlay.Init()` - the SDK reads the advertising identifier during initialization, so a request later in the session is too late for personalized fill.

- `TrackingConfig.requestAuthorization` (default `true`) requests the native alert on iOS 14.5+.
- `TrackingConfig.usageDescription` is written to `NSUserTrackingUsageDescription` by the package's `[PostProcessBuild]` step. Keep it specific - Apple rejects missing or vague purpose strings.
- The native alert is shown once per install. The helper only requests it while the status is `NotDetermined`.
- `TrackingState` exposes the result and `OnTrackingAuthorizationCompleted` fires when it is known.

### Waiting for an external consent owner

**With `com.wagenheimer.tracking` installed this is automatic** (`TrackingPackageBridge`, detected by an
asmdef versionDefine): the tracking package becomes the single ATT owner, the helper never sends its own
request (its `requestAuthorization` flag is ignored), its build processor no longer writes
`NSUserTrackingUsageDescription` (the tracking package writes it only into the profiles that declare
tracking), and `LevelPlay.Init()` waits for `TrackingConsent.IsResolved`. No project code is needed.

For any other consent owner, set `TrackingConfig.requestAuthorization` to **false** and give the helper
a gate before it is created:

```csharp
LevelPlayHelper.InitializationGate = () => myConsentOwner.IsResolved;
```

`Initialize()` (including the automatic call from `Start`) waits for the gate (60s by default,
`InitializationGateTimeoutSeconds`) before calling `LevelPlay.Init()`. If the prefab is created
before the answer, the SDK still does not read the IDFA too early.

### Optional pre-prompt (project-side, localized)

If you show a screen before the native alert, assign a coroutine before the helper initializes. The helper calls the ATT API when the coroutine completes. The pre-prompt must **not** call ATT itself and must offer a single "Continue"/"Next" action (App Store guideline 5.1.1(iv)).

```csharp
LevelPlayHelper.PreTrackingPrompt = ShowTrackingPrePrompt;

private IEnumerator ShowTrackingPrePrompt()
{
    myDialog.SetActive(true);
    yield return new WaitUntil(() => !myDialog.activeSelf);
}
```

### Consent gate (GDPR / CCPA / COPPA)

`ConsentGate` is the reusable consent owner for projects that must ask before ads
initialize. Add it next to `LevelPlayHelper` on the same prefab and assign a
`ConsentLocalization` asset (create one from **Assets > Create > Tools > Wagenheimer >
Level Play > Consent Localization**).

```text
LevelPlayHelper.prefab
  LevelPlayHelper       (ads)
  ConsentGate           (consent + standard dialog)
```

What it does:

- stores the answer in `PlayerPrefs` under `UserConsent` (the key the helper already reads);
- calls `LevelPlayHelper.Instance.SetUserConsent(...)` immediately;
- while the answer is missing, keeps `LevelPlayHelper.InitializationGate` closed, so
  `LevelPlay.Init()` waits (60s by default) instead of running without consent;
- shows the package's standard dialog on first launch, or you can call `Grant()` /
  `Deny()` from your own UI.

The standard dialog is built at runtime with UI Toolkit - no prefab to import and no
localization package dependency. It reads every string from the localization asset and
falls back to English when a language is incomplete. Assign a theme or a legacy `Font`
on the gate when the default font does not cover your script (for example Korean).

`ConsentLocalization` has one entry per language and a `requiredLanguageCodes` list. The
LevelPlay Manager's **Overview** tab finds the gate in your prefabs/scenes and
reports every required language that is missing or has an empty title, body, accept or
decline string.

#### One-click setup

GDPR consent is on by default, so **Overview > Privacy & consent** flags a helper that has
no gate and offers **Add consent gate** (a helper created with **Create prefab** gets one
automatically). That button:

- adds `ConsentGate` next to `LevelPlayHelper` (inside the prefab, or on the scene object);
- creates `Assets/LevelPlay/Resources/ConsentLocalization.asset` for the languages the game
  already ships (read from I2 Localization sources or Unity Localization locales; English
  when neither is used), filled from built-in translations: en, pt-BR, es, fr, de, it, nl,
  pl, tr, ru, ko, ja, zh-Hans, zh-Hant;
- copies the privacy-policy and terms links the game's own scripts already open;
- assigns a project font to Korean, Japanese or Chinese entries when one is found by file
  name (for example `NotoSansKR`).

Whatever it cannot settle stays on the checklist with its own fix button: missing links,
languages without a built-in translation (**Fill translations** never overwrites text you
wrote), fonts, and **Players can change their consent**, which passes when game code
reopens the dialog (`ConsentGate.Instance.ShowDialog()` from a privacy/settings button).
Whether GDPR applies to your game is a legal question: if it does not, turn
`enableGDPRConsent` off instead of adding the gate. Review the built-in texts with your
own legal and localization team before shipping.

From an editor script or an AI agent, the same setup is
`Wagenheimer.LevelPlayHelper.Editor.ConsentSetup.AddGate(helper)`.

---

## Fallback Behavior (Rewarded Ads)

To protect user experience and retain players even during ad network outages, `ShowRewardedAd` executes a graceful fallback strategy:

1. **Rewarded ad is ready** → Displays ad and grants reward upon completion.
2. **Rewarded not ready, Interstitial is ready** → Shows interstitial and grants reward immediately.
3. **No ads available** → Grants reward directly without showing an ad.

In all cases, an ad reload is queued immediately with exponential backoff.

---

## Runtime Debug Overlay (F8)

In the Unity Editor and Development Builds, tap the **ADS DBG** button or press **F8** to open the runtime diagnostic HUD:

- **WHY NOT LOADING Banner**: Diagnoses the exact root cause of delivery failures (missing keys, consent not granted, paused units, mock state).
- **State Machine Inspection**: Real-time status (`Idle`, `Loading`, `Ready`, `Showing`, `Failed`).
- **Live Event Log**: Color-coded, thread-safe event log with instant **Copy Report** to clipboard.
- **Interactive Triggers**: Manually trigger ad loads, shows, banner toggles, and consent testing.
- **Consent Gate Card**: resolved/consent/stored state, `InitializationGate` status, localization asset and resolved language, missing translations, Grant / Deny / Reset / Show dialog, one-click preview of every language and a copyable consent report.

---

## Production Release Checklist

Before building for release:
- [ ] Open **LevelPlay Manager > Overview** and make sure it says *Ready* (no items under To do).
- [ ] Verify both **ironSource** and **Unity Ads** are marked `LIVE` in the LevelPlay Account tab.
- [ ] Ensure **Enable Test Suite** is disabled.
- [ ] Confirm real App Keys and Ad Unit IDs are entered (no placeholders).
- [ ] Verify native dependencies resolved (`Assets > External Dependency Manager > Android/iOS Resolver`).
- [ ] On Android, verify `AD_ID` permission is declared for target API 33+.

---

## Architecture

```
Your Game Logic
  └── LevelPlayHelper (Singleton MonoBehaviour)
        ├── LevelPlayPrivacySettings (GDPR / CCPA / COPPA)
        ├── LevelPlayAdFormat (Rewarded / Interstitial / Banner)
        └── Unity.Services.LevelPlay (Ads Mediation SDK v9.5.1)
              ├── ironSource Network Demand
              └── Unity Ads Network Demand (Bidding & Waterfall)
```

---

## License

Distributed under the [MIT License](LICENSE).

---

### Wagenheimer Unity ecosystem

[Package Hub](https://github.com/wagenheimer/UnityPackageHub) ·
[Unity Utils](https://github.com/wagenheimer/UnityUtils) ·
[Build Pipeline](https://github.com/wagenheimer/UnityBuildPipeline) ·
[Cloud Save](https://github.com/wagenheimer/UnityCloudSave) ·
[Rate Control](https://github.com/wagenheimer/UnityRateControl) ·
[IAP Helper](https://github.com/wagenheimer/UnityIAPHelper) ·
[LevelPlay Helper](https://github.com/wagenheimer/UnityLevelPlayHelper) ·
[Native Social](https://github.com/wagenheimer/UnityNativeSocial) ·
[Rewired Helper](https://github.com/wagenheimer/RewiredHelper) ·
[Timeline Typewriter](https://github.com/wagenheimer/UnityTimelineTypewriter) ·
[Tk2d Porter](https://github.com/wagenheimer/UnityTk2dPorter) ·
[Tracking](https://github.com/wagenheimer/UnityTracking) ·
[I2 Localization](https://github.com/wagenheimer/UnityI2Localization)

Explore every project at **[wagenheimer.com/opensource](https://wagenheimer.com/opensource)**.
