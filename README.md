# Dog Browser 🐕

Um navegador sem abas para Windows, macOS e Linux. Tudo o que você abre fica numa árvore na barra lateral, as **farejadas**: cada link vira uma página logo abaixo da página de onde veio, e a árvore mostra o caminho que você fez.

[**Baixar a última versão**](https://github.com/mtgr18977/DogBrowser/releases/latest) · [Instalar](#instalar) · [Primeiros passos](docs/primeiros-passos.md) · [Wiki](docs/README.md)

![Dog Browser no Windows, tema escuro: a árvore de farejadas à esquerda e a página aberta à direita](docs/imagens/windows-escuro.png)

> O Dog está em desenvolvimento ativo. Cada mudança mesclada na `main` vira um [release](https://github.com/mtgr18977/DogBrowser/releases).

## O que ele faz

| Recurso | O que você ganha |
|---|---|
| [Farejadas](docs/farejadas.md) | Uma árvore de páginas no lugar das abas. Dá para nomear, arrumar, buscar e reabrir o que foi fechado nos últimos 30 dias |
| [Bloqueador de anúncios](docs/bloqueador.md) | Bloqueia anúncios e rastreadores sem extensão, com o EasyList e o EasyPrivacy, e tira os anúncios dos vídeos do YouTube. No Windows e no Linux, usa também as listas do uBlock Origin nos outros sites |
| [Web apps](docs/farejadas.md#web-apps-links-no-lugar) | Gmail, Google Docs, YouTube, Fastmail e Claude funcionam como apps: os cliques ficam na mesma página |
| [Modo de leitura](docs/modo-de-leitura.md) | `F9` mostra só o texto do artigo, com tema, fonte, tamanho e largura ajustáveis (Windows e Linux) |
| [Temas](docs/temas.md) | Claro, escuro ou igual ao sistema, com 6 cores de destaque |
| [Sincronização](docs/sincronizacao.md) | As mesmas farejadas em vários computadores, por uma pasta do Google Drive, Dropbox ou Syncthing. Sem conta e sem servidor do Dog |
| [Perfis](docs/perfis-e-conf.md) | Trabalho e casa separados, cada um com os seus logins e na sua janela |
| [Arquivo .conf](docs/perfis-e-conf.md#arquivo-de-configurações-conf) | Todas as configurações num arquivo de texto em português |
| [Janela anônima](docs/janela-anonima.md) | Esquece tudo ao fechar |
| [Privacidade](docs/privacidade.md) | Nenhuma telemetria |

Nem tudo existe nos três sistemas ainda. A página [O que funciona em cada sistema](docs/recursos.md) tem a comparação completa.

## Instalar

| Sistema | Arquivo do [último release](https://github.com/mtgr18977/DogBrowser/releases/latest) | Requisito |
|---|---|---|
| Windows (Intel/AMD) | `DogBrowser-Setup-<versão>-x64.exe` | Windows 10 1809 ou mais novo |
| Windows (ARM, Snapdragon) | `DogBrowser-Setup-<versão>-arm64.exe` | Windows 10 1809 ou mais novo |
| macOS | `DogBrowser-<versão>-macOS.dmg` | macOS 13 ou mais novo, Apple silicon ou Intel |
| Arch Linux, Omarchy | `DogBrowser-linux-x86_64.pkg.tar.zst` | x86_64 |

### Windows

1. Baixe o instalador e abra. Ele não pede administrador.
2. Se o SmartScreen avisar que o app não é reconhecido, clique em **Mais informações** e em **Executar assim mesmo**. O aviso aparece porque o instalador ainda não tem assinatura de código.
3. Abra o Dog Browser pelo Menu Iniciar.

O Dog procura versão nova uma vez por dia e se atualiza quando você clica em **Atualizar**. Há também uma [versão portátil](docs/instalacao-e-atualizacoes.md#versão-portátil) em zip.

### macOS

1. Abra o `.dmg` e arraste o Dog Browser para **Aplicativos**.
2. Abra o app. O macOS vai dizer que não pode verificá-lo, porque ele ainda não tem assinatura da Apple.
3. Vá em **Ajustes do Sistema > Privacidade e Segurança**, role até o fim e clique em **Abrir Mesmo Assim**.

As versões seguintes chegam pelo próprio Dog, sem repetir o passo 3. Veja [Dog Browser no Mac](docs/macos.md).

### Linux (Arch e Omarchy)

```bash
curl -LO https://github.com/mtgr18977/DogBrowser/releases/latest/download/DogBrowser-linux-x86_64.pkg.tar.zst
sudo pacman -U DogBrowser-linux-x86_64.pkg.tar.zst
```

Abra pelo lançador de apps ou rode `dogbrowser`. Veja [Dog Browser no Linux](docs/linux.md).

O guia completo, com navegador padrão, atualização, desinstalação e conferência do arquivo baixado, está em [Instalação e atualizações](docs/instalacao-e-atualizacoes.md). Se algo não funcionar, veja [Solução de problemas](docs/solucao-de-problemas.md).

## Usar em um minuto

No Mac, use `⌘` no lugar de `Ctrl` nestes atalhos.

| Para | Faça |
|---|---|
| Abrir um endereço ou buscar | `Ctrl+L`, digite e tecle `Enter` |
| Seguir um link | Clique: a página nova entra abaixo da atual na árvore |
| Abrir um link sem sair da página | `Ctrl+clique` ou botão do meio |
| Abrir um link ao lado da página atual | `Shift+clique` |
| Começar outro assunto | `Ctrl+Shift+N` cria uma farejada |
| Achar uma página | `Ctrl+Shift+F` busca nas farejadas, inclusive nas fechadas |
| Fechar a página e as que saíram dela | `Ctrl+W` |
| Desfazer o fechamento | `Ctrl+Shift+T` |

Siga os [Primeiros passos](docs/primeiros-passos.md) para montar a sua primeira farejada, ou veja [todos os atalhos](docs/atalhos.md).

## Compilar e contribuir

São três apps nativos no mesmo repositório, com o mesmo formato de dados:

| Pasta | App |
|---|---|
| `src/` | Windows: C#, .NET 10, WinUI 3 e WebView2 |
| `mac/` | macOS: Swift, SwiftUI e WebKit |
| `linux/` | Linux: Python, Qt 6 e Qt WebEngine |
| `native/dogblock` | Motor do bloqueador (no Mac, só para o YouTube): Rust, sobre o adblock-rust da Brave |

[Compilar e contribuir](docs/compilar-e-contribuir.md) tem os pré-requisitos, os comandos e os testes. [Arquitetura](docs/arquitetura.md) explica como as peças se encaixam. O que vem a seguir está no [TODO](docs/todo.md). Bugs e ideias vão nas [issues](https://github.com/mtgr18977/DogBrowser/issues).

## Licença

O código do Dog Browser é distribuído sob a [licença MIT](LICENSE). O app usa componentes e listas de terceiros com licenças próprias, entre eles adblock-rust (MPL-2.0), scriptlets do uBlock Origin (GPLv3) e EasyList (GPLv3 ou CC BY-SA 3.0). A relação completa está em [Licença, créditos e referências](docs/licenca-e-creditos.md).

## Política de assinatura de código

Assinatura de código gratuita fornecida por [SignPath.io](https://about.signpath.io), certificado da [SignPath Foundation](https://signpath.org). A assinatura ainda não está ativa: os instaladores publicados até agora saem sem ela.

- Autores e revisores: [mtgr18977](https://github.com/mtgr18977) (dono do repositório). Contribuições de outras pessoas entram só por pull request revisado e mesclado por ele.
- Aprovação da assinatura: [mtgr18977](https://github.com/mtgr18977). Só são assinados os instaladores compilados pelo GitHub Actions a partir da `main`.

**Privacidade:** o Dog Browser não envia dados a nenhum servidor do projeto e não tem telemetria. Fora os sites que você abre, ele só se conecta para baixar as listas de bloqueio de anúncios, dos sites de quem as publica ou de cópias delas no GitHub, e, no Windows e no Linux, para perguntar ao GitHub uma vez por dia se há versão nova. As duas coisas podem ser desligadas. A sincronização, se você ligar, só escreve arquivos numa pasta do seu computador. Veja [Privacidade](docs/privacidade.md).
