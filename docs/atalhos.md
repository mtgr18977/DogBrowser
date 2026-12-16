# Atalhos de teclado e mouse

`F1` (ou Menu > Atalhos de teclado) mostra esta lista dentro do Dog. A lista no app vem de [`MainWindow.xaml.cs`](../src/DogBrowser.App/MainWindow.xaml.cs) (`ShortcutList`).

## Teclado

| Atalho | O que faz |
|---|---|
| `Ctrl+L` ou `Ctrl+T` | Endereço ou busca |
| `Enter` / `Shift+Enter` (na caixa de endereço) | Abrir como página nova / na página atual |
| `Ctrl+Shift+F` | Buscar nas farejadas |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Próxima / anterior página aberta, na ordem da árvore |
| `Ctrl+PgDn` / `Ctrl+PgUp` | Próxima / anterior página aberta |
| `Alt+←` / `Alt+→` | Voltar / avançar |
| `Alt+↑` | Ir para a página de onde esta veio |
| `F5` ou `Ctrl+R` | Recarregar |
| `Ctrl+W` | Fechar a página (e as de baixo) |
| `Ctrl+Shift+T` | Reabrir a última fechada |
| `Ctrl+Shift+N` | Nova farejada |
| `Ctrl+Shift+B` | Mostrar ou esconder a barra lateral |
| `Delete` / `F2` (na árvore) | Fechar / renomear |
| `Ctrl+H` | Histórico |
| `Ctrl+J` | Downloads |
| `F9` | [Modo de leitura](modo-de-leitura.md) (`Esc` ou `F9` de novo para sair) |
| `Ctrl+F` | Procurar na página |
| `Ctrl++` / `Ctrl+-` / `Ctrl+0` | Zoom |
| `F1` | Lista de atalhos |

Quando a página não tem mais histórico, `Alt+←` vai para a página de onde ela veio, como `Alt+↑`.

## Mouse

| Ação | O que faz |
|---|---|
| Clique num link | Página nova abaixo da atual (ou na mesma página, em sites com links no lugar) |
| `Shift+clique` | Página nova ao lado da atual |
| `Ctrl+clique` ou botão do meio | Página nova em segundo plano |
| `Alt+clique` | Duplica a página mesmo que o endereço já esteja aberto |
| Clique com a rodinha num item da árvore | Fecha a página |
| Botão redondo ao passar o mouse no item | Fecha a página |
| Clique direito num item da árvore | Renomear, emoji, copiar como Markdown, regras do site |
| Arrastar itens da árvore | Reorganiza as farejadas |

Os atalhos funcionam mesmo com o foco dentro da página: o script que o Dog injeta em cada página repassa os atalhos que o site engoliria.
