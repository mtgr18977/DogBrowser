# Licença, créditos e referências

## Licença do código

O código do Dog Browser é distribuído sob a **[licença MIT](../LICENSE)**:

> Copyright (c) 2026 mtgr18977 and Dog Browser contributors

Na prática:

| Você pode | Desde que |
|---|---|
| Usar, copiar, modificar e distribuir | Mantenha o aviso de copyright e o texto da licença |
| Usar em projetos comerciais ou fechados | Idem |
| Publicar versões modificadas | Idem |

O software é fornecido "como está", sem garantia.

A licença MIT vale para o código deste repositório. Os componentes de terceiros abaixo têm as suas próprias licenças, que continuam valendo para eles.

## Componentes de terceiros

### Distribuídos junto com o app

| Componente | Autor | Licença | Como entra |
|---|---|---|---|
| [adblock-rust](https://github.com/brave/adblock-rust) | Brave Software | MPL-2.0 | Compilado dentro de `dogblock.dll` (Windows) e `libdogblock.so` (Linux) |
| [Scriptlets do uBlock Origin](https://github.com/gorhill/uBlock) | Raymond Hill e contribuidores | GPLv3 | Convertidos no build por `tools/build-scriptlets.mjs` e distribuídos como `scriptlets.json` nos apps do Windows e do Linux. Tiram os anúncios de vídeo do YouTube |
| [Brave adblock resources](https://github.com/brave/adblock-resources) | Brave Software e contribuidores do uBlock Origin | MPL-2.0 / GPLv3 | Baixados no build, numa versão fixa, e distribuídos como `resources.json` nos apps do Windows e do Linux |
| [Readability.js](https://github.com/mozilla/readability) 0.6.0 | Mozilla e Arc90 | Apache-2.0 | Embutido nos três apps para o modo de leitura (`src/DogBrowser.App/Browser/Reader`, com a licença ao lado). Alterado só para não montar HTML a partir de texto, por causa dos sites com Trusted Types |
| [.NET](https://github.com/dotnet/runtime) | Microsoft / .NET Foundation | MIT | O app do Windows é autocontido |
| [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK) | Microsoft | MIT | Interface no Windows |
| [WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) | Microsoft | Licença própria da Microsoft (no pacote NuGet) | Ponte com o motor do Edge |
| [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) e [SQLite](https://sqlite.org) | Microsoft / domínio público | MIT / domínio público | Banco de dados local no Windows |

Fora o Readability.js, o app do Mac usa só o que vem no macOS (SwiftUI, WebKit, SQLite).

### Instalados pelo sistema, no Linux

O pacote não traz estes componentes: o `pacman` os instala como dependências, dos repositórios do Arch.

| Componente | Licença |
|---|---|
| [Qt 6 e Qt WebEngine](https://doc.qt.io/qt-6/licensing.html) | LGPLv3 e outras; o Qt WebEngine inclui o Chromium |
| [PySide6](https://doc.qt.io/qtforpython-6/) | LGPLv3, entre outras opções |
| [Python](https://docs.python.org/3/license.html) | PSF |

### Baixados pelo app (não vêm no código)

| Lista | Autor | Licença |
|---|---|---|
| [EasyList e EasyPrivacy](https://easylist.to/pages/licence.html) | The EasyList authors | GPLv3 ou CC BY-SA 3.0 |
| [uBlock filters e Quick fixes](https://github.com/uBlockOrigin/uAssets) | Contribuidores do uBlock Origin | GPLv3 |

As listas são baixadas pelo app direto de quem as publica. No Windows e no Linux, os créditos estão em Menu > **Sobre o Dog Browser**.

### Usados só no build

| Ferramenta | Licença |
|---|---|
| [Inno Setup](https://jrsoftware.org/isinfo.php) | Licença do Inno Setup (gratuita, inclusive para uso comercial) |
| [xUnit](https://xunit.net) | Apache-2.0 |
| [SignPath](https://about.signpath.io) | Assinatura de código gratuita para projetos de código aberto, certificado da [SignPath Foundation](https://signpath.org) |

## Política de assinatura de código

- Autores e revisores: [mtgr18977](https://github.com/mtgr18977), dono do repositório. Contribuições de outras pessoas entram só por pull request revisado e mesclado por ele.
- Aprovação da assinatura: [mtgr18977](https://github.com/mtgr18977). Só são assinados os instaladores compilados pelo GitHub Actions a partir da `main`.
- Situação: a assinatura ainda não está ativa. Veja [Assinatura de código](instalacao-e-atualizacoes.md#assinatura-de-código).

## Referências

| Referência | Para quê |
|---|---|
| [Horse Browser](https://www.macstories.net/reviews/horse-browser-tries-its-hooves-at-a-new-take-on-tabs/) | Inspiração da navegação em árvore sem abas (*Trails*). O Dog é independente e não tem relação com o Horse |
| [Documentação do WebView2](https://learn.microsoft.com/microsoft-edge/webview2/) | Motor das páginas, filtro de requisições, scripts injetados |
| [Documentação do WinUI 3](https://learn.microsoft.com/windows/apps/winui/winui3/) | Interface, Mica, temas |
| [adblock-rust](https://github.com/brave/adblock-rust) | Motor de bloqueio e sintaxe dos filtros |
| [Sintaxe de filtros do uBlock Origin](https://github.com/gorhill/uBlock/wiki/Static-filter-syntax) | Filtros de rede, cosméticos e scriptlets |
| [WCAG 2.x, contraste](https://www.w3.org/TR/WCAG21/#contrast-minimum) | Escolha das cores de destaque |
| [Plano de implementação](https://claude.ai/artifact/VaDYybm8vsGpyNQ3Q4XKjB) | Visão geral, etapas e decisões do projeto |
