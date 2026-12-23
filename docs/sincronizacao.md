# Sincronização entre computadores

O Dog sincroniza **por uma pasta**, não por um servidor. Você escolhe uma pasta que um app de nuvem já mantém igual entre os computadores (Google Drive para computador, OneDrive, Dropbox…), e o app de nuvem move os arquivos. Funciona entre Windows, Mac e Linux, em qualquer combinação. O Dog não tem conta, não usa a API do Google e não manda nada para servidor nenhum do projeto.

## Ligar no Windows

1. Instale o [Google Drive para computador](https://www.google.com/drive/download/) (ou outro app de nuvem com pasta local).
2. No Dog: Menu > **Sincronização entre computadores…**
3. O Dog procura a pasta do Google Drive ("Meu Drive" / "My Drive") nos discos e na pasta do usuário e sugere `Meu Drive\DogBrowser`. Também dá para escolher outra pasta.
4. Repita no outro computador, apontando para a mesma pasta.

A mesma janela mostra o nome deste computador, a última leitura, a última gravação e o último erro.

## Ligar no Mac e no Linux

| Sistema | Onde | Detalhe |
|---|---|---|
| Mac | Ajustes > **Sincronização** | **Usar o Google Drive** encontra a pasta sozinho. **Escolher pasta…** aceita qualquer outra |
| Linux | Menu > **Sincronização** > **Escolher a pasta…** | O Google não tem app do Drive para Linux. Use Syncthing, Dropbox ou rclone |

Aponte todos os computadores para a **mesma** pasta `DogBrowser`.

## O que vai e o que fica

| Vai para o outro computador | Fica só neste computador |
|---|---|
| Farejadas inteiras, incluindo páginas fechadas | Histórico |
| Exclusões (para uma página apagada não voltar) | Downloads |
| Regras de site que você mudou | Logins, cookies e senhas |
| Bloqueador ligado/desligado | Largura da barra lateral |
| Modelo de busca | A pasta de sincronização e o id do computador |
| Tema, cor de destaque, Mica (`appearance.*`) | Procurar atualizações ao abrir |
| Preferências do modo de leitura (`reader.*`) | |

## Como funciona por dentro

Cada computador escreve **só o seu arquivo**, `dog-<id do computador>.json`, e lê o arquivo de todos os outros. Assim a nuvem nunca vê dois computadores escrevendo no mesmo arquivo, que é o que costuma gerar cópias em conflito.

| Quando | O que o Dog faz |
|---|---|
| Ao abrir | Lê os arquivos dos outros computadores |
| Quando o arquivo de outro computador muda | Lê de novo, 2 segundos depois |
| 3 segundos depois de uma mudança sua | Grava o seu arquivo |
| A cada 5 minutos | Lê e grava |

Para juntar as mudanças, cada página tem um identificador que é o mesmo em todos os computadores e a hora da última mudança. **A mudança mais recente ganha**, página por página e regra por regra. Uma exclusão ganha de qualquer mudança mais antiga que ela. Exclusões ficam guardadas por 90 dias.

Arquivos que o app de nuvem ainda está escrevendo, ou que não são do Dog, são pulados e lidos na próxima vez. O formato do arquivo é `dogbrowser-sync/1` ([`SyncDocument.cs`](../src/DogBrowser.Core/Sync/SyncDocument.cs)); um Dog antigo ignora arquivos de um formato mais novo em vez de estragar seus dados.

## Com perfis

Com [perfis](perfis-e-conf.md) (Windows e Linux), cada perfil que não é o padrão sincroniza numa subpasta própria (`DogBrowser/Perfis/<nome do perfil>`), então as farejadas de dois perfis nunca se misturam.

## Alternativa: só o visual

Para levar só o tema e as configurações, sem as farejadas, use um [arquivo .conf](perfis-e-conf.md). No Windows e no Linux, o Dog pode ficar ligado a um `.conf` guardado na nuvem. No Mac e no Linux, exporte e importe.
