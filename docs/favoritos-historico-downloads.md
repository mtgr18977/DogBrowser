# Favoritos, histórico e downloads

## Importar favoritos

Menu > **Importar favoritos do Chrome, Edge…** encontra sozinho os perfis destes navegadores no seu usuário do Windows:

| Navegador | Pasta lida (dentro de `%LOCALAPPDATA%`) |
|---|---|
| Google Chrome | `Google\Chrome\User Data` |
| Microsoft Edge | `Microsoft\Edge\User Data` |
| Brave | `BraveSoftware\Brave-Browser\User Data` |
| Vivaldi | `Vivaldi\User Data` |

Para Firefox, Safari ou qualquer outro, use **Escolher arquivo…** com o HTML de "Exportar favoritos" que todo navegador gera.

Os favoritos entram numa farejada nova: pastas viram pastas e links viram páginas. Nada é aberto até você clicar. O código está em [`BookmarkImport.cs`](../src/DogBrowser.Core/Import/BookmarkImport.cs).

## Importar e exportar Markdown

| Ação | Onde |
|---|---|
| Exportar uma página e tudo abaixo dela | Clique direito > Copiar como Markdown |
| Importar uma lista | Copie a lista e use Menu > Importar farejada (Markdown da área de transferência) |

Itens com link viram páginas; itens sem link viram pastas.

## Histórico

`Ctrl+H` ou o relógio no rodapé.

- Agrupado por dia (hoje, ontem, datas anteriores).
- Busca sem acentos.
- Clique direito num item para apagar.
- A lixeira limpa **a última hora**, **hoje** ou **tudo**.
- Guardado por **90 dias** e **só neste computador**: o histórico não vai na sincronização.

O histórico é diferente das farejadas: as farejadas mostram o que está aberto (e o que foi fechado há menos de 30 dias); o histórico registra o que foi visitado.

## Downloads

`Ctrl+J` ou a seta no rodapé. O painel abre sozinho quando um download começa (no lugar do balão do Edge).

| Você pode | |
|---|---|
| Ver o progresso | Barra e tamanho |
| Pausar e continuar | |
| Cancelar | |
| Abrir o arquivo | |
| Mostrar na pasta | |

Os arquivos vão para a pasta **Downloads** do Windows. A lista de downloads fica no `dog.db` de cada perfil.
