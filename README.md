# Dog Browser 🐕

Um browser para Windows, macOS e Linux sem abas: toda a navegação vive numa árvore de páginas na barra lateral, as **farejadas**. Cada link aberto vira uma página logo abaixo da página de onde veio, então o histórico é a própria forma da árvore. Bloqueio de anúncios nativo com EasyList, EasyPrivacy e as listas do uBlock Origin.

> Status: MVP em construção. Veja a [Wiki do projeto](docs/README.md) e o [plano de implementação](https://claude.ai/artifact/VaDYybm8vsGpyNQ3Q4XKjB).

## Baixar

Cada PR mesclado na `main` gera um [Release](https://github.com/mtgr18977/DogBrowser/releases) com o instalador (`DogBrowser-Setup-…-x64.exe` ou `-arm64.exe`) e zips portáteis, tudo compilado no Actions. O instalador não pede administrador: instala em `%LOCALAPPDATA%\Programs\Dog Browser`, cria o atalho no Menu Iniciar e aparece em Aplicativos instalados para desinstalar. Seus dados ficam em `%LOCALAPPDATA%\DogBrowser` e sobrevivem a atualizações.

No Mac, baixe o `DogBrowser-…-macOS.dmg` do mesmo release e arraste o Dog Browser para Aplicativos. Ele roda em Apple silicon e Intel, no macOS 13 ou mais novo. Enquanto o app não tiver assinatura da Apple, o macOS pede uma liberação na primeira vez: Ajustes do Sistema > Privacidade e Segurança > "Abrir Mesmo Assim". Veja [Dog Browser no Mac](docs/macos.md).

No Linux (Arch, Omarchy), baixe o `DogBrowser-linux-x86_64.pkg.tar.zst` do mesmo release e rode `sudo pacman -U DogBrowser-linux-x86_64.pkg.tar.zst`. Veja [Dog Browser no Linux](docs/linux.md).

O app instalado no Windows procura versão nova uma vez por dia. Quando há, aparece um aviso discreto na barra lateral; "Atualizar" baixa o instalador do release, instala por cima e reabre o Dog. Também dá para procurar na hora em Menu > Procurar atualizações agora.

## Como usar

| Ação | Como |
|---|---|
| Abrir endereço ou buscar | `Ctrl+L` (ou `Ctrl+T`), digitar e `Enter`: nova página no fim da farejada atual |
| Abrir na página atual | `Shift+Enter` na caixa de endereço |
| Abrir link | Clique: nova página abaixo da atual |
| Abrir link ao lado (side trail) | `Shift+clique` |
| Abrir link em segundo plano | `Ctrl+clique` ou botão do meio |
| Duplicar página já aberta | `Alt+clique` (sem isso, o Dog foca a página que já existe) |
| Fechar página e as de baixo | `Ctrl+W`, `Del` na árvore, clique com a rodinha no item ou o botão redondo que aparece ao passar o mouse |
| Voltar | Botão ← ou `Alt+←`. Sem histórico na página, vai para a página de onde ela veio (`Alt+↑`) |
| Recarregar | Botão ↻, `F5` ou `Ctrl+R` |
| Buscar nas farejadas | Lupa no cabeçalho ou `Ctrl+Shift+F`. Ignora acentos; `↑`/`↓` e `Enter` abrem; acha páginas fechadas também |
| Próxima / anterior página | `Ctrl+Tab` / `Ctrl+Shift+Tab` (ou `Ctrl+PgDn` / `Ctrl+PgUp`), na ordem da árvore |
| Desfazer fechamento | `Ctrl+Shift+T` (fica guardado por 30 dias) |
| Nova farejada | `Ctrl+Shift+N` |
| Esconder a barra lateral | `Ctrl+Shift+B` |
| Renomear, emoji, copiar como Markdown, regras do site | Clique direito no item da árvore |
| Histórico | Relógio no rodapé ou `Ctrl+H`. Agrupado por dia, busca sem acentos, clique direito para apagar; lixeira limpa a última hora, hoje ou tudo. Guardado por 90 dias, só neste computador |
| Downloads | Seta no rodapé ou `Ctrl+J`. Abre sozinho quando um download começa: progresso, pausar, continuar, cancelar, abrir e mostrar na pasta. Os arquivos vão para a pasta Downloads |
| Modo de leitura | Botão de livro ao lado do ↻ ou `F9`. Mostra só o texto do artigo, com tema claro, sépia ou escuro, fonte, tamanho e largura ajustáveis (botão **Aa**). `Esc` ou `F9` volta à página |
| Todos os atalhos | `F1` ou Menu > Atalhos de teclado |

Em web apps (Gmail, Fastmail, Claude, YouTube, Google Docs…) cliques comuns ficam na mesma página, como num app; `Ctrl+clique` ainda cria uma página nova. Isso é configurável por site no menu de contexto.

### Perfis

Menu > **Perfil** cria perfis (Trabalho, Faculdade…). Cada um tem farejadas, histórico, downloads, configurações, logins e cookies próprios e abre na sua janela, então dá para usar dois ao mesmo tempo. O perfil padrão continua na pasta de sempre (`%LOCALAPPDATA%\DogBrowser\Default`); os outros ficam em `%LOCALAPPDATA%\DogBrowser\Profiles`. Com a sincronização ligada, cada perfil usa uma subpasta própria.

### Arquivo de configurações (.conf)

Menu > **Arquivo de configurações** exporta ou importa um `.conf` legível, em português, com tema, cor de destaque, Mica, largura da barra lateral, bloqueador, busca, atualizações e regras de sites. Não leva senhas, cookies nem páginas.

```ini
[aparencia]
tema = escuro
destaque = oceano
mica = sim

[barra_lateral]
largura = 300

[sites]
mail.google.com = links_no_lugar
```

"Ligar este perfil a um .conf" mantém o arquivo em dia: o Dog lê o arquivo ao abrir, se ele mudou, e grava nele cada mudança. Com o arquivo no Google Drive, o mesmo visual vai para outro computador ou outro perfil. Linhas que o Dog não entende são ignoradas com um aviso.

## Arquitetura

```
src/DogBrowser.Core      Árvore (TrailStore), roteador de navegação, regras por site, SQLite, Markdown
src/DogBrowser.Adblock   Wrapper C# do motor nativo, download e cache das listas
native/dogblock          DLL em Rust: C ABI sobre o adblock-rust (Brave)
src/DogBrowser.App       App WinUI 3 + WebView2
tests/                   Testes xUnit (rodam em Linux e Windows)
```

- **TrailStore** é a única fonte de verdade. A UI só lê dele, o roteador só escreve nele, e cada mudança vai para o SQLite na hora.
- **NavigationRouter** decide o destino de cada navegação: popup de login fora da árvore, focar página existente, filho, irmão ou nova página na farejada.
- **Pool de WebViews**: no máximo 6 páginas vivas; as outras guardam URL, título, ícone e rolagem e recarregam ao serem abertas. Páginas tocando áudio não são descartadas.
- **Bloqueador**: cada requisição passa pelo adblock-rust (cerca de 3 µs por requisição com as listas reais); o CSS cosmético entra por uma folha de estilo construída, que o CSP das páginas não bloqueia.

## Compilar

Pré-requisitos: Windows 10 1809+ ou 11, [.NET 10 SDK](https://dotnet.microsoft.com/download), [Rust](https://rustup.rs), Visual Studio 2022/2026 com a carga "Desenvolvimento de aplicativos WinUI" (ou só o SDK).

```powershell
cargo build --release --manifest-path native/dogblock/Cargo.toml
dotnet test --project tests/DogBrowser.Core.Tests
dotnet test --project tests/DogBrowser.Adblock.Tests
dotnet publish src/DogBrowser.App -c Release -r win-x64 -p:Platform=x64 -o publish
.\publish\DogBrowser.exe
```

O CI (GitHub Actions) compila para x64 e ARM64 e publica o app pronto como artefato de cada execução.

No Mac (Xcode 16 ou mais novo):

```bash
cd mac
swift test
scripts/build-app.sh 0.1.0      # gera "mac/dist/Dog Browser.app" universal
scripts/make-dmg.sh 0.1.0       # gera mac/dist/DogBrowser-0.1.0-macOS.dmg
```

No Linux, veja [Compilar](docs/linux.md#compilar).

Os dados ficam em `%LOCALAPPDATA%\DogBrowser\Default` (árvore em `dog.db`, perfil do WebView2, listas de bloqueio).

## Licença

O código do Dog Browser é distribuído sob a [licença MIT](LICENSE).

## Política de assinatura de código

Assinatura de código gratuita fornecida por [SignPath.io](https://about.signpath.io), certificado da [SignPath Foundation](https://signpath.org).

- Autores e revisores: [mtgr18977](https://github.com/mtgr18977) (dono do repositório). Contribuições de outras pessoas entram só por pull request revisado e mesclado por ele.
- Aprovação da assinatura: [mtgr18977](https://github.com/mtgr18977). Só são assinados os instaladores compilados pelo GitHub Actions a partir da `main`.

**Privacidade:** o Dog Browser não envia dados a nenhum servidor do projeto e não tem telemetria. Fora os sites que você abre, ele só se conecta para baixar as listas de bloqueio de anúncios (listadas abaixo), uma vez por dia, dos sites de quem as publica ou de cópias delas no GitHub. Uma vez por dia ele também pergunta ao GitHub (api.github.com) se há versão nova; dá para desligar em Menu > Procurar atualizações ao abrir. A sincronização entre computadores, se você ligar, só escreve arquivos numa pasta do seu computador (por exemplo a do Google Drive).

## Licenças de terceiros

- [Inno Setup](https://jrsoftware.org/isinfo.php), usado para gerar o instalador
- [adblock-rust](https://github.com/brave/adblock-rust), Brave Software, MPL-2.0
- [EasyList e EasyPrivacy](https://easylist.to/pages/licence.html), The EasyList authors, GPLv3 ou CC BY-SA 3.0
- [uBlock Origin filters](https://github.com/uBlockOrigin/uAssets), GPLv3
- [Scriptlets do uBlock Origin](https://github.com/gorhill/uBlock), GPLv3: convertidos no build por `tools/build-scriptlets.mjs` e distribuídos como `scriptlets.json` ao lado do executável. São eles que tiram os anúncios de vídeo do YouTube.

As listas são baixadas pelo app, não embutidas no código.
