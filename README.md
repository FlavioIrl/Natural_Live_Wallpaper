# Natural Life Wallpaper

**E se o papel de parede do Windows fosse uma janela ao vivo para as ruas de Tóquio, o porto de Sydney ou um comedouro de pássaros?**

Foi com essa ideia que comecei a desenvolver o Natural Life Wallpaper. O app transforma transmissões ao vivo e vídeos em papel de parede no Windows. O catálogo da beta reúne **63 opções** e inclui busca por cidade, filtros por categoria, clima e horário, além de favoritos.

![Papel de parede ao vivo de Kabukichō, em Tóquio, com horário local e temperatura](docs/screenshots/toquio.png)

## Opções de download

- [Beta 4 para Windows 10 e 11 (64 bits)](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v0.1.0-beta.4/NaturalLifeWallpaper-0.1.0-beta.4-win-x64.exe) — versão de teste com a dependência do player incluída no instalador.
- [Beta para Windows 11 (64 bits)](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v0.1.0-beta.3/NaturalLifeWallpaper-0.1.0-beta.3-win-x64.exe) — versão de teste com ajuste para exibir o wallpaper atrás dos ícones. A correção ainda precisa ser validada no Windows 11.
- [Beta 2 para Windows 10 22H2 (64 bits)](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases/download/v0.1.0-beta.2/NaturalLifeWallpaper-0.1.0-beta.2-win-x64.exe) — versão anterior.

Se estiver atualizando, saia do app pela bandeja antes de executar o instalador. [Veja as notas das versões](https://github.com/FlavioIrl/Natural_Live_Wallpaper/releases)

## Reprodução e desempenho

Um dos desafios do projeto é manter a qualidade da imagem sem pesar no uso diário do computador. Para isso, o app usa Direct3D 11 para renderizar o wallpaper e pode usar decodificação de vídeo por hardware quando disponível.

- Use o modo **Desempenho** no dia a dia ou escolha o **Modo 4K** para fontes compatíveis.
- A reprodução pausa automaticamente quando o wallpaper fica encoberto em todas as telas.
- Pela bandeja do Windows, você pode pausar, remover o wallpaper, passar para outra favorita ou trocar a qualidade.
- Quando a transmissão tem dados de localização disponíveis, o wallpaper pode mostrar o horário local e a temperatura.

## Catálogo

![Catálogo do Natural Life Wallpaper com busca, filtros e categorias, sobre o wallpaper Esquilos e pássaros](docs/screenshots/catalogo.png)

![Transmissão Pássaros na neve como papel de parede, com relógio e dia da semana](docs/screenshots/passaros-na-neve.png)

## Quando o YouTube pedir verificação

Se uma live tocar no Firefox depois do login, mas continuar indisponível no wallpaper, experimente **Configurações → Reprodução do YouTube → Usar minha sessão do Firefox**. A opção vem desligada por padrão.

## Enviar feedback

O projeto segue em desenvolvimento. Se encontrar um problema, conte o que aconteceu, qual live estava usando, o modo de qualidade e a versão do Windows. Para problemas com a pausa, inclua quantos monitores estavam conectados. [Abrir uma issue](https://github.com/FlavioIrl/Natural_Live_Wallpaper/issues/new)
