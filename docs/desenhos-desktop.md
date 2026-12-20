## Desenhos sobre o desktop

A referência usada foi o Skydive.exe do pacote OpenAI.Codex 26.1215.5372.0, junto com a captura do jogo enviada pelo usuário. O leitor de exportações PE do REA 6.7.0 identificou o executável com SHA-256 ab09d43ff8fad9bbf51a88c15612a996553191fd45f7c7cdb2a9dd2d5501cb6b. O provedor de metadados Swift do REA estava indisponível. O [inventário complementar](rea-skydive-windows.md) descreve a leitura local dos tipos Swift e as lacunas de paridade.

A leitura estática das strings do executável encontrou DrawingScene, DrawingHostWindows, DrawingSurfaceWindows, DesktopDrawingPresenterWindows, DrawingInteractionWindows, drawing_id e annotations.clear. Há descrições de comandos geométricos com coordenadas, cor, largura e identificador. Isso sugere que o agente descreve uma cena e o aplicativo mantém os elementos gráficos. A imagem mostra uma grade sobre outro aplicativo. A análise não comprova o protocolo interno nem o mecanismo de entrada do Skydive.

### Implementação do Piloto

O modelo recebe a ação board da ferramenta desktop. O texto simples produz uma anotação à direita. Para uma cena, o campo text recebe draw: seguido de uma lista JSON. As posições usam o mesmo desktop virtual de 0 a 1000 da captura. Um pedido posterior pode enviar add: para manter os outros objetos e substituir ou remover um id. O aplicativo valida os dados antes de renderizar. Não executa scripts.

Exemplo de uma indicação seguida de uma correção e da remoção da seta

~~~text
draw:[{"action":"arrow","id":"seta","x":650,"y":340,"x2":810,"y2":170,"color":"#20B4ED"},{"action":"text","id":"legenda","x":550,"y":350,"text":"Clique aqui"}]
add:[{"action":"text","id":"legenda","x":550,"y":350,"text":"Salvar"}]
add:[{"action":"erase","id":"seta"}]
~~~

InkMark aceita text, label, line, arrow, box, rect, fill, platter, ellipse, arc e polyline. A camada usa UpdateLayeredWindow com transparência por pixel e não recebe foco. As anotações gerais deixam passar o mouse. O jogo usa uma área de clique com opacidade de 1/255 nas casas, responde localmente e aceita coordenadas pela barra. Esc fecha a camada em repouso. Durante uma tarefa, Esc primeiro interrompe a tarefa. O comando “limpar desenhos” remove a camada. Cada nova cena tem um X próprio. Clique no X para fechar o grupo ou arraste pelo X para movê-lo. O comando add: edita a cena mais recente. O Piloto conserva até oito quadros persistentes por vez e descarta o mais antigo ao atingir o limite. A indicação local por nome de controle continua temporária.

O ponteiro independente mantém coordenadas próprias. Os comandos de mouse usam a janela visível sob o ponto, sem mover o cursor físico. Ações nativas de acessibilidade ainda são preferíveis quando disponíveis. Aplicativos que dependem de entrada física, janelas cobertas, foco e teclado continuam limitados. Os modos em pixels reativam o mouse compartilhado. A captura padrão usa GDI para evitar abrir uma sessão WGC por imagem. PILOTO_GPU_CAPTURE=1 reativa o caminho anterior.

O teste --cursor-test exercita o cursor, o clique em outro processo, o jogo pela barra, a transparência, as coordenadas e a execução de uma cena. A escolha das formas por um modelo real depende do provedor e da captura.

## Escolhas e turnos

Peça “vamos jogar pedra, papel e tesoura”. O Piloto sorteia a jogada antes de exibir as alternativas. Clique no nome ou envie a palavra pela barra. Após 1,05 s aparecem as duas jogadas, o resultado e a opção de repetir. No jogo da velha, o Piloto espera uma casa válida, mostra o turno dele por 1,25 s e só então marca a resposta. Esses tempos são decisões do Piloto. Fechar o jogo cancela o temporizador.

Para uma pergunta criada pelo modelo, a ação board aceita o seguinte texto em uma etapa isolada.

~~~text
choose:{"question":"Qual planeta você quer conhecer?","options":["Vênus","Marte","Saturno"]}
~~~

O modelo recebe o índice a partir de 1 e o rótulo escolhido. A resposta é um dado da conversa e não autoriza operações. São aceitas de duas a seis opções distintas. O X cancela a pergunta. A conversa por voz pode encaminhar uma transcrição que corresponda a uma opção.

## Superfícies interativas geradas pelo modelo

Peça, por exemplo, “desenhe duas ilhas na tela, espere eu escolher uma e mostre três tesouros para eu escolher”. O modelo cria a arte, as regiões de entrada e as regras de cada etapa. O executável contém um interpretador de cenas e eventos. Jogo da velha e pedra, papel e tesoura também têm atalhos locais para pedidos simples. Variações que fogem desses atalhos podem usar o interpretador.

Uma ação board isolada pode receber o seguinte valor de text.

~~~text
interact:[
  {
    "marks":[
      {"action":"text","text":"Qual caminho?","x":700,"y":230},
      {"action":"text","text":"Floresta","x":710,"y":330},
      {"action":"text","text":"Rio","x":710,"y":430}
    ],
    "targets":[
      {"id":"Floresta","x":700,"y":310,"w":160,"h":80,"next":1},
      {"id":"Rio","x":700,"y":410,"w":160,"h":80}
    ]
  },
  {
    "marks":[{"action":"text","text":"Abrir o baú","x":710,"y":330}],
    "targets":[{"id":"Abrir o baú","x":700,"y":310,"w":190,"h":80}]
  }
]
~~~

- A primeira cena tem índice zero. Cada cena contém um desenho completo e áreas retangulares de entrada. As coordenadas de 0 a 1000 representam a área virtual dos monitores.
- Somente as regiões demarcadas e o X recebem cliques. O resto deixa o mouse passar. Um clique ou uma resposta pelo nome da região escolhe a opção. Arrastar pelo X move a superfície inteira.
- O campo opcional next troca de cena localmente. Cada transição exige um gesto. O histórico enviado contém até 32 identificadores recentes. Uma região sem next devolve o evento ao modelo, que decide a próxima etapa. No exemplo, Rio responde imediatamente ao modelo. Floresta abre uma segunda cena enquanto a chamada continua pendente.
- Na região de origem, o campo opcional drops associa o identificador da região de destino ao índice da cena seguinte. Por exemplo, `"drops":{"cesta":2}` salta para a terceira cena ao soltar sobre cesta. Se não houver destino correspondente, vale next ou o retorno ao modelo. Ao arrastar, o evento inclui origem, destino e identificação do alvo de soltura, se existir. Para movimentação contínua, use motion conforme descrito abaixo.
- O campo opcional carry na origem lista os identificadores de marcas que acompanham o arraste. Cada identificador precisa apontar para uma única marca e pertencer a uma única origem. Deixe o fundo e os destinos fora do grupo. Para cenas antigas com drops e sem carry, o Piloto seleciona as marcas contidas na origem. Com carry e sem drops, o modelo recebe o evento e decide como continuar.
- Durante uma resposta do modelo, a escolha fica destacada até a próxima ação ou o fim da tarefa. A superfície ignora respostas duplicadas. Fechar pelo X cancela a espera.
- Se o modelo enviar outro interact: enquanto a cena anterior aguarda resposta, o Piloto reutiliza a mesma janela na mesma posição. O placar, o número da jogada e as últimas 32 escolhas acompanham a partida entre chamadas. As regiões de clique pertencem à nova cena. O modelo continua responsável pelas regras e pela estratégia. A nova arte substitui a anterior por completo. Preserve as coordenadas, a forma, as cores e os textos dos elementos que devem continuar visíveis. A comparação ignora o identificador e verifica inclusive os pontos e a pressão das linhas livres. Os corpos com física reiniciam na posição indicada para a nova cena.
- O limite é de 32.000 caracteres por interação, 24 cenas, 64 marcas e 64 regiões sem sobreposição por cena. Os nomes das regiões precisam ser distintos após normalização da fala. Somente os objetos declarativos aceitos pelo validador são desenhados. O evento não autoriza ações no computador.
- A duração de uma partida depende dos limites de turnos e de tempo do provedor. O histórico da partida fica em memória até o fim da tarefa. Para guardá-lo, salve a partida antes de fechar.

