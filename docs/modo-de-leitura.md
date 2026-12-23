# Modo de leitura

O modo de leitura mostra só o texto de um artigo, sem menus, anúncios, barras laterais nem pop-ups, numa coluna confortável de ler. Funciona no Windows, no Mac e no Linux.

![Modo de leitura no Linux, tema escuro](imagens/linux-leitura.png)

## Como usar

| Para | Faça |
|---|---|
| Abrir | Botão de livro ao lado do ↻ ou `F9` (no Mac, `⇧⌘R`) |
| Sair | `Esc`, o mesmo atalho de novo, o botão × no canto ou "Ver a página original" no fim do texto |
| Mudar a aparência | Botão **Aa** no canto: tema, fonte, tamanho e largura da coluna |

O botão de livro fica apagado quando a página não parece um artigo (uma busca, um web app, a página inicial de um site). Mesmo assim dá para tentar: se não houver texto para ler, o Dog avisa com uma mensagem rápida e a página fica como está.

## Opções

| Opção | Valores | Padrão |
|---|---|---|
| Tema | Automático (segue o claro/escuro do Dog), Claro, Sépia, Escuro | Automático |
| Fonte | Serifa (Sitka, Cambria, Georgia) ou Sem serifa (Segoe UI) | Serifa |
| Tamanho do texto | De 14 a 32 pixels | 20 |
| Largura da coluna | Estreita (cerca de 56 caracteres), Média (68), Larga (84) | Média |

As escolhas valem para todas as páginas, ficam salvas, vão junto na [sincronização](sincronizacao.md) e no [arquivo .conf](perfis-e-conf.md) (seção `[leitura]`). Os links usam a sua cor de destaque, ajustada para ter contraste em cada tema.

No topo aparecem o site e o tempo de leitura (230 palavras por minuto), e uma linha fina na cor de destaque mostra quanto do texto você já leu.

## O que acontece com a página

- A leitura aparece **por cima** da própria página. A página continua no mesmo lugar da farejada, com a mesma rolagem, e sair é instantâneo.
- Links do texto abrem como sempre: um clique cria uma página nova abaixo desta na farejada, `Ctrl+clique` abre em segundo plano. Links para uma parte do próprio texto rolam dentro da leitura.
- Ao navegar para outra página, o modo de leitura fecha.
- Nada sai do computador: o texto é extraído pela página que já está aberta.

## Como funciona

1. Quando a página termina de carregar, o Dog roda a checagem rápida do Readability (`isProbablyReaderable`) para decidir se o botão fica aceso.
2. Ao pedir a leitura, o Dog injeta o [Readability.js](https://github.com/mozilla/readability) da Mozilla (o mesmo do modo de leitura do Firefox) e o `reader.js` do Dog. O Readability analisa **uma cópia** do documento, então o site original não é alterado.
3. O artigo é mostrado num shadow DOM, com folha de estilo construída e sem montar HTML a partir de texto. Por isso funciona também em sites com CSP rígida ou Trusted Types (Google, GitHub e outros).
4. Os scripts só entram na página quando você pede, nunca em toda página. No Mac e no Linux, eles rodam num mundo isolado: a página não os vê nem fala no lugar deles.

| Arquivo | Papel |
|---|---|
| [`Browser/Reader/Readability.js`](../src/DogBrowser.App/Browser/Reader/Readability.js) | Readability 0.6.0 (Apache-2.0), com três mudanças marcadas "Dog Browser" para Trusted Types |
| [`Browser/Reader/reader.js`](../src/DogBrowser.App/Browser/Reader/reader.js) | A tela de leitura, o painel Aa e o Esc |
| [`Browser/ReaderScript.cs`](../src/DogBrowser.App/Browser/ReaderScript.cs) | Monta o script com as cores e as preferências |
| [`ReaderScript.swift`](../mac/Sources/DogBrowser/ReaderScript.swift) e [`ReaderSettings.swift`](../mac/Sources/DogCore/ReaderSettings.swift) | O mesmo no Mac, com os mesmos arquivos `.js` |
| [`Reader/ReaderSettings.cs`](../src/DogBrowser.Core/Reader/ReaderSettings.cs) | Preferências `reader.*` e as paletas, com testes de contraste |
