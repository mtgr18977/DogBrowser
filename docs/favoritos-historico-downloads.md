# Favoritos, histórico e downloads

## Importar favoritos

Menu > **Importar favoritos do Chrome, Edge…** (no Linux e no Mac, **Importar favoritos…**; no Mac, no menu **Arquivo**) encontra sozinho os perfis destes navegadores no seu usuário:

| Navegador | Windows (dentro de `%LOCALAPPDATA%`) | Mac (dentro de `~/Library/Application Support`) | Linux (dentro de `~/.config`) |
|---|---|---|---|
| Chromium | não procura | `Chromium` | `chromium` |
| Google Chrome | `Google\Chrome\User Data` | `Google/Chrome` | `google-chrome` |
| Microsoft Edge | `Microsoft\Edge\User Data` | `Microsoft Edge` | `microsoft-edge` |
| Brave | `BraveSoftware\Brave-Browser\User Data` | `BraveSoftware/Brave-Browser` | `BraveSoftware/Brave-Browser` |
| Vivaldi | `Vivaldi\User Data` | `Vivaldi` | `vivaldi` |
| Arc | não procura | `Arc/User Data` | não existe |

Para Firefox, Safari ou qualquer outro, use **Escolher arquivo…** com o HTML de "Exportar favoritos" que todo navegador gera.

Os favoritos entram numa farejada nova: pastas viram pastas e links viram páginas. Nada é aberto até você clicar. O código está em [`BookmarkImport.cs`](../src/DogBrowser.Core/Import/BookmarkImport.cs) (Windows), em [`BookmarkImport.swift`](../mac/Sources/DogCore/BookmarkImport.swift) (Mac) e em [`bookmarks.py`](../linux/dogbrowser/core/bookmarks.py) (Linux).

## Importar e exportar Markdown

| Ação | Onde |
|---|---|
| Exportar uma página e tudo abaixo dela | Clique direito > Copiar como Markdown |
| Importar uma lista | Copie a lista e use Menu > Importar farejada (Markdown da área de transferência). No Mac, no menu Arquivo |

Itens com link viram páginas; itens sem link viram pastas.

## Histórico

`Ctrl+H` ou o relógio no rodapé. No Mac, `⌘Y`.

- Agrupado por dia (hoje, ontem, datas anteriores).
- Busca sem acentos.
- No Windows e no Linux, clique direito num item para apagar. O botão de limpar oferece **a última hora**, **hoje** ou **tudo**.
- No Mac, só há **Limpar tudo**.
- Guardado por **90 dias** e **só neste computador**: o histórico não vai na sincronização.

O histórico é diferente das farejadas: as farejadas mostram o que está aberto (e o que foi fechado há menos de 30 dias); o histórico registra o que foi visitado.

## Downloads

No Windows e no Linux, `Ctrl+J` ou a seta no rodapé. O painel abre sozinho quando um download começa.

Nele você acompanha o progresso, pausa, continua ou cancela, abre o arquivo e mostra a pasta onde ele está.

Nos três sistemas, os arquivos vão para a pasta **Downloads**. O Mac ainda não tem o painel. A lista de downloads fica no `dog.db`, só neste computador.
