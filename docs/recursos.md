# O que funciona em cada sistema

O Dog Browser é feito de três apps nativos que usam o mesmo formato de dados. As farejadas, a sincronização e o arquivo `.conf` são compatíveis entre eles. O app do Windows é o mais antigo e o mais completo. Esta página mostra o que já existe nos outros dois.

✓ funciona · ◐ funciona em parte · ✗ ainda não existe

## Navegação

| Recurso | Windows | Mac | Linux |
|---|:-:|:-:|:-:|
| Farejadas, com as mesmas regras para cada link | ✓ | ✓ | ✓ |
| Busca nas farejadas, inclusive nas páginas fechadas | ✓ | ✓ | ✓ |
| Reabrir páginas fechadas (30 dias) | ✓ | ✓ | ✓ |
| Web apps com links no lugar e regras por site | ✓ | ✓ | ✓ |
| Popups de login e pagamento | ✓ | ✓ | ✓ |
| Netflix, Spotify e outros com DRM | ✓ | não testado | ◐ [com o Widevine de outro navegador](linux.md#netflix-spotify-e-drm) |
| Arrastar itens na árvore | ✓ | ✓ | ✓ |
| Emoji nos itens da árvore | ✓ | ✓ | ✓ |
| Copiar farejada como Markdown | ✓ | ✓ | ✓ |
| Importar farejada de Markdown | ✓ | ✓ | ✓ |
| Procurar na página | ✓ | ✓ | ✓ |
| [Modo de leitura](modo-de-leitura.md) | ✓ | ✓ | ✓ |
| Páginas mantidas carregadas | 6 | 12 | 6 |

## Bloqueador

| Recurso | Windows | Mac | Linux |
|---|:-:|:-:|:-:|
| Motor | adblock-rust | WebKit, com o adblock-rust para o YouTube | adblock-rust |
| EasyList e EasyPrivacy | ✓ | ◐ as regras que o WebKit aceita | ✓ |
| Listas do uBlock Origin | ✓ | ◐ só os scripts do YouTube | ✓ |
| Tirar os anúncios de dentro dos vídeos do YouTube | ✓ | ✓ | ✓ |
| Pausar por site | ✓ | ✓ | ✓ |
| Contador de itens bloqueados | ✓ | ✓ | ✓ |

## Dados e configurações

| Recurso | Windows | Mac | Linux |
|---|:-:|:-:|:-:|
| [Sincronização](sincronizacao.md) por pasta | ✓ | ✓ | ✓ |
| Exportar e importar [.conf](perfis-e-conf.md) | ✓ | ✓ | ✓ |
| Manter o app ligado a um `.conf` | ✓ | ✓ | ✓ |
| [Perfis](perfis-e-conf.md) | ✓ | ✓ com o macOS 14 ou mais novo | ✓ |
| Importar favoritos de outros navegadores | ✓ | ✓ | ✓ |
| [Senhas salvas](linux.md#senhas) | ✓ | não testado | ✓ no chaveiro do sistema |
| Histórico com busca (90 dias) | ✓ | ✓ | ✓ |
| [Janela anônima](janela-anonima.md) | ✓ | ✓ | ✓ |
| Lista de downloads | ✓ | ✓ | ✓ |
| Escolher o buscador | ✓ pelo menu | ✓ pelos Ajustes | ◐ pelo menu, digitando o endereço de busca |
| Temas e 6 cores de destaque | ✓ | ✓ | ✓ |

## Instalação

| Recurso | Windows | Mac | Linux |
|---|:-:|:-:|:-:|
| Aviso de versão nova | ✓ | ✓ | ✓ |
| Atualizar pelo app | ✓ | ✓ | ◐ abre o `pacman` num terminal para você confirmar |
| [Navegador padrão](instalacao-e-atualizacoes.md#dog-como-navegador-padrão) | ✓ pelo menu do Dog | ✓ pelos Ajustes do Sistema | ✓ pelo menu do Dog |
| Assinatura de código | ✗ | ✗ | ✗ |

## Motor das páginas

| | Windows | Mac | Linux |
|---|---|---|---|
| Motor | WebView2 (o Chromium do Edge) | WebKit (o do Safari) | Qt WebEngine (Chromium) |
| Quem atualiza o motor | Windows | macOS | `pacman -Syu` |

As particularidades de cada app estão em [Dog Browser no Mac](macos.md) e [Dog Browser no Linux](linux.md). O que falta fazer está no [TODO](todo.md).