## Arrastar uma peça

[DemonstrarArraste.cmd](../DemonstrarArraste.cmd) abre [uma cena local](arraste.json) sobre o monitor do mouse. Espere a caneta terminar, segure o centro da estrela e leve-a até um dos planetas. Solte e depois arraste para o outro. O X encerra a demonstração. A arte foi gerada pelo modelo no teste de interação. As mudanças de etapa, o título e a repetição foram acrescentados ao JSON para funcionar sem conexão.

Exemplo de uma origem que leva junto a forma e o texto.

~~~json
{"id":"ficha","x":100,"y":400,"w":140,"h":130,"carry":["circulo","letra"],"drops":{"cesta":1}}
~~~

O arraste começa com um deslocamento de pelo menos cinco pixels em um eixo. O desenho acompanha o ponto da pegada. A posição do mouse ao soltar determina o destino. Se o Windows interromper a captura, as marcas voltam à origem sem registrar jogada. Se as coordenadas resultantes saírem do intervalo permitido, a prévia volta à posição anterior e o evento informa a soltura. A cena seguinte pode encaixar a peça em uma posição definida nas marcas. Durante o arraste, a interação ignora escolhas por nome. Somente o conteúdo criado pelo Piloto é movimentado.

## Movimento local

A [cena de exemplo](movimento.json) é o conteúdo de interact: sem o prefixo. A propriedade motion delimita uma área x, y, w, h em coordenadas de 0 a 1000. Os botões ficam fora dessa área. Em cada corpo, x e y são o centro na mesma escala global e size é o diâmetro em pixels. As marcas do corpo usam um sistema local de 0 a 1000. Na abertura, a caneta desenha as marcas do cenário e, em seguida, as de cada corpo, na ordem da lista. O relógio começa no fim da apresentação e não acumula gravidade durante o desenho. Cada corpo mantém a imagem concluída e se desloca como uma unidade. O X também encerra a cena durante o desenho. Cada corpo aceita até 16 marcas. Há no máximo 12 corpos por cena.

O simulador usa passos de 1/240 s e integração de Euler semi-implícita. A cada passo, a aceleração é a gravidade mais a atração pela posição inicial menos o amortecimento proporcional à velocidade. A nova velocidade determina a posição. A interface solicita atualizações a cada 16 ms e mede o tempo real decorrido. Cada atualização processa até 100 ms para evitar saltos depois de suspender o PC. Não há promessa de 60 quadros por segundo.

| Parâmetro | Unidade e limites |
|---|---|
| vx, vy | Velocidade inicial em pixels por segundo, de −1500 a 1500 por eixo. O módulo da velocidade integrada é limitado a 1500. |
| gravity | Aceleração vertical em pixels por segundo ao quadrado, de −5000 a 5000. Valores positivos apontam para baixo. |
| spring | Atração pela posição inicial em s⁻², de 0 a 500. |
| damping | Amortecimento em s⁻¹, de 0 a 60. |
| bounce | Restituição de 0 a 1. Zero remove a componente normal da velocidade no impacto e um preserva essa componente em colisões ideais. |
| size | Diâmetro entre 20 e 320 pixels. |

O usuário pode agarrar um objeto pelos pixels pintados e lançá-lo. As colisões usam discos de mesma massa, independentemente do formato desenhado. Há colisões entre discos e com as bordas do retângulo. O modelo não recebe uma chamada a cada contato. As limitações incluem ausência de rotação física, malhas, atrito tangencial, colisão contra os desenhos estáticos e detecção contínua exata entre dois passos. O X encerra a cena. Ao mudar de etapa, os objetos anteriores são descartados.

## Respostas por voz

Com o Whisper local instalado e o idioma configurado, o modo de áudio do cliente pode receber respostas sem interromper a chamada que espera a escolha. Experimente “eu escolho a segunda opção” em uma lista, “eu escolho a floresta” em um alvo chamado Floresta, “tesoura” ou “minha jogada é B dois”. Em cenas livres use o nome do alvo. O Piloto descarta transcrições que chegam após um clique ter encerrado a vez. “Feche o quadro” durante uma pergunta fecha apenas a pergunta. O reconhecimento de uma opção não concede aprovação para outras ações.

## Escrever enquanto o ChatGPT responde

Com a conexão ChatGPT, peça “Escreva na tela uma lista de seis dicas para aprender a desenhar”. Para outro tipo de conteúdo use “Escreva ao vivo na tela” seguido da instrução. A escrita ao vivo aceita solicitações digitadas e fala já transcrita em texto antes do envio. O fluxo normal de imagem da conexão continua ativo. Nesse pedido, o Piloto exibe a resposta em texto simples e recusa chamadas a ferramentas. Para mostrar literalmente o que você escreveu, inclusive sem conexão, use “Quadro: reunião às 14h” ou “Escreva na tela: reunião às 14h”.

Durante uma pausa entre atualizações, a ponta fica sobre o último ponto por 340 ms e desaparece nos 160 ms seguintes. Quando chegam mais pontos nesse intervalo, a caneta retoma da última posição com a opacidade atual. Para começar outra forma, ela atravessa o espaço sem deixar tinta. Em pausas mais longas, a ponta desaparece e reaparece ao retomar. A tinta permanece no quadro.

A caneta reúne palavras enquanto o modelo responde. Se a escrita estiver atrasada, o próximo trecho incorpora o texto pendente. A última mensagem confirma o texto final. O modelo recebe a orientação de usar até 420 caracteres. A camada exibe no máximo 1200 unidades UTF-16 e reticências. A área disponível pode limitar a quantidade de linhas visíveis. O quadro abre à direita, pode ser movido pelo X e aceita edição após a escrita. Fechar a nota dispensa o desenho daquela resposta. Esc cancela o pedido em andamento.

