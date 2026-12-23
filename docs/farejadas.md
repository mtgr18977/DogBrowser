# Como funcionam as farejadas

O Dog não tem abas. No lugar delas há uma árvore na barra lateral, igual no Windows, no Mac e no Linux. Os atalhos desta página são do Windows e do Linux; os do Mac estão em [Atalhos](atalhos.md#teclado-no-mac). Cada nó da árvore é de um de três tipos:

| Tipo | O que é | Tem endereço? |
|---|---|---|
| **Farejada** | O começo de um assunto ou projeto, com nome. Guarda páginas. A primeira se chama "Minha farejada". | Não |
| **Pasta** | Agrupa farejadas ou páginas. Os favoritos importados viram pastas. | Não |
| **Página** | Um site aberto. | Sim |

Quando você clica num link, a página nova entra **abaixo** da página onde você clicou. Assim, olhando a árvore, você sabe de onde veio cada página. Não existe um histórico de "voltar" separado da árvore: o caminho é a própria árvore.

## Para onde vai cada link

Quem decide é o roteador de navegação ([`NavigationRouter`](../src/DogBrowser.Core/Navigation/NavigationRouter.cs)). As regras são aplicadas nesta ordem:

| # | Situação | Resultado |
|---|---|---|
| 1 | O site abre uma janela com tamanho definido, ou uma janela em branco que ele mesmo vai controlar (login com Google, pagamento) | **Popup** temporário, fora da árvore |
| 2 | O endereço já está aberto em outra página | O Dog **foca** a página que já existe (com `Alt+clique`, duplica) |
| 3 | Você digitou o endereço (`Ctrl+L`) | Página nova **no fim da farejada atual** |
| 4 | `Shift+clique` num link | Página nova **ao lado** da atual (mesmo nível) |
| 5 | Qualquer outro link ou janela nova | Página nova **abaixo** da atual |

Navegações dentro da própria página (redirecionamentos, envio de formulários, mudanças de rota em sites de uma página só) não passam pelo roteador: a página só acompanha o novo endereço. É isso que mantém logins e web apps funcionando.

## Web apps: links no lugar

Em web apps, abrir cada clique como página nova seria ruim. Por isso alguns sites já vêm com a regra **links no lugar**: cliques comuns ficam na mesma página, como num app, e `Ctrl+clique` ainda cria uma página nova.

Sites que já vêm com essa regra ([`SiteRuleSet`](../src/DogBrowser.Core/Sites/SiteRuleSet.cs)):

| Serviço | Domínio |
|---|---|
| Gmail | mail.google.com |
| Google Agenda | calendar.google.com |
| Google Docs | docs.google.com |
| Google Drive | drive.google.com |
| Login do Google | accounts.google.com |
| YouTube | youtube.com |
| Fastmail | fastmail.com |
| Claude | claude.ai |
| Outlook | outlook.live.com, outlook.office.com |
| WhatsApp Web | web.whatsapp.com |

A regra vale para o domínio e todos os subdomínios. Uma regra mais específica ganha da mais geral (`mail.google.com` ganha de `google.com`).

## Regras por site

Clique direito numa página da árvore mostra as regras do site dela. No Mac, elas ficam no escudo da barra de ferramentas.

| Opção no menu | Efeito |
|---|---|
| Links ficam na mesma página em *site* | Cliques comuns ficam na mesma página |
| Pausar bloqueador em *site* | O bloqueador de anúncios não age neste site |

Há também uma política de popups por site. No Linux ela está no mesmo menu (**Janelas novas em** *site*), e no Mac, no escudo (**Janelas novas**). No Windows, por enquanto, só se muda pelo [arquivo .conf](perfis-e-conf.md):

| No menu | No `.conf` | Efeito |
|---|---|---|
| Automático (padrão) | | Janelas com tamanho e janelas de login viram popup; o resto vira página |
| Sempre como página | `popups_como_pagina` | Toda janela nova entra na árvore |
| Sempre como janela | `popups_sempre` | Toda janela nova abre como popup temporário |

Os popups mantêm a ligação com a página que os abriu (`window.opener`), então logins OAuth (Google, Claude, Fastmail) devolvem o resultado e o popup fecha sozinho.

## Páginas vivas e páginas dormindo

Uma farejada longa pode ter dezenas de páginas, e manter um navegador inteiro vivo para cada uma gastaria muita memória. Então o Dog mantém **no máximo 6 páginas vivas** (12 no Mac), as usadas mais recentemente. As outras guardam endereço, título, ícone e posição da rolagem, e recarregam quando você as abre de novo. No Windows e no Linux, páginas tocando áudio nunca são descartadas.

## Fechar, reabrir e buscar

- **Fechar** uma página fecha também as páginas abaixo dela.
- **Reabrir** (`Ctrl+Shift+T`) traz de volta a última página fechada, com tudo o que estava abaixo dela. Páginas fechadas ficam guardadas por **30 dias**.
- **Buscar nas farejadas** (`Ctrl+Shift+F` ou a lupa) procura em títulos e endereços, ignora acentos e acha também páginas fechadas.
- **Mover**: arraste itens na árvore para reorganizar. Solte no meio de um item para pôr dentro dele, ou na borda para pôr antes ou depois. No Mac, o clique direito também tem **Mover para cima** e **Mover para baixo**.
- **Personalizar**: clique direito para renomear (`F2`), escolher um emoji, copiar ou editar o endereço. No Mac dá para copiar o endereço, mas não editar.

## Copiar e colar como Markdown

Clique direito > **Copiar como Markdown** exporta a página e tudo abaixo dela como uma lista Markdown aninhada, com os links. No caminho contrário, Menu > **Importar farejada (Markdown da área de transferência)** (no Mac, menu **Arquivo**) transforma uma lista Markdown em farejada. Itens com link viram páginas; itens sem link viram pastas. Serve para trazer listas do Notion, Obsidian ou Apple Notas.
