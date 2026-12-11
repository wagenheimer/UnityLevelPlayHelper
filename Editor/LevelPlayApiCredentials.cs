using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// LevelPlay API credentials, one entry per account. Secrets live only in EditorPrefs (machine-local, never in
    /// the project or in logs). Each project stores just the account NAME in
    /// <c>ProjectSettings/LevelPlayHelperAccount.json</c>, so several studios can be used side by side without
    /// logging in again.
    /// </summary>
    internal static class LevelPlayApiCredentials
    {
        const string AccountsPref = "Wagenheimer.LevelPlayHelper.Api.Accounts";
        const string LegacySecretKeyPref = "Wagenheimer.LevelPlayHelper.Api.SecretKey";
        const string LegacyRefreshTokenPref = "Wagenheimer.LevelPlayHelper.Api.RefreshToken";
        const string ProjectFile = "ProjectSettings/LevelPlayHelperAccount.json";
        const string LegacyAccountName = "Account 1";

        [Serializable]
        internal sealed class Account
        {
            public string name;
            public string secretKey;
            public string refreshToken;
            public List<string> companies = new List<string>();
        }

        [Serializable]
        sealed class AccountList { public List<Account> items = new List<Account>(); }

        [Serializable]
        sealed class ProjectLink { public string account; }

        public static IReadOnlyList<string> AccountNames => Load().items.Select(a => a.name).ToList();

        /// <summary>
        /// Account used by this project: the one linked in the project, else the one last used with the same Company
        /// Name, else the only stored account while it has no company yet. Null when the choice would be a guess.
        /// </summary>
        public static string ActiveName => Resolve(Load())?.name ?? string.Empty;

        /// <summary>Name written in the project, even when this machine has no keys for it.</summary>
        public static string LinkedName
        {
            get
            {
                if (!File.Exists(ProjectFile)) return string.Empty;
                try { return JsonUtility.FromJson<ProjectLink>(File.ReadAllText(ProjectFile))?.account ?? string.Empty; }
                catch (Exception e)
                {
                    Debug.LogWarning($"[LevelPlay] {ProjectFile} is invalid: {e.Message}");
                    return string.Empty;
                }
            }
        }

        public static string SecretKey => Resolve(Load())?.secretKey ?? string.Empty;

        public static string RefreshToken => Resolve(Load())?.refreshToken ?? string.Empty;

        public static bool HasCredentials =>
            !string.IsNullOrWhiteSpace(SecretKey) && !string.IsNullOrWhiteSpace(RefreshToken);

        /// <summary>
        /// Creates or updates <paramref name="name"/> and links this project to it. Empty keys keep the stored ones;
        /// with no keys and a new name, the active account is renamed.
        /// </summary>
        public static bool Save(string name, string secretKey, string refreshToken)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) return false;

            var list = Load();
            var account = Find(list, name);
            bool noKeys = string.IsNullOrWhiteSpace(secretKey) && string.IsNullOrWhiteSpace(refreshToken);

            if (account == null)
            {
                var active = Resolve(list);
                if (noKeys && active != null)
                    account = active;
                else if (!string.IsNullOrWhiteSpace(secretKey) && !string.IsNullOrWhiteSpace(refreshToken))
                    list.items.Add(account = new Account());
                else
                    return false;

                account.name = name;
            }

            if (!string.IsNullOrWhiteSpace(secretKey)) account.secretKey = secretKey.Trim();
            if (!string.IsNullOrWhiteSpace(refreshToken)) account.refreshToken = refreshToken.Trim();

            Store(list);
            return Link(account.name);
        }

        /// <summary>Links this project (and its Company Name) to a stored account.</summary>
        public static bool Link(string name)
        {
            var list = Load();
            var account = Find(list, name);
            if (account == null) return false;

            var company = PlayerSettings.companyName;
            if (!string.IsNullOrEmpty(company))
            {
                foreach (var other in list.items) other.companies.Remove(company);
                account.companies.Add(company);
                Store(list);
            }

            File.WriteAllText(ProjectFile, JsonUtility.ToJson(new ProjectLink { account = account.name }, true));
            ResetSession();
            return true;
        }

        /// <summary>Forgets the keys of the account this project uses.</summary>
        public static void Clear()
        {
            var list = Load();
            var account = Resolve(list);
            if (account == null) return;

            list.items.Remove(account);
            Store(list);
            if (File.Exists(ProjectFile)) File.Delete(ProjectFile);
            ResetSession();
        }

        public static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value)) return "(none)";
            if (value.Length <= 8) return new string('*', value.Length);
            return value.Substring(0, 4) + "..." + value.Substring(value.Length - 4);
        }

        // The bearer token and the loaded apps belong to the previous account.
        static void ResetSession()
        {
            LevelPlayApiClient.InvalidateToken();
            LevelPlayCloudCache.Clear();
        }

        static Account Find(AccountList list, string name) =>
            list.items.FirstOrDefault(a => string.Equals(a.name, name, StringComparison.OrdinalIgnoreCase));

        static Account Resolve(AccountList list)
        {
            var linked = LinkedName;
            if (!string.IsNullOrEmpty(linked)) return Find(list, linked);

            var company = PlayerSettings.companyName;
            var byCompany = list.items.FirstOrDefault(a => a.companies.Contains(company));
            if (byCompany != null) return byCompany;

            return list.items.Count == 1 && list.items[0].companies.Count == 0 ? list.items[0] : null;
        }

        static AccountList Load()
        {
            var json = EditorPrefs.GetString(AccountsPref, string.Empty);
            if (!string.IsNullOrEmpty(json))
                return JsonUtility.FromJson<AccountList>(json) ?? new AccountList();

            // Single key pair saved by versions before multi-account support.
            var list = new AccountList();
            var secret = EditorPrefs.GetString(LegacySecretKeyPref, string.Empty);
            var refresh = EditorPrefs.GetString(LegacyRefreshTokenPref, string.Empty);
            if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(refresh)) return list;

            list.items.Add(new Account { name = LegacyAccountName, secretKey = secret, refreshToken = refresh });
            Store(list);
            EditorPrefs.DeleteKey(LegacySecretKeyPref);
            EditorPrefs.DeleteKey(LegacyRefreshTokenPref);
            return list;
        }

        static void Store(AccountList list) => EditorPrefs.SetString(AccountsPref, JsonUtility.ToJson(list));
    }
}
