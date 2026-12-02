using System;
using System.Collections.Generic;

namespace Wagenheimer.LevelPlayHelper.Editor
{
    /// <summary>
    /// Built-in translations of the standard consent dialog, used to fill a
    /// <see cref="ConsentLocalization"/> asset in one click. Every text says the same thing as the
    /// English default; review them with your own legal and localization team before shipping.
    /// </summary>
    internal static class ConsentTranslations
    {
        private sealed class Text
        {
            public string Title, Body, Accept, Decline, Privacy, Terms;
        }

        private static readonly Dictionary<string, Text> Table = new Dictionary<string, Text>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = new Text
            {
                Title = "Privacy & consent",
                Body = "We work with advertising partners to keep this game free. With your consent, they may use your advertising identifier to show personalized ads. You can change this choice at any time.",
                Accept = "Accept", Decline = "Decline", Privacy = "Privacy Policy", Terms = "Terms of Service"
            },
            ["pt-BR"] = new Text
            {
                Title = "Privacidade e consentimento",
                Body = "Trabalhamos com parceiros de publicidade para manter este jogo gratuito. Com o seu consentimento, eles podem usar o seu identificador de publicidade para mostrar anúncios personalizados. Você pode mudar essa escolha a qualquer momento.",
                Accept = "Aceitar", Decline = "Recusar", Privacy = "Política de Privacidade", Terms = "Termos de Serviço"
            },
            ["es"] = new Text
            {
                Title = "Privacidad y consentimiento",
                Body = "Trabajamos con socios publicitarios para que este juego siga siendo gratuito. Con tu consentimiento, pueden usar tu identificador de publicidad para mostrarte anuncios personalizados. Puedes cambiar esta elección en cualquier momento.",
                Accept = "Aceptar", Decline = "Rechazar", Privacy = "Política de privacidad", Terms = "Términos del servicio"
            },
            ["fr"] = new Text
            {
                Title = "Confidentialité et consentement",
                Body = "Nous travaillons avec des partenaires publicitaires pour que ce jeu reste gratuit. Avec votre consentement, ils peuvent utiliser votre identifiant publicitaire pour afficher des publicités personnalisées. Vous pouvez modifier ce choix à tout moment.",
                Accept = "Accepter", Decline = "Refuser", Privacy = "Politique de confidentialité", Terms = "Conditions d'utilisation"
            },
            ["de"] = new Text
            {
                Title = "Datenschutz und Einwilligung",
                Body = "Wir arbeiten mit Werbepartnern zusammen, damit dieses Spiel kostenlos bleibt. Mit deiner Einwilligung können sie deine Werbe-ID verwenden, um dir personalisierte Werbung anzuzeigen. Du kannst diese Entscheidung jederzeit ändern.",
                Accept = "Akzeptieren", Decline = "Ablehnen", Privacy = "Datenschutzerklärung", Terms = "Nutzungsbedingungen"
            },
            ["it"] = new Text
            {
                Title = "Privacy e consenso",
                Body = "Collaboriamo con partner pubblicitari per mantenere gratuito questo gioco. Con il tuo consenso, possono usare il tuo identificativo pubblicitario per mostrarti annunci personalizzati. Puoi modificare questa scelta in qualsiasi momento.",
                Accept = "Accetta", Decline = "Rifiuta", Privacy = "Informativa sulla privacy", Terms = "Termini di servizio"
            },
            ["nl"] = new Text
            {
                Title = "Privacy en toestemming",
                Body = "We werken samen met advertentiepartners om deze game gratis te houden. Met je toestemming kunnen zij je advertentie-ID gebruiken om gepersonaliseerde advertenties te tonen. Je kunt deze keuze op elk moment wijzigen.",
                Accept = "Accepteren", Decline = "Weigeren", Privacy = "Privacybeleid", Terms = "Servicevoorwaarden"
            },
            ["pl"] = new Text
            {
                Title = "Prywatność i zgoda",
                Body = "Współpracujemy z partnerami reklamowymi, aby ta gra pozostała darmowa. Za Twoją zgodą mogą oni używać Twojego identyfikatora reklamowego do wyświetlania spersonalizowanych reklam. Możesz zmienić ten wybór w dowolnym momencie.",
                Accept = "Akceptuję", Decline = "Odrzucam", Privacy = "Polityka prywatności", Terms = "Warunki korzystania"
            },
            ["tr"] = new Text
            {
                Title = "Gizlilik ve onay",
                Body = "Bu oyunu ücretsiz tutmak için reklam ortaklarıyla çalışıyoruz. Onay vermeniz halinde, kişiselleştirilmiş reklamlar göstermek için reklam kimliğinizi kullanabilirler. Bu tercihi istediğiniz zaman değiştirebilirsiniz.",
                Accept = "Kabul et", Decline = "Reddet", Privacy = "Gizlilik Politikası", Terms = "Hizmet Şartları"
            },
            ["ru"] = new Text
            {
                Title = "Конфиденциальность и согласие",
                Body = "Мы сотрудничаем с рекламными партнёрами, чтобы эта игра оставалась бесплатной. С вашего согласия они могут использовать ваш рекламный идентификатор для показа персонализированной рекламы. Вы можете изменить этот выбор в любое время.",
                Accept = "Принять", Decline = "Отклонить", Privacy = "Политика конфиденциальности", Terms = "Условия использования"
            },
            ["ko"] = new Text
            {
                Title = "개인정보 및 동의",
                Body = "이 게임을 무료로 제공하기 위해 광고 파트너와 협력하고 있습니다. 동의하시면 파트너가 광고 식별자를 사용하여 맞춤형 광고를 표시할 수 있습니다. 이 선택은 언제든지 변경할 수 있습니다.",
                Accept = "동의", Decline = "거부", Privacy = "개인정보 처리방침", Terms = "서비스 약관"
            },
            ["ja"] = new Text
            {
                Title = "プライバシーと同意",
                Body = "このゲームを無料でお楽しみいただくため、広告パートナーと協力しています。同意いただくと、パートナーが広告IDを使用してパーソナライズされた広告を表示する場合があります。この選択はいつでも変更できます。",
                Accept = "同意する", Decline = "拒否する", Privacy = "プライバシーポリシー", Terms = "利用規約"
            },
            ["zh-Hans"] = new Text
            {
                Title = "隐私与同意",
                Body = "我们与广告合作伙伴合作，以便让这款游戏保持免费。在您同意的情况下，他们可能会使用您的广告标识符来展示个性化广告。您可以随时更改此选择。",
                Accept = "同意", Decline = "拒绝", Privacy = "隐私政策", Terms = "服务条款"
            },
            ["zh-Hant"] = new Text
            {
                Title = "隱私權與同意",
                Body = "我們與廣告合作夥伴合作，讓這款遊戲維持免費。在您同意的情況下，他們可能會使用您的廣告識別碼來顯示個人化廣告。您可以隨時變更此選擇。",
                Accept = "同意", Decline = "拒絕", Privacy = "隱私權政策", Terms = "服務條款"
            },
        };

