# Instalação e atualizações

## Baixar

Cada PR mesclado na `main` gera um [Release](https://github.com/mtgr18977/DogBrowser/releases) com tag `v0.1.<número da execução>`, tudo compilado no GitHub Actions:

| Arquivo | Para quem |
|---|---|
| `DogBrowser-Setup-<versão>-x64.exe` | Instalador para PCs Intel/AMD (a maioria) |
| `DogBrowser-Setup-<versão>-arm64.exe` | Instalador para PCs ARM (Snapdragon) |
| `DogBrowser-win-x64.zip` / `DogBrowser-win-arm64.zip` | Versão portátil: descompacte e rode `DogBrowser.exe` |

O app é autocontido: .NET e Windows App SDK vão dentro dele, então não é preciso instalar nada antes. O WebView2 já vem no Windows 11 (e na maioria dos Windows 10 atualizados).

## O instalador

| | |
|---|---|
| Administrador | Não precisa: instala só para o seu usuário |
| Pasta | `%LOCALAPPDATA%\Programs\Dog Browser` |
| Atalhos | Menu Iniciar; na área de trabalho, se você marcar |
| Telas | Aviso de privacidade e licença MIT antes de instalar |
| Idiomas | Português do Brasil e inglês |
| Desinstalar | Configurações > Aplicativos instalados > Dog Browser |
| Requisito | Windows 10 1809 (build 17763) ou mais novo |

Desinstalar **não apaga** seus dados (`%LOCALAPPDATA%\DogBrowser`). Para começar do zero, apague essa pasta depois de desinstalar.

### Assinatura de código

Os instaladores compilados a partir da `main` são assinados via [SignPath.io](https://about.signpath.io), com certificado da [SignPath Foundation](https://signpath.org), quando o projeto está configurado no SignPath (variável `SIGNPATH_ORGANIZATION_ID` e segredo `SIGNPATH_API_TOKEN` no repositório). Sem isso, o instalador sai sem assinatura e o Windows SmartScreen pode avisar na primeira vez.

## Atualização automática

| Etapa | O que acontece |
|---|---|
| 1 | Uma vez por dia, o Dog pergunta ao GitHub (`api.github.com`) qual é o último release |
| 2 | Se há versão nova, aparece um aviso discreto na barra lateral |
| 3 | "Atualizar" baixa o instalador da sua arquitetura e confere o tamanho e o SHA-256 que o GitHub publica para o arquivo. Se não bater, nada roda |
| 4 | O instalador roda em silêncio por cima da versão atual (`/SILENT /RELAUNCH=1`) |
| 5 | O Dog reabre sozinho, com tudo como estava |

- Menu > **Procurar atualizações agora** procura na hora.
- Menu > **Procurar atualizações ao abrir** liga ou desliga a checagem diária.
- A versão portátil (zip) não se atualiza sozinha: baixe o zip novo.
- Versões anteriores à primeira com atualização automática precisam ser atualizadas à mão uma vez.

## Dog como navegador padrão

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

## Onde ficam os dados

```
%LOCALAPPDATA%\DogBrowser\
├── profiles.json          lista de perfis
├── Default\               perfil padrão
│   ├── dog.db             farejadas, histórico, downloads, regras de site, configurações (SQLite)
│   ├── WebView2\          cookies, logins, cache dos sites
│   └── Adblock\           listas baixadas e motor compilado
└── Profiles\<id>\         outros perfis, com a mesma estrutura
```

O `dog.db` é um banco SQLite comum: dá para abrir com o [DB Browser for SQLite](https://sqlitebrowser.org) para inspecionar (com o Dog fechado).
