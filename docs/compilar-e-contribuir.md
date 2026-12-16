# Compilar e contribuir

## Pré-requisitos

| Ferramenta | Para quê |
|---|---|
| Windows 10 1809+ ou 11 | Rodar o app (o Core e os testes também rodam no Linux) |
| [.NET 10 SDK](https://dotnet.microsoft.com/download) | Compilar o C# (versão fixada em `global.json`) |
| [Rust](https://rustup.rs) | Compilar a DLL do bloqueador |
| Visual Studio 2022/2026 com a carga "Desenvolvimento de aplicativos WinUI" (ou só o SDK) | Ferramentas do WinUI 3 |
| [Node.js](https://nodejs.org) 22 (opcional) | Gerar `scriptlets.json` |
| [Inno Setup 6](https://jrsoftware.org/isinfo.php) (opcional) | Gerar o instalador |

## Compilar e rodar

```powershell
cargo build --release --manifest-path native/dogblock/Cargo.toml
dotnet test --project tests/DogBrowser.Core.Tests
dotnet test --project tests/DogBrowser.Adblock.Tests
dotnet publish src/DogBrowser.App -c Release -r win-x64 -p:Platform=x64 -o publish
.\publish\DogBrowser.exe
```

Para ARM64, troque `win-x64` por `win-arm64` e `x64` por `ARM64`, e compile o Rust com `--target aarch64-pc-windows-msvc`.

### Scriptlets do uBlock Origin (opcional)

Sem `scriptlets.json` o Dog funciona, mas os anúncios de vídeo do YouTube voltam. Para gerar:

```bash
git clone --depth 1 --filter=blob:none --sparse https://github.com/gorhill/uBlock.git ublock
git -C ublock sparse-checkout set src/js/resources
mkdir -p build
node tools/build-scriptlets.mjs ublock/src/js/resources/scriptlets.js build/scriptlets.json
```

O `publish` copia `build/scriptlets.json` para perto do executável.

### Instalador (opcional)

```powershell
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=0.1.0 /DArch=x64 "/DSourceDir=..\publish" installer\DogBrowser.iss
```

O instalador sai em `dist\`.

### Opções de linha de comando

| Opção | Para quê |
|---|---|
| `--profile <id>` | Abrir um perfil específico |
| `--screenshots <pasta>` | Tirar capturas de tela de cada tema (usado no CI) |
| `--smoke-test <arquivo>` | Abrir o app, carregar uma página e gravar o resultado (usado no CI) |

## Testes

| Projeto | Cobre |
|---|---|
| `tests/DogBrowser.Core.Tests` | Árvore, roteador, persistência, busca, Markdown, favoritos, sincronização, perfis e .conf, temas, histórico e downloads, atualizações |
| `tests/DogBrowser.Adblock.Tests` | Motor de bloqueio; com `DOG_LISTS_DIR` apontando para as listas reais, mede o tempo por requisição |
| `cargo test` em `native/dogblock` | A DLL em Rust |

## O que o CI faz

O workflow [`build.yml`](../.github/workflows/build.yml) roda em todo PR e em todo push na `main`:

| Job | Onde | Passos |
|---|---|---|
| Core and ad-block tests | Linux | Testes do Rust, scriptlets, listas reais, testes .NET, benchmark do bloqueador no resumo |
| Windows app (x64 e ARM64) | Windows | Testes, publicação, confere a DLL e os scriptlets, teste de fumaça com o app de verdade, instalador, instalação silenciosa e desinstalação, assinatura (só na `main`), capturas de tela |
| GitHub Release | Linux, só na `main` | Cria a tag `v0.1.<n>` com instaladores e zips |

## Como contribuir

1. Abra uma [issue](https://github.com/mtgr18977/DogBrowser/issues) para bug ou ideia, de preferência com o endereço do site e os passos.
2. Faça um fork, crie um branch e mande um pull request para a `main`.
3. O CI precisa passar. Mudanças no Core devem vir com teste.
4. O dono do repositório ([mtgr18977](https://github.com/mtgr18977)) revisa e mescla. Só o que é mesclado na `main` vira release assinado.

Ao contribuir, você concorda que seu código seja distribuído sob a [licença MIT](../LICENSE) do projeto.

### Convenções

- A interface é em **português**; o código e os comentários são em inglês.
- O nome da árvore na interface é **farejada** (plural farejadas); no código, `Trail`/`Trailhead`.
- `TrailStore` é a única fonte de verdade: a interface não muda a árvore por fora dele.
- Atalhos novos entram em `RegisterShortcuts`, em `page-script.js` e na lista `ShortcutList` (tecla `F1`).