## Desenhar enquanto o ChatGPT gera as formas

Peça “Desenhe na tela um farol à beira-mar à noite, com feixe de luz, lua, ondas e duas estrelas” ou “Desenhe na tela em tempo real um fluxograma com três etapas”. Use o ChatGPT com o pedido digitado ou transcrito localmente. Para criar opções clicáveis, inclua “interativo” ou “botões” no pedido ao vivo.

Em pedidos de desenho novo, indique “na tela”, “na minha tela”, “no quadro” ou “no desktop”. Também é possível pedir “ao vivo” explicitamente. O reconhecimento usa frases em português. Pedidos de localização de arquivos, edições e ações em outros aplicativos precisam das ferramentas do fluxo comum.

A primeira forma completa inicia a caneta. Para linhas livres (polyline), se o modelo informar a ação antes das coordenadas, dois pares válidos já permitem começar. Os próximos pontos estendem a linha. Se mudar o traço anterior ou o estilo, o Piloto redesenha a forma. [Reproduzir a onda](../DemonstrarOnda.cmd) mostra as dez etapas de uma resposta real com o relógio local da caneta.

As formas seguintes entram em ordem no mesmo quadro. Durante um traço, o Piloto guarda a versão mais recente da cena para a próxima atualização. A mensagem final confirma ou corrige a prévia. O X dispensa apenas o desenho atual. Esc cancela o pedido. A edição manual fica disponível ao terminar.

Esse fluxo admite até 64 formas, sem remoções nem identificadores repetidos, e até 65.536 unidades de texto UTF-16 na mensagem. Uma mensagem final inválida descarta a prévia. Chamadas a ferramentas ficam desativadas nesse modo. O fluxo comum de comandos continua aguardando as instruções completas.

[A reprodução local](../DemonstrarFarol.cmd) usa as [64 formas do ensaio com o modelo](farol.json). A duração nominal de 15 segundos da reprodução é independente da rede. O modelo recebeu uma imagem sintética uniforme e escolheu um fundo azul-marinho para a noite.

## Pausar e retomar a última partida

Durante sua vez em uma atividade interativa de painel único criada pelo agente, digite **pausar partida**. O Piloto grava uma cópia local e fecha a atividade. Para continuar, digite **retomar última partida** ou escolha **Retomar última partida** no menu do ícone do Piloto junto ao relógio do Windows. A retomada usa as etapas locais salvas, sem pedir uma nova resposta ao modelo.

Para que o Piloto também salve enquanto você joga, digite **lembrar partidas**. O salvamento automático começa desligado. Ao sair do aplicativo com uma partida pendente, a cópia fica disponível para a próxima abertura. O X da atividade descarta a partida em andamento. Digite **esquecer partidas** para desativar a opção e remover a cópia local. Isso mantém os arquivos exportados manualmente.

Há espaço para uma partida. A próxima gravação substitui a anterior. O arquivo local pode conter textos, respostas, traços, histórico de escolhas, peças, tempo restante, sorteios e pontuação. O Piloto omite o campo do pedido original. Os dados ficam em JSON no diretório de preferências. O recurso não se aplica aos jogos integrados, aos painéis simultâneos ou a tarefas de controle do computador. Para escolher um arquivo ou continuar com o modelo, use o fluxo manual abaixo.

## Salvar e retomar uma partida

1. Em um quadro interativo gerado pelo agente, espere sua vez. Clique com o botão direito no X ou digite “salvar partida” na barra.
2. Escolha um arquivo `.pilotopartida`. Salvar mantém a partida aberta. O clique esquerdo no X continua fechando o quadro.
3. Com a barra livre, digite “retomar partida” e escolha o arquivo. Se o ChatGPT estiver configurado, escolha se deseja continuar online. A opção padrão é local.

O arquivo é JSON legível e pode conter o pedido original, as cenas declaradas, os textos, a posição relativa, o turno, o placar, até 32 escolhas e os traços da área de desenho. Guarde-o como um documento pessoal. O limite é 1 MB. O arquivo não guarda capturas, áudio, credenciais ou a conversa completa.

No modo local, o Piloto percorre as etapas já presentes no arquivo até a primeira escolha que precisaria do modelo. Para gerar novas etapas, escolha continuar com o ChatGPT. Depois da sua jogada, ele recebe o pedido disponível, a cena salva, o histórico e o evento em texto, sem nova captura. As respostas seguintes podem mudar. O movimento físico volta do ponto salvo. Arquivos antigos sem dados do movimento continuam abrindo nas condições iniciais da cena. Os atalhos locais de jogo da velha e pedra, papel e tesoura usam janelas próprias e ainda não têm essa opção.

## Pontos e turnos

[Abrir a caça ao tesouro](../DemonstrarTesouros.cmd). Escolha um tesouro por turno. A partida dura três turnos e funciona sem conexão. Esta amostra usa as [três cenas](tesouros.json) de uma partida gerada pelo ChatGPT, ligadas por transições locais. Removi as legendas que mencionavam as escolhas específicas do teste para permitir outras jogadas.

Para uma partida nova, peça “Crie um jogo interativo na tela com três turnos de caça ao tesouro. Invente três opções por turno, mostre o valor de cada uma e some meus pontos. Espere meu clique antes de criar o próximo turno”.

Inclua `{score}` e `{turn}` nos textos. O contador começa em 1. Cada escolha aceita ou acerto em uma zona avança uma jogada. O valor inteiro de `points` do alvo ou da zona é somado uma vez, inclusive quando negativo. O placar muda enquanto o Piloto aguarda o próximo desenho. O histórico enviado ao modelo contém no máximo 32 eventos anteriores, além do evento atual. O total independe desse limite. O resultado mostra a soma local. “Outra rodada” reinicia a contagem.

## Abrir uma interação enquanto o ChatGPT a desenha

Experimente “Crie na minha tela um menu interativo com três destinos de viagem. Quero escolher clicando em Praia, Serra ou Cidade”. A caneta começa a desenhar as formas completas da primeira etapa enquanto a resposta chega. Aguarde o aviso de que é sua vez. Durante a prévia, o Piloto descarta cliques sobre o texto, as formas preenchidas, os traços e o interior de botões pequenos. O ponteiro de espera indica essa área. As regiões vazias e o interior de molduras grandes continuam disponíveis para os aplicativos de trás. Antes de receber o desenho, o Piloto não conhece as posições de futuros botões. O X continua disponível durante a escrita. Os alvos ficam ativos na mesma janela depois que o Piloto valida todas as etapas e conclui o desenho inicial. A física também só começa depois da validação.

O Piloto usa o formato interact com limite de 32.000 caracteres incluindo o prefixo. As transições com next acontecem localmente. Enquanto a próxima etapa é desenhada, os alvos anteriores e os novos ficam protegidos contra cliques antecipados. Quando a escolha não indica uma etapa local, o Piloto envia o evento em texto ao ChatGPT na mesma conversa. O modelo pode gerar outra cena de acordo com a escolha ou encerrar com um resultado escrito. As opções da nova etapa só respondem depois que o desenho inteiro passa pela validação. A prévia mantém contornos anteriores que ainda podem fazer parte do desenho. Ao terminar, o Piloto escreve o resultado sobre a área das opções. Clique em “Outra rodada” ou responda “Sim” para pedir uma nova cena ao modelo. “Concluir” ou “Não” encerra a interação. O Piloto limita o texto ao espaço disponível e usa reticências quando necessário. Essa etapa não envia outra captura de tela e recusa chamadas a ferramentas. Para encerrar durante a atividade, clique no X ou pressione Esc.

