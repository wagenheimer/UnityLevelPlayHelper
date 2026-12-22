using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

using UnityEditor;

using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>Severity of a startup-sequence finding. <see cref="Fail"/> stops Android and iOS builds.</summary>
    internal enum StartupSeverity
    {
        Pass,
        Info,
        Warning,
        Fail
    }

    /// <summary>One result of <see cref="StartupSequenceAudit"/>, written so a person or an AI can act on it.</summary>
    internal sealed class StartupFinding
    {
        public string Id;
        public StartupSeverity Severity;
        public string Title;

        /// <summary>What is wrong and why it matters.</summary>
        public string Detail;

        /// <summary>Exact steps to fix it by hand or for an AI agent.</summary>
        public string HowToFix;

        /// <summary>Files involved.</summary>
        public readonly List<string> Files = new List<string>();

        /// <summary>One-click fix, when it is safe to automate (prefab settings only).</summary>
        public Action AutoFix;

        public string AutoFixLabel;
    }

    /// <summary>
    /// Checks that a project uses the mandatory startup sequence of this package (ConsentGate through the
    /// <see cref="StartupModalCoordinator"/>, then ATT) and nothing parallel to it. The Setup Checker shows the
    /// findings; <see cref="StartupSequenceBuildGuard"/> stops Android/iOS builds on any <see cref="StartupSeverity.Fail"/>.
    /// It reads the project's text files (YAML prefabs/scenes and C#), so it also works in batch mode.
    /// </summary>
    internal static class StartupSequenceAudit
    {
        private const string RulesDoc = "Packages/com.wagenheimer.levelplayhelper/docs/STARTUP_SEQUENCE.md";

        /// <summary>Put this comment in the script of the Options 'change my privacy choice' button.</summary>
        internal const string AllowManualMarker = "startup-sequence: allow-manual-consent";

        private static readonly string[] LegacyCodeMarkers =
        {
            "TermsPrivacyAccepted", "formTermsPrivacy", "formPrivacy", "FormTermsPrivacy", "FormPrivacy"
        };

        private static readonly string[] ManualShowMarkers =
        {
            "ConsentGate.Instance.ShowDialog(", "ConsentDialog.Show(", "ConsentGate.Instance.ShowDialogPreview("
        };

        private static readonly Regex LegacyAssetName =
            new Regex(@"(^|/)(form)?(terms)?privacy(policy)?(terms)?[^/]*\.(prefab|unity)$|(^|/)formterms[^/]*\.(prefab|unity)$",
                RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<StartupFinding> Run()
        {
            var findings = new List<StartupFinding>();
            var texts = ProjectTexts.Load();

            CheckGate(findings, texts);
            CheckLegacyDialogs(findings, texts);
            CheckManualShow(findings, texts);
            CheckGameHooks(findings, texts);
            StartupPaidEditionAudit.Check(findings);
            return findings;
        }

        public static bool HasFailure(List<StartupFinding> findings)
        {
            foreach (var finding in findings)
            {
                if (finding.Severity == StartupSeverity.Fail)
                    return true;
            }

            return false;
        }

        // ── Consent gate ─────────────────────────────────────────────────────

        private static void CheckGate(List<StartupFinding> findings, ProjectTexts texts)
        {
            var guid = ScriptGuid("ConsentGate");
            var gates = new List<GateInfo>();

            if (!string.IsNullOrEmpty(guid))
            {
                foreach (var asset in texts.YamlAssets)
                    gates.AddRange(ReadGates(asset.Path, asset.Text, guid));
            }

            if (gates.Count == 0)
            {
                findings.Add(new StartupFinding
                {
                    Id = "gate-missing",
                    Severity = StartupSeverity.Fail,
                    Title = "No ConsentGate in the project",
                    Detail = "Every game that uses LevelPlayHelper must show the privacy/ads consent dialog through the ConsentGate. " +
                             "Without it ads initialize with no answer and the startup sequence (consent, then ATT) has nothing to run.",
                    HowToFix = "Open Tools > Wagenheimer > LevelPlay > Setup Checker and press 'Add consent gate' (it creates the component " +
                               "next to LevelPlayHelper with the game's languages and legal links). By hand: add the ConsentGate component to " +
                               "the same prefab/object as LevelPlayHelper, assign a ConsentLocalization, keep showDialogOnStart and " +
                               "deferToCoordinator ON. Do not write a dialog of your own. See " + RulesDoc + "."
                });
                return;
            }

            foreach (var gate in gates)
            {
                if (!gate.ShowDialogOnStart)
                {
                    var finding = new StartupFinding
                    {
                        Id = "gate-no-show",
                        Severity = StartupSeverity.Fail,
                        Title = "ConsentGate.showDialogOnStart is off",
                        Detail = "The dialog is only shown when game code calls it. The sequence must run by itself, so the queue has to own it. " +
                                 "Games that open it manually put it over loading or over Create Player.",
                        HowToFix = "Set showDialogOnStart = true on the ConsentGate (and delete the game code that calls ShowDialog). " +
                                   "Rule: the game never shows the consent dialog; the StartupModalCoordinator does."
                    };
                    finding.Files.Add(gate.Path);
                    AttachPrefabFix(finding, gate, "showDialogOnStart");
                    findings.Add(finding);
                }

                if (!gate.DeferToCoordinator)
                {
                    var finding = new StartupFinding
                    {
                        Id = "gate-no-defer",
                        Severity = StartupSeverity.Fail,
                        Title = "ConsentGate.deferToCoordinator is off",
                        Detail = "The dialog opens directly in Start(), possibly during a scene load or over another dialog.",
                        HowToFix = "Set deferToCoordinator = true on the ConsentGate."
                    };
                    finding.Files.Add(gate.Path);
                    AttachPrefabFix(finding, gate, "deferToCoordinator");
                    findings.Add(finding);
                }

                if (!gate.GateSdkInitialization)
                {
                    var finding = new StartupFinding
                    {
                        Id = "gate-no-init-gate",
                        Severity = StartupSeverity.Fail,
                        Title = "ConsentGate.gateSdkInitialization is off",
                        Detail = "LevelPlay can initialize before the player answers, which is not a valid consent flow.",
                        HowToFix = "Set gateSdkInitialization = true on the ConsentGate."
                    };
                    finding.Files.Add(gate.Path);
                    AttachPrefabFix(finding, gate, "gateSdkInitialization");
                    findings.Add(finding);
                }
            }

            if (!findings.Exists(f => f.Id.StartsWith("gate-", StringComparison.Ordinal)))
            {
                findings.Add(new StartupFinding
                {
                    Id = "gate-ok",
                    Severity = StartupSeverity.Pass,
                    Title = "ConsentGate is set up for the startup sequence",
                    Detail = "showDialogOnStart, deferToCoordinator and gateSdkInitialization are on."
                });
            }
        }

        private static void AttachPrefabFix(StartupFinding finding, GateInfo gate, string field)
        {
            if (!gate.Path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                finding.HowToFix += " (The gate is in a scene: open " + gate.Path + " and set it on the component.)";
                return;
            }

            finding.AutoFixLabel = "Turn " + field + " on";
            finding.AutoFix = () => SetPrefabBool(gate.Path, field, true);
        }

        private static void SetPrefabBool(string prefabPath, string field, bool value)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                foreach (var gate in root.GetComponentsInChildren<ConsentGate>(true))
                {
                    var so = new SerializedObject(gate);
                    var property = so.FindProperty(field);
                    if (property == null)
                        continue;

                    property.boolValue = value;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ── Legacy dialogs ───────────────────────────────────────────────────

        private static void CheckLegacyDialogs(List<StartupFinding> findings, ProjectTexts texts)
        {
            var files = new List<string>();

            foreach (var code in texts.Code)
            {
                if (IsEditorOnly(code.Path))
                    continue;

                var source = StripComments(code.Text);
                foreach (var marker in LegacyCodeMarkers)
                {
                    if (source.Contains(marker))
                    {
                        files.Add(code.Path + "  (" + marker + ")");
                        break;
                    }
                }
            }

            foreach (var asset in texts.YamlAssets)
            {
                if (LegacyAssetName.IsMatch(asset.Path.Replace('\\', '/')))
                    files.Add(asset.Path + "  (legacy dialog asset)");
            }

            if (files.Count == 0)
            {
                findings.Add(new StartupFinding
                {
                    Id = "legacy-none",
                    Severity = StartupSeverity.Pass,
                    Title = "No legacy terms/privacy dialog",
                    Detail = "The ConsentGate is the only privacy dialog."
                });
                return;
            }

            var finding = new StartupFinding
            {
                Id = "legacy-dialog",
                Severity = StartupSeverity.Fail,
                Title = "Legacy terms/privacy dialog (formTermsPrivacy / formPrivacy) still in the project",
                Detail = "The ConsentGate already shows the privacy policy and terms links and stores the answer; it also migrates " +
                         "TermsPrivacyAccepted = 1 to UserConsent, so players who accepted the old dialog are not asked again. " +
                         "A second dialog makes two privacy windows appear, one over the other, and can open over Create Player.",
                HowToFix = "1) Delete the code that opens the old dialog and every read/write of TermsPrivacyAccepted " +
                           "(do not delete the key from PlayerPrefs of old saves: ConsentGate migrates it). " +
                           "2) Delete the form/prefab and remove it from the scenes and from the Dialogs list. " +
                           "3) Keep the 'Privacy' and 'Terms' buttons of the Extras/Options screen: they open the URLs, they are not a startup dialog. " +
                           "4) If the game needs to read the answer, use ConsentGate.IsResolved / ConsentGate.HasConsent. " +
                           "5) Run the Setup Checker again. Details: " + RulesDoc + " section 'Retiring formTermsPrivacy'."
            };
            finding.Files.AddRange(files);
            findings.Add(finding);
        }

        private static void CheckManualShow(List<StartupFinding> findings, ProjectTexts texts)
        {
            var files = new List<string>();
            foreach (var code in texts.Code)
            {
                if (code.Text.Contains(AllowManualMarker))
                    continue;

                if (IsEditorOnly(code.Path))
                    continue;

                var source = StripComments(code.Text);
                foreach (var marker in ManualShowMarkers)
                {
                    if (source.Contains(marker))
                    {
                        files.Add(code.Path + "  (" + marker + ")");
                        break;
                    }
                }
            }

            if (files.Count == 0)
                return;

            var finding = new StartupFinding
            {
                Id = "manual-show",
                Severity = StartupSeverity.Fail,
                Title = "Game code opens the consent dialog by itself",
                Detail = "The consent dialog and the ATT alert are shown by the StartupModalCoordinator, in order, only on a calm screen. " +
                         "A manual ShowDialog bypasses the queue and can put the dialog over loading, Create Player or the ATT alert.",
                HowToFix = "Delete the call. If the game needs a safe-moment rule (for example 'a player profile exists'), set " +
                           "StartupModalCoordinator.SafeMomentProvider = () => <rule>; instead of choosing the moment yourself. " +
                           "The one legitimate use is a 'Change my privacy choice' button in Options (consent must be as easy to withdraw as to give): " +
                           "add the package's PrivacyChoiceButton component to that button and delete your own call; it needs no code. " +
                           "Only for a custom script, keep the call in a file dedicated to the button and add the comment line '" + AllowManualMarker + "' to it " +
                           "(the marker is a promise that the call only runs when the player taps the button)."
            };
            finding.Files.AddRange(files);
            findings.Add(finding);
        }

        /// <summary>Editor tools (for example a "reset consent" debug menu) never ship in a build, so they cannot show a dialog.</summary>
        private static bool IsEditorOnly(string path) => path.Contains("/Editor/");

        private static readonly Regex CommentPattern =
            new Regex(@"//[^\r\n]*|/\*.*?\*/", RegexOptions.Singleline | RegexOptions.Compiled);

        /// <summary>A comment that mentions an old dialog (for example "formPrivacy was retired") is not a use of it.</summary>
        private static string StripComments(string text) => CommentPattern.Replace(text, string.Empty);

        // ── Game hooks ───────────────────────────────────────────────────────

        private static void CheckGameHooks(List<StartupFinding> findings, ProjectTexts texts)
        {
            var hooks = new List<string>();
            foreach (var code in texts.Code)
            {
                if (code.Text.Contains("AppModalState.") ||
                    code.Text.Contains("StartupModalCoordinator.ExternalModalOpen") ||
                    code.Text.Contains("StartupModalCoordinator.SafeMomentProvider"))
                {
                    hooks.Add(code.Path);
                }
            }

            if (hooks.Count > 0)
            {
                var ok = new StartupFinding
                {
                    Id = "hooks-ok",
                    Severity = StartupSeverity.Pass,
                    Title = "The game feeds the startup sequence",
                    Detail = "Found calls to AppModalState / ExternalModalOpen / SafeMomentProvider."
                };
                ok.Files.AddRange(hooks);
                findings.Add(ok);
                return;
            }

            findings.Add(new StartupFinding
            {
                Id = "hooks-missing",
                Severity = StartupSeverity.Warning,
                Title = "The game does not tell the sequence when its screens are busy",
                Detail = "Out of the box the package detects scene loads and startup scenes by itself. It cannot see the game's own dialog " +
                         "system, fade screens or 'no profile yet' state, so a modal could still open over them.",
                HowToFix = "Add, once at startup (for example in the main bootstrap script): " +
                           "StartupModalCoordinator.ExternalModalOpen = () => <the game's 'a dialog is open' check>; and, when the game has a " +
                           "loading/fade screen that is not a scene, call AppModalState.SetScreenBusy(true/false) from it. " +
                           "If the game has a state where no modal may appear (for example before a player profile exists, which is when Create Player is shown), " +
                           "set StartupModalCoordinator.SafeMomentProvider = () => HasPlayerProfile(); " +
                           "Do not add timers. See " + RulesDoc + " section 'When is it safe?'."
            });
        }

        // ── Project text helpers ─────────────────────────────────────────────

        private static string ScriptGuid(string typeName)
        {
            foreach (var guid in AssetDatabase.FindAssets(typeName + " t:MonoScript"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == typeName)
                    return guid;
            }

            return null;
        }

        private static readonly Regex BoolField = new Regex(@"^\s*(\w+):\s*(\d)\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

        private static IEnumerable<GateInfo> ReadGates(string path, string text, string guid)
        {
            var from = 0;
            while (true)
            {
                var at = text.IndexOf("guid: " + guid, from, StringComparison.Ordinal);
                if (at < 0)
                    yield break;

                var end = text.IndexOf("\n--- ", at, StringComparison.Ordinal);
                if (end < 0) end = text.Length;
                var block = text.Substring(at, end - at);
                from = end;

                var info = new GateInfo { Path = path, ShowDialogOnStart = true, DeferToCoordinator = true, GateSdkInitialization = true };
                foreach (Match match in BoolField.Matches(block))
                {
                    var value = match.Groups[2].Value == "1";
                    switch (match.Groups[1].Value)
                    {
                        case "showDialogOnStart": info.ShowDialogOnStart = value; break;
                        case "deferToCoordinator": info.DeferToCoordinator = value; break;
                        case "gateSdkInitialization": info.GateSdkInitialization = value; break;
                    }
                }

                yield return info;
            }
        }

        private sealed class GateInfo
        {
            public string Path;
            public bool ShowDialogOnStart;
            public bool DeferToCoordinator;
            public bool GateSdkInitialization;
        }

        private readonly struct TextFile
        {
            public readonly string Path;
            public readonly string Text;

            public TextFile(string path, string text)
            {
                Path = path;
                Text = text;
            }
        }

        private sealed class ProjectTexts
        {
            public readonly List<TextFile> Code = new List<TextFile>();
            public readonly List<TextFile> YamlAssets = new List<TextFile>();

            public static ProjectTexts Load()
            {
                var result = new ProjectTexts();
                foreach (var file in Directory.EnumerateFiles("Assets", "*.*", SearchOption.AllDirectories))
                {
                    var extension = Path.GetExtension(file).ToLowerInvariant();
                    var isCode = extension == ".cs";
                    var isYaml = extension == ".prefab" || extension == ".unity";
                    if (!isCode && !isYaml)
                        continue;

                    string text;
                    try { text = File.ReadAllText(file); }
                    catch (IOException) { continue; }

                    var entry = new TextFile(file.Replace('\\', '/'), text);
                    if (isCode) result.Code.Add(entry);
                    else result.YamlAssets.Add(entry);
                }

                return result;
            }
        }
    }
}

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Batch/CI entry point: <c>Unity -batchmode -nographics -quit -projectPath ... -executeMethod
    /// Wagenheimer.LevelPlayHelper.Editor.StartupSequenceCli.Check</c>. Prints every finding with its fix and
    /// exits with code 1 when something would block the build.
    /// </summary>
    public static class StartupSequenceCli
    {
        public static void Check()
        {
            var findings = StartupSequenceAudit.Run();
            foreach (var finding in findings)
                UnityEngine.Debug.Log("[StartupSequence] " + StartupSequenceBuildGuard.Describe(finding));

            var failed = StartupSequenceAudit.HasFailure(findings);
            UnityEngine.Debug.Log("[StartupSequence] RESULT: " + (failed ? "FAIL" : "OK"));
            EditorApplication.Exit(failed ? 1 : 0);
        }
    }
}
