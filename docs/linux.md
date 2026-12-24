# Dog Browser no Linux 🐧

O Dog Browser para Linux é feito para Arch Linux e derivados, como o [Omarchy](https://omarchy.org). Roda direto no Wayland (Hyprland, Sway, GNOME) e também no X11. É escrito em Python com Qt 6 e usa o Qt WebEngine, que é o Chromium. O motor vem do pacote do sistema, então as correções de segurança chegam com o `pacman -Syu`. O código fica em [`linux/`](../linux).

![Dog Browser no Linux, tema escuro com a cor Floresta](imagens/linux-floresta.png)

## Instalar

```bash
curl -LO https://github.com/mtgr18977/DogBrowser/releases/latest/download/DogBrowser-linux-x86_64.pkg.tar.zst
sudo pacman -U DogBrowser-linux-x86_64.pkg.tar.zst
```

O pacman instala as dependências sozinho (`pyside6`, `qt6-webengine` e outras). Depois, abra pelo lançador de apps ou rode `dogbrowser`.

Baixe o arquivo antes, como acima: `sudo pacman -U https://…` exige um pacote assinado, e o do Dog ainda não é.

| Para | Como |
|---|---|
| Abrir um endereço pelo terminal | `dogbrowser github.com` |
| Tornar o Dog o navegador padrão | Menu > Tornar o Dog o navegador padrão |
| Atualizar | O Dog avisa quando há versão nova; "Atualizar" baixa, confere o SHA-256 e abre o `pacman` num terminal |
| Desinstalar | `sudo pacman -R dogbrowser` (os seus dados ficam) |

### No Omarchy

O atalho de navegador do Omarchy abre o navegador padrão do sistema. Então basta usar Menu > **Tornar o Dog o navegador padrão** e o mesmo atalho passa a abrir o Dog.

| No Omarchy | No Dog |
|---|---|
| Trocar para um tema claro ou escuro | Com o tema em "Sistema", o Dog e os sites mudam junto, na hora |
| Atalho de navegador anônimo | Abre uma [janela anônima](janela-anonima.md) do Dog |
| Web apps do Omarchy | Continuam no Chromium |

## O que é igual ao Windows

| Assunto | Linux |
|---|---|
| Farejadas | a mesma árvore e as mesmas regras de onde cada link vai |
| Bloqueador | o mesmo motor (adblock-rust), as mesmas listas e os scriptlets do uBlock Origin |
| Modo de leitura | o mesmo, com `F9` |
| Temas | sistema, claro, escuro e 6 cores. "Sistema" acompanha o claro/escuro do Omarchy |
| Banco local, sincronização e `.conf` | os mesmos formatos, então dá para usar a mesma pasta em Windows, Mac e Linux |
| Favoritos | importa do Chromium, Chrome, Brave, Edge e Vivaldi, ou de um HTML exportado |
| [Perfis](perfis-e-conf.md) | cada um na sua janela, com logins e farejadas próprios. `dogbrowser --profile trabalho` abre direto |
| [Janela anônima](janela-anonima.md) | `Ctrl+Shift+P`, ou `dogbrowser --incognito` no terminal |
| Ligar o app a um `.conf` | sim, e aqui o Dog também aplica na hora o que você editar no arquivo |
| Atalhos | os mesmos, e [mais alguns](atalhos.md#só-no-linux); `F1` mostra todos |

## O que muda no Linux

| Assunto | Windows | Linux |
|---|---|---|
| Motor | WebView2 (Edge) | Qt WebEngine (Chromium) |
| Senhas salvas | sim | sim, no chaveiro do sistema: veja [Senhas](#senhas) |
| Netflix, Spotify e outros com DRM | sim | com o Widevine de outro navegador: veja [Netflix, Spotify e DRM](#netflix-spotify-e-drm) |
| Google Drive | pasta do app oficial | o Google não tem app para Linux; use uma pasta do Syncthing, Dropbox ou rclone |

## Compartilhar a tela

Quando um site pede para ver a tela (Google Meet, Zoom, Slack…), o Dog pergunta antes o que mostrar.

| Sessão | Como fica |
|---|---|
| Wayland (Hyprland, Sway, GNOME) | Escolha **Uma tela** ou **Uma janela** no Dog. Depois o seletor do próprio sistema pergunta qual. Precisa do `xdg-desktop-portal` com o portal do seu ambiente, como o `xdg-desktop-portal-hyprland`, e do PipeWire |
| X11 | Escolha a tela ou a janela numa lista |

Só a página na tela pode pedir, e a resposta vale para aquela vez. Para parar, use o botão do próprio site ou feche a página. O som do computador não vai junto. Janelas de login (popups) não podem compartilhar a tela.

## Netflix, Spotify e DRM

Serviços com DRM precisam do Widevine, um módulo do Google. O Dog não pode distribuí-lo, então usa o que outro navegador já instalou neste computador. Se houver mais de um, usa o mais novo.

| Você tem | O que fazer |
|---|---|
| Google Chrome, que já vem com o módulo | Nada |
| Firefox | Abra a Netflix nele uma vez e aceite ativar o DRM |
| Chromium, Brave, Edge ou Vivaldi | Nada, se a Netflix já toca nele |
| Nenhum deles | Instale o Chrome (`yay -S google-chrome`) |

Depois, feche e abra o Dog. Menu > **Netflix, Spotify e DRM…** mostra se ele encontrou o módulo e qual é a versão. Para usar outro, abra com `QTWEBENGINE_CHROMIUM_FLAGS="--widevine-path=/caminho/libwidevinecdm.so"`.

A Netflix e o Spotify foram testados num computador real, e o CI toca um vídeo protegido de teste a cada versão. A qualidade máxima do vídeo é decisão de cada serviço.

## Senhas

Depois de um login que deu certo, o Dog pergunta se deve guardar a senha. Na próxima vez, pergunta se deve preencher. Ele nunca preenche sozinho: a página só recebe a senha depois do seu ok.

| Para | Como |
|---|---|
| Preencher de novo, ou escolher entre várias contas | Botão da chave, ao lado do modo de leitura, ou `Ctrl+Shift+L` |
| Ver a lista, copiar ou apagar uma senha | Menu > **Senhas…** |
| Trazer de outro navegador, do Bitwarden ou do 1Password | Exporte um CSV lá e use Menu > **Senhas…** > **Importar CSV…**. Depois apague o arquivo: ele não tem proteção |
| Não perguntar num site | **Nunca neste site**, na própria pergunta |
| Desligar | Menu > **Senhas…** > **Oferecer para guardar e preencher senhas** |

- As senhas ficam no chaveiro do sistema (GNOME Keyring, KeePassXC ou KWallet, pelo Secret Service). Nos arquivos do Dog não vai nenhuma. Quem abre o chaveiro com a sua sessão também consegue lê-las, como no Chromium.
- Cada [perfil](perfis-e-conf.md) tem as suas, e apagar o perfil apaga as senhas dele. Elas não são sincronizadas nem vão para o `.conf`.
- Só valem no mesmo endereço em que foram guardadas, e só em `https`.
- Ainda não funcionam nas janelas de login (popups) nem em formulários dentro de um quadro de outro site.

## Onde ficam os dados

| O quê | Onde |
|---|---|
| Farejadas, histórico, cookies e logins | `~/.local/share/dogbrowser` |
| Cache, ícones e listas do bloqueador | `~/.cache/dogbrowser` |
| Outros perfis | `profiles/<id>`, dentro dessas duas pastas |
| Senhas | no chaveiro do sistema |

## Se algo der errado

| Sintoma | O que tentar |
|---|---|
| Janela preta ou piscando (comum com NVIDIA) | `QTWEBENGINE_CHROMIUM_FLAGS="--disable-gpu" dogbrowser` |
| O Google diz que o navegador não é seguro | Tente de novo pela página do serviço (por exemplo mail.google.com). O Google às vezes recusa navegadores fora da lista dele |
| Compartilhar a tela não abre o seletor do sistema | Confira se o portal está rodando: `systemctl --user status xdg-desktop-portal` |
| O app não abre | `dogbrowser --debug` mostra o motivo no terminal |

## Compilar

Precisa de `base-devel`, `rust`, `nodejs` e `git`, além das dependências do pacote.

```bash
# scriptlets e recursos neutros do uBlock Origin (a versão fica em UBO_TAG, no build.yml)
git clone --depth 1 --branch 1.77.4 https://github.com/gorhill/uBlock.git /tmp/ublock
mkdir -p build
node tools/build-scriptlets.mjs /tmp/ublock build/scriptlets.json

linux/scripts/build-package.sh 0.1.0 --syncdeps    # linux/dist/DogBrowser-linux-x86_64.pkg.tar.zst
```

Para rodar sem empacotar e para os testes:

```bash
cargo build --release --manifest-path native/dogblock/Cargo.toml
cd linux
python -m dogbrowser --data-dir /tmp/dog-teste
python -m pytest
python -m dogbrowser --data-dir /tmp/dog-smoke --smoke-test /tmp/smoke.txt    # o app de verdade, de ponta a ponta
dbus-run-session -- scripts/portal-smoke-test.sh /tmp/portal.txt    # o pacote instalado, com o portal do Sway
```

| Arquivo | O que faz |
|---|---|
| `dogbrowser/core/` | Árvore, roteador, SQLite, sincronização, perfis, favoritos, Markdown, `.conf` e cores. Sem Qt, coberto por testes |
| `dogbrowser/adblock.py` | O `native/dogblock` por ctypes, mais o download e o cache das listas |
| `dogbrowser/web.py` | Perfil do Chromium, filtro de requisições, páginas vivas e popups |
| `dogbrowser/window.py` | A janela e as ações |
| `dogbrowser/passwords.py`, `logins.js` | Guardar e preencher senhas |
| `dogbrowser/services.py` | Sincronização, ligação com o `.conf`, atualizações, navegador padrão e janelas de outros perfis |
| `dogbrowser/sidebar.py`, `panels.py`, `dialogs.py`, `theme.py` | Farejadas, histórico e downloads, perguntas, cores e ícones |

Os scripts que rodam nas páginas (`page-script.js` e o modo de leitura) são os mesmos arquivos do app Windows. No Linux eles rodam num mundo JavaScript separado, que a página não enxerga.
