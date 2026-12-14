using System;

namespace Wagenheimer.LevelPlayHelper
{
    /// <summary>
    /// Estado global de "posso mostrar um modal agora?".
    ///
    /// A tela de loading do jogo avisa quando está carregando/transicionando
    /// (<see cref="SetScreenBusy"/>) e o sistema de diálogos do jogo avisa quando há um modal aberto
    /// (<see cref="SetModalOpen"/>). O <see cref="StartupModalCoordinator"/> só mostra modais de
    /// startup quando nada disso está acontecendo — assim o consentimento não aparece em cima do
    /// loading nem junto com o diálogo de criar jogador.
    ///
    /// Nenhum jogo é obrigado a chamar: sem chamadas, os valores ficam false e o comportamento é o
    /// de antes (o coordenador mostra assim que a primeira cena existir).
    /// </summary>
    public static class AppModalState
    {
        /// <summary>True enquanto uma cena está carregando ou em transição (fade/loading).</summary>
        public static bool IsScreenBusy { get; private set; }

        /// <summary>True enquanto algum modal do jogo está aberto.</summary>
        public static bool IsModalOpen { get; private set; }

        /// <summary>Raised when either flag changes.</summary>
        public static event Action Changed;

        public static void SetScreenBusy(bool busy)
        {
            if (IsScreenBusy == busy)
                return;

            IsScreenBusy = busy;
            Changed?.Invoke();
        }

        public static void SetModalOpen(bool open)
        {
            if (IsModalOpen == open)
                return;

            IsModalOpen = open;
            Changed?.Invoke();
        }

        /// <summary>Clears both flags (domain reload, tests, returning to a clean state).</summary>
        public static void Reset()
        {
            IsScreenBusy = false;
            IsModalOpen = false;
        }
    }
}
