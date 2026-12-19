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

## Marco 2: gás e camadas

- Gás por SPH na GPU (busca de vizinhos em grade com hash, densidade, pressão, viscosidade artificial), passo de tempo adaptativo (Courant).
- Resfriamento radiativo do gás primordial (hidrogênio 75%, hélio 25%, lítio em traços; sem metais), piso de 10 mil K.
- Formação de estrelas básica: gás denso (mais de ~0,1 átomo de H por cm³) e frio (menos de 30 mil K) vira estrela; adiantada do marco 3 porque sem ela o gás frio desaba sem parar.
- Cenários: galáxia e colisão agora com disco de gás; nuvem de gás primordial num halo de matéria escura, que esfria e forma um disco girando.
- Camadas (aba no painel): densidade visível, escura e total, velocidade em relação ao centro, temperatura; escala linear ou logarítmica, com legenda.

## Próximos marcos

3. Supernovas, metalicidade, aglomerados globulares; poeira e opacidade.
4. Buracos negros na simulação (acreção, fusões, energia devolvida).
5. Modos de 1 e 50 milhões de anos-luz; gravidade por árvore (grupos distantes como uma unidade) e passos de tempo individuais (corpos rápidos atualizados mais vezes).
6. Sandbox: espaço vazio e posicionamento de galáxias, aglomerados, buracos negros e gás.
7. Modo voxels (opcional): grade adaptativa de blocos 4×4×4 só onde há matéria, brilho e opacidade por camada, ray marching.
8. Modo buraco negro de perto: lente gravitacional sobre estrelas de fundo, disco de acreção, horizonte de eventos, redshift gravitacional e Doppler.
9. Faixas do espectro, do infravermelho aos raios X.