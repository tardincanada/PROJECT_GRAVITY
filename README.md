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

## Marco 3: supernovas, metais, aglomerados globulares e poeira

- Estrelas nascidas do gás explodem 10 milhões de anos depois (1 supernova por 100 Msol): energia e metais vão para o gás vizinho, que fica 30 milhões de anos sem esfriar. As explosões seguram a formação de estrelas.
- Metalicidade por partícula de gás e estrela nova; resfriamento extra pelos metais.
- Aglomerados globulares: no gás muito denso (mais de ~30 átomos de H por cm³), 3% das estrelas nascem como aglomerado (um corpo dourado).
- Poeira: massa de metais do gás numa grade 3D de 128³; as estrelas atrás dela ficam mais fracas e avermelhadas (τ ≈ N_H · Z / 1,96·10²¹ cm⁻²).
- Camada de metalicidade.

## Marco 4: buracos negros

- Buraco negro supermassivo no centro de cada galáxia pronta (100 milhões Msol) e uma semente de 10 milhões na nuvem primordial.
- Acreção de Bondi (reforçada 100×, porque a simulação não resolve o gás perto do buraco), limitada pelo limite de Eddington; o gás é engolido em partículas inteiras.
- Energia devolvida ao gás (AGN): 0,5% da massa engolida vira calor no gás em volta.
- Atrito dinâmico aproximado (mantém o buraco no centro da galáxia) e fusão de buracos negros quando se encontram presos um ao outro.
- No desenho: violeta calmo, brilha forte quando engole gás. O painel mostra quantos há, o maior e a acreção em % de Eddington.

## Marco 5: árvore, passos individuais e escala de 50 milhões de anos-luz

- Gravidade por árvore na GPU: chaves de Morton, ordenação radix, árvore binária sobre baldes de 64 corpos, percorrida por grupos de 64 corpos vizinhos (θ = 0,6: erro abaixo de 1% em 99% dos corpos). Ligada a partir de 131 mil corpos.
- Passos de tempo individuais em faixas (0,5 milhão de anos dividido por até 32): só quem termina o passo calcula forças; a árvore é reordenada no fim de cada passo grande e só reajustada no meio.
- Modo de 50 milhões de anos-luz: grupo de 12 galáxias (tamanhos de 0,3 a 1,5 Via Láctea) numa região de 8 milhões de anos-luz, com 256 mil, 512 mil ou 1 milhão de corpos. Velocidade de até 1 bilhão de anos por segundo no painel (o que a GPU alcança aparece no painel).

## Marco 6: sandbox

- Cenário "Espaço vazio" nas duas escalas: a simulação reserva lugar para os corpos (40% para gás, 32 buracos negros) e começa vazia.
- Aba Criar no painel: galáxia pronta (pequena, média, grande), gás primordial (1, 10 ou 100 bilhões de massas solares, metalicidade zero), buraco negro (1 milhão, 100 milhões ou 1 bilhão), aglomerado globular.
- VR: o gatilho direito marca o lugar na ponta do controle; arrastando, a seta mostra onde o objeto estará em 100 milhões de anos (o painel mostra a velocidade em km/s); soltar cria. A inclinação do controle define o eixo de rotação. Monitor: o mesmo com o mouse.
- Aquecimento por supernova e por buraco negro limitado a ~100 milhões de K por partícula.

## Marco 7: modo voxels (opcional)

- Aba Camadas → Desenho: Partículas (padrão) ou Voxels.
- Grade esparsa: 64³ blocos de 4×4×4 voxels (256³ efetivos), só os blocos com matéria recebem lugar (até 32 mil blocos). Cada corpo se espalha pelos 27 voxels em volta.
- Ray marching no próprio VR: pula blocos vazios de uma vez e para quando o raio fica opaco (~30 ms por quadro de 1600×900 na RTX 4080, incluindo a leitura do quadro no teste).
- Natural: luz das estrelas, brilho rosado do gás e poeira (massa de metais) que apaga e avermelha; camadas: cor da barra da camada e opacidade pela densidade. Brilho e opacidade ajustáveis no painel.

