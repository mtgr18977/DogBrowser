# Dog Browser no Mac 🍎

O Dog Browser para Mac é um app nativo, escrito em Swift com SwiftUI, que usa o WebKit, o mesmo motor do Safari. Não usa Electron nem traz um Chromium embutido, então o app é pequeno e gasta pouca bateria. O código fica em [`mac/`](../mac).

![Dog Browser no Mac, tema claro](imagens/mac-claro.png)

## Instalar

1. Baixe o `DogBrowser-…-macOS.dmg` do [último release](https://github.com/mtgr18977/DogBrowser/releases/latest).
2. Abra o `.dmg` e arraste o Dog Browser para a pasta Aplicativos.
3. Na primeira vez, se o macOS disser que não pode verificar o app, abra **Ajustes do Sistema > Privacidade e Segurança**, role até o fim e clique em **Abrir Mesmo Assim**. As atualizações feitas pelo próprio Dog não pedem isso de novo.

O passo 3 existe porque o app ainda não tem assinatura de uma conta Apple Developer (US$ 99 por ano). Quando houver uma, o CI passa a assinar e notarizar sozinho, e o aviso some (veja [Assinatura](#assinatura)).

Requisitos: macOS 13 Ventura ou mais novo, Apple silicon ou Intel (o app é universal).

## O que é igual ao Windows

| | Windows | Mac |
|---|---|---|
| Farejadas | árvore na barra lateral | a mesma árvore, as mesmas regras de onde cada link vai |
| Banco local | `dog.db` (SQLite, schema 3) | o mesmo schema |
| Sincronização | pasta `DogBrowser` no Google Drive | a mesma pasta e os mesmos arquivos `dog-<computador>.json` |
| Arquivo `.conf` | português, uma linha por opção | o mesmo arquivo, nos dois sentidos |
| Temas | sistema, claro, escuro, 6 cores | os mesmos |
| Regras por site | links no lugar, bloqueador pausado, popups | as mesmas |

Um mesmo perfil pode ser usado nos dois sistemas: ligue a sincronização no Windows e no Mac apontando para a mesma pasta do Google Drive. No Mac, o botão "Usar o Google Drive" em Ajustes > Sincronização encontra a pasta sozinho em `~/Library/CloudStorage/GoogleDrive-…/Meu Drive`.

## O que muda no Mac

| Assunto | Windows | Mac |
|---|---|---|
| Motor | WebView2 (Chromium) | WebKit (Safari) |
| Bloqueador | adblock-rust, com scriptlets do uBlock Origin | regras de content blocker do WebKit, geradas do EasyList e do EasyPrivacy |
| Anúncios dentro dos vídeos do YouTube | bloqueados (scriptlets) | bloqueados (os mesmos scriptlets, só no YouTube) |
| Contador de itens bloqueados | no rodapé | no escudo da barra de ferramentas |
| Fundo translúcido | Mica | a barra lateral do macOS, sempre translúcida |
| Perfis | sim | sim, com o macOS 14 Sonoma ou mais novo |
| Painel de downloads | `Ctrl+J` | `⌥⌘L`, como no Safari |
| Modo de leitura | `F9` | `⇧⌘R`, como no Safari |
| Dados | `%LOCALAPPDATA%\DogBrowser` | `~/Library/Application Support/DogBrowser` |

## Perfis

O menu **Perfil** abre, cria, renomeia e apaga [perfis](perfis-e-conf.md#perfis). Cada um roda num processo próprio, então o Dock mostra um ícone do Dog para cada perfil aberto. O nome do perfil aparece no alto da barra lateral.

Se só um perfil que não é o padrão estiver aberto, clicar no Dog em Aplicativos traz a janela dele. Para abrir o padrão, use o menu **Perfil**.

## Atalhos

Os atalhos do Mac estão em [Atalhos de teclado e mouse](atalhos.md#teclado-no-mac). Eles também aparecem ao lado de cada item na barra de menus.

## Vídeos do YouTube em H.264

Em **Ajustes › Navegação › Vídeos** fica a opção **Vídeos do YouTube em H.264**, ligada por padrão. Com ela, o Dog Browser diz ao YouTube que o Mac não toca VP9 nem AV1, e o YouTube manda o vídeo em H.264, que todo Mac decodifica no hardware.

| | H.264 (padrão) | VP9 / AV1 |
|---|---|---|
| Arrastar a barra do vídeo | imagem e som juntos | a imagem pode ficar parada no ponto antigo enquanto o som avança |
| Qualidade máxima | 1080p | até 4K/8K |
| Bateria | menor consumo | maior em Macs sem decodificação no hardware |

Desligue a opção se quiser 4K. A mudança vale ao recarregar a página do YouTube (o Dog Browser recarrega sozinho se ela estiver na tela). Só afeta youtube.com e youtube-nocookie.com, inclusive vídeos do YouTube embutidos em outros sites. O Windows não precisa disso.

## Como o bloqueador funciona no Mac

O WebKit não deixa o app olhar cada requisição, como o WebView2 deixa no Windows. Em vez disso, ele aceita uma lista de regras em JSON, compila uma vez e bloqueia sozinho, sem custo por página. O Dog baixa o EasyList e o EasyPrivacy, converte as regras que o WebKit entende (bloqueio de endereços, exceções `@@`, ocultar elementos com `##`) e deixa de fora as que ele não sabe fazer (expressões regulares, `$redirect`, `$csp`, scriptlets). O CI compila as listas reais no WebKit a cada build, porque uma única regra recusada derrubaria a lista inteira.

O número ao lado do escudo, na barra de ferramentas, diz quantos itens foram bloqueados na página. O WebKit só avisa disso por uma função interna, a mesma que o Safari usa. Se a Apple a tirar um dia, o número some e o bloqueio continua.

### Anúncios nos vídeos do YouTube

O YouTube manda os anúncios junto com os dados do vídeo, então não há um endereço para bloquear. O que os tira são os scriptlets do uBlock Origin, que limpam esses dados antes de o player ler. Para isso o app traz o adblock-rust, o motor do Windows e do Linux. Uma vez por dia ele lê as listas do uBlock Origin e separa os scripts de cada endereço do YouTube. Os scripts rodam só ali, inclusive em vídeos do YouTube dentro de outros sites.

Quando o YouTube muda, os anúncios podem voltar até o uBlock Origin se ajustar. Para pausar, use o escudo com o YouTube aberto e recarregue.

O EasyList e o EasyPrivacy são atualizados a cada 4 dias. Dá para atualizar na hora em Ajustes > Navegação, e pausar por site no escudo da barra de ferramentas.

## Assinatura

Sem conta Apple Developer, o CI assina o app "ad hoc": o app roda, mas o Gatekeeper pede a liberação do passo 3. Para assinar e notarizar, crie estes secrets no repositório:

| Secret | O que é |
|---|---|
| `MACOS_CERTIFICATE_P12` | o certificado "Developer ID Application" exportado em .p12, em base64 |
| `MACOS_CERTIFICATE_PASSWORD` | a senha do .p12 |
| `MACOS_SIGN_IDENTITY` | o nome do certificado, por exemplo `Developer ID Application: Nome (TEAMID)` |
| `APPLE_ID` | o e-mail da conta Apple Developer |
| `APPLE_TEAM_ID` | o Team ID da conta |
| `APPLE_APP_PASSWORD` | uma senha de app criada em account.apple.com |

Com eles, o CI assina com hardened runtime, envia o `.dmg` para notarização e grampeia o resultado.

## Compilar

Pré-requisito: Xcode 16 ou mais novo (ou só as Command Line Tools com Swift 6).

```bash
cd mac
swift test                         # testes do núcleo
swift run DogBrowser               # roda direto, sem empacotar
scripts/build-app.sh 0.1.0         # "dist/Dog Browser.app", universal
scripts/make-dmg.sh 0.1.0          # dist/DogBrowser-0.1.0-macOS.dmg
```

Para o app sair com os scripts do YouTube, rode antes `scripts/build-dogblock.sh` (precisa do Rust) e gere o `build/scriptlets.json` como em [Compilar e contribuir](compilar-e-contribuir.md#scriptlets-e-recursos-do-bloqueador-opcional). Sem isso, o app funciona, mas os anúncios dos vídeos voltam.

O projeto é um pacote Swift com três alvos: `DogCore` (árvore, SQLite, sync, `.conf`, regras de site, conversão do bloqueador, tudo testado), `DogBrowser` (o app SwiftUI) e `DogCoreTests`.
