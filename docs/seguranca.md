# Segurança

O motor das páginas é o do Edge (WebView2) no Windows e o do Safari (WebKit) no Mac, com as proteções deles: isolamento de sites, SmartScreen no Windows, avisos de certificado. Esta página fala do que o próprio Dog acrescenta por cima.

## O que o Dog faz por você

| Proteção | Windows | Mac | Por quê |
|---|:-:|:-:|---|
| Páginas só abrem endereços `http`/`https` pelo Dog | ✓ | ✓ | Um site não consegue fazer o Dog abrir `file://` (no Windows, um `\\servidor\pasta` vaza o hash da sua senha), `javascript:` ou outro esquema |
| Limite de links por página (8 a cada 3 s) | ✓ | ✓ | Um script não consegue encher a árvore de páginas |
| Mensagens só da página principal | ✓ | ✓ | Um anúncio num iframe não fala com o Dog |
| Apps externos (`mailto:`, Zoom, Teams…) pedem confirmação | ✓ (do WebView2) | ✓ | Um site não abre outro app sem você ver |
| Popups de login mostram o site real no título | ✓ | ✓ | A janela não tem barra de endereço; o título começa com 🔒 e o domínio, que a página não controla |
| "Não seguro" em páginas `http` | ✓ | ✓ | Sem HTTPS, o que você digita pode ser lido no caminho (`localhost` não conta) |
| Domínios com letras de outros alfabetos aparecem em punycode | ✓ | — | `аpple.com` com "а" cirílico vira `xn--pple-43d.com`. Acentos do português aparecem normais (`pão.com.br`) |
| Downloads marcados como vindos da internet | ✓ (do WebView2) | ✓ | No Mac o Gatekeeper confere um app ou instalador baixado antes de abrir |
| Atualização confere tamanho e SHA-256 | ✓ | — | O instalador só roda se for exatamente o arquivo publicado no GitHub |
| Sync e importação só aceitam endereços web | ✓ | ✓ | Um arquivo na pasta do Drive ou um Markdown não planta `file://` nem `javascript:` na árvore |
| Modelo de busca precisa ser `http(s)` com `{0}` | ✓ | ✓ | Um modelo inválido vindo do `.conf` ou do sync volta para o DuckDuckGo em vez de travar a caixa de endereço |
| Scriptlets do uBlock Origin de uma versão fixa | ✓ | — | O CI usa uma tag revisada (`UBO_TAG` no workflow), não o que estiver no `main` do projeto |
| Desinstalador só apaga uma pasta chamada "Dog Browser" | ✓ | — | Se alguém instalou numa pasta própria, ela não é apagada inteira |

## O que ainda depende de você

| Ponto | O que fazer |
|---|---|
| A pasta de sync tem a sua árvore inteira (endereços e títulos) em texto | Não compartilhe a pasta `DogBrowser` do Drive com ninguém. Quem pode escrever nela pode mudar a sua árvore e as suas configurações sincronizadas |
| O arquivo `.conf` ligado a um perfil é lido a cada início | Guarde-o numa pasta só sua |
| Instaladores ainda sem assinatura de código | Até a SignPath aprovar o projeto, o Windows mostra o aviso do SmartScreen na primeira instalação. Baixe só da [página de releases](https://github.com/mtgr18977/DogBrowser/releases) |
| As listas e os recursos do bloqueador são baixados pelo app | Vêm direto de quem as publica (EasyList, uBlock Origin, Brave), por HTTPS. É o mesmo modelo do uBlock Origin |

## Encontrou um problema de segurança?

Abra uma [issue](https://github.com/mtgr18977/DogBrowser/issues) sem detalhes de como explorar e peça um contato privado, ou use **Security › Report a vulnerability** no repositório.