Experimente “Crie um menu interativo na tela para planejar uma viagem. Primeiro pergunte o destino. Depois do meu clique, invente três passeios próprios daquele lugar. Espere minha escolha e escreva o resultado”. O modelo cria as opções a partir da resposta anterior. O tempo de espera depende da conexão e do modelo.

[Abrir a demonstração de viagem](../DemonstrarViagem.cmd). A reprodução local mostra as [49 formas geradas pelo modelo](viagem.json), aguarda um clique e escreve a escolha com a caneta. A demonstração funciona sem conexão e repete o mesmo menu a cada rodada. O vídeo exportado ilustra a escolha de Serra.

## Legendas escritas por partes

Peça “Desenhe na tela uma legenda azul com seis versos sobre o céu estrelado”. A caneta pode começar uma marca de texto antes de a frase terminar, desde que o modelo já tenha enviado a ação, a posição e palavras completas separadas por espaços. Se as coordenadas vierem depois da frase, a caneta aguarda a marca completa. Uma resposta final inválida descarta a prévia. As opções da cena continuam bloqueadas até a validação.

A ponta faz o retorno de linha sem deixar um traço entre as palavras. As letras são reveladas na fonte final. [Abrir a demonstração](../DemonstrarLegenda.cmd) reproduz as três atualizações do [poema](poema.json).

## Velocidade da caneta

Peça “Desenhe na tela duas estrelas iguais. Faça a dourada bem devagar e a azul bem rápido”. [Abrir a demonstração](../DemonstrarRitmo.cmd) reproduz a [resposta salva](ritmo.json) sem conexão.

O campo opcional `speed` de cada marca aceita de 0,25 a 4. O valor padrão é 1. Ele muda o tempo de desenho e de escrita. O modelo pode escolher a velocidade para cada objeto. Para um traço enviado por partes, informe a velocidade antes dos pontos. A caneta reduz a velocidade perto de mudanças de direção e recupera o ritmo nas retas. O contorno final permanece nas coordenadas solicitadas. Os limites de duração da prévia e da cena podem abreviar traços muito lentos.

## Caneta progressiva

O Piloto anima automaticamente os comandos draw: e add:. O modelo envia a geometria e o cliente percorre cada contorno na ordem recebida. Os segmentos usam a distância acumulada em pixels, com aceleração e desaceleração. O preenchimento e a ponta das setas entram ao terminar o contorno. Em textos, a caneta revela os caracteres na posição da fonte final, sem simular caligrafia.

Abra [a demonstração de escrita](../DemonstrarEscrita.cmd) para ver a caneta acrescentar itens a uma lista. Para ampliar um texto, envie a marca com o mesmo identificador, posição e estilo, mantendo o início do texto anterior. O Piloto anima apenas os caracteres acrescentados. Quando a frase cresce além da margem, a distribuição das palavras acompanha o layout final. Alterar a fonte, a posição ou o começo da frase provoca uma nova escrita. A divisão considera acentos combinados e as quebras de linha. A direção da ponta usa uma heurística para letras hebraicas e árabes.

```text
draw:[{"action":"text","id":"lista","text":"1. Revisar","x":550,"y":250}]
add:[{"action":"text","id":"lista","text":"1. Revisar\n2. Enviar","x":550,"y":250}]
```

A animação usa o relógio local, um deslocamento de 75 a 420 ms entre marcas conforme a distância em pixels e duração nominal máxima de 15 s por grupo. O tempo real pode aumentar quando há atrasos de renderização. A tarefa aguarda o último quadro. O X fica ancorado ao limite do desenho final e permite fechar durante a animação. Ao cancelar uma adição pelo agente, o desenho anterior é restaurado. Uma alteração por identificador mantém os elementos anteriores que não foram substituídos.

Ao abrir uma interação, o Piloto desenha até mesmo uma única marca antes de ativar os alvos. Ao mudar de etapa com next, drops ou uma zona de movimento, o Piloto compara a nova composição com a anterior. As marcas idênticas permanecem no quadro e a caneta percorre as novas ou alteradas. O tempo de desenho previsto para a atualização é limitado a 2,5 s. Nas indicações temporárias, a caneta percorre a linha ou a borda da caixa antes de revelar a legenda. Em uma sequência de indicações do modelo, cada uma aguarda a anterior. O X permite dispensar uma indicação individual durante o traçado. As notas simples e as opções de choose: são escritas progressivamente. A pergunta continua aberta até você responder ou fechar.

No jogo da velha, a caneta traça a grade e escreve as coordenadas em cerca de 2,45 s. Se você já souber a casa, pode adiantar a primeira jogada. A cada lance a caneta desenha apenas a peça nova e a mensagem da vez. A resposta começa cerca de 1,25 s depois da sua jogada. Aguarde o fim do O para jogar novamente.

Em pedra, papel e tesoura, as três opções aparecem em cerca de 1,55 s. Ao escolher, você vê sua jogada antes de o Piloto revelar a dele. A linha com sua escolha permanece no lugar durante a revelação. A rodada seguinte depende de um novo comando ou clique. O X permanece fixo durante cada animação. Fechar o desenho interrompe a animação.

O modo --pen-demo --export-turns gera em obj/turn-frames uma prévia a 30 quadros por segundo da abertura do tabuleiro, de um par de jogadas e das opções do segundo jogo. A prévia usa fundo liso e uma partida simulada com o mesmo renderizador do aplicativo.

[DemonstrarCaneta.cmd](../DemonstrarCaneta.cmd) usa o desenho local [caneta.json](caneta.json) no monitor do mouse. O modo --pen-demo --verify-pen termina sozinho após o último quadro. O modo --pen-demo --export-frames gera quadros do mesmo renderizador em fundo escuro a 30 amostras por segundo, sem capturar a área de trabalho.

## Como editar e guardar desenhos

1. Abra [a amostra das sete canetas](../DemonstrarPinceis.cmd) ou peça ao Piloto para desenhar sobre a tela. Aguarde o último traço.
2. Clique **com o botão direito no X** do desenho para editar. O botão esquerdo fecha o grupo. Durante a edição a área tracejada recebe os cliques.
3. Clique com o botão direito dentro dessa área para escolher uma caneta, cor ou a borracha de objetos. Em Selecionar e mover, arraste uma forma, use Ctrl com cliques ou arraste um retângulo a partir de um espaço vazio. O menu permite copiar, recortar, colar, excluir e mudar a escala da seleção ou do conjunto. A cópia e o histórico de até 32 alterações valem dentro da edição atual.
4. Use **Salvar quadro…** para escolher um arquivo local. Concluir ou Esc encerra a edição mantendo o resultado na tela. Para reabrir, digite **abrir quadro salvo** na barra livre do Piloto e selecione o arquivo.

