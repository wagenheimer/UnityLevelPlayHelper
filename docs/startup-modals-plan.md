# Plano — Modais de startup fora do loading (consentimento / termos / criar jogador)

Objetivo: nenhum diálogo de startup aparecer **enquanto a cena carrega** nem **empilhado sobre outro
diálogo**. Um coordenador único, no `com.wagenheimer.levelplayhelper`, usado por todos os jogos, e o
**checker do LevelPlayHelper** passa a detectar e corrigir a configuração automaticamente.

## 1. O problema (evidência no código)

Existem hoje **três donos independentes** de modal de startup, sem fila e sem saber que a tela está
carregando:

| Onde | O que faz hoje | Efeito |
| --- | --- | --- |
| `Storm-Tale2/Assets/_Game/Scripts/_Game/PreLoading.cs:32-51` | Mostra `formTermsPrivacy` e faz `WaitUntil` até fechar, **antes** de chamar `LoadingScreen.LoadLevel("mainmenu")` | O diálogo aparece na cena `preloading` (tela de loading), e o menu só começa a carregar depois da resposta |
| `LevelPlayHelper/Runtime/Consent/ConsentGate.cs:102-106` | `Start()` → `ShowDialog()` direto quando `!IsResolved && showDialogOnStart` | **Segundo** diálogo de consentimento (`UserConsent`), independente do primeiro; aparece sobre o loading e/ou junto com o criar-jogador |
| `Storm-Tale2/Assets/_Game/Scripts/MainMenu.cs:192-198` | `if (!Dialogs.HasModals && player == null) Dialogs.ShowDialog(formCreatePlayer)` | Como o `ConsentGate` (UI Toolkit, `sortingOrder` próprio) **não** entra em `Dialogs.HasModals`, os dois podem aparecer juntos |
| `Storm-Tale2/Assets/_GreenSauceGames/Privacy/formTermsPrivacy.cs` | `Close()` grava `TermsPrivacyAccepted=1`; o botão "Recusar" não grava nada | Quem recusa vê o diálogo de novo a cada abertura; e há **dois** consentimentos (`TermsPrivacyAccepted` e `UserConsent`) |

## 2. Best practice a seguir

1. **Um coordenador único de modais de startup** — fila, **um por vez**, por prioridade. Nada de
   cada sistema chamando `ShowDialog()` no próprio `Start()`.
2. **Nunca mostrar modal enquanto a tela está carregando/transicionando.** Só depois que a primeira
   tela jogável está visível e interativa (fade-in terminado).
3. **Consentimento de ads antes de inicializar o SDK / coletar dados** (isso é obrigatório e o
   LevelPlay já garante via `InitializationGate`). A *pergunta* pode e deve aparecer depois do
   primeiro frame da tela inicial — não antes do loading.
4. **Um único diálogo de consentimento.** O `ConsentGate` já tem Privacy Policy, Termos,
   Aceitar/Recusar e é localizado (`ConsentLocalization`). O `formTermsPrivacy` do jogo é duplicado.
5. **Prompts não críticos** (criar jogador, avaliar, novidades) vão depois do consentimento e nunca
   sobre outro modal.
6. **Persistir a resposta — inclusive "recusar"** (hoje "Recusar" não grava).
7. Se um modal falhar ao abrir, **não travar o jogo**: logar e seguir.

## 3. Arquitetura proposta (pacote `com.wagenheimer.levelplayhelper`, Runtime)

### 3.1 `AppModalState` (static, novo — `Runtime/Startup/AppModalState.cs`)
Fonte única de "pode mostrar modal agora?".
- `bool IsScreenBusy` — loading/transição em andamento.
- `bool IsModalOpen` — algum modal aberto (do jogo ou do LevelPlay).
- `SetScreenBusy(bool)` / `NotifySceneReady()` / `SetModalOpen(bool)`.
- Os jogos chamam `SetScreenBusy(true/false)` no `LoadingScreen` (em `StartAsyncLoad` e quando o
  fade termina) e `SetModalOpen` no `Dialogs`.
- Sem chamador (jogo antigo): `IsScreenBusy` false e nada muda.

### 3.2 `StartupModalCoordinator` (novo — `Runtime/Startup/StartupModalCoordinator.cs`)
`MonoBehaviour` singleton `DontDestroyOnLoad`, criado por
`[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` (garante existir antes
de qualquer `Start()`).
- `Enqueue(StartupModalRequest)`:
  - `Id` (string), `Priority` (int: Consent=100, Terms=90, CreatePlayer=50, Rate=10),
  - `IsResolved` (Func<bool>) — se true, não mostra,
  - `Show` (Action), `IsOpen` (Func<bool>),
  - `CanShowWhileLoading` (default **false**),
  - `Required` (bool) — se falhar em abrir dentro de `TimeoutSeconds` (ex. 5 s), loga e segue.
