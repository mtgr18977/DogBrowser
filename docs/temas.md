# Aparência e temas

A interface é minimalista: cores neutras e uma única cor de destaque. As opções são as mesmas nos três sistemas, menos o Mica, que é do Windows 11.

| Sistema | Onde |
|---|---|
| Windows | Paleta no rodapé da barra lateral |
| Linux | Menu > **Aparência** |
| Mac | Ajustes > **Aparência** |

![Painel Aparência no Windows, tema escuro com a cor Lavanda](imagens/windows-aparencia.png)

## Tema

| Opção | Efeito |
|---|---|
| Sistema (padrão) | Segue o modo claro/escuro do sistema |
| Claro | Sempre claro |
| Escuro | Sempre escuro |

## Cor de destaque

Cada cor tem um tom ajustado para o tema claro e outro para o escuro, testados para contraste (WCAG). A cor aparece no item selecionado da árvore, nos botões e nos realces.

| Cor | Tema claro | Tema escuro |
|---|---|---|
| Caramelo (padrão) | `#A35A22` | `#E7A465` |
| Oceano | `#2463C7` | `#7DAEF5` |
| Floresta | `#23754F` | `#6CCB9C` |
| Lavanda | `#6C4BC0` | `#B39AF0` |
| Cereja | `#B83A52` | `#F28AA0` |
| Grafite | `#4E5563` | `#AEB5C2` |

## Outras opções

| Opção | Efeito |
|---|---|
| Fundo translúcido (Mica) | Só no Windows 11 |
| Sites seguem o tema | Pede aos sites o mesmo tema claro/escuro do Dog (`prefers-color-scheme`). Desligado, os sites seguem o sistema. No Linux, os sites sempre seguem o tema do Dog |
| Largura da barra lateral | Arraste a borda; vai de 200 a 640 pixels no Windows e no Linux, e fica salva |

## Onde isso fica guardado

As escolhas ficam como configurações `appearance.*` no `dog.db`. Por isso elas viajam com a [sincronização](sincronizacao.md) e com o [arquivo .conf](perfis-e-conf.md). A paleta está em [`Appearance.cs`](../src/DogBrowser.Core/Appearance/Appearance.cs).

## Capturas de tela

O CI abre cada app de verdade e tira capturas dos temas (`--screenshots <pasta>`). Elas ficam nos artefatos `DogBrowser-screenshots`, `DogBrowser-macOS-screenshots` e `DogBrowser-linux-screenshots` de cada execução do [workflow de build](https://github.com/mtgr18977/DogBrowser/actions).