O arquivo .pilotoquadro contém título, deslocamento relativo e marcas vetoriais, incluindo os textos desenhados. Não guarda pixels dos aplicativos, eventos ou comandos. Limites de 4 MB, 128 marcas e 16 mil caracteres por quadro. A edição é para desenhos estáticos. Os controles dos jogos continuam reservados para jogar.

Em polyline, tool pode ser pen (caneta), pen2 (marca-texto), pen3 (pincel), pen4 (lápis), pen5 (caligrafia), pen6 (néon) ou pen7 (pontilhado). O campo opcional pressure recebe um valor entre 0 e 1 por ponto. Caneta, pincel, lápis e caligrafia variam a espessura com essa amostra. No desenho manual, o Piloto estima a pressão pela velocidade e limita cada traço a 256 pontos. Veja [as amostras](canetas.json). A ponta aparece e desaparece gradualmente. Entre traços, a posição de partida é calculada pelo fim da geometria mesmo quando há atraso de renderização.

## Continuar um desenho depois de uma edição

Ao compartilhar as indicações de controles com uma captura completa, o Piloto inclui na observação do modelo as últimas oito ações manuais de mover, editar e fechar desenhos, além de um resumo dos quadros vetoriais ainda abertos. Para cada quadro, envia o número e a versão, o deslocamento, a contagem de formas e os tipos e limites das primeiras 32. O resumo omite os textos, os identificadores originais e os títulos. O conteúdo visível na própria imagem continua sujeito às configurações de captura. Não há envio desse resumo em capturas com zoom.

Um exemplo de alteração é `add@2.3:[{"action":"erase","id":"#1"}]`. Ele retira a primeira forma do quadro 2, versão 3. Todas as referências numéricas de um lote pertencem à mesma versão. As coordenadas são locais ao quadro, de 0 a 1000. Subtraia o deslocamento informado da posição desejada na tela. Ao receber um endereço antigo ou de um quadro em edição, o Piloto recusa a mudança. O comando simples `add:` continua apontando para o quadro mais recente, sem essa garantia de versão.

O histórico fica na memória do processo. Ele não inicia uma chamada ao modelo por conta própria. A atualização depende de uma nova captura compartilhada.

## Responder com um desenho

Peça ao Piloto “Vamos brincar de adivinhar desenhos. Quero desenhar à mão livre e você adivinha quando eu enviar”. A área azul recebe os traços. O botão direito desfaz o último. Desfazer e Limpar também podem aparecer como botões. Enviar conclui sua vez e o X cancela a interação. Para experimentar os controles sem modelo, abra [a demonstração local](../DemonstrarDesenhoLivre.cmd). Nela, Enviar apenas encerra a demonstração.

A [cena de exemplo](desenhe.json) usa uma etapa de interact com um alvo de tipo kind igual a sketch (mínimo 100 × 100 em coordenadas normalizadas), outro submit e os opcionais undo e clear. Todos têm id e retângulo. Não combine esses controles com next, drops ou alvos comuns na mesma etapa. Há até 32 traços. O botão de envio só conclui a vez quando há tinta e o ponteiro foi solto. Os alvos também respondem aos respectivos nomes pelo canal de comandos.

O Piloto mantém os traços locais até o envio da resposta. Ao enviar, o resultado da ferramenta inclui os caminhos em coordenadas do quadro de 0 a 1000, com até 96 pontos por traço e 512 no conjunto. A redução preserva os extremos e prioriza as curvas. O desenho aparece sobre o desktop e pode ficar visível nas capturas de tela de uma sessão em andamento. A área não deve ser usada para assinaturas ou dados sigilosos.

## Alvos físicos, placar e rodadas

Abra [a demonstração de alvos](../DemonstrarAlvos.cmd). Arraste a esfera para o centro de um alvo e solte, ou lance na direção dele. O alvo verde soma um ponto e o laranja soma três. Há três disposições alternadas. Concluir encerra a partida. Essa demonstração roda localmente com o mesmo interpretador usado para as cenas criadas pelo modelo.

Para gerar uma atividade nova, peça “Desenhe uma bola e dois alvos valendo 2 e 7 pontos. Espere eu soltar a bola e diga quantos pontos fiz”. O [exemplo completo](alvos.json) mostra a estrutura no formato interact.

Cada etapa admite até 24 regiões em motion.zones. Cada uma contém id único, body igual ao identificador do corpo, x, y, w e h dentro da arena, e opcionalmente next e points. A arte dos alvos fica em marks. O movimento anterior à primeira soltura, o arraste e a perda de captura não pontuam. Quando o centro do corpo solto entra na região, o primeiro contato do passo decide o resultado. Em caso de empate, vence a ordem de declaração. A detecção usa o segmento percorrido pelo centro a cada passo de física.

Por padrão, com next, a próxima cena inicia localmente com os corpos nas posições iniciais e o placar acumulado. Sem next, a interação termina e o modelo recebe o evento, os centros finais, o histórico de até 32 transições e a pontuação. Botões comuns também aceitam points. Use valores inteiros de −1000 a 1000 e escreva {score} na marca de texto do placar. A soma vale para a interação atual. Um novo comando interact inicia em zero. Não combine regiões físicas de conclusão com entrada de desenho livre na mesma etapa.

## Salvar uma cena em movimento

Abra a [demonstração de física](../DemonstrarFisica.cmd), solte uma peça e clique com o botão direito no X. O Piloto pausa o movimento enquanto a janela de salvar estiver aberta. Quando você confirma ou cancela, o relógio continua sem somar o tempo do diálogo. Uma peça que ainda está sendo arrastada precisa ser solta antes de salvar.

Ao retomar, a caneta desenha os objetos na posição salva. Depois começa a simulação com as velocidades anteriores. A mola mantém a âncora original. Se o tamanho da área de trabalho mudou, o Piloto ajusta as coordenadas dos centros proporcionalmente e limita cada peça às paredes. O diâmetro em pixels e a velocidade em pixels por segundo são mantidos. Se o diâmetro não couber na nova arena, a cena não abre. Uma zona só volta a pontuar depois de um novo lançamento.

## Alterar a física sem interromper o movimento

Abra [a demonstração de gravidade](../DemonstrarGravidade.cmd). Clique em Ligar gravidade e depois em Desligar gravidade. A esfera continua se movendo enquanto a caneta escreve as instruções. Desligar a gravidade remove a aceleração vertical e preserva a velocidade já adquirida. Arraste a esfera para testar outra trajetória. Clique em Concluir ou no X para sair.

O [exemplo em JSON](gravidade.json) foi gerado pelo modelo gpt-6.3-astra sobre uma tela sintética. Ele usa `"resume": true` no objeto motion da etapa de destino. Use os mesmos identificadores e diâmetros em todas as etapas que compartilham as peças. O Piloto mantém as janelas das peças, as posições e as velocidades. Os parâmetros de força, as zonas, a arte e os limites passam a ser os da nova etapa. Os campos x e y continuam definindo a âncora da mola. Uma arena menor limita as posições às novas paredes. Se faltar uma peça, mudar um diâmetro ou não houver uma cena anterior, a arena começa nas posições iniciais.

