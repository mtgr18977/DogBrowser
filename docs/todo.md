# TODO: o que falta fazer

Esta é a lista do que vem a seguir no Dog Browser. O que já funciona em cada sistema está em [O que funciona em cada sistema](recursos.md).

Atualizada em 23/12/2026, na versão v0.1.71.

| Parte | Itens |
|---|:-:|
| [Assinatura](#assinatura) | 3 |
| [Testar em máquinas reais](#testar-em-máquinas-reais) | 9 |
| [Windows](#windows) | 2 |
| [Mac](#mac) | 11 |
| [Linux](#linux) | 8 |
| [Segurança](#segurança) | 2 |

**Esforço** é uma estimativa: *pequeno* cabe em um PR com outros itens, *médio* pede um PR só dele, *grande* pede mais de um PR ou um estudo antes.

## Assinatura

Sem assinatura, o Windows e o macOS mostram um aviso na instalação. O CI já está pronto para assinar no Windows e no Mac: faltam as contas, que só o dono do repositório pode criar.

| # | Tarefa | Depende de |
|---|---|---|
| A1 | Windows: pedir a assinatura gratuita na [SignPath Foundation](https://signpath.org) e, com a aprovação, criar a variável `SIGNPATH_ORGANIZATION_ID` e o segredo `SIGNPATH_API_TOKEN` no repositório | Aprovação da SignPath |
| A2 | Mac: criar a conta Apple Developer (US$ 99 por ano) e os [segredos de assinatura](macos.md#assinatura) | Decidir se vale o custo |
| A3 | Linux: assinar o pacote, para o `pacman -U https://…` funcionar direto | Criar uma chave GPG do projeto |

## Testar em máquinas reais

O CI compila, instala e abre os três apps, mas não tem conta do Google, placa de vídeo nem serviços pagos. Se algo falhar, [abra uma issue](https://github.com/mtgr18977/DogBrowser/issues) com o número do teste.

| # | Sistema | O que testar | Deu certo se |
|---|---|---|---|
| T1 | Linux | Abrir no Hyprland, com a placa de vídeo do computador | A janela não pisca nem fica preta |
| T2 | Linux | Entrar na conta do Google | O login termina e o Gmail abre |
| T3 | Linux | Usar YouTube, Gmail, Fastmail e Claude | Funcionam, e os vídeos do YouTube não têm anúncio |
| T4 | Linux | Tornar o Dog o navegador padrão e usar o atalho de navegador do Omarchy | O atalho abre o Dog |
| T5 | Windows | Menu > **Tornar o Dog o navegador padrão** | Um link de outro app abre no Dog |
| T6 | Windows | Tocar algo na Netflix e no Spotify (DRM) | O vídeo e a música tocam |
| T7 | Mac | Arrastar a barra de um vídeo longo no YouTube | A imagem acompanha o som |
| T8 | Windows, Mac | Entrar num site que abre janela de login (Google ou Claude) | A janela abre com o clique e o login termina |
| T9 | Todos | Seguir o guia de [instalação](instalacao-e-atualizacoes.md) do começo ao fim | Os passos batem com o que aparece na tela |

## Windows

| # | Tarefa | Hoje | Esforço |
|---|---|---|---|
| W1 | Escolher o buscador pelo menu | Só pelo arquivo `.conf` | Pequeno |
| W2 | Escolher, por site, o que fazer com janelas novas | Só pelo arquivo `.conf` | Pequeno |

## Mac

O app do Mac é o que está mais longe do Windows.

| # | Tarefa | Hoje | Esforço |
|---|---|---|---|
| M1 | Procurar na página | Não existe | Pequeno |
| M2 | [Modo de leitura](modo-de-leitura.md) | Não existe | Médio |
| M3 | Aviso de versão nova e atualização pelo app | Baixar o `.dmg` à mão | Médio |
| M4 | Painel de downloads | Os arquivos vão para a pasta Downloads | Médio |
| M5 | Arrastar itens na árvore | Mover para cima e para baixo, pelo menu | Médio |
| M6 | [Perfis](perfis-e-conf.md) | Não existem | Grande |
| M7 | Manter o app ligado a um `.conf` | Exportar e importar | Pequeno |
| M8 | Importar favoritos | Chegam pela sincronização | Médio |
| M9 | Emoji nos itens, copiar e importar farejada em Markdown | Não existe | Pequeno |
| M10 | Contador de itens bloqueados | Não existe. O WebKit não avisa o app do que bloqueou, então é preciso estudar | Grande |
| M11 | Bloquear anúncios dentro dos vídeos do YouTube | Ainda passam. O WebKit não roda os scriptlets das listas, então é preciso estudar | Grande |

## Linux

| # | Tarefa | Hoje | Esforço |
|---|---|---|---|
| L1 | Compartilhar a tela em chamadas | Não funciona | Médio |
| L2 | Importar favoritos | Chegam pela sincronização | Médio |
| L3 | [Perfis](perfis-e-conf.md) | Não existem | Grande |
| L4 | Manter o app ligado a um `.conf` | Exportar e importar | Pequeno |
| L5 | Importar farejada de Markdown | Só copiar | Pequeno |
| L6 | Netflix, Spotify e outros com DRM | Não tocam. O Qt WebEngine não traz o Widevine, então é preciso estudar | Grande |
| L7 | Guardar senhas | O Qt WebEngine não guarda. É preciso escolher como | Grande |
| L8 | Escolher, por site, o que fazer com janelas novas | Só pelo arquivo `.conf` | Pequeno |

## Segurança

| # | Tarefa | Depende de |
|---|---|---|
| S1 | Windows: conferir a assinatura do instalador antes de atualizar, além do SHA-256 | A1 |
| S2 | Windows e Linux: fixar a versão dos recursos do bloqueador que vêm da Brave, como já é feito com os scriptlets do uBlock Origin | Nada |

## Como usar esta página

- Quando um item ficar pronto, o mesmo PR tira a linha daqui, corrige a contagem do começo e atualiza [O que funciona em cada sistema](recursos.md).
- Os números não são reaproveitados, então "M2" é sempre o mesmo item.
- Uma feature nova só entra aqui depois de aprovada pelo dono do projeto. Para sugerir uma, [abra uma issue](https://github.com/mtgr18977/DogBrowser/issues).
