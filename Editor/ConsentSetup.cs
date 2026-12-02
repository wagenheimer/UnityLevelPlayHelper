using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using UnityEditor;
using UnityEditor.SceneManagement;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// One-click consent setup used by the LevelPlay Manager checklist: adds a <see cref="ConsentGate"/>
    /// next to the helper, creates a translated <see cref="ConsentLocalization"/> for the languages the
    /// game already ships, picks up the privacy/terms links the project already opens, and assigns a
    /// project font for scripts the default UI font cannot draw (Korean, Japanese, Chinese...).
    ///
    /// Everything it detects is reported as evidence so the user can review it; nothing here decides
    /// whether GDPR applies to the game.
    /// </summary>
    public static class ConsentSetup
    {
        public const string LocalizationFolder = "Assets/LevelPlay/Resources";

        // ---------------------------------------------------------------- languages

        /// <summary>
        /// Languages the game ships, read from I2 Localization sources and Unity Localization locales.
        /// Falls back to English when neither package is used.
        /// </summary>
        public static List<string> DetectGameLanguages(out string source)
        {
            var codes = new List<string>();
            var sources = new List<string>();

            foreach (string guid in SafeFindAssets("t:LanguageSourceAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset == null)
                    continue;

                var languages = new SerializedObject(asset).FindProperty("mSource.mLanguages");
                if (languages == null || !languages.isArray)
                    continue;

                for (int i = 0; i < languages.arraySize; i++)
                {
                    var language = languages.GetArrayElementAtIndex(i);
                    var code = language.FindPropertyRelative("Code");
                    var flags = language.FindPropertyRelative("Flags");
                    bool disabled = flags != null && (flags.intValue & 1) != 0;
                    if (code != null && !disabled)
                        AddCode(codes, code.stringValue);
                }

                sources.Add("I2 Localization (" + path + ")");
            }

            foreach (string guid in SafeFindAssets("t:Locale"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset == null)
                    continue;

                var code = new SerializedObject(asset).FindProperty("m_Identifier.m_Code");
                if (code != null && AddCode(codes, code.stringValue) && !sources.Contains("Unity Localization locales"))
                    sources.Add("Unity Localization locales");
            }

            if (codes.Count == 0)
            {
                codes.Add("en");
                source = "no localization package found, English only";
            }
            else
            {
                source = string.Join(", ", sources);
            }

            // English first: it is the dialog's default language.
            int english = codes.FindIndex(c => Prefix(c) == "en");
            if (english > 0)
            {
                string en = codes[english];
                codes.RemoveAt(english);
                codes.Insert(0, en);
            }

            return codes;
        }

        private static bool AddCode(List<string> codes, string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return false;

            code = code.Trim();
            if (codes.Any(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase)))
                return false;

            codes.Add(code);
            return true;
        }

        // ---------------------------------------------------------------- legal links

        private static readonly Regex UrlPattern = new Regex(@"https?://[^\s""'<>\)\]]+", RegexOptions.Compiled);

        // Vendor policy pages that SDK code embeds; they are never the game's own policy.
        private static readonly string[] VendorHosts =
        {
            "unity.com", "unity3d.com", "google.", "apple.com", "facebook.", "meta.com", "applovin", "ironsrc",
            "is.com", "levelplay", "admob", "chartboost", "vungle", "liftoff", "mintegral", "pangle", "bytedance",
            "inmobi", "fyber", "digitalturbine", "moloco", "bigo", "yandex", "microsoft.com", "github.com",
            "gameanalytics", "firebase", "sentry.io", "adjust.com", "appsflyer", "amazon."
        };

        /// <summary>
        /// Privacy policy and terms links the game's own scripts already open. Picks the most
        /// frequent match; empty when nothing is found.
        /// </summary>
        public static void DetectLegalUrls(out string privacy, out string terms)
        {
            var privacyHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var termsHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (string guid in SafeFindAssets("t:MonoScript", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || IsThirdPartyPath(path))
                    continue;

                string text;
                try { text = File.ReadAllText(path); }
                catch { continue; }

                foreach (Match match in UrlPattern.Matches(text))
                {
                    string url = match.Value.TrimEnd('.', ',', ';');
                    string lower = url.ToLowerInvariant();
                    if (VendorHosts.Any(host => lower.Contains(host)))
                        continue;

                    if (lower.Contains("privacy") || lower.Contains("/policy"))
                        Count(privacyHits, url);
                    else if (lower.Contains("terms") || lower.Contains("/tos") || lower.Contains("eula"))
                        Count(termsHits, url);
                }
            }

            privacy = Best(privacyHits);
            terms = Best(termsHits);
        }

        private static bool IsThirdPartyPath(string path)
        {
            string lower = path.Replace('\\', '/').ToLowerInvariant();
            return lower.Contains("/plugins/") || lower.Contains("/externaldependencymanager/")
                   || lower.Contains("/levelplay/") || lower.Contains("/editor/");
        }

        private static void Count(Dictionary<string, int> hits, string url) =>
            hits[url] = hits.TryGetValue(url, out int n) ? n + 1 : 1;

        private static string Best(Dictionary<string, int> hits) =>
            hits.Count == 0 ? "" : hits.OrderByDescending(p => p.Value).ThenBy(p => p.Key.Length).First().Key;

        // ---------------------------------------------------------------- fonts

        /// <summary>True when the language uses a script the package's default dialog font does not draw.</summary>
        public static bool NeedsDedicatedFont(string code)
        {
            switch (Prefix(code))
            {
                case "ko": case "ja": case "zh": case "ar": case "he": case "th": case "hi":
                    return true;
                default:
                    return false;
            }
        }

        private static string[] FontHints(string code)
        {
            switch (Prefix(code))
            {
                case "ko": return new[] { "kr", "korean", "hangul", "nanum", "malgun", "cjk" };
                case "ja": return new[] { "jp", "japanese", "cjk" };
                case "zh": return new[] { "sc", "tc", "chinese", "hans", "hant", "cjk" };
                case "ar": return new[] { "arabic" };
                case "he": return new[] { "hebrew" };
                case "th": return new[] { "thai" };
                case "hi": return new[] { "devanagari", "hindi" };
                default: return Array.Empty<string>();
            }
        }

        /// <summary>A font in Assets whose file name names the language's script, or null.</summary>
        public static Font FindProjectFont(string code)
        {
            var hints = FontHints(code);
            if (hints.Length == 0)
                return null;

            foreach (string guid in SafeFindAssets("t:Font", new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var tokens = Regex.Split(Path.GetFileNameWithoutExtension(path), @"[^A-Za-z]+|(?<=[a-z])(?=[A-Z])")
                    .Where(t => t.Length > 0)
                    .Select(t => t.ToLowerInvariant())
                    .ToList();

                if (hints.Any(h => tokens.Contains(h)))
                {
                    var font = AssetDatabase.LoadAssetAtPath<Font>(path);
                    if (font != null)
                        return font;
                }
            }

            return null;
        }

        /// <summary>Languages that need a dedicated font and have none (no entry font, no gate font).</summary>
        public static List<string> LanguagesWithoutFont(ConsentGate gate, ConsentLocalization localization)
        {
            var result = new List<string>();
            if (gate == null || localization == null || localization.entries == null || gate.UiFont != null)
                return result;

            foreach (var entry in localization.entries)
            {
                if (entry != null && entry.font == null && NeedsDedicatedFont(entry.languageCode))
                    result.Add(entry.languageCode.Trim());
            }

            return result;
        }

        /// <summary>Assigns a matching project font to every language entry that needs one. Returns what it set.</summary>
        public static List<string> AssignFonts(ConsentLocalization localization)
        {
            var assigned = new List<string>();
            if (localization == null || localization.entries == null)
                return assigned;

            Undo.RecordObject(localization, "Assign consent fonts");
            foreach (var entry in localization.entries)
            {
                if (entry == null || entry.font != null || !NeedsDedicatedFont(entry.languageCode))
                    continue;

                var font = FindProjectFont(entry.languageCode);
                if (font == null)
                    continue;

                entry.font = font;
                assigned.Add(entry.languageCode.Trim() + " -> " + AssetDatabase.GetAssetPath(font));
            }

            if (assigned.Count > 0)
            {
                EditorUtility.SetDirty(localization);
                AssetDatabase.SaveAssets();
            }

            return assigned;
        }

        // ---------------------------------------------------------------- localization asset

        /// <summary>
        /// Adds the given languages to <see cref="ConsentLocalization.requiredLanguageCodes"/> and fills
        /// every missing or incomplete entry from <see cref="ConsentTranslations"/>. Existing, complete
        /// entries are never overwritten. Returns the codes that still have no translation.
        /// </summary>
        public static List<string> FillTranslations(ConsentLocalization localization, IEnumerable<string> languages)
        {
            var untranslated = new List<string>();
            if (localization == null)
                return untranslated;

            Undo.RecordObject(localization, "Fill consent translations");

            if (localization.requiredLanguageCodes == null)
                localization.requiredLanguageCodes = new List<string>();
            if (localization.entries == null)
                localization.entries = new List<ConsentLocalization.Entry>();

            var wanted = new List<string>(localization.requiredLanguageCodes.Where(c => !string.IsNullOrWhiteSpace(c)));
            foreach (string code in languages ?? Enumerable.Empty<string>())
            {
                if (!wanted.Any(c => string.Equals(c.Trim(), code, StringComparison.OrdinalIgnoreCase)))
                    wanted.Add(code);
            }

            localization.requiredLanguageCodes = wanted.Select(c => c.Trim()).ToList();
            if (string.IsNullOrWhiteSpace(localization.defaultLanguageCode))
                localization.defaultLanguageCode = "en";

            // The default language must exist even when the game does not list it.
            var all = new List<string>(localization.requiredLanguageCodes);
            if (!all.Any(c => Prefix(c) == Prefix(localization.defaultLanguageCode)))
                all.Insert(0, localization.defaultLanguageCode);

            foreach (string code in all)
            {
                if (localization.HasCompleteEntry(code))
                    continue;

                var translated = ConsentTranslations.Create(code);
                if (translated == null)
                {
                    untranslated.Add(code);
                    continue;
                }

                var existing = localization.Find(code);
                if (existing == null)
                {
                    localization.entries.Add(translated);
                    continue;
                }

                // Keep whatever the user already wrote; fill only the empty fields.
                if (string.IsNullOrWhiteSpace(existing.title)) existing.title = translated.title;
                if (string.IsNullOrWhiteSpace(existing.body)) existing.body = translated.body;
                if (string.IsNullOrWhiteSpace(existing.accept)) existing.accept = translated.accept;
                if (string.IsNullOrWhiteSpace(existing.decline)) existing.decline = translated.decline;
                if (string.IsNullOrWhiteSpace(existing.privacyPolicy)) existing.privacyPolicy = translated.privacyPolicy;
                if (string.IsNullOrWhiteSpace(existing.terms)) existing.terms = translated.terms;
            }

            EditorUtility.SetDirty(localization);
            AssetDatabase.SaveAssets();
            return untranslated;
        }

        /// <summary>Creates a translated localization asset for the game's languages.</summary>
        public static ConsentLocalization CreateLocalization(List<string> languages, out List<string> untranslated)
        {
            EnsureFolder(LocalizationFolder);
            string path = AssetDatabase.GenerateUniqueAssetPath(LocalizationFolder + "/ConsentLocalization.asset");

            var asset = ScriptableObject.CreateInstance<ConsentLocalization>();
            asset.requiredLanguageCodes = new List<string>();
            AssetDatabase.CreateAsset(asset, path);

            untranslated = FillTranslations(asset, languages);
            AssignFonts(asset);
            return asset;
        }

        // ---------------------------------------------------------------- gate

        /// <summary>Result of <see cref="AddGate"/>, for the log and the checklist evidence.</summary>
        public sealed class Report
        {
            public string GateLocation = "";
            public string LocalizationPath = "";
            public string LanguageSource = "";
            public List<string> Languages = new List<string>();
            public List<string> Untranslated = new List<string>();
            public string PrivacyUrl = "";
            public string TermsUrl = "";

            public override string ToString() =>
                "[LevelPlayHelper] Consent gate added to " + GateLocation +
                "\n  localization: " + LocalizationPath +
                "\n  languages: " + string.Join(", ", Languages) + " (from " + LanguageSource + ")" +
                (Untranslated.Count > 0 ? "\n  NO built-in translation (fill by hand): " + string.Join(", ", Untranslated) : "") +
                "\n  privacyPolicyUrl: " + (string.IsNullOrEmpty(PrivacyUrl) ? "(not found, set it on the ConsentGate)" : PrivacyUrl) +
                "\n  termsUrl: " + (string.IsNullOrEmpty(TermsUrl) ? "(not found, set it on the ConsentGate)" : TermsUrl);
        }

        /// <summary>
        /// Adds a fully configured <see cref="ConsentGate"/> to the GameObject that holds the helper:
        /// inside the prefab asset when the helper lives in one, otherwise on the scene object.
        /// </summary>
        public static Report AddGate(LevelPlayHelper helper)
        {
            if (helper == null)
                throw new ArgumentNullException(nameof(helper));

            var report = new Report();
            report.Languages = DetectGameLanguages(out report.LanguageSource);
            DetectLegalUrls(out report.PrivacyUrl, out report.TermsUrl);

            var localization = CreateLocalization(report.Languages, out report.Untranslated);
            report.LocalizationPath = AssetDatabase.GetAssetPath(localization);

            string prefabPath = AssetDatabase.GetAssetPath(helper);
            if (!string.IsNullOrEmpty(prefabPath))
            {
                string relative = RelativePath(helper.transform);
                var root = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var target = string.IsNullOrEmpty(relative) ? root.transform : root.transform.Find(relative);
                    if (target == null)
                        throw new InvalidOperationException("Could not find '" + relative + "' inside " + prefabPath + ".");

                    if (!target.TryGetComponent(out ConsentGate gate))
                        gate = target.gameObject.AddComponent<ConsentGate>();
                    Configure(gate, localization, report);
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }

                report.GateLocation = prefabPath;
            }
            else
            {
                if (!helper.TryGetComponent(out ConsentGate gate))
                    gate = Undo.AddComponent<ConsentGate>(helper.gameObject);
                Configure(gate, localization, report);
                EditorSceneManager.MarkSceneDirty(helper.gameObject.scene);
                EditorSceneManager.SaveScene(helper.gameObject.scene);
                report.GateLocation = helper.gameObject.scene.path + " (" + helper.gameObject.name + ")";
            }

            AssetDatabase.SaveAssets();
            Debug.Log(report.ToString());
            return report;
        }

        private static void Configure(ConsentGate gate, ConsentLocalization localization, Report report)
        {
            var so = new SerializedObject(gate);
            Set(so, "localization", p => p.objectReferenceValue = localization);
            Set(so, "gateSdkInitialization", p => p.boolValue = true);
            Set(so, "showDialogOnStart", p => p.boolValue = true);
            Set(so, "privacyPolicyUrl", p => { if (string.IsNullOrWhiteSpace(p.stringValue)) p.stringValue = report.PrivacyUrl; });
            Set(so, "termsUrl", p => { if (string.IsNullOrWhiteSpace(p.stringValue)) p.stringValue = report.TermsUrl; });
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Writes the detected links into empty link fields of an existing gate.</summary>
        public static bool ApplyLegalUrls(ConsentGate gate, string privacy, string terms)
        {
            bool changed = false;
            EditGate(gate, so =>
            {
                Set(so, "privacyPolicyUrl", p =>
                {
                    if (string.IsNullOrWhiteSpace(p.stringValue) && !string.IsNullOrEmpty(privacy)) { p.stringValue = privacy; changed = true; }
                });
                Set(so, "termsUrl", p =>
                {
                    if (string.IsNullOrWhiteSpace(p.stringValue) && !string.IsNullOrEmpty(terms)) { p.stringValue = terms; changed = true; }
                });
            });
            return changed;
        }

        /// <summary>Applies an edit to a gate wherever it lives (prefab asset or open scene) and saves it.</summary>
        public static void EditGate(ConsentGate gate, Action<SerializedObject> edit)
        {
            var so = new SerializedObject(gate);
            edit(so);
            so.ApplyModifiedProperties();

            if (EditorUtility.IsPersistent(gate))
            {
                EditorUtility.SetDirty(gate);
                AssetDatabase.SaveAssets();
            }
            else if (gate.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(gate.gameObject.scene);
                EditorSceneManager.SaveScene(gate.gameObject.scene);
            }
        }

        private static void Set(SerializedObject so, string name, Action<SerializedProperty> apply)
        {
            var property = so.FindProperty(name);
            if (property != null)
                apply(property);
        }

        // ---------------------------------------------------------------- helpers

        private static string RelativePath(Transform transform)
        {
            var parts = new List<string>();
            for (var t = transform; t.parent != null; t = t.parent)
                parts.Insert(0, t.name);
            return string.Join("/", parts);
        }

        public static string Prefix(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return "";
            string lower = code.Trim().Replace('_', '-').ToLowerInvariant();
            int dash = lower.IndexOf('-');
            return dash > 0 ? lower.Substring(0, dash) : lower;
        }

        private static string[] SafeFindAssets(string filter, string[] folders = null)
        {
            try
            {
                return folders == null ? AssetDatabase.FindAssets(filter) : AssetDatabase.FindAssets(filter, folders);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;

            string parent = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(parent))
                return;

            parent = parent.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
