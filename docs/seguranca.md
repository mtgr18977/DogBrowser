# Segurança

O motor das páginas é o do Edge (WebView2) no Windows, o do Safari (WebKit) no Mac e o Chromium do Qt WebEngine no Linux, com as proteções deles: isolamento de sites, SmartScreen no Windows, avisos de certificado. Esta página fala do que o próprio Dog acrescenta por cima.

## O que o Dog faz por você

| Proteção | Windows | Mac | Linux | Por quê |
|---|:-:|:-:|:-:|---|
| Páginas só abrem endereços `http`/`https` pelo Dog | ✓ | ✓ | ✓ | Um site não consegue fazer o Dog abrir `file://` (no Windows, um `\\servidor\pasta` vaza o hash da sua senha), `javascript:` ou outro esquema |
| Compartilhar a tela pede a sua escolha a cada vez | ✓ (do WebView2) | — | ✓ | Uma página não vê a tela sozinha, nem em segundo plano |
| Limite de links por página (8 a cada 3 s) | ✓ | ✓ | ✓ | Um script não consegue encher a árvore de páginas |
| Mensagens só da página principal | ✓ | ✓ | ✓ | Um anúncio num iframe não fala com o Dog |
| Apps externos (`mailto:`, Zoom, Teams…) pedem confirmação | ✓ (do WebView2) | ✓ | ✓ | Um site não abre outro app sem você ver |
| Popups de login mostram o site real no título | ✓ | ✓ | ✓ | A janela não tem barra de endereço; o título começa com 🔒 e o domínio, que a página não controla |
| "Não seguro" em páginas `http` | ✓ | ✓ | ✓ | Sem HTTPS, o que você digita pode ser lido no caminho (no Windows e no Mac, `localhost` não conta) |
| Domínios com letras de outros alfabetos aparecem em punycode | ✓ | — | ✓ | `аpple.com` com "а" cirílico vira `xn--pple-43d.com`. No Windows, acentos do português aparecem normais (`pão.com.br`); no Linux, todo domínio com acento aparece em punycode |
| Downloads marcados como vindos da internet | ✓ (do WebView2) | ✓ | — | No Mac o Gatekeeper confere um app ou instalador baixado antes de abrir |
| Atualização confere tamanho e SHA-256 | ✓ | — | ✓ | O instalador só roda se for exatamente o arquivo publicado no GitHub. Sem o SHA-256 do GitHub, não atualiza |
| Sync e importação só aceitam endereços web | ✓ | ✓ | ✓ | Um arquivo na pasta do Drive ou um Markdown não planta `file://` nem `javascript:` na árvore |
| Modelo de busca precisa ser `http(s)` com `{0}` | ✓ | ✓ | ✓ | Um modelo inválido vindo do `.conf` ou do sync volta para o DuckDuckGo em vez de travar a caixa de endereço |
| Scriptlets do uBlock Origin e recursos da Brave de uma versão fixa | ✓ | — | ✓ | O CI usa versões fixas (`UBO_TAG` e `BRAVE_RESOURCES_COMMIT` no workflow), não o que estiver no `main` dos projetos, e o app não baixa outras |
| Desinstalador só apaga uma pasta chamada "Dog Browser" | ✓ | — | — | Se alguém instalou numa pasta própria, ela não é apagada inteira |
| Só a página na tela usa atalhos e `window.close()` | ✓ | — | ✓ (uma página só fecha a si mesma) | Uma página em segundo plano não fecha nem troca a página que você está lendo |
| Avisos (`alert`, `confirm`, `prompt`) só da página na tela, com opção de silenciar | — (do WebView2) | ✓ | ✓ | Uma página em loop de `alert()` não trava o navegador |
| Favicons só de endereços web | ✓ | ✓ | ✓ | Um arquivo de sync não faz o Dog ler arquivos locais nem de rede |
| Arquivos de sync acima de 64 MB são ignorados | ✓ | ✓ | ✓ | Um arquivo gigante na pasta não estoura a memória a cada início |
| Ações do CI de terceiros fixadas por commit; certificado da Apple só na `main` | ✓ | ✓ | ✓ | Uma ação alterada ou um PR não chegam aos segredos de assinatura |
| Janelas só abrem a partir de um clique ou tecla | ✓ | ✓ | ✓ | Uma página não abre janelas sozinha nem em loop. Logins e pagamentos abrem o popup de um clique, então continuam funcionando |
| Um erro no bloqueador nativo não derruba o navegador | ✓ | — | ✓ | A ponte em Rust pega qualquer pânico do motor antes de ele chegar ao app, e a requisição segue liberada |
| Cada release traz `SHA256SUMS.txt` | ✓ | ✓ | ✓ | Dá para conferir o arquivo baixado com `Get-FileHash` (Windows), `shasum -a 256` (Mac) ou `sha256sum` (Linux). Veja [como](instalacao-e-atualizacoes.md#conferir-o-arquivo-baixado) |

## O que ainda depende de você

| Ponto | O que fazer |
|---|---|
| A pasta de sync tem a sua árvore inteira (endereços e títulos) em texto | Não compartilhe a pasta `DogBrowser` do Drive com ninguém. Quem pode escrever nela pode mudar a sua árvore e as suas configurações sincronizadas |
| O arquivo `.conf` ligado a um perfil é lido a cada início | Guarde-o numa pasta só sua |
| Pacotes ainda sem assinatura de código | O Windows e o macOS mostram um aviso na primeira vez, e o pacote do Linux não é assinado. Baixe só da [página de releases](https://github.com/mtgr18977/DogBrowser/releases) |
| As listas do bloqueador são baixadas pelo app | Vêm direto de quem as publica (EasyList, uBlock Origin), por HTTPS. É o mesmo modelo do uBlock Origin |

## Encontrou um problema de segurança?

Abra uma [issue](https://github.com/mtgr18977/DogBrowser/issues) sem detalhes de como explorar e peça um contato privado, ou use **Security › Report a vulnerability** no repositório.
