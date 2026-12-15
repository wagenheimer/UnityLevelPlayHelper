using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Consent-gate checks for <see cref="SetupChecklistView"/>.
    ///
    /// The checklist must find the gate the project actually uses (prefab or open scene) and
    /// verify that its <see cref="ConsentLocalization"/> covers every required language.
    /// </summary>
    internal sealed partial class SetupChecklistView
    {
        private const string ConsentDocsUrl =
            "https://docs.unity.com/en-us/grow/levelplay/sdk/unity/regulation-advanced-settings";

        private void CheckConsentGate()
        {
            var gates = FindConsentGates();

            if (gates.Count == 0)
            {
                bool gdprEnabled = helpers
                    .Select(h => h.Component)
                    .Distinct()
                    .Any(h =>
                    {
                        var so = new SerializedObject(h);
                        return GetNestedBool(so.FindProperty("consentConfig"), "enableGDPRConsent", true);
                    });

                var notFound = Add(CheckStatus.Fail, "Consent gate not found",
                    gdprEnabled
                        ? "GDPR consent is enabled on the helper, but there is no ConsentGate in the project. " +
                          "The SDK is initialized before the player can answer, which is not a valid consent flow. " +
                          "Add the ConsentGate component next to LevelPlayHelper (one click: it is created translated " +
                          "for the game's languages, with the privacy/terms links the game already opens). " +
                          "If the game does not ship to the EEA/UK, turn enableGDPRConsent off instead."
                        : "No ConsentGate component found. Add one when your app must collect GDPR, US-state or COPPA consent before ads initialize.",
                    ConsentDocsUrl);

                var target = helpers.Select(h => h.Component).FirstOrDefault(h => h != null);
                if (target != null)
                {
                    var languages = ConsentSetup.DetectGameLanguages(out string languageSource);
                    ConsentSetup.DetectLegalUrls(out string privacyUrl, out string termsUrl);
                    notFound.WithFacts(
                        "helper: " + DescribeHelper(target),
                        "game languages: " + string.Join(", ", languages) + " (" + languageSource + ")",
                        "built-in translations missing for: " + DescribeOrNone(languages.Where(c => !ConsentTranslations.Has(c))),
                        "privacy link found in game code: " + (string.IsNullOrEmpty(privacyUrl) ? "none" : privacyUrl),
                        "terms link found in game code: " + (string.IsNullOrEmpty(termsUrl) ? "none" : termsUrl));

                    Fix(notFound, "Add consent gate", () =>
                    {
                        var report = ConsentSetup.AddGate(target);
                        var localization = AssetDatabase.LoadAssetAtPath<ConsentLocalization>(report.LocalizationPath);
                        if (localization != null)
                        {
                            Selection.activeObject = localization;
                            EditorGUIUtility.PingObject(localization);
                        }
                        RunChecks();
                    });
                }
                return;
            }

            foreach (var gate in gates)
            {
                var so = new SerializedObject(gate);
                string where = DescribeGate(gate);

                var localizationProp = so.FindProperty("localization");
                var localization = localizationProp != null
                    ? localizationProp.objectReferenceValue as ConsentLocalization
                    : gate.Localization;

                if (localization == null)
                {
                    Add(CheckStatus.Fail, "Consent gate has no localization",
                        "The player would see the built-in English fallback. Assign a ConsentLocalization asset so the dialog follows the device language.",
                        ConsentDocsUrl,
                        "Create translated localization",
                        () => CreateConsentLocalizationFor(gate))
                        .WithFacts("gate: " + where);
                }
                else
                {
                    Add(CheckStatus.Pass, "Consent gate has localization",
                        "The gate resolves the dialog strings from '" + localization.name + "'.",
                        ConsentDocsUrl)
                        .WithFacts("gate: " + where,
                                   "languages: " + DescribeLanguages(localization));
                }

                bool gateInit = true;
                var gateInitProp = so.FindProperty("gateSdkInitialization");
                if (gateInitProp != null)
                    gateInit = gateInitProp.boolValue;

                Add(gateInit ? CheckStatus.Pass : CheckStatus.Warning,
                    "Consent gate controls SDK initialization",
                    gateInit
                        ? "LevelPlayHelper.InitializationGate stays closed until the player answers."
                        : "The gate is not wired to InitializationGate. LevelPlay may initialize before consent is collected.",
                    ConsentDocsUrl)
                    .WithFacts("gate: " + where);

                var deferProp = so.FindProperty("deferToCoordinator");
                bool defers = deferProp == null || deferProp.boolValue;

                var deferItem = Add(defers ? CheckStatus.Pass : CheckStatus.Fail,
                    "Consent gate waits for the startup coordinator",
                    defers
                        ? "The gate queues the dialog behind the loading screen and after other modals close."
                        : "The gate opens the dialog directly in Start(), which can show it during a scene load or on top of another dialog.",
                    ConsentDocsUrl)
                    .WithFacts("gate: " + where);

                if (!defers && deferProp != null)
                {
                    Fix(deferItem, "Defer to coordinator", () =>
                    {
                        so.Update();
                        deferProp.boolValue = true;
                        so.ApplyModifiedProperties();
                        EditorUtility.SetDirty(gate);
                        RunChecks();
                    });
                }

                var privacy = so.FindProperty("privacyPolicyUrl");
                var terms = so.FindProperty("termsUrl");
                bool hasPrivacy = privacy != null && !string.IsNullOrWhiteSpace(privacy.stringValue);
                bool hasTerms = terms != null && !string.IsNullOrWhiteSpace(terms.stringValue);

                if (!hasPrivacy || !hasTerms)
                {
                    ConsentSetup.DetectLegalUrls(out string foundPrivacy, out string foundTerms);
                    bool canFill = (!hasPrivacy && !string.IsNullOrEmpty(foundPrivacy))
                                   || (!hasTerms && !string.IsNullOrEmpty(foundTerms));

                    var links = Add(CheckStatus.Warning, "Consent gate legal links",
                        "Store policies expect a reachable privacy policy (and usually terms). Empty links are hidden from the dialog.",
                        ConsentDocsUrl)
                        .WithFacts("privacyPolicyUrl: " + (hasPrivacy ? privacy.stringValue : "empty"),
                                   "termsUrl: " + (hasTerms ? terms.stringValue : "empty"),
                                   "privacy link found in game code: " + (string.IsNullOrEmpty(foundPrivacy) ? "none" : foundPrivacy),
                                   "terms link found in game code: " + (string.IsNullOrEmpty(foundTerms) ? "none" : foundTerms));

                    if (canFill)
                        Fix(links, "Use the game's links", () =>
                        {
                            ConsentSetup.ApplyLegalUrls(gate, foundPrivacy, foundTerms);
                            RunChecks();
                        });
                    else
                        Fix(links, "Select gate", () => SelectGate(gate));
                }
                else
                {
                    Add(CheckStatus.Pass, "Consent gate legal links",
                        "The dialog links to the privacy policy and the terms.",
                        ConsentDocsUrl)
                        .WithFacts("privacyPolicyUrl: " + privacy.stringValue, "termsUrl: " + terms.stringValue);
                }

                CheckConsentFonts(gate, localization, where);
            }

            CheckConsentCanBeChanged();
            CheckStartupSequence();
        }

        /// <summary>
        /// The mandatory startup sequence (consent, then ATT, through the coordinator). Same audit the build uses:
        /// a Fail here blocks Android and iOS builds.
        /// </summary>
        private void CheckStartupSequence()
        {
            foreach (var finding in StartupSequenceAudit.Run())
            {
                var status = finding.Severity switch
                {
                    StartupSeverity.Fail => CheckStatus.Fail,
                    StartupSeverity.Warning => CheckStatus.Warning,
                    StartupSeverity.Pass => CheckStatus.Pass,
                    _ => CheckStatus.Info
                };

                var detail = finding.Detail;
                if (!string.IsNullOrEmpty(finding.HowToFix))
                    detail += " HOW TO FIX: " + finding.HowToFix;

                var item = Add(status, finding.Title, detail, ConsentDocsUrl);
                if (finding.Files.Count > 0)
                    item.WithFacts(finding.Files.Select(f => "file: " + f).ToArray());

                if (finding.AutoFix != null)
                {
                    var fix = finding.AutoFix;
                    Fix(item, finding.AutoFixLabel ?? "Fix", () =>
                    {
                        fix();
                        AssetDatabase.SaveAssets();
                        RunChecks();
                    });
                }
            }
        }

        /// <summary>Languages such as Korean need a font that has their glyphs, or the dialog draws empty boxes.</summary>
        private void CheckConsentFonts(ConsentGate gate, ConsentLocalization localization, string where)
        {
            if (localization == null)
                return;

            var missing = ConsentSetup.LanguagesWithoutFont(gate, localization);
            if (missing.Count == 0)
            {
                if (localization.entries != null
                    && localization.entries.Any(e => e != null && ConsentSetup.NeedsDedicatedFont(e.languageCode)))
                {
                    Add(CheckStatus.Pass, "Consent dialog fonts",
                        "Every language that needs its own script has a font assigned.", ConsentDocsUrl)
                        .WithFacts("gate: " + where);
                }
                return;
            }

            var found = missing
                .Select(c => new { Code = c, Font = ConsentSetup.FindProjectFont(c) })
                .ToList();

            var item = Add(CheckStatus.Fail, "Consent dialog fonts",
                "The default dialog font has no glyphs for " + string.Join(", ", missing) +
                ": the text would show as empty boxes. Assign a font that covers the script to the language entry " +
                "(or one font that covers every language to ConsentGate.uiFont).",
                ConsentDocsUrl)
                .WithFacts(found.Select(f => f.Code + ": " + (f.Font != null
                    ? "project font " + AssetDatabase.GetAssetPath(f.Font)
                    : "no matching font in Assets")).ToArray());

            if (found.Any(f => f.Font != null))
            {
                Fix(item, "Assign project fonts", () =>
                {
                    var assigned = ConsentSetup.AssignFonts(localization);
                    Debug.Log("[LevelPlayHelper] Consent fonts assigned: " + DescribeOrNone(assigned));
                    RunChecks();
                });
            }
            else
            {
                Fix(item, "Select localization", () =>
                {
                    Selection.activeObject = localization;
                    EditorGUIUtility.PingObject(localization);
                });
            }
        }

        /// <summary>
        /// GDPR consent must be as easy to withdraw as to give, so the game needs a way to reopen the
        /// dialog (a privacy button calling ConsentGate.Instance.ShowDialog()).
        /// </summary>
        private void CheckConsentCanBeChanged()
        {
            string[] calls = { "ConsentGate.Instance", ".ShowDialog()", ".ResetConsent()" };
            var users = new List<string>();

            foreach (string guid in AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    continue;

                string text;
                try { text = File.ReadAllText(path); }
                catch (IOException) { continue; }

                if (text.Contains("ConsentGate") && calls.Any(c => text.Contains(c)))
                    users.Add(path);
            }

            if (users.Count > 0)
            {
                Add(CheckStatus.Pass, "Players can change their consent",
                    "Game code reopens the consent dialog, so the answer can be withdrawn later.", ConsentDocsUrl)
                    .WithFacts(users.Select(u => "uses: " + u).ToArray());
                return;
            }

            var item = Add(CheckStatus.Warning, "Players can change their consent",
                "The dialog says the choice can be changed at any time, but no game code reopens it. Add a privacy " +
                "button (settings or about screen) that calls ConsentGate.Instance.ShowDialog(), in a script that carries the " +
                "comment '" + StartupSequenceAudit.AllowManualMarker + "' (otherwise the startup-sequence audit treats the call as a manual show). The new answer is " +
                "stored and passed to the SDK right away.",
                ConsentDocsUrl);
            item.Prompt = BuildPrompt(item,
                "Find the game's settings, options or privacy/terms screen. Add a \"Privacy choices\" button there " +
                "(localized like the screen's other buttons) whose click calls " +
                "Wagenheimer.LevelPlayHelper.ConsentGate.Instance?.ShowDialog(). Keep the screen's existing style.");
        }

        private void CheckConsentTranslations()
        {
            var assets = FindConsentLocalizations();
            if (assets.Count == 0)
                return;

            foreach (var localization in assets)
            {
                var required = localization.requiredLanguageCodes;
                if (required == null || required.Count == 0)
                {
                    var undeclared = Add(CheckStatus.Warning, "Consent translations not declared (" + localization.name + ")",
                        "No required languages are listed, so the checklist cannot prove the dialog is translated. " +
                        "List every shipped language code (for example en, pt-BR, es, fr, de, it, nl, ru, ko).",
                        ConsentDocsUrl);
                    var target = localization;
                    Fix(undeclared, "Use the game's languages", () =>
                    {
                        var languages = ConsentSetup.DetectGameLanguages(out _);
                        var left = ConsentSetup.FillTranslations(target, languages);
                        ConsentSetup.AssignFonts(target);
                        Debug.Log("[LevelPlayHelper] Consent languages set to " + string.Join(", ", languages) +
                                  ". Still untranslated: " + DescribeOrNone(left));
                        RunChecks();
                    });
                    continue;
                }

                var missing = localization.MissingRequiredLanguages();
                var incomplete = new List<string>();

                foreach (string code in required)
                {
                    if (string.IsNullOrWhiteSpace(code))
                        continue;

                    var fields = localization.IncompleteFields(code.Trim());
                    if (fields.Count > 0)
                        incomplete.Add(code.Trim() + " (" + string.Join(", ", fields) + ")");
                }

                var facts = new List<string>
                {
                    "required: " + string.Join(", ", required.Where(c => !string.IsNullOrWhiteSpace(c))),
                    "available: " + DescribeLanguages(localization)
                };

                if (missing.Count > 0)
                    facts.Add("missing: " + string.Join(", ", missing));

                if (incomplete.Count > 0)
                    facts.Add("incomplete: " + string.Join("; ", incomplete));

                var defaultEntry = localization.Find(localization.defaultLanguageCode);
                if (defaultEntry == null)
                    facts.Add("default language '" + localization.defaultLanguageCode + "' has no entry");

                CheckResult item = Add(
                    missing.Count == 0 && incomplete.Count == 0 && defaultEntry != null
                        ? CheckStatus.Pass
                        : CheckStatus.Fail,
                    "Consent translations (" + localization.name + ")",
                    missing.Count == 0 && incomplete.Count == 0 && defaultEntry != null
                        ? "Every required language is complete."
                        : "The consent dialog would fall back to English for the languages above. Fill the missing strings before shipping.",
                    ConsentDocsUrl);

                item.WithFacts(facts.ToArray());

                if (missing.Count > 0 || incomplete.Count > 0)
                {
                    bool fillable = missing.Any(ConsentTranslations.Has)
                                    || required.Any(c => !string.IsNullOrWhiteSpace(c)
                                                         && localization.IncompleteFields(c.Trim()).Count > 0
                                                         && ConsentTranslations.Has(c));

                    if (fillable)
                    {
                        Fix(item, "Fill translations", () =>
                        {
                            var left = ConsentSetup.FillTranslations(localization, null);
                            ConsentSetup.AssignFonts(localization);
                            Debug.Log("[LevelPlayHelper] Consent translations filled. Still untranslated: " + DescribeOrNone(left));
                            RunChecks();
                        });
                    }
                    else
                    {
                        Fix(item, "Select localization", () =>
                        {
                            Selection.activeObject = localization;
                            EditorGUIUtility.PingObject(localization);
                        });
                    }
                }
            }
        }

        // ---------------------------------------------------------------- discovery

        private List<ConsentGate> FindConsentGates()
        {
            var result = new List<ConsentGate>();
            var seen = new HashSet<ConsentGate>();

            foreach (string guid in AssetDatabase.FindAssets("t:Prefab"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null)
                    continue;

                foreach (var gate in prefab.GetComponentsInChildren<ConsentGate>(true))
                {
                    if (gate != null && seen.Add(gate))
                        result.Add(gate);
                }
            }

            foreach (var gate in Resources.FindObjectsOfTypeAll<ConsentGate>())
            {
                if (gate == null || EditorUtility.IsPersistent(gate))
                    continue;
                if (!gate.gameObject.scene.IsValid())
                    continue;
                if (seen.Add(gate))
                    result.Add(gate);
            }

            return result;
        }

        private List<ConsentLocalization> FindConsentLocalizations()
        {
            var result = new List<ConsentLocalization>();

            foreach (string guid in AssetDatabase.FindAssets("t:ConsentLocalization"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<ConsentLocalization>(path);
                if (asset != null && !result.Contains(asset))
                    result.Add(asset);
            }

            foreach (var gate in FindConsentGates())
            {
                if (gate.Localization != null && !result.Contains(gate.Localization))
                    result.Add(gate.Localization);
            }

            return result;
        }

        // ---------------------------------------------------------------- helpers

        private static string DescribeGate(ConsentGate gate)
        {
            string path = AssetDatabase.GetAssetPath(gate);
            if (!string.IsNullOrEmpty(path))
                return path;

            var scene = gate.gameObject.scene;
            if (scene.IsValid() && !string.IsNullOrEmpty(scene.path))
                return scene.path;

            return gate.gameObject.name;
        }

        private static string DescribeLanguages(ConsentLocalization localization)
        {
            if (localization.entries == null || localization.entries.Count == 0)
                return "none";

            return string.Join(", ", localization.entries
                .Where(e => e != null && !string.IsNullOrWhiteSpace(e.languageCode))
                .Select(e => e.languageCode.Trim()));
        }

        private void CreateConsentLocalizationFor(ConsentGate gate)
        {
            var languages = ConsentSetup.DetectGameLanguages(out _);
            var asset = ConsentSetup.CreateLocalization(languages, out var untranslated);
            ConsentSetup.EditGate(gate, so =>
            {
                var prop = so.FindProperty("localization");
                if (prop != null)
                    prop.objectReferenceValue = asset;
            });

            if (untranslated.Count > 0)
                Debug.LogWarning("[LevelPlayHelper] No built-in consent translation for: " + string.Join(", ", untranslated) +
                                 ". Fill them in " + AssetDatabase.GetAssetPath(asset) + ".");

            Selection.activeObject = asset;
            EditorGUIUtility.PingObject(asset);
            RunChecks();
        }

        private static void SelectGate(ConsentGate gate)
        {
            Selection.activeObject = gate.gameObject;
            EditorGUIUtility.PingObject(gate.gameObject);
        }

        private static string DescribeHelper(LevelPlayHelper helper)
        {
            string path = AssetDatabase.GetAssetPath(helper);
            return string.IsNullOrEmpty(path)
                ? helper.gameObject.scene.path + " (" + helper.gameObject.name + ")"
                : path;
        }

        private static string DescribeOrNone(IEnumerable<string> values)
        {
            var list = values?.Where(v => !string.IsNullOrWhiteSpace(v)).ToList() ?? new List<string>();
            return list.Count == 0 ? "none" : string.Join(", ", list);
        }
    }
}
