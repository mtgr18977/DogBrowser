# Arquitetura

O Dog são três apps nativos, um por sistema. Eles não compartilham a interface, e sim os **formatos**: o mesmo banco SQLite (esquema 3), o mesmo arquivo de sincronização (`dogbrowser-sync/1`), o mesmo `.conf` e as mesmas regras de navegação, reescritas e testadas em cada linguagem.

| | Windows | Mac | Linux |
|---|---|---|---|
| Pasta | `src/` | `mac/` | `linux/` |
| Linguagem | C# / .NET 10 | Swift | Python |
| Interface | WinUI 3 | SwiftUI | Qt 6 (PySide6) |
| Motor das páginas | WebView2 | WebKit | Qt WebEngine |
| Núcleo sem interface | `DogBrowser.Core` | `DogCore` | `dogbrowser/core` |
| Bloqueador | `native/dogblock` por P/Invoke | regras convertidas para o WebKit | `native/dogblock` por ctypes |
| Script nas páginas | `page-script.js` | `PageScript.swift` | o mesmo `page-script.js` do Windows |

Quem muda um formato precisa mudar os três. O resto desta página detalha o app do Windows. Os outros dois estão em [Dog Browser no Mac](macos.md#compilar) e [Dog Browser no Linux](linux.md#compilar).

## Pilha do Windows

| Camada | Tecnologia | Por quê |
|---|---|---|
| Linguagem | C# / .NET 10 (LTS) | Nativo no Windows, rápido, testável em qualquer sistema |
| Interface | WinUI 3 (Windows App SDK 2.x) | Visual moderno do Windows 11, Mica, tema do sistema |
| Motor das páginas | Microsoft Edge WebView2 | Chromium mantido pela Microsoft: Gmail, YouTube, Claude e Fastmail funcionam como no Edge |
| Dados | SQLite (`Microsoft.Data.Sqlite`) | Um arquivo, transacional, sem servidor |
| Bloqueador | adblock-rust (Rust), via C ABI | O mesmo motor do Brave, com suporte às listas do uBlock Origin |
| Instalador | Inno Setup 6 | Instalador por usuário, sem administrador |
| CI e releases | GitHub Actions | Testes e pacotes dos três sistemas, release a cada merge |
| Testes | xUnit v3 | Rodam em Linux e Windows |

## Projetos

```
src/DogBrowser.Core      Árvore (TrailStore), roteador de navegação, regras por site, SQLite,
                         sincronização, perfis, .conf, importação de favoritos, Markdown, atualizações
src/DogBrowser.Adblock   Wrapper C# do motor nativo, download e cache das listas
native/dogblock          DLL em Rust: C ABI sobre o adblock-rust (Brave)
src/DogBrowser.App       App WinUI 3 + WebView2 (janela, árvore, páginas, popups, temas)
tests/                   Testes xUnit do Core e do Adblock
tools/                   build-scriptlets.mjs (converte os scriptlets do uBlock Origin no build)
installer/               Script do Inno Setup e aviso de privacidade
mac/                     App do Mac (pacote Swift)
linux/                   App do Linux e pacote do pacman
```

O `DogBrowser.Core` não depende de Windows nem de interface: dá para testar tudo nele no Linux. A interface fica toda no `DogBrowser.App`.

```mermaid
flowchart LR
    UI["App (WinUI 3)"] -->|lê| TS[TrailStore]
    PV["PageView (WebView2)"] -->|pedido de navegação| NR[NavigationRouter]
    NR -->|escreve| TS
    NR -->|consulta| SR[SiteRuleSet]
    TS -->|grava na hora| DB[(SQLite dog.db)]
    PV -->|cada requisição| AB[AdblockService]
    AB -->|P/Invoke| RS["dogblock.dll (adblock-rust)"]
    FS[FolderSync] <-->|dog-id.json| GD[(Pasta do Google Drive)]
    FS --> TS
```

## Peças principais

| Peça | Arquivo | O que faz |
|---|---|---|
| TrailStore | [`Trails/TrailStore.cs`](../src/DogBrowser.Core/Trails/TrailStore.cs) | A **única fonte de verdade** da árvore. A interface só lê dele, o roteador só escreve nele, e cada mudança vai para o SQLite antes de avisar a interface |
| NavigationRouter | [`Navigation/NavigationRouter.cs`](../src/DogBrowser.Core/Navigation/NavigationRouter.cs) | Decide o destino de cada navegação: popup, focar página existente, filho, irmão ou página nova na farejada. É puro: decide sem mudar nada, e `Apply` aplica |
| SiteRuleSet | [`Sites/SiteRuleSet.cs`](../src/DogBrowser.Core/Sites/SiteRuleSet.cs) | Regras por site, com padrões para web apps |
| LruPool | [`Navigation/LruPool.cs`](../src/DogBrowser.Core/Navigation/LruPool.cs) | Mantém no máximo 6 WebViews vivos; páginas tocando áudio ficam "presas" e não saem |
| CommandParser | [`Navigation/CommandParser.cs`](../src/DogBrowser.Core/Navigation/CommandParser.cs) | Transforma o que você digitou em endereço ou busca |
| SqliteStore | [`Persistence/SqliteStore.cs`](../src/DogBrowser.Core/Persistence/SqliteStore.cs) | Tabelas `nodes`, `window_state`, `site_rules`, `settings`, `tombstones`, `history`, `downloads` (esquema versão 3, migração por `PRAGMA user_version`) |
| FolderSync | [`Sync/FolderSync.cs`](../src/DogBrowser.Core/Sync/FolderSync.cs) | Sincronização por pasta, um arquivo por computador |
| AdblockService | [`DogBrowser.Adblock/AdblockService.cs`](../src/DogBrowser.Adblock/AdblockService.cs) | Baixa listas, compila em segundo plano, troca o motor sem pausa |
| dogblock | [`native/dogblock/src/lib.rs`](../native/dogblock/src/lib.rs) | Funções C (`dog_engine_new`, `dog_engine_check`, `dog_engine_url_cosmetic_resources`…) sobre o adblock-rust |
| PageView | [`Browser/PageView.cs`](../src/DogBrowser.App/Browser/PageView.cs) | Um WebView2 para uma página: filtra requisições, injeta o script da página, guarda rolagem |
| page-script.js | [`Browser/page-script.js`](../src/DogBrowser.App/Browser/page-script.js) | Injetado em toda página: intercepta cliques em links, aplica filtros cosméticos, repassa atalhos |
| Modo de leitura | [`Browser/Reader/reader.js`](../src/DogBrowser.App/Browser/Reader/reader.js), [`ReaderScript.cs`](../src/DogBrowser.App/Browser/ReaderScript.cs), [`Reader/ReaderSettings.cs`](../src/DogBrowser.Core/Reader/ReaderSettings.cs) | Injetado só quando você pede (`F9`): o Readability da Mozilla acha o artigo numa cópia do documento e o Dog mostra por cima da página, num shadow DOM. Preferências em `reader.*` |
| PopupWindow | [`Browser/PopupWindow.cs`](../src/DogBrowser.App/Browser/PopupWindow.cs) | Janela temporária para logins e pagamentos, com `window.opener` |

## Decisões de projeto

- **A árvore é o histórico.** Não há pilha de "voltar" separada para abrir páginas novas; a estrutura da árvore guarda de onde cada página veio.
- **Ordem fracionária.** A posição entre irmãos é um número fracionário (`SortKey`), então mover um item reescreve uma linha só.
- **Ids locais e ids globais.** Cada nó tem um `Id` local (do SQLite) e um `Uid` estável, igual em todos os computadores, usado na sincronização.
- **Links pelo script, não pela navegação.** O script da página escuta cliques na fase de bolha, depois do site. Se o site tratou o clique sozinho (apps de página única), o Dog não interfere. Redirecionamentos e formulários nunca passam pelo roteador.
- **CSS cosmético por folha de estilo construída**, que a CSP dos sites não bloqueia.
- **Motor compilado em cache.** Abrir o Dog carrega o motor serializado do disco; a compilação das listas novas roda em segundo plano.
- **Sem servidor.** Sincronização por pasta e atualização pelo GitHub Releases.

## Inspiração

A ideia de navegar por árvore em vez de abas vem do [Horse Browser](https://www.macstories.net/reviews/horse-browser-tries-its-hooves-at-a-new-take-on-tabs/), que chama a árvore de *Trails*. O Dog é um projeto independente, sem relação com o Horse, e chama a árvore de **farejadas**.
