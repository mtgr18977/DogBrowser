# Perfis e arquivo .conf

## Perfis

Menu > **Perfil** (no Mac, o menu **Perfil** da barra de menus) cria perfis como Trabalho, Faculdade ou Cliente X. Cada perfil tem os seus próprios:

| Separado por perfil |
|---|
| Farejadas |
| Histórico e downloads |
| Configurações (tema, bloqueador, busca…) |
| Logins, cookies e senhas |
| Pasta de sincronização |

No Mac, os perfis precisam do macOS 14 Sonoma ou mais novo, porque só nele o WebKit separa os logins de cada um. No macOS 13, o Dog funciona só com o perfil padrão.

Cada perfil abre **na sua janela**, num processo próprio, então dá para usar dois ao mesmo tempo. No menu, o perfil atual aparece marcado; os outros abrem com um clique.

O perfil padrão usa a pasta de sempre, então nada muda para quem já usava o Dog.

| Perfil | Dados no Windows | Dados no Mac | Dados no Linux |
|---|---|---|---|
| Padrão | `%LOCALAPPDATA%\DogBrowser\Default` | `~/Library/Application Support/DogBrowser` | `~/.local/share/dogbrowser` |
| Outros | `%LOCALAPPDATA%\DogBrowser\Profiles\<id>` | `~/Library/Application Support/DogBrowser/Profiles/<id>` | `~/.local/share/dogbrowser/profiles/<id>` |
| Lista de perfis | `%LOCALAPPDATA%\DogBrowser\profiles.json` | `~/Library/Application Support/DogBrowser/profiles.json` | `~/.local/share/dogbrowser/profiles.json` |

**Apagar um perfil** remove as farejadas, o histórico, os logins e os cookies dele neste computador. Não dá para desfazer. Os arquivos baixados, a pasta de sincronização e o `.conf` ligado a ele ficam. Feche a janela do perfil antes de apagar.

Links que vêm de outros apps abrem no perfil padrão.

### Abrir um perfil direto por um atalho

| Sistema | Comando |
|---|---|
| Windows | `DogBrowser.exe --profile <id>` |
| Mac | `open -n -a "Dog Browser" --args --profile trabalho` (o nome ou o id) |
| Linux | `dogbrowser --profile trabalho` (o nome ou o id) |

No Hyprland, por exemplo:

```ini
bind = SUPER ALT, T, exec, dogbrowser --profile trabalho
```

No Mac e no Linux, se o perfil não existir, ou se dois tiverem o mesmo nome, o Dog avisa e não abre nada.

## Arquivo de configurações (.conf)

Exporte ou importe um arquivo de texto legível, em português. O formato é o mesmo nos três sistemas. Ele leva o visual e o comportamento, mas **não leva** senhas, cookies nem páginas.

| Sistema | Onde |
|---|---|
| Windows | Menu > **Arquivo de configurações (.conf)** |
| Linux | Menu > **Arquivo de configurações** |
| Mac | Ajustes > **Arquivo .conf** |

```ini
[aparencia]
tema = escuro
destaque = oceano
mica = sim
sites_seguem_tema = sim

[leitura]
tema = sepia
fonte = serifa
tamanho = 20
largura = media

[barra_lateral]
largura = 300

[bloqueador]
ligado = sim

[busca]
modelo = https://duckduckgo.com/?q={0}

[atualizacoes]
procurar_ao_abrir = sim

[sites]
mail.google.com = links_no_lugar
exemplo.com.br = bloqueador_pausado, popups_como_pagina
```

### Todas as opções

| Seção | Chave | Valores |
|---|---|---|
| `[aparencia]` | `tema` | `sistema`, `claro` ou `escuro` |
| `[aparencia]` | `destaque` | `caramelo`, `oceano`, `floresta`, `lavanda`, `cereja` ou `grafite` |
| `[aparencia]` | `mica` | `sim` ou `não` (fundo translúcido do Windows 11) |
| `[aparencia]` | `sites_seguem_tema` | `sim` ou `não` |
| `[leitura]` | `tema` | `automatico` (segue o tema do Dog), `claro`, `sepia` ou `escuro` |
| `[leitura]` | `fonte` | `serifa` ou `sem_serifa` |
| `[leitura]` | `tamanho` | De 14 a 32 (pixels) |
| `[leitura]` | `largura` | `estreita`, `media` ou `larga` |
| `[barra_lateral]` | `largura` | De 200 a 640 (pixels) |
| `[bloqueador]` | `ligado` | `sim` ou `não` |
| `[busca]` | `modelo` | Endereço de busca; `{0}` é o que você digitou |
| `[atualizacoes]` | `procurar_ao_abrir` | `sim` ou `não` |
| `[sites]` | *domínio* | Uma ou mais opções separadas por vírgula (abaixo) |

| Opção de site | Efeito |
|---|---|
| `links_no_lugar` | Cliques comuns ficam na mesma página |
| `bloqueador_pausado` | Bloqueador desligado neste site |
| `popups_como_pagina` | Toda janela nova entra na árvore |
| `popups_sempre` | Toda janela nova abre como popup |
| `padrao` | Sem regra especial |

O Dog é tolerante com a escrita: aceita `sim`/`não`, `s`/`n`, `ligado`/`desligado`, `true`/`false` e `1`/`0`; ignora acentos e maiúsculas; e "Barra lateral" vale o mesmo que `barra_lateral`. Linhas que ele não entende são ignoradas com um aviso. A busca padrão é o [DuckDuckGo](https://duckduckgo.com).

### Ligar um perfil a um .conf

"Ligar este perfil a um .conf…" (no Mac e no Linux, "Ligar a um .conf…") mantém o arquivo sempre em dia:

- ao abrir, o Dog lê o arquivo, se ele mudou desde a última vez;
- no Mac e no Linux, também lê com o Dog aberto: salve o arquivo no editor e a mudança aparece na hora;
- cada mudança de tema, barra lateral, bloqueador, busca ou regra de site é gravada no arquivo.

O Dog reescreve o arquivo inteiro, então os comentários que você escrever nele se perdem na próxima mudança. Se o arquivo for um link simbólico (dotfiles), no Mac e no Linux o link continua valendo.

Com o arquivo numa pasta do Google Drive, o mesmo visual vai para outro computador ou outro perfil. "Desligar do .conf" desfaz a ligação. O código está em [`DogConfig.cs`](../src/DogBrowser.Core/Config/DogConfig.cs).
