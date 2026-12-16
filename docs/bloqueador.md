# Bloqueador de anúncios

O Dog bloqueia anúncios e rastreadores sem extensão. O motor é o [adblock-rust](https://github.com/brave/adblock-rust), o mesmo do navegador Brave, compilado numa DLL própria (`dogblock.dll`, em [`native/dogblock`](../native/dogblock)).

## Como funciona

1. **Cada requisição** da página (imagens, scripts, frames, vídeos…) passa pelo motor antes de sair. A resposta é uma de três: deixar passar, bloquear (resposta vazia) ou redirecionar para um recurso neutro. Com as listas reais, cada consulta leva cerca de **3 µs**.
2. **Filtros cosméticos** escondem os espaços onde os anúncios estariam. O CSS entra por uma folha de estilo construída pelo script da página, que a política de segurança (CSP) dos sites não bloqueia.
3. **Scriptlets** são pequenos scripts que rodam dentro da página para neutralizar anúncios que não dá para bloquear pela rede. São eles que tiram os **anúncios de vídeo do YouTube**.

O contador no rodapé mostra quantas requisições foram bloqueadas na página atual.

## Listas usadas

| Lista | Para quê | Licença |
|---|---|---|
| [EasyList](https://easylist.to) | Anúncios | GPLv3 ou CC BY-SA 3.0 |
| [EasyPrivacy](https://easylist.to) | Rastreadores | GPLv3 ou CC BY-SA 3.0 |
| [uBlock filters](https://github.com/uBlockOrigin/uAssets) | Regras do uBlock Origin, incluindo YouTube | GPLv3 |
| [uBlock filters – Quick fixes](https://github.com/uBlockOrigin/uAssets) | Correções rápidas do uBlock Origin | GPLv3 |
| [Brave adblock resources](https://github.com/brave/adblock-resources) | Corpos de redirecionamentos | MPL-2.0 / GPLv3 |
| Scriptlets do uBlock Origin | Scripts que rodam na página | GPLv3 |

As listas do uBlock Origin são marcadas como **confiáveis**: só elas podem usar os scriptlets que exigem confiança. As listas são definidas em [`FilterLists.cs`](../src/DogBrowser.Adblock/FilterLists.cs).

## Atualização das listas

- As listas são **baixadas pelo app**, não vêm embutidas no código.
- O Dog baixa as listas **uma vez por dia**, do site de quem as publica. Se o site falhar, usa uma cópia no GitHub; se tudo falhar, continua com a versão guardada.
- O motor compilado fica em cache no disco, então abrir o Dog não recompila nada. A versão nova é compilada em segundo plano e trocada sem pausa.
- Menu > **Atualizar listas de bloqueio** força o download na hora.
- Com o bloqueador **desligado**, nada é baixado.

## Scriptlets no build

Os scriptlets vêm do código do uBlock Origin. No CI, o script [`tools/build-scriptlets.mjs`](../tools/build-scriptlets.mjs) os converte para o formato do adblock-rust e gera `scriptlets.json`, que vai ao lado do executável. Sem esse arquivo, os filtros de scriptlet são ignorados e os anúncios de vídeo do YouTube voltam.

## Ligar, desligar e pausar

| Onde | O quê |
|---|---|
| Menu > Bloqueador de anúncios | Liga ou desliga para tudo |
| Clique direito na página > Pausar bloqueador em *site* | Desliga só naquele site |
| [Arquivo .conf](perfis-e-conf.md), seção `[bloqueador]` | `ligado = sim` ou `não` |

Se um site quebrar com o bloqueador, pause nele e [abra uma issue](https://github.com/mtgr18977/DogBrowser/issues) com o endereço.
