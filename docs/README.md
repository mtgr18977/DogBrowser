# Wiki do Dog Browser 🐕

O Dog Browser é um navegador nativo para Windows e macOS sem abas. Toda a navegação vive numa árvore de páginas na barra lateral, as **farejadas**: cada link aberto vira uma página logo abaixo da página de onde veio, então o histórico é a própria forma da árvore. Ele traz bloqueio de anúncios nativo, temas, perfis e sincronização entre computadores por uma pasta do Google Drive.

O código é aberto, sob a [licença MIT](../LICENSE).

## Páginas

| Página | O que explica |
|---|---|
| [Como funcionam as farejadas](farejadas.md) | A árvore, para onde vai cada link, web apps, popups de login, busca, fechar e reabrir |
| [Atalhos de teclado e mouse](atalhos.md) | Todos os atalhos |
| [Modo de leitura](modo-de-leitura.md) | Só o texto do artigo, com tema, fonte, tamanho e largura (`F9`) |
| [Bloqueador de anúncios](bloqueador.md) | adblock-rust, listas usadas, anúncios do YouTube, regras por site |
| [Aparência e temas](temas.md) | Claro, escuro, cores de destaque, Mica, sites que seguem o tema |
| [Sincronização entre computadores](sincronizacao.md) | Como a pasta do Google Drive leva farejadas e configurações para outro PC |
| [Perfis e arquivo .conf](perfis-e-conf.md) | Perfis separados e o arquivo de configurações legível |
| [Favoritos, histórico e downloads](favoritos-historico-downloads.md) | Importar favoritos, Markdown, histórico e gerenciador de downloads |
| [Instalação e atualizações](instalacao-e-atualizacoes.md) | Instalador, releases, atualização automática, onde ficam os dados |
| [Privacidade](privacidade.md) | Com quem o Dog conversa (quase ninguém) |
| [Segurança](seguranca.md) | O que o Dog bloqueia por você e o que ainda depende de você |
| [Dog Browser no Mac](macos.md) | Instalar o .dmg, o que é igual e o que muda no Mac, assinatura da Apple |
| [Dog Browser no Linux](linux.md) | Instalar no Arch e no Omarchy, o que é igual e o que muda no Linux |
| [Arquitetura](arquitetura.md) | .NET 10, WinUI 3, WebView2, SQLite, Rust, e como as peças se encaixam |
| [Compilar e contribuir](compilar-e-contribuir.md) | Pré-requisitos, comandos, testes, CI e como mandar um PR |
| [Licença, créditos e referências](licenca-e-creditos.md) | MIT, licenças de terceiros e o que inspirou o projeto |

## Em uma tabela

| | |
|---|---|
| Sistema | Windows 10 1809 ou mais novo, Windows 11 (x64 e ARM64); macOS 13 ou mais novo (Apple silicon e Intel) |
| Motor das páginas | Microsoft Edge WebView2 (Chromium) no Windows, WebKit (o do Safari) no Mac |
| Interface | WinUI 3 (Windows App SDK), C# / .NET 10 |
| Dados locais | SQLite (`dog.db`) |
| Bloqueador | [adblock-rust](https://github.com/brave/adblock-rust) da Brave, numa DLL em Rust |
| Listas | EasyList, EasyPrivacy, uBlock filters, uBlock Quick fixes |
| Instalador | Inno Setup, por usuário, sem pedir administrador |
| Licença | MIT |
| Telemetria | Nenhuma |

> Status: em construção. O [plano de implementação](https://claude.ai/artifact/VaDYybm8vsGpyNQ3Q4XKjB) tem a visão geral do projeto.