- Loop (Update): quando `!AppModalState.IsScreenBusy && !IsBusyShowing && !Dialogs.HasModals`:
  pega o de maior prioridade ainda não resolvido e não mostrado nesta sessão → chama `Show()`.
  Aguarda `IsOpen()` virar false. Loga `[StartupModal] show/finish/skip <id> (motivo)`.
- Deduplica: um `Id` só é mostrado uma vez por sessão.

### 3.3 `ConsentGate` passa a usar o coordenador
- Deixa de chamar `ShowDialog()` no `Start()`. Em vez disso (se o coordinator existir) registra um
  `StartupModalRequest` com `Id="consent"`, `Priority=100`, `IsResolved = IsResolved`,
  `Show = ShowDialog`, `IsOpen = <dialog aberto>`.
- **Fallback**: sem coordinator (jogo que ainda não migrou), mantém o comportamento atual
  (`showDialogOnStart` + `Start()`).
- `ShowDialog()` continua público e igual (usado pelo botão "Privacidade" das Opções).

### 3.4 Um único diálogo
Recomendação: **aposentar o `formTermsPrivacy` do jogo** e usar o `ConsentGate` como único
consentimento. Migração das chaves legadas no primeiro boot:
- `TermsPrivacyAccepted == 1` → gravar `UserConsent = 1` (e apagar a chave antiga) — não perguntar
  de novo para quem já aceitou.
- Quem nunca respondeu → o `ConsentGate` pergunta.

### 3.5 Integração com `Dialogs` (ReWireHelper)
- `Dialogs.ShowDialog`/`CloseDialog` chamam `AppModalState.SetModalOpen(true/false)`.
- O coordinator consulta `Dialogs.HasModals` (ou `AppModalState.IsModalOpen`) antes de mostrar —
  assim o criar-jogador e outros modais do jogo nunca ficam sob o consentimento.

## 4. Checker do LevelPlayHelper (Editor) — auto-fix

Em `Editor/SetupChecklistView.Consent.cs`, usando o padrão existente `Add(status, título, detalhe)` +
`Fix(check, "rótulo", ação)`:

1. **"Consent gate defers to coordinator"** — se `ConsentGate` tem `showDialogOnStart == true` e não
   há `StartupModalCoordinator` no projeto/cena de bootstrap:
   - `Fix`: adiciona o coordinator (objeto persistente no bootstrap) e liga o defer no gate
     (nova propriedade `deferToCoordinator = true`), salva a cena.
2. **"Consent gate is persistent (survives scene load)"** — se o gate está só numa cena que carrega
   tarde: avisa e oferece mover/adicionar no bootstrap.
3. **"Consent before ads"** — confirma `gateSdkInitialization == true` (já existe a checagem de
   gate; complementar).
4. **"Legacy startup dialog detected"** (Warning, sem auto-fix destrutivo) — detecta no projeto
   referências a `formTermsPrivacy` / `TermsPrivacyAccepted` e a chamadas de `ShowDialog` dentro de
   `PreLoading`-like; aponta arquivo e linha e sugere a migração (seção 5).
5. Rodar o checklist duas vezes seguidas: o segundo passo tem que ficar 100% verde (idempotência).

## 5. Migração — Storm Tale 2 (piloto) e template para os outros jogos

1. `PreLoading.cs`: remover o bloco do `formTermsPrivacy` (linhas 32-51) — só carrega `mainmenu`.
2. `MainMenu.cs`: em vez de `Dialogs.ShowDialog(formCreatePlayer)` no Update, enfileirar no
   coordinator (`Id="create-player"`, `Priority=50`, `IsResolved = player != null`).
3. `ConsentGate`: usar o coordinator (item 3.3); confirmar que o objeto do gate é persistente
   (bootstrap/DontDestroyOnLoad).
4. `formTermsPrivacy`: aposentar; migração `TermsPrivacyAccepted → UserConsent` no boot.
5. Fluxo final esperado:
   `preloading` (logo/loading) → `mainmenu` carrega e aparece (fade-in) → **ConsentGate** se não
   resolvido → **Criar jogador** se sem player → menu livre.
   Nenhum modal durante loading; nunca dois abertos.