A mudança de etapa encerra o gesto anterior. Aguarde a caneta terminar para iniciar outro arraste. A zona só pontua depois de uma nova soltura. Durante a espera por uma resposta do modelo, as peças ficam visíveis e paradas. A próxima interação pode retomar o movimento se reutilizar o quadro e os mesmos corpos.

## Preencher um campo enquanto você usa outra janela

No modo independente, deixe o campo visível e peça, por exemplo, “Preencha o campo Nome da janela à direita com Ana, sem mudar meu foco”. A ferramenta set_value com coordenadas substitui o valor inteiro. O Piloto verifica a identidade do processo, a janela, o controle e a posição na tela. Quando há revisão, a proposta mostra o aplicativo de destino, o nome do campo, o valor e o recorte. Se o campo mudar de posição ou ficar coberto, o Piloto interrompe a operação.

A gravação em segundo plano é para caixas Edit padrão e Windows Forms compatíveis com nome acessível. Campos de senha, controles somente leitura e gerenciadores de senhas são excluídos nessa rota. Aplicativos com controles personalizados podem recusar a escrita. Para páginas web, prefira a integração de navegador. Digitação, colagem e atalhos globais ainda usam o foco do Windows. Se a última janela clicada pelo agente ou vinculada pelo preenchimento estiver fora de foco, o Piloto bloqueia essas teclas na solicitação atual.

## Apontar para um arquivo em outra janela

Com a lista de arquivos visível, digite “Me mostra onde está o arquivo Relatorio.pdf?” na barra. O Piloto procura primeiro na janela ativa. Sem correspondência, ele consulta outras janelas com partes visíveis por meio da acessibilidade local do Windows. Nomes de itens de lista podem ser reconhecidos mesmo se você omitir o acento ou a extensão. Se houver dois nomes parecidos, use o nome completo. “Aponte para o botão Salvar” também considera o tipo do controle.

Quando a localização local é confirmada, a caneta revela uma legenda e desenha a seta em direção ao alvo em 0,65 a 1,2 segundo. O X fica disponível desde o início. Ela acompanha o deslocamento da janela e desaparece se o ponto for encoberto, a janela for minimizada ou seu tamanho mudar. Ao arrastar a indicação pelo X, você passa a posicioná-la manualmente. A duração é de sete segundos desde a indicação mais recente. Em listas e árvores compatíveis com a acessibilidade do Windows, a seta acompanha a linha durante a rolagem enquanto o controle mantém a identidade e o nome do item. Se o item sair de vista ou deixar de ser reconhecido, peça uma nova indicação. Uma mudança rápida pode levar um instante para aparecer.

Se a acessibilidade não localizar o nome, o Piloto também procura uma linha visível de texto por OCR local. Por exemplo, “Piloto, me mostra com uma seta onde está o arquivo Atlas ponto pdf?” procura Atlas.pdf. O reconhecimento aceita variações de acentuação. Use a extensão completa para textos pintados em imagens, documentos e aplicativos sem controles acessíveis.

O Tesseract trata texto claro ou escuro numa imagem de até quatro megapixels. Se a leitura falhar ou tiver baixa confiança, o Piloto tenta o OCR do Windows, quando instalado. Um resultado fraco precisa ser confirmado na mesma região. A busca descarta linhas duplicadas identificadas pelo leitor e confere novamente os pixels antes de mostrar a seta. Para manter as letras legíveis, a ponta fica do lado de fora do nome.

O modo visual acompanha o deslocamento da janela, mas não identifica o item após uma rolagem. Quando os pixels mudam, a indicação fecha. Uma animação ou mudança de cor no texto pode fechar a seta também. Nomes pequenos, cortados ou misturados a outros dados na mesma linha podem não ser identificados. A indicação não abre o arquivo nem pesquisa o conteúdo do disco. Quando a busca local falha, o modelo configurado ainda pode usar a captura de tela conforme as opções da sessão.

## Figuras independentes

Experimente pedir “Desenhe duas estrelas, uma dourada bem devagar e outra azul bem rápido. Escreva uma legenda embaixo de cada uma. Quero mover e fechar cada estrela com sua legenda separadamente.” Para ver um exemplo local, abra DemonstrarRitmo.cmd.

Durante a geração, o X cancela o desenho em andamento. Ao terminar, cada grupo recebe um X. Clique para remover o grupo, arraste pelo X para mover ou use o botão direito para editar o quadro inteiro. No editor o X é do quadro inteiro. Ao sair do editor, os controles separados voltam.

Em draw, o campo opcional group identifica as marcas de uma mesma figura dentro do quadro. Use o mesmo nome curto em cada traço e legenda da figura. Ao concluir o desenho, o Piloto agrupa os traços próximos e associa cada bloco de texto à figura mais próxima quando a distância é pequena. Um traço longo pode unir regiões e uma legenda distante pode ganhar um X próprio. Os grupos permanecem ao mover, salvar e reabrir o desenho.

Para corrigir uma associação, clique com o botão direito no X. Selecione objetos com Ctrl e clique ou arraste uma área de seleção. Abra o menu com o botão direito dentro da área de edição e escolha **Um X para a seleção** ou **Um X por objeto selecionado**. Finalize em **Concluir edição**. Uma cópia colada ganha controles independentes.

As cenas interativas mantêm um controle único para preservar as áreas clicáveis.

## Animação por trajetória

Abra DemonstrarVoo.cmd para reproduzir uma cena gerada pelo modelo. O Piloto desenha o título, a moldura, o botão e o avião de papel. Em seguida o avião percorre um oito a cada oito segundos. Use Concluir ou o X para encerrar. A demonstração usa docs/voo.json e funciona offline.

Um pedido para o modelo pode ser “Crie na tela uma animação de duas estrelas seguindo percursos diferentes. Faça uma ir e voltar devagar e a outra completar uma volta a cada três segundos.”

Cada corpo em motion.bodies pode receber track. Os pontos são centros absolutos na escala global de 0 a 1000 dentro da área de movimento. O percurso começa no x e y do corpo. Cada trecho ocupa uma fração igual do tempo. O exemplo abaixo acrescenta dois destinos.

```json
{"points":[[640,320],[720,530]],"ms":3000,"mode":"alternate","ease":true}
```

- loop fecha o caminho de volta ao ponto inicial. É o padrão.
- alternate inverte o sentido após cada percurso.
- once para no último ponto.
- ease suaviza a partida e a chegada em cada segmento.
- O limite é de 1 a 128 pontos e 250 a 120000 milissegundos por percurso.

A orientação fica fixa por padrão. Para seguir a trajetória com o nariz do avião, use track.facing com a direção original do desenho em graus no sentido horário a partir da direita. Use 0 para a direita e -90 para cima. Para girar em torno do próprio centro, use track.turns com um inteiro entre -12 e 12 voltas por percurso. Valores negativos giram no sentido anti-horário. Você pode combinar os dois efeitos.

