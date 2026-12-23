# Janela anônima

Uma janela que esquece tudo ao fechar. Funciona no Windows, no Mac e no Linux.

| Para abrir | Como |
|---|---|
| Pelo teclado | `Ctrl+Shift+P`. No Mac, `⇧⌘P` |
| Pelo menu | Menu > **Nova janela anônima**. No Mac, Arquivo > **Nova janela anônima** |
| Pelo lançador de apps, no Linux | Ação **Nova janela anônima** do Dog |
| Pelo terminal | `dogbrowser --incognito` no Linux, `DogBrowser.exe --incognito` no Windows, com ou sem um endereço |
| No Omarchy | O atalho de navegador anônimo, com o Dog como navegador padrão |

A janela mostra que é anônima: na barra lateral no Linux e no Mac, e na barra de título no Windows.

## O que fica e o que some

| O quê | Ao fechar a janela |
|---|---|
| Farejadas, histórico e lista de downloads | Somem |
| Cookies, logins, cache e dados dos sites | Somem |
| Mudanças de tema, busca ou regras de site feitas nela | Somem |
| Arquivos baixados | Ficam na pasta Downloads |

Enquanto a janela está aberta, esses dados ficam só na memória: o Dog não os grava no disco.

## Como ela funciona

- Cada janela anônima começa do zero. Um login feito em uma não vale na outra, nem na janela normal.
- Ela começa com o tema, a busca, o bloqueador e as regras de site do perfil de onde foi aberta.
- No Windows e no Mac, a árvore não mostra os ícones dos sites, porque eles passam por um cache em disco.
- No Mac, tema e bloqueador se mudam nos Ajustes da janela normal.
- No Linux, ela pode preencher as [senhas](linux.md#senhas) guardadas no perfil, se você deixar, mas não guarda nenhuma.
- Ela não sincroniza, não usa o `.conf` e não procura atualizações.
- O bloqueador usa as mesmas listas da janela normal e pode atualizá-las.

## O que ela não esconde

Os sites, a rede que você usa e o seu provedor de internet ainda podem ver o que você acessa. A janela anônima não troca o seu endereço IP.