6. Teste manual (Play Mode e aparelho):
   - apagar `UserConsent` e `TermsPrivacyAccepted` → jogador novo: nenhum diálogo antes do menu
     aparecer; ConsentGate aparece sozinho; depois o criar-jogador; sem sobreposição;
   - "Recusar" persiste (não pergunta de novo no próximo boot);
   - botão "Privacidade" em Opções reabre o diálogo;
   - Opções → trocar de jogador continua funcionando.
7. Outros jogos (`ForgottenTales`, `AncientRelicsEgypt`, `QueensGardenXMAS`, etc.): o checker
   aponta o que falta; aplicar os mesmos 4 passos.

## 6. Fases e entregáveis

- **Fase 1 — pacote `com.wagenheimer.levelplayhelper`**: `AppModalState`,
  `StartupModalCoordinator`, `ConsentGate` integrado com fallback, migração de chave legada,
  checks/fixes do checklist, bump de versão + CHANGELOG, commit (sem push).
- **Fase 2 — Storm Tale 2 (piloto)**: migração da seção 5, manifest para a nova versão do pacote.
- **Fase 3 — demais jogos**: checklist do checker + migração.
- **Fora do escopo**: redesenhar o visual do diálogo; alterar textos/links legais.

## 7. Riscos e cuidados

- **Ads nunca antes do consentimento** — manter `LevelPlayHelper.InitializationGate` como está.
- Ordem de `Start()`/`Awake()`: o coordinator precisa nascer antes das cenas
  (`RuntimeInitializeOnLoadMethod(BeforeSceneLoad)`).
- Não quebrar jogos que não migraram: `ConsentGate` mantém o fallback atual.
- `Dialogs.HasModals` é a fonte de verdade para o create-player do MainMenu; o coordinator tem que
  consultá-lo (ou o `AppModalState` tem que ser alimentado pelo `Dialogs`).
- Safe area / sorting order do `ConsentDialog` (UI Toolkit) já são tratados pelo pacote.

## 8. Decisões em aberto (confirmar antes de executar)

1. Unificar os dois diálogos no `ConsentGate` (recomendado) ou manter `formTermsPrivacy` + `ConsentGate`
   em sequência?
2. Coordinator criado por código (`RuntimeInitializeOnLoadMethod`) ou objeto no prefab de bootstrap?
3. O auto-fix do checker pode editar cenas/prefabs automaticamente (como os outros fixes), ou só
   reportar para o dev aplicar?
4. Aposentar de vez o `formTermsPrivacy` ou manter por compatibilidade (só escondido)?

## 9. Esclarecimento: formTermsPrivacy x requisitos da Apple x ATT (corrigido 14/12)

> Correcao: o ATT **nao** e' lacuna — `com.wagenheimer.tracking` (obrigatorio com LevelPlay, auto-instalado pelo `TrackingPackageInstaller`) e' dono do ATT/`NSUserTrackingUsageDescription` e o `InstallGate` do LevelPlay encadeia com `TrackingConsent`. A unificacao dos dialogos (formTermsPrivacy fora, ConsentGate unico) + `StartupModalCoordinator` foi implementada no LevelPlayHelper 3.7.x e aplicada no Storm Tale 2.

- O `formTermsPrivacy` do jogo **nao e' exigencia da Apple**. Ele duplica o `ConsentGate` do
  LevelPlayHelper, que ja' tem Politica de Privacidade, Termos, Aceitar/Recusar, localizacao e
  `sortingOrder`, e ainda trava a inicializacao do SDK ate' a resposta (`InitializationGate`).
- A checagem "Consent gate legal links" do checker ja' preenche as URLs no gate a partir dos links
  do jogo (`ConsentSetup`).
- O que a Apple exige de fato: (a) link da Politica de Privacidade acessivel no app (o botao
  Privacidade das Opcoes ja' chama `ConsentGate.ShowDialog()`); (b) consentimento GDPR/CMP para
  ads personalizados (ConsentGate cobre); (c) **ATT** em iOS 14.5+ se o app usa IDFA: prompt do
  sistema via `AppTrackingTransparency.requestTrackingAuthorization` + `NSUserTrackingUsageDescription`.
- **Lacuna atual:** nao existe nenhuma chamada de ATT no pacote nem no jogo (so' a checagem da
  string do plist no checklist).
- Acao no plano: aposentar o `formTermsPrivacy` (migrar `TermsPrivacyAccepted=1 -> UserConsent=1`)
  e adicionar no LevelPlayHelper um passo de ATT no iOS depois do ConsentGate aceito (se recusado,
  seguir com ads nao personalizados) + check/fix no checklist para a string do Info.plist.
