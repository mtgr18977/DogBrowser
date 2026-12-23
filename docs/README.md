# Wiki do Dog Browser 🐕

O Dog Browser é um navegador sem abas para Windows, macOS e Linux. Tudo o que você abre fica numa árvore de páginas na barra lateral, as **farejadas**: cada link aberto vira uma página logo abaixo da página de onde veio.

![Dog Browser no Windows, tema claro](imagens/windows-claro.png)

## Comece aqui

| Você quer | Página |
|---|---|
| Instalar, atualizar ou desinstalar | [Instalação e atualizações](instalacao-e-atualizacoes.md) |
| Aprender o básico em alguns minutos | [Primeiros passos](primeiros-passos.md) |
| Saber o que existe no seu sistema | [O que funciona em cada sistema](recursos.md) |
| Resolver um problema | [Solução de problemas](solucao-de-problemas.md) |

## Usar

| Página | O que explica |
|---|---|
| [Como funcionam as farejadas](farejadas.md) | A árvore, para onde vai cada link, web apps, popups de login, busca, fechar e reabrir |
| [Atalhos de teclado e mouse](atalhos.md) | Os atalhos do Windows, do Linux e do Mac |
| [Modo de leitura](modo-de-leitura.md) | Só o texto do artigo, com tema, fonte, tamanho e largura (`F9`) |
| [Bloqueador de anúncios](bloqueador.md) | Como ele bloqueia, listas usadas, anúncios do YouTube, regras por site |
| [Aparência e temas](temas.md) | Claro, escuro, cores de destaque, sites que seguem o tema |
| [Favoritos, histórico e downloads](favoritos-historico-downloads.md) | Importar favoritos, Markdown, histórico e gerenciador de downloads |
| [Sincronização entre computadores](sincronizacao.md) | As mesmas farejadas em vários computadores, por uma pasta na nuvem |
| [Perfis e arquivo .conf](perfis-e-conf.md) | Perfis separados e o arquivo de configurações legível |

## Por sistema

| Página | O que explica |
|---|---|
| [Dog Browser no Mac](macos.md) | Instalar o `.dmg`, o que muda no Mac, YouTube em H.264, assinatura da Apple |
| [Dog Browser no Linux](linux.md) | Instalar no Arch e no Omarchy, o que muda no Linux |

O Windows é a referência das outras páginas: quando algo é diferente no Mac ou no Linux, a página avisa.

## Confiança

| Página | O que explica |
|---|---|
| [Janela anônima](janela-anonima.md) | Navegar sem deixar nada guardado no computador |
| [Privacidade](privacidade.md) | Com quem o Dog conversa (quase ninguém) |
| [Segurança](seguranca.md) | O que o Dog bloqueia por você e o que ainda depende de você |
| [Licença, créditos e referências](licenca-e-creditos.md) | MIT, licenças de terceiros e o que inspirou o projeto |

## Desenvolver

| Página | O que explica |
|---|---|
| [Arquitetura](arquitetura.md) | Os três apps, o que eles compartilham e como as peças se encaixam |
| [Compilar e contribuir](compilar-e-contribuir.md) | Pré-requisitos, comandos, testes, CI e como mandar um PR |
| [TODO](todo.md) | O que falta fazer em cada sistema, e o que ainda precisa de teste |

## Ficha técnica

| | Windows | Mac | Linux |
|---|---|---|---|
| Requisito | Windows 10 1809 ou mais novo, x64 ou ARM64 | macOS 13 ou mais novo, Apple silicon ou Intel | Arch Linux e derivados, x86_64 |
| Motor das páginas | WebView2 (Chromium) | WebKit | Qt WebEngine (Chromium) |
| Interface | WinUI 3, C# / .NET 10 | SwiftUI, Swift | Qt 6, Python |
| Bloqueador | [adblock-rust](https://github.com/brave/adblock-rust) | Content blocker do WebKit | adblock-rust |
| Dados locais | SQLite (`dog.db`) | SQLite (`dog.db`) | SQLite (`dog.db`) |
| Pacote | Inno Setup, sem administrador | `.dmg` | pacote do `pacman` |

Licença MIT. Nenhuma telemetria.
