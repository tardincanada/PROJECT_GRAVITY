# Project Gravity

Simulador de formação de galáxias em VR (Meta Quest 3 pelo Link, no PC). Unity 6000.3.29f1, pipeline padrão, OpenXR, DirectX 11; a física roda na placa de vídeo (compute shaders).

## Marco 1 (este)

- Gravidade de N corpos por soma direta na GPU: estrelas (disco e bojo) e matéria escura. 32, 64 ou 128 mil corpos.
- Galáxia parecida com a Via Láctea em equilíbrio (halo de Hernquist, disco exponencial, bojo), isolada ou em colisão com outra.
- Esfera-limite do modo 1: 1 milhão de anos-luz de diâmetro.
- Controle do tempo: pausar, mais rápido, mais devagar, voltar ao ritmo normal (10 milhões de anos por segundo). Se a GPU não alcançar a velocidade pedida, o painel mostra a velocidade real.
- Textos em português e inglês.

Unidades: mil anos-luz (kly), milhões de anos (Myr), 10^10 massas solares; G = 1,561.

## Controles

| VR (Quest) | Monitor | Ação |
| --- | --- | --- |
| Painel acima do controle esquerdo, raio + gatilho do direito | Painel à esquerda, clique | Todos os comandos |
| Grip em uma mão | Arrastar com o mouse | Segurar, mover e girar o universo |
| Grip nas duas mãos | Roda do mouse | Aumentar / diminuir |
| | Espaço, + / -, N, R, H | Pausar, velocidade, ritmo normal, recomeçar, esconder painel |

## Como gerar e testar (no PC, nunca em CI)

- Executável: `Tools\run_monitored.ps1 -Method Gravity.BuildGame.Run -Tag build` → `Builds\ProjectGravity\ProjectGravity.exe`.
- Teste: `Tools\run_monitored.ps1 -Method Gravity.SimTest.Run -Tag simtest` (velocidade da GPU, estabilidade da galáxia isolada por 500 milhões de anos, fotos da colisão em `TestOutput`).
- O script registra as temperaturas a cada 10 s e fecha o Unity se a CPU passar de 90 °C ou a GPU de 83 °C (precisa do HWiNFO com Shared Memory).

## Próximos marcos

2. Gás (SPH) primordial, temperatura e camadas (densidades, velocidade relativa ao centro, escala linear/log).
3. Formação de estrelas, supernovas, metalicidade e aglomerados globulares.
4. Buracos negros.
5. Modos de 1 e 50 milhões de anos-luz com gravidade por árvore/malha (milhões de corpos).
6. Sandbox: espaço vazio e posicionamento de galáxias, aglomerados, buracos negros e gás.