        /// <summary>Language codes that have a built-in translation.</summary>
        public static IEnumerable<string> Codes => Table.Keys;

        /// <summary>True when a built-in translation matches the code (exact, then by language prefix).</summary>
        public static bool Has(string code) => Lookup(code) != null;

        /// <summary>Builds a complete entry for the code, or null when no translation is built in.</summary>
        public static ConsentLocalization.Entry Create(string code)
        {
            var text = Lookup(code);
            if (text == null)
                return null;

            return new ConsentLocalization.Entry
            {
                languageCode = code.Trim(),
                title = text.Title,
                body = text.Body,
                accept = text.Accept,
                decline = text.Decline,
                privacyPolicy = text.Privacy,
                terms = text.Terms
            };
        }

        private static Text Lookup(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return null;

            string trimmed = code.Trim().Replace('_', '-');
            if (Table.TryGetValue(trimmed, out var exact))
                return exact;

            // "zh-CN"/"zh-SG" are Simplified, "zh-TW"/"zh-HK"/"zh-MO" Traditional, bare "zh" Simplified.
            string lower = trimmed.ToLowerInvariant();
            if (lower.StartsWith("zh", StringComparison.Ordinal))
            {
                bool traditional = lower.Contains("hant") || lower.EndsWith("-tw") || lower.EndsWith("-hk") || lower.EndsWith("-mo");
                return Table[traditional ? "zh-Hant" : "zh-Hans"];
            }

            string prefix = Prefix(lower);
            foreach (var pair in Table)
            {
                if (Prefix(pair.Key.ToLowerInvariant()) == prefix)
                    return pair.Value;
            }

            return null;
        }

        private static string Prefix(string code)
        {
            int dash = code.IndexOf('-');
            return dash > 0 ? code.Substring(0, dash) : code;
        }
    }
}