## Marco 8: buraco negro de perto

- Painel → Modo → "Buraco negro": traçado de raios por pixel na geometria de Schwarzschild (d²u/dφ² = 3u² − u, RK4), em volta do jogador (VR e monitor).
- Sombra do horizonte (2 M), anel de fótons (3 M), disco de acreção fino de 6 M a 20 M com temperatura de disco fino; a parte de trás do disco aparece por cima e por baixo da sombra (lente).
- Redshift gravitacional e Doppler: 1 + z = u^t (1 + Ω·L), intensidade ∝ g⁴ e cor ∝ g·T (botão para comparar sem redshift).
- Fundo de estrelas distantes distorcido pela lente. Grips aproximam e giram, como nos outros modos.

## Marco 9: faixas do espectro

- Aba Camadas → Faixa do espectro (e também no modo buraco negro): rádio, infravermelho, visível, ultravioleta, raios X, em cores falsas fora do visível.
- Rádio (21 cm): hidrogênio neutro frio; as estrelas somem; buracos negros engolindo gás brilham.
- Infravermelho: estrelas velhas e poeira morna dominam; a poeira tapa ~7 vezes menos.
- Ultravioleta: estrelas jovens e gás ionizado morno; a poeira tapa 2,5 vezes mais.
- Raios X: gás acima de 1 milhão de K (supernovas, halo quente, choques de colisão) e buracos negros engolindo gás. No buraco negro de perto, só a parte quente de dentro do disco, com o Doppler bem marcado.

## Teia cósmica

- Modo 50 milhões de anos-luz → "Teia cósmica": universo de Einstein-de Sitter (H0 = 70 km/s/Mpc) numa esfera de 50 milhões de anos-luz (medida hoje), de z = 30 (54 milhões de anos após o Big Bang) até hoje (9,3 bilhões de anos neste modelo sem energia escura).
- Condições iniciais: campo gaussiano com P(k) ∝ k^-2,5 gerado por FFT 3D; aproximação de Zel'dovich (deslocamentos e velocidades) mais a expansão de Hubble. Só matéria escura: 64³ pontos na esfera (~137 mil corpos) ou 128³ (~1,1 milhão) na precisão máxima.
- Vista comóvel (acompanha a expansão); cores pela densidade em relação à média do universo naquele instante (0,03 a 3 mil vezes); o painel mostra o redshift e a idade do universo.

## Nascimento e morte de uma estrela

- Painel → Modo → "Estrela": massa da estrela (0,4 a 80 Msol), metalicidade (0 a 3 × Sol), rotação da nuvem e semente.
- Colapso de dentro para fora (queda livre, pouso no raio centrífugo), disco de gás e poeira, linha de neve, planetas (massa de isolamento de Kokubo & Ida, gigantes gasosos com núcleo de 10 massas terrestres antes de o gás acabar, colisões gigantes até ~16 raios de Hill mútuos), zona habitável.
- Sequência principal (L ∝ M^3,5), gigante vermelha que engole planetas próximos, nebulosa planetária em ampulheta e anã branca; ou supergigante, supernova (clarão de ~10 bilhões de sóis, casca de ejetos em grumos esfriando de azul para vermelho e verde, planetas soltos) e estrela de nêutrons com feixes de pulsar ou buraco negro.
- Tempo automático em escala logarítmica (anos por segundo proporcionais à idade da fase atual) e zoom automático da nuvem ao disco, aos planetas e à casca da explosão.

## Ideias para depois

- Meia resolução no modo voxels e no buraco negro de perto, para aliviar o Quest.
- Passos de tempo mais baratos para o gás denso (o grupo de galáxias ainda anda devagar quando o gás se adensa).
- Buraco negro girando (Kerr) no modo de perto.