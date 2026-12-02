using System.IO;

using UnityEditor;
using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Finds the LevelPlayHelper instance the runtime will actually use. The prefab that lives
    /// under a Resources folder wins (that is the one <c>Resources.Load</c> instantiates), then
    /// any prefab, then the open scenes.
    /// </summary>
    internal static class LevelPlayHelperLocator
    {
        public const string DefaultPrefabPath = "Assets/Resources/Monetization/LevelPlayHelper.prefab";

        public static LevelPlayHelper FindPreferred()
        {
            // Fast path: the prefab is conventionally named after the component.
            var named = AssetDatabase.FindAssets("LevelPlayHelper t:Prefab");
            var found = SearchPrefabs(named);
            if (found != null) return found;

            // Fallback: any prefab carrying the component.
            return SearchPrefabs(AssetDatabase.FindAssets("t:Prefab"));
        }

        /// <summary>
        /// Re-resolves a cached target: the panels are built once, so a prefab created (or fixed)
        /// after the window opened must be picked up on the next Reload instead of staying "missing".
        /// </summary>
        public static bool Resolve(ref LevelPlayHelper helper, ref SerializedObject serialized)
        {
            if (helper != null && serialized != null && serialized.targetObject != null)
                return true;

            helper = FindPreferred();
            serialized = helper != null ? new SerializedObject(helper) : null;
            return helper != null;
        }

        /// <summary>
        /// Creates <see cref="DefaultPrefabPath"/> with the component, or adds the component when a prefab
        /// already sits there without it (a common manual mistake: an empty prefab named LevelPlayHelper).
        /// </summary>
        public static LevelPlayHelper CreateOrRepairPrefab()
        {
            string path = DefaultPrefabPath;

            if (File.Exists(path))
            {
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var existing = root.GetComponentInChildren<LevelPlayHelper>(true);
                    if (existing == null)
                    {
                        root.AddComponent<LevelPlayHelper>();
                        PrefabUtility.SaveAsPrefabAsset(root, path);
                        Debug.Log($"[LevelPlayHelper] {path} had no LevelPlayHelper component; added it.");
                    }
                    else
                    {
                        Debug.Log($"[LevelPlayHelper] {path} already has the component.");
                    }
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            else
            {
                EnsureFolder(Path.GetDirectoryName(path)?.Replace('\\', '/'));
                var go = new GameObject("LevelPlayHelper");
                go.AddComponent<LevelPlayHelper>();
                PrefabUtility.SaveAsPrefabAsset(go, path);
                Object.DestroyImmediate(go);
                Debug.Log($"[LevelPlayHelper] Created {path}. Fill in the App Key and the Ad Unit IDs there; it stays reachable at runtime because it lives under a Resources folder.");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var helper = prefab != null ? prefab.GetComponentInChildren<LevelPlayHelper>(true) : null;
            if (helper != null)
            {
                // GDPR consent is on by default, and it is only valid when the SDK waits for the
                // player's answer: a new helper gets a translated consent gate right away.
                if (IsGdprEnabled(helper) && prefab.GetComponentInChildren<ConsentGate>(true) == null)
                    ConsentSetup.AddGate(helper);

                Selection.activeObject = prefab;
                EditorGUIUtility.PingObject(prefab);
            }

            return helper;
        }

        public static string LocationOf(LevelPlayHelper helper)
        {
            if (helper == null) return "";
            return AssetDatabase.GetAssetPath(helper);
        }

        static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;

            EnsureFolder(Path.GetDirectoryName(folder)?.Replace('\\', '/'));
            AssetDatabase.CreateFolder(Path.GetDirectoryName(folder)?.Replace('\\', '/'), Path.GetFileName(folder));
        }

        static LevelPlayHelper SearchPrefabs(string[] guids)
        {
            LevelPlayHelper best = null;

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path)) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                var helper = prefab.GetComponentInChildren<LevelPlayHelper>(true);
                if (helper == null) continue;

                if (IsResources(path)) return helper;   // the runtime loads this one
                if (best == null) best = helper;
            }

            return best;
        }

        static bool IsGdprEnabled(LevelPlayHelper helper)
        {
            var gdpr = new SerializedObject(helper).FindProperty("consentConfig.enableGDPRConsent");
            return gdpr == null || gdpr.boolValue;
        }

        static bool IsResources(string assetPath) =>
            assetPath.Replace('\\', '/').IndexOf("/Resources/", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
