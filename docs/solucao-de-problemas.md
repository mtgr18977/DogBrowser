# Solução de problemas

Procure o sintoma na seção do seu caso. Se nada resolver, [abra uma issue](https://github.com/mtgr18977/DogBrowser/issues) com o sistema, a versão do Dog e o endereço do site.

## Instalar e abrir

| Sintoma | Sistema | O que fazer |
|---|---|---|
| "O Windows protegeu o computador" (SmartScreen) | Windows | Clique em **Mais informações > Executar assim mesmo**. O instalador ainda não tem assinatura de código |
| O macOS diz que não pode verificar o app | Mac | **Ajustes do Sistema > Privacidade e Segurança > Abrir Mesmo Assim**. É preciso repetir se você baixar outro `.dmg` à mão |
| O `pacman` recusa o pacote por falta de assinatura | Linux | Baixe o arquivo com `curl -LO` e instale o arquivo local. `sudo pacman -U https://…` exige pacote assinado |
| O app não abre | Linux | Rode `dogbrowser --debug` e leia o motivo no terminal |
| Janela preta ou piscando | Linux, comum com NVIDIA | `QTWEBENGINE_CHROMIUM_FLAGS="--disable-gpu" dogbrowser` |

Quer ter certeza de que o arquivo baixado é o publicado? Veja [Conferir o arquivo baixado](instalacao-e-atualizacoes.md#conferir-o-arquivo-baixado).

## Sites

| Sintoma | O que fazer |
|---|---|
| Uma parte do site sumiu ou um botão não responde | Pause o bloqueador nesse site: clique direito na página, na árvore > **Pausar bloqueador em** *site* (Windows e Linux), ou escudo > **Bloqueador ativo neste site** (Mac). Se resolver, conte na issue |
| Cada clique num web app cria uma página nova | Ligue [links no lugar](farejadas.md#regras-por-site) para o site |
| A janela de login não abre | O Dog só abre janelas a partir de um clique ou de uma tecla. Clique de novo no botão de login |
| O Google diz que o navegador não é seguro | Tente entrar pela página do serviço, por exemplo `mail.google.com`. O Google às vezes recusa navegadores fora da lista dele |
| Anúncios nos vídeos do YouTube | No Windows, use Menu > **Atualizar listas de bloqueio** e recarregue a página. No Mac eles ainda passam: veja [o que muda no Mac](macos.md#o-que-muda-no-mac) |
| No Mac, o YouTube não passa de 1080p | Desligue **Ajustes > Navegação > Vídeos do YouTube em H.264** |
| Netflix ou Spotify não tocam no Linux | Falta o Widevine, ou ele está velho. Menu > **Netflix, Spotify e DRM…** mostra se o Dog o encontrou; veja [como instalar](linux.md#netflix-spotify-e-drm) |

## Farejadas e sincronização

| Sintoma | O que fazer |
|---|---|
| Fechei uma página sem querer | `Ctrl+Shift+T` (no Mac, `⇧⌘T`). Fica guardada por 30 dias |
| As mudanças não chegam ao outro computador | Confira se os dois apontam para a mesma pasta e se o app de nuvem terminou de sincronizar. O Dog grava 3 segundos depois de uma mudança e relê a pasta a cada 5 minutos |
| O histórico não apareceu no outro computador | É o esperado: histórico, downloads, logins e senhas [não são sincronizados](sincronizacao.md#o-que-vai-e-o-que-fica) |

## Começar do zero

Feche o Dog e apague a pasta de dados. Isso remove as farejadas, o histórico e as configurações deste computador (no Windows e no Linux, também os logins), e não dá para desfazer. Os caminhos estão em [Onde ficam os dados](instalacao-e-atualizacoes.md#onde-ficam-os-dados).

No Mac, os logins e cookies ficam fora dessa pasta, em `~/Library/WebKit/io.github.mtgr18977.dogbrowser`.

Com a sincronização ligada, as farejadas continuam na pasta compartilhada e voltam quando você a escolher de novo.
