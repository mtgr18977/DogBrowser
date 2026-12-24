# TODO: o que falta fazer

Esta é a lista do que vem a seguir no Dog Browser. O que já funciona em cada sistema está em [O que funciona em cada sistema](recursos.md).

Atualizada em 24/12/2026, na versão v0.1.112. Os testes em máquinas reais (T1 a T13) passaram no Windows, no Mac e no Linux, inclusive o guia de [instalação](instalacao-e-atualizacoes.md).

| Parte | Itens |
|---|:-:|
| [Assinatura](#assinatura) | 3 |
| [Segurança](#segurança) | 1 |

**Esforço** é uma estimativa: *pequeno* cabe em um PR com outros itens, *médio* pede um PR só dele, *grande* pede mais de um PR ou um estudo antes.

## Assinatura

Sem assinatura, o Windows e o macOS mostram um aviso na instalação. O CI já está pronto para assinar no Windows e no Mac: faltam as contas, que só o dono do repositório pode criar.

| # | Tarefa | Depende de |
|---|---|---|
| A1 | Windows: pedir a assinatura gratuita na [SignPath Foundation](https://signpath.org) e, com a aprovação, criar a variável `SIGNPATH_ORGANIZATION_ID` e o segredo `SIGNPATH_API_TOKEN` no repositório | Aprovação da SignPath |
| A2 | Mac: criar a conta Apple Developer (US$ 99 por ano) e os [segredos de assinatura](macos.md#assinatura) | Decidir se vale o custo |
| A3 | Linux: assinar o pacote, para o `pacman -U https://…` funcionar direto | Criar uma chave GPG do projeto |

## Segurança

| # | Tarefa | Depende de |
|---|---|---|
| S1 | Windows: conferir a assinatura do instalador antes de atualizar, além do SHA-256 | A1 |

## Como usar esta página

- Quando um item ficar pronto, o mesmo PR tira a linha daqui, corrige a contagem do começo e atualiza [O que funciona em cada sistema](recursos.md).
- Os números não são reaproveitados, então "M2" é sempre o mesmo item.
- Uma feature nova só entra aqui depois de aprovada pelo dono do projeto. Para sugerir uma, [abra uma issue](https://github.com/mtgr18977/DogBrowser/issues).
