# Privacidade

O Dog Browser **não tem telemetria** e não envia dados a nenhum servidor do projeto. Não existe servidor do projeto.

## Com quem o Dog se conecta

| Destino | Quando | O que vai | Como desligar |
|---|---|---|---|
| Os sites que você abre | Quando você abre | O que qualquer navegador manda | — |
| easylist.to, ublockorigin.github.io, raw.githubusercontent.com | Uma vez por dia (no Mac, o EasyList e o EasyPrivacy a cada 4 dias) | Um pedido simples para baixar as listas de bloqueio | Desligar o bloqueador |
| api.github.com e github.com | Uma vez por dia | Um pedido simples pelo último release, sem identificador | Menu > Procurar atualizações ao abrir (no Mac, em Ajustes > Navegação) |

Como em qualquer site, o servidor vê o seu endereço IP. Nenhum id seu, do computador ou do perfil vai junto.

## Sincronização

Desligada até você ligar. Ligada, ela só grava arquivos numa pasta do seu computador que você escolhe. Quem leva esses arquivos para a nuvem é o seu app de nuvem (Google Drive, OneDrive, Dropbox), sob a conta e as regras dele. Veja [Sincronização](sincronizacao.md).

## Dados locais

Farejadas, histórico, lista de downloads, configurações e cookies dos sites ficam só no seu computador, nas pastas listadas em [Onde ficam os dados](instalacao-e-atualizacoes.md#onde-ficam-os-dados). O histórico fica 90 dias e as páginas fechadas, 30 dias. Desinstalar não apaga esses dados.

No Linux, as [senhas](linux.md#senhas) que você mandar guardar ficam no chaveiro do sistema, também só neste computador.

Para navegar sem guardar nada disso, use uma [janela anônima](janela-anonima.md).

O texto que o instalador do Windows mostra está em [`installer/privacidade.txt`](../installer/privacidade.txt).