A caneta desenha o objeto já orientado. A direção é calculada em pixels na tela atual e muda gradualmente nas curvas. O objeto mantém o tamanho original. O centro é limitado para caber na área. Por padrão os cliques atravessam os objetos com trajetória. Para arrastar, lançar, pontuar por zona ou usar colisões, use um corpo físico sem track. Os dois tipos podem coexistir. Salvar uma partida preserva a fase da animação e motion.resume mantém a fração percorrida ao alterar a duração.

## Alvos em movimento

Abra DemonstrarBolas.cmd. Clique na bola azul ou verde enquanto ela cruza a tela. O exemplo reproduz a cena do modelo em docs/bolas.json e mostra a escolha localmente. Na barra do Piloto, experimente pedir “Crie na tela duas bolas coloridas indo e voltando. Quero clicar em uma delas e ouvir qual escolhi.”

O modelo pode adicionar `"tap":{}` a um corpo em motion.bodies. A área de clique acompanha os pixels pintados do objeto. Espaços transparentes deixam passar o mouse. Use um desenho preenchido para facilitar a escolha. Pressionar pausa o objeto. Soltar no mesmo lugar confirma. Arrastar cinco pixels ou perder a captura cancela. Na sessão interativa, o nome do objeto também é uma resposta válida pela barra.

O campo tap substitui o arraste e o lançamento daquele objeto. Cada nome precisa ser distinto dos outros alvos. Em `"tap":{"next":1,"points":3}`, o clique vale três pontos e leva ao segundo estado local. Sem next, o Piloto envia a escolha e as posições finais ao modelo. Um objeto sem tap continua seguindo as regras anteriores.

## Rótulos de botões

O Piloto mede o contorno das letras em pixels antes de desenhar o rótulo. Em botões com borda ou fundo, o centro visual tem prioridade sobre a área extra de clique. Em alvos de texto simples, o centro é o da área clicável. Cartões com ilustração acima da legenda preservam uma faixa inferior para o texto. Elementos arrastáveis e regiões de desenho mantêm o posicionamento original.

Um botão com um único rótulo pode ajustar o tamanho da fonte e usar várias linhas centralizadas. Se o texto não couber mesmo com fonte de 10 pixels, a exibição usa reticências e preserva o identificador original da escolha. Para fundos compactos já recebidos na prévia, a caneta espera o fim da marca de texto antes de escrever as letras. Em botões compactos com duas a quatro linhas distintas, o Piloto centraliza o conjunto e preserva a cor e o tamanho relativo de cada linha. Para isso, o fundo deve vir antes dos textos e as marcas de título e subtítulo devem ser consecutivas. O Piloto preserva a disposição original de rótulos lado a lado ou de composições sem altura suficiente. A prévia pode mudar quando a área de clique chega depois do texto e ainda não havia uma borda visível.

O comando de teste --pen-demo --export-buttons exporta obj/botoes.png com os botões de gravidade, voo, bolas e exemplos de títulos e subtítulos. O teste --writing-live --cards pede duas rodadas ao modelo em uma tela sintética. Ele compara o centro do conjunto com a área clicável e verifica se existe espaço entre as linhas.

## Contorno e confirmação de botões

Quando a posição e o tamanho de uma marca ellipse, platter, fill, rect ou box correspondem ao alvo, o Piloto usa o contorno para o destaque e o clique. A tolerância é uma unidade na escala de 0 a 1000 em cada coordenada e dimensão. Uma margem transparente de um botão arredondado deixa o mouse passar. A proteção de cliques prematuros permanece retangular durante o desenho.

O clique normal precisa começar e terminar no mesmo botão. Arrastar para fora e soltar cancela a escolha. As origens de arraste com carry ou drops conservam a área retangular e podem receber uma soltura em outro lugar. Um alvo de texto sem fundo explícito conserva a indicação retangular de área clicável.

## Fundo de texto

Abra DemonstrarLembretes.cmd ou peça “Escreva na tela com fundo azul escuro um lembrete de duas linhas sobre fazer uma pausa”. Para mudar o fundo de uma anotação já pronta, clique com o botão direito no X e selecione o texto. Abra o menu com o botão direito dentro da área de edição e escolha **Fundo do texto selecionado**. Sem seleção, a opção se aplica a todos os textos do quadro. A mudança pode ser desfeita e acompanha o texto ao salvar e mover.

O campo opcional backing nas marcas text e label aceita system para o tema do Piloto, off para transparência ou uma cor #RRGGBB. Ao editar por identificador, omitir o campo conserva o fundo. O padrão de uma nova marca é transparente. O Piloto compara a cor da letra à cor declarada do fundo e substitui a letra por preto ou branco se o contraste calculado ficar abaixo de 4,5. O fundo tem leve transparência e a aparência final depende também do aplicativo abaixo.

O Piloto também recalcula a posição quando o texto chega depois do fundo ou o agente substitui uma legenda por endereço. Usando o identificador ou o endereço do fundo, o agente pode mover ou redimensionar um botão compacto. O Piloto verifica se a legenda estava centralizada antes da alteração e ajusta sua posição sobre o novo fundo. Para distinguir rótulos centralizados de textos deslocados à mão, a tolerância é de 1,5 pixel por eixo.

## Reabrir desenhos com o Piloto

Digite **lembrar desenhos** na barra para guardar os quadros abertos. A opção começa desligada. O arquivo local `%LOCALAPPDATA%\SkydiveWindows\open-boards.json` contém textos legíveis, traços, grupos e deslocamentos relativos. O limite é de oito quadros e 4 MB no total. Prévia em andamento, capturas de tela e partidas ficam de fora. Os novos arquivos incluem as dimensões originais do quadro. Na reabertura em outra resolução, o Piloto redimensiona as letras, as linhas e os cantos arredondados pela menor razão entre as dimensões novas e as antigas. O Piloto recalcula o centro dos rótulos em botões compactos. Quadros antigos sem dimensões conservam o tamanho original das letras em pixels.

Ao fechar um desenho pelo X, ele sai da sessão. Use **esquecer desenhos** para apagar a sessão local e desligar a gravação sem retirar os desenhos da tela. Os arquivos individuais `.pilotoquadro` permanecem intactos.

## Painéis interativos simultâneos

Um exemplo de pedido é “Crie na tela dois painéis interativos independentes para montar um lanche. À esquerda, Pão e Bolo. À direita, Chá e Suco. Espere uma escolha em cada painel e diga o que escolhi.”

Cada painel tem seu próprio X, etapas locais, placar e histórico de gestos. A pessoa pode responder em qualquer ordem. Quando a mesma opção aparece em dois painéis ativos, o Piloto pede um clique para resolver a ambiguidade. O botão direito no X permite salvar a partida daquele painel na vez do usuário.

Em `interact:`, o modelo pode dar um nome `panel` de até 48 caracteres a cada estado. Há até quatro painéis e 24 estados ao todo. Cada painel começa no seu primeiro estado. As referências de transição contam a partir de zero dentro do próprio painel, mesmo se os estados vierem intercalados. O Piloto rejeita áreas clicáveis ou de movimento de painéis diferentes que se sobreponham na definição. O usuário ainda pode mover os painéis manualmente.

