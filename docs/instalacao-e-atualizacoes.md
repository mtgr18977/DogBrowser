# Instalação e atualizações

## Escolher o arquivo

Baixe do [último release](https://github.com/mtgr18977/DogBrowser/releases/latest):

| Seu computador | Arquivo |
|---|---|
| Windows, Intel ou AMD (a maioria) | `DogBrowser-Setup-<versão>-x64.exe` |
| Windows, ARM (Snapdragon) | `DogBrowser-Setup-<versão>-arm64.exe` |
| Windows, sem instalar | `DogBrowser-win-x64.zip` ou `DogBrowser-win-arm64.zip` |
| Mac, Apple silicon ou Intel | `DogBrowser-<versão>-macOS.dmg` |
| Arch Linux, Omarchy e derivados | `DogBrowser-linux-x86_64.pkg.tar.zst` |

Cada PR mesclado na `main` gera um release com a tag `v0.1.<número da execução>`, compilado no GitHub Actions.

## Instalar no Windows

Requisito: Windows 10 1809 (build 17763) ou mais novo.

1. Abra o `DogBrowser-Setup-…exe`.
2. Se aparecer **O Windows protegeu o computador**, clique em **Mais informações** e em **Executar assim mesmo**. O aviso vem do SmartScreen, porque o instalador [ainda não tem assinatura](#assinatura-de-código).
3. Siga as telas: aviso de privacidade, licença MIT e a opção de atalho na área de trabalho.
4. Abra o Dog Browser pelo Menu Iniciar.

| Detalhe | |
|---|---|
| Administrador | Não precisa: instala só para o seu usuário |
| Pasta | `%LOCALAPPDATA%\Programs\Dog Browser` |
| Idiomas do instalador | Português do Brasil e inglês |
| O que vem junto | .NET e Windows App SDK. O WebView2 já vem no Windows 11 e na maioria dos Windows 10 atualizados |

### Versão portátil

Descompacte o `.zip` numa pasta sua e rode `DogBrowser.exe`. Ela usa a mesma pasta de dados da versão instalada e não se atualiza sozinha: para atualizar, baixe o zip novo.

## Instalar no Mac

Requisito: macOS 13 Ventura ou mais novo.

1. Abra o `.dmg` e arraste o Dog Browser para a pasta **Aplicativos**.
2. Abra o app. O macOS avisa que não pode verificá-lo, porque ele ainda não tem assinatura da Apple.
3. Abra **Ajustes do Sistema > Privacidade e Segurança**, role até o fim e clique em **Abrir Mesmo Assim**.

O passo 3 se repete se você baixar outro `.dmg` à mão, mas não nas atualizações feitas pelo próprio Dog. Veja [Dog Browser no Mac](macos.md).

## Instalar no Linux

O pacote é para Arch Linux e derivados, como o Omarchy.

```bash
curl -LO https://github.com/mtgr18977/DogBrowser/releases/latest/download/DogBrowser-linux-x86_64.pkg.tar.zst
sudo pacman -U DogBrowser-linux-x86_64.pkg.tar.zst
```

O `pacman` instala as dependências. Depois, abra pelo lançador de apps ou rode `dogbrowser`. Baixe o arquivo antes de instalar, como acima: `sudo pacman -U https://…` exige um pacote assinado, e o do Dog ainda não é. Veja [Dog Browser no Linux](linux.md).

## Conferir o arquivo baixado

Cada release traz um `SHA256SUMS.txt`. Calcule o código do seu arquivo e compare com a linha dele nessa lista:

| Sistema | Comando |
|---|---|
| Windows (PowerShell) | `Get-FileHash .\DogBrowser-Setup-<versão>-x64.exe` |
| Mac | `shasum -a 256 DogBrowser-<versão>-macOS.dmg` |
| Linux | `sha256sum DogBrowser-linux-x86_64.pkg.tar.zst` |

## Atualizar

| Sistema | Como |
|---|---|
| Windows | O Dog avisa na barra lateral quando há versão nova. Clique em **Atualizar** |
| Linux | O Dog avisa. **Atualizar** baixa o pacote, confere o SHA-256 e abre o `pacman` num terminal para você confirmar |
| Mac | O Dog avisa na barra lateral. **Atualizar** baixa o `.dmg`, troca o app e reabre |

A checagem é diária. No Windows e no Linux, o menu tem **Procurar atualizações agora** e **Procurar atualizações ao abrir**, que liga ou desliga a checagem. No Mac, use **Dog Browser > Procurar atualizações…** e a opção em Ajustes > Navegação.

### Como a atualização funciona no Windows

| Etapa | O que acontece |
|---|---|
| 1 | Uma vez por dia, o Dog pergunta ao GitHub (`api.github.com`) qual é o último release |
| 2 | Se há versão nova, aparece um aviso discreto na barra lateral |
| 3 | "Atualizar" baixa o instalador da sua arquitetura e confere o tamanho e o SHA-256 que o GitHub publica para o arquivo. Se não bater, nada roda |
| 4 | O instalador roda em silêncio por cima da versão atual (`/SILENT /RELAUNCH=1`) |
| 5 | O Dog reabre sozinho, com tudo como estava |

### Como a atualização funciona no Mac

| Etapa | O que acontece |
|---|---|
| 1 | A checagem é a mesma do Windows, no último release do GitHub |
| 2 | "Atualizar" baixa o `.dmg` e confere o tamanho e o SHA-256. Se não bater, nada muda |
| 3 | O Dog abre o `.dmg`, confere a assinatura do app novo e o põe no lugar do atual |
| 4 | O Dog reabre sozinho, com tudo como estava |

O Dog precisa poder escrever na pasta onde está. Se ele estiver aberto de dentro do `.dmg`, arraste-o antes para Aplicativos.

Versões anteriores à primeira com atualização automática precisam ser atualizadas à mão uma vez.

## Dog como navegador padrão

### Windows

O instalador registra o Dog no Windows como navegador (links `http`/`https` e arquivos `.htm`, `.html`, `.shtml`, `.xht`, `.xhtml`). O Windows não deixa nenhum app se tornar padrão sozinho: você confirma uma vez nas Configurações.

| Passo | O que fazer |
|---|---|
| 1 | No Dog, Menu (⋯) > **Tornar o Dog o navegador padrão…** > **Abrir Configurações** |
| 2 | Na tela **Aplicativos padrão > Dog Browser**, clique em **Definir padrão**, no alto |
| 3 | Pronto: links de outros apps e arquivos `.html` abrem no Dog, numa farejada nova |

Sem o Dog aberto, o caminho é Configurações > Aplicativos > Aplicativos padrão > Dog Browser > Definir padrão. No Windows 10, em Aplicativos padrão > **Navegador da Web**, escolha Dog Browser.

| Detalhe | |
|---|---|
| Versão portátil (zip) | O item do menu registra o Dog para o seu usuário, apontando para o `DogBrowser.exe` de onde ele está rodando |
| Dog já aberto | O link vai para a janela aberta, em vez de abrir outra |
| Perfis | Links de outros apps abrem no perfil padrão |
| Arquivos em pastas de rede (`\\servidor\...`) | São ignorados, para o Windows não mandar sua senha a outro computador |
| Desinstalar | Tira o registro; o Windows volta a usar outro navegador |

### Mac

Nos Ajustes do Sistema, procure por "navegador padrão" e escolha Dog Browser na lista. O app precisa estar na pasta Aplicativos.

### Linux

Menu > **Tornar o Dog o navegador padrão**. O item some quando o Dog já é o padrão.

## Desinstalar

| Sistema | Como |
|---|---|
| Windows | Configurações > Aplicativos instalados > Dog Browser |
| Mac | Arraste o Dog Browser da pasta Aplicativos para o Lixo |
| Linux | `sudo pacman -R dogbrowser` |

Desinstalar **não apaga** seus dados. Para apagá-los também, veja [Começar do zero](solucao-de-problemas.md#começar-do-zero).

## Onde ficam os dados

| Sistema | Pasta |
|---|---|
| Windows | `%LOCALAPPDATA%\DogBrowser` |
| Mac | `~/Library/Application Support/DogBrowser` |
| Linux | `~/.local/share/dogbrowser`, com o cache em `~/.cache/dogbrowser` |

No Windows, a pasta é organizada por perfil:

```text
%LOCALAPPDATA%\DogBrowser\
├── profiles.json          lista de perfis
├── Default\               perfil padrão
│   ├── dog.db             farejadas, histórico, downloads, regras de site, configurações (SQLite)
│   ├── WebView2\          cookies, logins, cache dos sites
│   └── Adblock\           listas baixadas e motor compilado
└── Profiles\<id>\         outros perfis, com a mesma estrutura
```

O `dog.db` é um banco SQLite comum: com o Dog fechado, dá para inspecionar com o [DB Browser for SQLite](https://sqlitebrowser.org).

## Assinatura de código

Nenhum dos pacotes tem assinatura de código hoje. Por isso o Windows e o macOS mostram um aviso na primeira vez.

| Sistema | Situação |
|---|---|
| Windows | O CI já está preparado para assinar pela [SignPath.io](https://about.signpath.io), com certificado da [SignPath Foundation](https://signpath.org). Falta configurar o projeto lá (variável `SIGNPATH_ORGANIZATION_ID` e segredo `SIGNPATH_API_TOKEN` no repositório) |
| Mac | O CI já está preparado para assinar e notarizar. Falta uma conta Apple Developer: veja [Assinatura](macos.md#assinatura) |
| Linux | O pacote do `pacman` não é assinado |
