# Natural Life Wallpaper

**E se o papel de parede do Windows fosse uma janela ao vivo para as ruas de Tóquio, o porto de Sydney ou um comedouro de pássaros?**

Foi com essa ideia que comecei a desenvolver o Natural Life Wallpaper. O app transforma transmissões ao vivo e vídeos em papel de parede no Windows. O catálogo da beta reúne **63 opções** e inclui busca por cidade, filtros por categoria, clima e horário, além de favoritos.

![Papel de parede ao vivo de Kabukichō, em Tóquio, com horário local e temperatura](docs/screenshots/toquio.png)

## Opções de download

- [Baixar 1.4.3 para Windows 11 x64](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v1.4.3/NaturalLifeWallpaper-1.4.3-win11-x64.exe)
- [Baixar 1.4.3 para Windows 10 22H2 x64](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v1.4.3/NaturalLifeWallpaper-1.4.3-win10-x64.exe)

Antes de atualizar, saia do app pela bandeja. [Veja as notas das versões](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases).

### Atualizações pelo aplicativo

Nas versões com atualização integrada, o aplicativo consulta as Releases do GitHub ao abrir e a cada seis horas. Use **Verificar atualizações** em **Configurações → Sistema** ou no menu da bandeja para consultar na hora. **Mais tarde** adia o aviso daquela versão por 24 horas.

Ao escolher **Atualizar agora** em uma instalação normal, o aplicativo baixa o pacote para o seu Windows, verifica o tamanho e o SHA-256 publicado pelo GitHub e fecha. A instalação ocorre na mesma pasta, sem abrir o assistente, e o aplicativo reabre ao terminar. Favoritos, lives salvas, playlists e preferências ficam no AppData e são mantidos. Cópias abertas fora de uma instalação levam à página da Release.

Para disponibilizar uma atualização, incremente `<Version>` em `NaturalLifeWallpaper.csproj`, gere o instalador com `installer/Build-Beta.ps1` e publique uma Release com a tag `vMAJOR.MINOR.PATCH`. Envie como anexo `NaturalLifeWallpaper-MAJOR.MINOR.PATCH-win11-x64.exe` e, se houver suporte ao Windows 10, o arquivo correspondente `-win10-x64.exe`. O verificador oferece versões numeradas mais novas com instalador compatível e SHA-256 nos metadados da Release. Uma Release numerada pode estar marcada como pré-lançamento, como a 1.4.0. Tags com sufixos como `-teste` ficam fora da consulta.


## Reprodução e desempenho

Um dos desafios do projeto é manter a qualidade da imagem sem pesar no uso diário do computador. Para isso, o app usa Direct3D 11 para renderizar o wallpaper e pode usar decodificação de vídeo por hardware quando disponível.

Em **Configurações → Qualidade**, escolha um perfil. Os perfis prontos ativam a pausa automática e desativam a estabilização experimental.

| Perfil | Resolução preferencial | Limite de FPS |
| --- | --- | --- |
| Econômico | 480p, sem suavização | 15 |
| Equilibrado | Automática | 30 |
| Qualidade | 1080p | 60 |
| Personalizado | Última escolha manual | Ajustável |

Alterar a resolução, o limite de FPS, a pausa automática, a suavização ou a estabilização ativa o perfil personalizado. Suas preferências anteriores são mantidas ao atualizar.

No YouTube, **1440p e 4K** podem exigir reprodução por segmentos, com um breve atraso e sem áudio original. Se os segmentos forem incompatíveis ou indisponíveis, o app tenta a transmissão comum. A resolução recebida aparece no rodapé e pode diferir da resolução renderizada na tela.

- Em **Configurações → Qualidade**, escolha a resolução preferencial do YouTube. A opção automática prioriza até 720p em PCs com até 4 GB de RAM e até 1080p nos demais. Também há opções de 480p a 1440p e o **Modo 4K** para fontes compatíveis.
- Mantenha a taxa original ou limite a renderização a 60, 30, 24, 20, 15 ou 10 FPS. A taxa efetiva depende da fonte e do hardware. A aba mostra o desempenho medido durante a reprodução.
- Por padrão, quando todas as telas ficam cobertas, o app libera o player e guarda a última imagem até a live voltar. Você pode desligar a pausa automática na aba **Qualidade**.
- Pela bandeja do Windows, você pode pausar, remover o wallpaper, passar para outra favorita ou trocar a qualidade.
- Quando a transmissão tem dados de localização disponíveis, o wallpaper pode mostrar o horário local e a temperatura.

## Lives salvas e áudio

No **Catálogo**, clique em **Salvar** para guardar uma live no **Início**. Use a estrela para marcar as favoritas e encontrá-las primeiro.

Com o wallpaper aplicado, abra **Configurações → Personalização → Áudio**. Você pode combinar 19 sons ambientes, incluindo lo-fi instrumental. Ative **Usar os mesmos volumes em todas as lives** para compartilhar a mistura atual e o volume original. Desative para recuperar os ajustes individuais. [Créditos das gravações](Assets/AudioCredits.txt)

O **Áudio original** vem desligado. Aumente o volume para ouvir a transmissão quando ela tiver uma faixa de áudio. Para ouvir o áudio original em uma live que usa segmentos, escolha a resolução automática.

## Catálogo

O aplicativo consulta o [catálogo na branch `main`](catalog.json) ao abrir e depois a cada cinco minutos. Ele guarda a última versão válida em cache e usa o catálogo do instalador se ainda não tiver uma cópia local. Uma publicação inválida ou uma falha de conexão mantém a versão anterior. Esse recurso requer uma versão do aplicativo com suporte ao catálogo online.

Para atualizar o catálogo, edite `catalog.json` e publique as mudanças na branch `main`.

- Para **adicionar** uma live, crie uma entrada com um `id` único, `name`, `category` e `url` HTTPS. Use uma entrada existente como modelo.
- Para **trocar** uma transmissão, preserve o `id` e atualize a `url`. Favoritos e playlists continuam vinculados ao mesmo ID. O link novo é usado na próxima vez que a live for aberta.
- Para **desativar** uma live, adicione `"enabled": false`. Ela sai do catálogo e das listas exibidas, mas suas referências salvas permanecem. Para reativá-la, remova `enabled` ou use `"enabled": true`.
- Para **adicionar ou trocar uma capa**, publique um arquivo JPG ou PNG em `Assets/` e indique o caminho no campo `cover`, por exemplo `Assets/thumbnail_camera-da-cidade.jpg`. Use um nome de arquivo novo ao trocar uma imagem já incluída em um instalador.

![Catálogo do Natural Life Wallpaper com busca, filtros e categorias, sobre o wallpaper Esquilos e pássaros](docs/screenshots/catalogo.png)

![Transmissão Pássaros na neve como papel de parede, com relógio e dia da semana](docs/screenshots/passaros-na-neve.png)

## Quando o YouTube pedir verificação

Se uma live tocar no Firefox depois do login, mas continuar indisponível no wallpaper, experimente **Configurações → Sistema → Usar minha sessão do Firefox**. A opção vem desligada por padrão.

## Enviar feedback

O projeto segue em desenvolvimento. Se encontrar um problema, conte o que aconteceu, qual live estava usando, o modo de qualidade e a versão do Windows. Para problemas com a pausa, inclua quantos monitores estavam conectados. [Abrir uma issue](https://github.com/FlavioIrl/Natural_Live_Wallpaper/issues/new)