Durante a geração, a prévia mostra o primeiro painel. Depois da validação, os demais começam a ser desenhados em paralelo. Cada um pode reagir localmente enquanto os outros aguardam. O modelo recebe as escolhas reunidas, com o nome do painel e a ordem de conclusão, quando todos tiverem terminado ou sido fechados. Fechar um painel antes de responder não gera uma escolha. Fechar todos sem responder cancela a interação.

## Cenas com tempo limitado

Experimente “Crie na tela um desafio de reação com contagem regressiva de três segundos” ou “Crie um jogo de memória na tela, mostre as cores por quatro segundos e depois esconda as peças”.

Para testar sem o modelo, digite **retomar partida** na barra, escolha [memoria-cores.pilotopartida](memoria-cores.pilotopartida) e selecione a opção local. Clique em **Começar** para ver as três cores durante quatro segundos. Clique em **Já memorizei** para avançar antes do prazo. Depois você tem oito segundos para indicar a cor do meio. Em **Repetir**, a cor do meio varia. Cada uma das três cores aparece uma vez no centro antes de começar um novo ciclo.

A propriedade opcional `after` pertence à cena. Por exemplo, `"after":{"ms":4000,"next":1}` muda para a segunda cena do painel quatro segundos depois de a caneta terminar. Um texto com `{seconds}` exibe a quantidade de segundos restantes, arredondada para cima. Uma escolha antes do prazo cancela a transição. O botão direito no X pausa a contagem durante o salvamento. A partida salva conserva o tempo restante.

Use de 250 a 600000 milissegundos por cena. O campo opcional `points` soma ou desconta até 1000 pontos. Sem `next` ou `deal`, o modelo recebe um evento de tempo esgotado, sem escolha do usuário. É necessário manter pelo menos um alvo interativo. Um ciclo entre cenas deve incluir uma interação do usuário. As cenas de desenho à mão exigem envio explícito e não aceitam temporizador.

## Sorteios sem repetição

Experimente “Crie um jogo interativo na tela com três cartas, Sol, Lua e Mar. Sorteie uma a cada clique, sem repetir até mostrar todas e sem chamar o modelo a cada rodada”.

Em uma cena interativa, um botão, toque em objeto móvel, zona de chegada ou temporizador pode usar `"deal":[1,2,3]` no lugar de `next`. O Piloto escolhe uma dessas cenas no próprio computador. É possível usar de 2 a 24 índices distintos que já existam no mesmo painel. O conjunto dos índices identifica o grupo, mesmo se a ordem da lista variar de botão para botão. Dois painéis têm sorteios independentes.

O Piloto esgota as opções antes de recomeçar e evita repetir a última cena na abertura do ciclo seguinte. Salvar preserva as opções restantes. Uma cena inteiramente nova gerada pelo modelo inicia novos sorteios. Em uma peça arrastável com `drops`, o destino explícito do encaixe tem prioridade. Os demais gestos usam o sorteio. O validador verifica todas as alternativas dos temporizadores para evitar ciclos sem ação humana.

O [exemplo de três cartas](tres-cartas.pilotopartida) contém as cenas geradas pelo modelo no teste real. Use **retomar partida** para abrir o arquivo localmente. Clique em **Sortear** três vezes e depois em **Fim**.

## Pedidos de jogo e respostas pela barra

Com o ChatGPT configurado, experimente “Vamos jogar um quiz de capitais?” ou “Bora brincar de adivinhar o animal?”. O Piloto inicia o desenho interativo para convites reconhecidos em português, mesmo quando o pedido não inclui “na tela”. Os atalhos locais de jogo da velha e pedra, papel e tesoura continuam disponíveis. Pedidos que indicam um navegador ou site seguem o caminho normal do assistente.

“Crie uma animação em tempo real na tela” usa a caneta. “Observe os alertas em tempo real” continua no modo de monitoramento. Para pedir monitoramento explicitamente, use o prefixo `assistir:`.

Você pode clicar ou digitar o texto de um botão, por exemplo “Eu escolho Claro”. Em uma única linha ou coluna de duas a seis opções, também pode usar “a segunda opção”, “a última”, “a da esquerda”, “a de cima” ou “a do meio”, conforme o arranjo. A posição considera a ordem visual. As grades com várias linhas e colunas exigem o nome ou o clique. Se um número for a resposta da pergunta, use “opção dois” para indicar a segunda posição.

Em atividades simultâneas, identifique a opção dizendo ou digitando “No painel Jogo, eu escolho Iniciar”. Se uma resposta servir para dois painéis, o Piloto pede que você indique um deles. O reconhecimento de voz depende de uma transcrição compatível. Se não souber o nome do painel, use o clique.

Em português, com a voz ativa e o Whisper local instalado, você também pode dizer “Eu quero o botão Praia”. O Piloto usa até dez legendas curtas do desenho como contexto de reconhecimento. Uma escolha sem correspondência mantém a pergunta aberta. Se você clicar antes do fim da transcrição, prevalece o clique.

## Acelerar enquanto o botão está pressionado

Abra [DemonstrarImpulso.cmd](../DemonstrarImpulso.cmd). Espere a caneta terminar. Mantenha Direita pressionado, solte para deslizar e pressione Esquerda até inverter o movimento. Concluir encerra a demonstração. O [desenho e os controles](impulso.json) foram gerados pelo GPT-6.3 Astra.

Um pedido para experimentar no Piloto é “Desenhe uma arena com uma esfera parada no centro. Quero acelerar a esfera enquanto mantenho pressionado o botão Esquerda ou Direita e ver ela deslizar quando solto. Inclua um botão Concluir.”

A cena usa `drive` em um alvo estático fora da arena. O campo `body` identifica uma peça livre. Os campos `ax` e `ay` definem a aceleração em pixels por segundo ao quadrado, de −5000 a 5000 por eixo. Valores positivos movem para a direita e para baixo. A aceleração soma-se à gravidade, à mola e ao amortecimento. Ao soltar ou sair do botão, a força do controle termina e a peça conserva a velocidade adquirida. Dizer ou digitar o nome do controle no Piloto aplica a força por 150 milissegundos.

A peça pode atravessar uma zona de pontuação sem arraste inicial. Use botões separados para terminar ou trocar de cena. O controle de força não aceita pontuação, arraste ou transição no mesmo alvo. Peças com trajetória programada ou seleção por toque não recebem essa força.

## Escolher a tela dos jogos e desenhos

Clique com o botão direito no ícone do Piloto na bandeja do Windows e abra **Tela dos desenhos…**. Clique na miniatura do monitor desejado. Para desfazer, escolha **Seguir o ponteiro do Piloto**. A escolha vale até fechar o Piloto ou mudar a configuração dos monitores. As atividades já abertas permanecem onde estavam.

A seleção fixa a área dos novos jogos interativos, painéis de escolhas e notas. Para desenhos livres o modelo recebe uma preferência de posição. Setas de localização continuam apontando para o alvo real em qualquer tela. A escolha não limita a captura nem o controle do desktop a um único monitor.
