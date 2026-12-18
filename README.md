# Natural Life Wallpaper

**E se o papel de parede do Windows fosse uma janela ao vivo para as ruas de Tóquio, o porto de Sydney ou um comedouro de pássaros?**

Foi com essa ideia que comecei a desenvolver o Natural Life Wallpaper. O app transforma transmissões ao vivo e vídeos em papel de parede no Windows. O catálogo da beta reúne **63 opções** e inclui busca por cidade, filtros por categoria, clima e horário, além de favoritos.

![Papel de parede ao vivo de Kabukichō, em Tóquio, com horário local e temperatura](docs/screenshots/toquio.png)

## Opções de download

- [Baixar 1.3.3 para Windows 11 x64](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v1.3.3/NaturalLifeWallpaper-1.3.3-win11-diagnostico-x64.exe): traz a correção de saída gráfica testada no Windows 11.
- [Baixar 1.3.1 para Windows 10 x64](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v1.3.1/NaturalLifeWallpaper-1.3.1-win-x64.exe): pacote anterior, compatível com Windows 10 22H2.

Antes de atualizar, saia do app pela bandeja. [Veja as notas das versões](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases).


## Reprodução e desempenho

Um dos desafios do projeto é manter a qualidade da imagem sem pesar no uso diário do computador. Para isso, o app usa Direct3D 11 para renderizar o wallpaper e pode usar decodificação de vídeo por hardware quando disponível.

- Use o modo **Desempenho** no dia a dia ou escolha o **Modo 4K** para fontes compatíveis.
- A reprodução pausa automaticamente quando o wallpaper fica encoberto em todas as telas.
- Pela bandeja do Windows, você pode pausar, remover o wallpaper, passar para outra favorita ou trocar a qualidade.
- Quando a transmissão tem dados de localização disponíveis, o wallpaper pode mostrar o horário local e a temperatura.

## Lives salvas e áudio

No **Catálogo**, clique em **Salvar** para guardar uma live no **Início**. Use a estrela para marcar as favoritas e encontrá-las primeiro.

Com o wallpaper aplicado, abra **Configurações → Áudio**. Você pode combinar 19 sons ambientes, incluindo lo-fi instrumental. O volume de cada som vai de 0 a 100%. A mistura fica salva para aquela live. [Créditos das gravações](Assets/AudioCredits.txt)

O **Áudio original** vem desligado. Aumente o volume para ouvir a transmissão quando ela tiver uma faixa de áudio. No YouTube, use o modo **Desempenho**. O áudio original ainda não está disponível no modo 4K por segmentos.

## Catálogo

![Catálogo do Natural Life Wallpaper com busca, filtros e categorias, sobre o wallpaper Esquilos e pássaros](docs/screenshots/catalogo.png)

![Transmissão Pássaros na neve como papel de parede, com relógio e dia da semana](docs/screenshots/passaros-na-neve.png)

## Quando o YouTube pedir verificação

Se uma live tocar no Firefox depois do login, mas continuar indisponível no wallpaper, experimente **Configurações → Reprodução do YouTube → Usar minha sessão do Firefox**. A opção vem desligada por padrão.

## Enviar feedback

O projeto segue em desenvolvimento. Se encontrar um problema, conte o que aconteceu, qual live estava usando, o modo de qualidade e a versão do Windows. Para problemas com a pausa, inclua quantos monitores estavam conectados. [Abrir uma issue](https://github.com/FlavioIrl/Natural_Live_Wallpaper/issues/new)
