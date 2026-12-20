# Skydive para Windows e Piloto

Análise local de 20 de dezembro de 2026. A amostra é o Skydive.exe do pacote OpenAI.Codex 26.1215.5372.0 x64. O hash SHA-256 consta em [desenhos sobre o desktop](desenhos-desktop.md). A análise distingue nomes e campos presentes no binário, hipóteses de funcionamento e testes do Piloto. Um tipo compilado pode estar desativado, depender de um serviço ou representar compatibilidade antiga.

## O que o executável revela

O REA 6.7.0 identificou 11 exportações em Skydive.exe, uma entrada de recurso PE e 25 exportações em SkydiveRTC.dll. As exportações cobrem apenas uma fração do código. Na primeira execução o provedor de análise nativa do REA estava indisponível para metadados Swift e imagem carregada. O perfil de layout disponível era para Linux. A leitura de certificado pelo REA também não concluiu. Nenhuma dessas falhas determina a autenticidade do pacote.

O leitor local [SwiftInventory.py](../tools/SwiftInventory.py) percorreu a seção .sw5tymd, resolveu referências relativas entre seções PE e leu nomes, módulos, campos e casos de enumerações. Encontrou 3.079 registros nominais na tabela principal, com 0 registros não vazios ignorados e 55 sem módulo identificado. Entre eles, 1.483 são do módulo de interoperabilidade __C. O total inclui estruturas de suporte e tipos repetidos. Ele não mede a quantidade de funcionalidades. A tabela suplementar .sw5tym2 trouxe mais 13 registros, com zero entradas não vazias ignoradas. São quatro de SQLite, um de GraphicsCapture (CaptureDispatcher) e oito de Win32Support. O total combinado é de 3.092 registros. Corpos de funções, chamadas a serviços, experimentos e estados de conta ficam fora dessa contagem.

A análise estática sugere o seguinte fluxo. O aplicativo recebe uma solicitação, o motor produz comandos, o executor decide se pode agir e o apresentador mantém uma cena por superfície. Há componentes separados para capturar a tela, controlar entrada, desenhar e editar. A captura do usuário mostra o resultado visual de uma dessas superfícies. Observei o aplicativo em execução pela interface do Windows, sem instrumentar seu processo.

## Conferência com Ghidra e interação por turnos

Instalei o Ghidra 12.1.4 em %LOCALAPPDATA%/Programs, configurei GHIDRA_INSTALL_DIR para o usuário e confirmei o reconhecimento pelo diagnóstico do REA. Usei Java 21 e uma cópia local com o mesmo SHA-256 do executável instalado. A análise automática de inspect-native-dispatch-metadata pelo REA excedeu 330 segundos. Uma segunda leitura direta pelo Ghidra com -noanalysis e [SkydiveFeatures.java](../tools/SkydiveFeatures.java) confirmou 3.079 entradas não nulas em .sw5tymd. Essa leitura específica não decompila o programa.

O Ghidra identificou importações de UpdateLayeredWindow, DCompositionCreateDevice, D2D1CreateFactory, DWriteCreateFactory, SetWindowDisplayAffinity, GetDpiForWindow, WindowFromPoint, PostMessageW e SendInput. Isso confirma a disponibilidade de recursos para composição, captura e entrada. A lista por si só não revela qual API é usada a cada clique.

ModelInput possui informações de revisão, contexto, layout, mensagens e tarefas. SessionSubmission associa texto e origem por voz à tarefa. DesktopCommand inclui wait. DisplayFrameFence e mensagens de diagnóstico mencionam a espera por uma imagem atualizada após entrada do usuário e o envio de feedback junto à próxima imagem. DrawingInteractionWindows contém estados de interação e AnnotationClickHistory tem os campos hidden e earlierHide. Isso não comprova que ele guarde a escolha do jogador. Não identifiquei nomes específicos dos dois jogos na tabela.

A hipótese de trabalho é que o agente pode apresentar opções, aguardar um evento e reavaliar a tarefa. As capturas fornecidas mostram as alternativas e o resultado. Elas não permitem concluir quando o Skydive escolhe a jogada ou como o servidor decide a resposta. No Piloto, a ação choose devolve a seleção ao modelo. Para os dois jogos conhecidos, as regras e a alternância de turnos são locais.

## Segunda análise e implementação

Aumentei REA_GHIDRA_STARTUP_TIMEOUT_MS para 1800000 no ambiente do usuário e na sessão de análise. O limite de inicialização agora é de 30 minutos. A análise padrão do Ghidra terminou em aproximadamente 19 minutos e 43 segundos, com os analisadores habilitados. A consulta inspect-native-dispatch-metadata examinou 5.000 nomes e não detectou símbolos Swift nesse conjunto. O resultado está em obj/rea-dispatch-full.json.

Uma segunda execução solicitou 20.000 nomes, o máximo aceito pelo REA, e desabilitou somente Decompiler Switch Analysis para essa sessão complementar. Encontrou dois símbolos Swift com os termos DesktopCapture, activeDimensions e sound. O REA classificou a cobertura como parcial, sem converter os símbolos em declarações, e atingiu o limite de nomes nas duas execuções. Os conjuntos podem se sobrepor e não devem ser somados. O resultado ampliado está em obj/rea-dispatch-wide.json. O término da fase automática não equivale ao estudo de todas as funções. O leitor especializado em bytes Apple do REA exige Mach-O. A amostra do Windows é PE, por isso o inventário das seções Swift permanece uma verificação separada.

A estrutura DrawingSurfaceWindows reúne scene, area, viewBox, canvasScale, textScale, drag, dragScale e onCloseLast. DrawingNodeWindows associa id, mark, interactionOffset e surface. DrawingInteractionWindows inclui shapes, viewport, exclusions, hover e press. DrawingGestureWindows possui begin, move, close e end. As mensagens locais mencionam identificadores únicos, persistência por monitor, descarte da anotação por clique e nova captura ao mudar uma anotação. A existência de mensagens sobre interrupção por entrada do usuário também indica que o comportamento pode variar conforme a operação.

O Piloto separa desenho e entrada em duas janelas sem foco. Apenas as áreas de resposta recebem gestos. O modelo pode descrever várias cenas, ligações locais entre elas e o evento que retorna ao raciocínio. Esse formato é uma implementação própria. Não há evidência suficiente para atribuir o mesmo protocolo ao Skydive. Consulte [a especificação e um exemplo](desenhos-desktop.md#superfícies-interativas-geradas-pelo-modelo).

## Movimento e tempo real

A análise de movimento usa o mesmo SHA-256 da amostra identificada acima. A revisão do leitor Swift registra a cadeia de tipos que contém cada tipo aninhado. Isso esclarece a finalidade de dois registros com o mesmo nome, Spring. As evidências abaixo vêm dos arquivos instalados. Não houve rastreamento dinâmico de quadros do Skydive ou medição de sua taxa de atualização.

| Componente | O que foi observado | Interpretação e limites |
|---|---|---|
| Cursor | SkydiveCursorMotion.Spring contém phase e velocity. O tipo pai inclui lastTimestamp, simulated, driveVelocity e centerVelocity. Segment.Curve enumera slow, flight, tracking, stationary e approach. SkydiveCursorFrame inclui position, scale, stretch, trail e ripples. | O movimento parece combinar trajetórias segmentadas com estados dinâmicos. Há dados para calcular efeitos entre duas posições. A equação e os parâmetros não foram recuperados. |
| Barra | ComposerResizeWindows.Spring contém value e velocity. ComposerResizeWindows.Transition tem clock, samples e snapTime. ComposerAnimationWindows.Frame guarda posição, escala, opacidade e rotação. | Há dados para mover e redimensionar a barra ao longo do tempo. O executável também contém os nomes CreateSpringScalarAnimation e put_DampingRatio. Só a presença desses nomes não identifica quem chama a API. |
| Caneta | InkPenTrace.Frame tem points, duration e endDistance. InkMotion contém incomingTangent, samples, lastFrame, queuedDistance, queuedDuration e smoothing. InkPacing contém deadline, budget e recoveryFrames. DrawingHostWindows inclui observeRendering. | É consistente com mostrar o traçado progressivamente usando amostras temporizadas e um orçamento por quadro. Uma linha que aparece aos poucos não demonstra que exista um simulador de objetos. |
| Anotações | InkPlatterMotion contém body, dot, fontSize, multiline, emerging, direction e dotScale. InkDirection enumera leftToRight e rightToLeft. | Os campos sugerem uma animação de apresentação de texto com indicador. A palavra body, isolada, não comprova a simulação de corpos físicos. |
| Indicadores | TaskActivity.xaml declara rotação de 0 a 360 graus em um segundo com repetição contínua. TaskWorkingTitle.xaml contém animações de opacidade com quadros-chave defasados. | Esses arquivos especificam diretamente a animação visual de controles. Não estabelecem a taxa de quadros de jogos ou da caneta. |

Não encontrei no inventário nominal examinado um modelo de mundo com gravidade e contatos entre corpos. A falta de nomes explícitos não exclui lógica em funções compiladas, outras bibliotecas ou serviços. As evidências permitem explicar como partes da interface podem continuar em movimento localmente. Não demonstram que o Skydive aceite jogos arbitrários com física.

A continuidade de peças com `motion.resume` é uma solução própria do Piloto. No teste com gpt-6.3-astra em uma tela sintética de 1440 × 900, o modelo gerou [duas etapas](gravidade.json) com uma bola, gravidade alternável e botões locais. Na simulação, a velocidade horizontal se manteve em 320 px/s e a vertical passou de 0 para cerca de 67,3 px/s após 19 passos de 1/240 s com aceleração de 850 px/s². Esses valores pertencem ao teste do Piloto.

No ensaio interativo do Piloto com gpt-6.3-astra, uma tela sintética de 1440 × 900 e o pedido de um menu de viagens produziram [49 formas e três alvos](viagem.json). Foram observados 724 quadros de prévia durante a geração. A escolha simulada pelo identificador Serra foi reconhecida na resposta textual. Um teste separado no Windows confirmou o clique no alvo central. A reprodução local usa o mesmo conteúdo, com outra cadência. A implementação de prévia e a validação antes de habilitar alvos são decisões do Piloto. PreviewGuard usa uma janela sem ativação e uma máscara com alfa de 1/255 sobre a geometria da prévia e os alvos durante transições. A máscara acompanha o deslocamento do desenho e sai quando os controles assumem os cliques. Não há evidência suficiente para atribuir essa técnica ao Skydive.

### Reprodução da leitura

Após definir $sky conforme a seção Reprodução, use os comandos abaixo. O arquivo gerado inclui os tipos pais. O leitor só segue descritores diretos válidos.

~~~powershell
python tools/SwiftInventory.py "$sky/Skydive.exe" > obj/rea-motion.json
$types = (Get-Content obj/rea-motion.json -Raw | ConvertFrom-Json).types
$types | Where-Object { $_.name -in 'Spring','SkydiveCursorMotion','InkMotion','InkPacing','InkPlayback' } | Format-List module,parents,name,fields
Select-String -Path "$sky/TaskActivity.xaml","$sky/TaskWorkingTitle.xaml" -Pattern 'Animation|KeyFrame|RepeatBehavior'
~~~

### Experimento no Piloto

A [demonstração](../DemonstrarFisica.cmd) reproduz [uma cena criada pelo modelo](movimento.json). A barra de tarefas e os aplicativos continuam disponíveis fora dos controles. Arraste e solte cada bola. A azul cai sob aceleração constante. A laranja é atraída de volta ao centro inicial com amortecimento. Concluir e X encerram o exemplo. A cena usa o executável de testes compilado em Release e não exige uma conta conectada.

A simulação é uma extensão própria do Piloto. O modelo escolhe a geometria e parâmetros. Na abertura, o Piloto calcula os centros válidos dos objetos, desenha o cenário e percorre as marcas de cada objeto no sistema de coordenadas dele. Só após a conclusão transfere as imagens para janelas individuais, libera os controles e inicia o relógio da física. Essa ordem é uma decisão do Piloto. O Windows move os objetos já pintados. A aplicação devolve os centros ao modelo quando se escolhe um botão. Veja [o contrato de movimento](desenhos-desktop.md#movimento-local).

O modo --motion-live obteve do gpt-6.3-astra dois corpos e mediu deslocamento máximo de 503,4 px em dois segundos simulados numa tela sintética de 1440 × 900. O modo --cursor-test usou janelas reais e mensagens de mouse simuladas. Em uma execução, o temporizador produziu 40 atualizações em 1.010 ms e a bola se deslocou 169 px na horizontal e 233 px na vertical. Essa contagem mede chamadas da interface do Piloto, sem contar quadros apresentados pelo monitor. O modo --motion-demo --verify-motion testou o encerramento da cena salva após 30 atualizações.

## Arraste de desenhos

O inventário obj/rea-motion.json contém DesktopControl.DrawingDrag com press, nodes, starts e didDrag. DrawingSurfaceWindows inclui drag, dragScale, viewBox e canvasScale. Esses nomes são compatíveis com o acompanhamento de uma seleção a partir do ponto de pressão. Não determinam como o Skydive escolhe as peças de um jogo ou processa a soltura.

O Piloto usa uma lista de marcas na origem, com uma janela transparente ao mouse para o grupo em movimento. A imagem é pintada uma vez e deslocada durante o gesto. A camada de entrada mantém a captura e localiza o destino. O teste --interaction-live --drag pediu uma estrela e dois planetas ao GPT-6.3 Astra com tela sintética. O modelo agrupou seis marcas e reconheceu Oríndor após uma soltura simulada. O teste de desktop verifica separadamente as janelas, o deslocamento, a interrupção e a limpeza.

## Continuidade entre escolhas

O Piloto usa a janela da interação anterior enquanto o modelo prepara a próxima chamada interact:. No próximo desenho, compara a geometria, o estilo e o texto de cada marca com o quadro anterior. Um traço já existente corresponde a apenas uma cópia nova. Elementos preservados na frente de um traço em andamento continuam cobrindo as partes que ficam atrás deles. Uma nova chamada reinicia as regiões de entrada. O X permanece disponível durante a troca. Essa estratégia é uma implementação local, sem confirmação de que o Skydive compare marcas da mesma forma.

No teste --interaction-live com imagem sintética, houve uma tentativa em que o modelo pediu confirmação da ilha mesmo com o evento de clique disponível. Para ações interact: pela assinatura, o cliente agora envia a escolha e o novo quadro juntos no resultado da ferramenta e suprime a mensagem de imagem avulsa. A interpretação não depende de o provedor exibir imagens dentro desse resultado. A identificação da opção está no texto. Um teste posterior com GPT-6.3 Astra reconheceu Ilha da Brisa e Dobrão. Das 33 marcas da segunda cena, 22 permaneceram da primeira. As duas escolhas foram simuladas. O teste de janelas nativas usa cenas controladas e verifica a continuidade do identificador da janela, a espera pela nova entrada e o fechamento pelo X. Uma execução bem-sucedida não isola a causa da falha inicial nem garante a interpretação de todas as partidas.

## Reprodução da caneta

Executei uma busca de strings do REA com o provedor Ghidra 12.1.4 sobre o mesmo executável. A busca retornou 25 ocorrências em obj/rea-ink-search.json. Para esta leitura de nomes desativei somente Decompiler Switch Analysis. Entre as ocorrências estão as referências a DesktopControl/InkMotion.swift, DesktopControl/InkPlayback.swift e DesktopControl/RasterInkViewWindows.swift. Esses são nomes compilados. Não tive acesso aos arquivos-fonte Swift.

Cruzei esses nomes com os campos em obj/rea-motion.json. A tabela registra as evidências e a interpretação usada no Piloto.

| Evidência local | Interpretação |
|---|---|
| InkPlayback.ToolState com position, speed, gesture, tail, pacing e labelQueue | Há estado por ferramenta, com posição e fila para os textos. |
| InkPlayback.ToolState.Gesture com writing e path, InkPlayback.Label com visible, playing, finished e writer | Os nomes distinguem escrita de caminho geométrico e sugerem controle separado do progresso do texto. |
| InkText com confirmed, received e final, InkWriter com primary e secondary | Os nomes sugerem que o texto recebido pode diferir do texto já consolidado. A estratégia de atualização e a origem dos fragmentos não são identificáveis pelos nomes. |
| InkPenTrace.Frame com points, duration, endDistance | Os trechos de um traço podem ter duração e distância próprias. |
| InkMotion com samples, incomingTangent, queuedDistance, segmentSpeed e smoothing | A ponta pode avançar em função da distância e variar a velocidade por trecho. |
| InkPacing com lastFrame, deadline, budget e recoveryFrames | O relógio e a recuperação de atrasos podem ser tratados no cliente. |
| InkPenCache com retained, uploads e savedCount, RasterInkViewWindows.Layer com tiles e regions | São indícios de reaproveitamento do desenho já produzido. |
| InkCursorWindows com entering e lingering, InkCursorWindows.Frame com materialize e fade | A ponta tem um estado visual separado da tinta. |
| RasterInkPen com pressure, speed e liftOff | A pressão e o levantamento da ponta podem alterar o resultado. O Piloto estima a pressão pela velocidade do mouse ou lê amostras explícitas. A curva original permanece desconhecida. |

No Piloto, InkStroke mede caminhos e InkWriting revela grupos de caracteres sobre o layout final. Se uma legenda for ampliada entre comandos, o Piloto mede somente a parte acrescentada para calcular a duração. No modo de escrita ao vivo com ChatGPT, o Piloto usa item/agentMessage/delta para começar antes da conclusão e a mensagem final para conciliar o texto. A transmissão em trechos foi observada no Piloto usando uma imagem sintética e gpt-6.3-astra. No ensaio, a caneta começou a escrever com dois caracteres, depois recebeu uma versão com 44 e concluiu com 171. O modo explícito de desenho ao vivo interpreta uma lista de formas na mensagem final do ChatGPT. Em um teste com uma tela sintética de 1440 × 900, a primeira forma chegou aos 12,8 s e o teste terminou aos 68,7 s. Houve 25 atualizações para 64 formas. O arquivo [farol.json](farol.json) preserva a composição final. As medições são do Piloto. As chamadas comuns de ferramentas aguardam a instrução completa. A análise não comprova como o Skydive transmite ou confirma texto. InkPlayback compõe o próximo quadro sobre as marcas concluídas. Annotation.RevealTurn aplica o mesmo mecanismo aos jogos, opções e notas. Um relógio local atualiza a imagem e é descartado ao fechar ou substituir a jogada. Um clique não depende de uma nova inferência a cada quadro. O REA não estabelece os intervalos entre jogadas do original ou como seu servidor decide a resposta.

O Piloto estima a duração de cada deslocamento com a caneta levantada pela distância entre o fim de uma marca e o início da próxima. A ponta acelera e freia sem deixar tinta nesse intervalo. O Piloto usa sua própria curva de velocidade, uma imagem com os traços concluídos e outra para a ponta e o trecho atual. As indicações temporárias também usam o relógio de Annotation. A caneta percorre linhas e caixas e revela a legenda até a seta apontar para o alvo. A duração, a ordem dos elementos e a curva são escolhas locais. As medidas de tempo do Piloto não são medições do Skydive. Veja [a demonstração](../DemonstrarCaneta.cmd) e [os detalhes de uso](desenhos-desktop.md#caneta-progressiva).

Para reproduzir a consulta, use as variáveis $rea e $exe da seção Reprodução.

~~~powershell
$previous = $env:REA_GHIDRA_DISABLED_ANALYZERS
try {
    $env:REA_GHIDRA_DISABLED_ANALYZERS = 'Decompiler Switch Analysis'
    node $rea search $exe 'InkMotion|InkPlayback|InkPenTrace|InkPacing|InkCursor|smoothing|segmentSpeed|speedMultiplier|queuedDistance|endDistance|recoveryFrames|RasterInk|ink speed|pen speed|stroke duration|ink animation' --mode regex --provider ghidra --format json > obj/rea-ink-search.json
} finally {
    $env:REA_GHIDRA_DISABLED_ANALYZERS = $previous
}
~~~

## Capacidades e cobertura

| Área | Evidência nos metadados | Cobertura no Piloto e lacuna |
|---|---|---|
| Desenhos sobre apps | DesktopDrawingPresenterWindows, DisplayAnnotationBoards, DrawingScene, DrawingNodeWindows | Camada com transparência por pixel, IDs e grupos independentes. Seleção múltipla por Ctrl ou retângulo no modo de edição. |
| Interação | AnnotationCloseWindows, DrawingGestureWindows, DrawingDrag, DrawingInteractionWindows | X independente com realce, clique para fechar e arraste do grupo pela alça. O editor move formas individuais e seleções. |
| Remoção | AnnotationClickHistory, annotationDismissal, clearAnnotations | X, Esc e limpar desenhos. Até oito alterações manuais de desenhos vetoriais entram na observação compartilhada. Avisos temporários e jogos ficam fora deste histórico. |
| Formas | DesktopDrawing e casos box, fill, rect, line, platter, circle, arc, polyline, label | Retângulos, fundos, elipses, arcos, setas, linhas, texto, preenchimento e painel arredondado. Sem equivalência exata de fontes e materiais. |
| Tinta | InkTool, InkSelectionEdit, InkMotion, InkPlayback, InkPenTrace | Traçado progressivo por distância, ponta de caneta e texto progressivo. Sete perfis locais, pressão variável, borracha por objeto e seleção editável. |
| Documentos gráficos | DesktopCanvasStore, CanvasDocumentContents, CanvasDocumentWindows, CanvasDrawingArchive | Arquivo local .pilotoquadro com título, geometria e deslocamento relativo. Fundo opcional por texto. Restauração opcional dos desenhos abertos. Faltam fundo global do quadro e compatibilidade com o formato original. |
| Localização | inspect, label, pictureSize, DisplayFrameFence | UI Automation com confirmação do alvo, indicação por seta e análise de imagem pelo modelo. Não garante encontrar arquivos ocultos ou fora da tela. |
| Ponteiros | DesktopPointerWindows, SharedControlCursorsWindows, InputScope, InputOwnershipWindows | Coordenadas virtuais e mensagens para janelas compatíveis. Campos Edit compatíveis permitem substituir ou acrescentar texto em segundo plano. O teclado global e o foco continuam compartilhados. Os nomes não provam dois mouses físicos. |
| Entrada e revisão | DesktopCommandRunner, HeldInputRelease, confirm, cancelConfirmation, InputPermission | Revisão de ações e interrupção por Esc. Faltam testes de equivalência de conflitos, teclas mantidas e mudança de monitor. |
| Vários monitores | DisplayCaptureSet, DisplayOverview, DisplayThumbnails, HeldDisplayCrossing | Miniaturas locais e escolha do monitor para atividades. Faltam testes físicos com dois monitores e escalas mistas. |
| Captura e gravação | DesktopCaptureWindows, ModelVideoBudget, ModelVideoCadence, HardwareVideoEncoderWindows, RecordingAudioSpoolWindows | Captura GDI ou WGC, recortes e gravação. Falta verificar equivalência de cadência, áudio e codificação. |
| Voz e mídia | VoiceReservationWindows, VoiceCheck, AudioEndpointRequest, ScreenAudioMixer, OpusInputWindows | Gemini Live e agente separado. Faltam testes com fala real, interrupções, troca de dispositivos e saídas simultâneas. |
| Sessões | SessionSteering, TaskCheckpoint, SessionRecovery, DiskQueue, TaskStateMutation | Há planos, cancelamento, continuidade e histórico. O Piloto recupera desenhos e a última atividade interativa de painel único mediante escolha do usuário. A recuperação de tarefas gerais segue pendente. |
| Organização de tarefas | TaskCommand e TaskListQuery | Há objetivos e delegação. Faltam fila persistente, pesquisa paginada e alternância por apelidos falados. |
| Histórico e memória | HistoryCommand, HistoryItemType, MemoryTarget, TaskMemoryLimits, TaskNotesPaneWindows | Memória, recapitulação e conversas salvas. Faltam linha do tempo multimídia e notas por tarefa com limites próprios. |
| Arquivos | VFSCommand com list, write, append, read, search e patch | Leitura, escrita, edição e busca locais. Os metadados não definem o escopo dos arquivos virtuais do Skydive. |
| Motores | EngineStore, SessionModelCatalog, ModelSpeedOptions, EngineBackend | Vários provedores e modelos. Rotas internas, políticas do serviço e disponibilidade por conta são desconhecidas. |
| Diagnóstico | DrawingDiagnostics, SessionTimingWindows, FeedbackHistoryWindows, SkydiveUsageMonitor | Logs e temporização no Piloto. Faltam inspeção da sequência de desenhos e histórico visual de diagnósticos. |

## Reprodução

Os comandos abaixo leem os arquivos instalados, sem iniciar o Skydive. O inventário detalhado fica em obj, fora do Git. As saídas do REA e a tabela Swift devem ser regeneradas após atualizar o pacote. Confirme o hash antes de comparar resultados.

~~~powershell
$sky = Join-Path (Get-AppxPackage OpenAI.Codex).InstallLocation 'app/resources/skydive'
$rea = 'D:/projetos/rea/scripts/rea.mjs'
node $rea inspect-native-exports "$sky/Skydive.exe" --format json > obj/rea-inspect-native-exports.json
node $rea inspect-pe-resources "$sky/Skydive.exe" --format json > obj/rea-inspect-pe-resources.json
node $rea inspect-native-exports "$sky/SkydiveRTC.dll" --format json > obj/rea-rtc.json
python tools/SwiftInventory.py "$sky/Skydive.exe" > obj/rea-swift.json
python tools/SwiftInventory.py "$sky/Skydive.exe" --table .sw5tym2 > obj/rea-supplement.json
$inventory = Get-Content obj/rea-swift.json -Raw | ConvertFrom-Json
$inventory.modules
$inventory.types | Where-Object module -eq DesktopControl | Format-Table name,fields
~~~

Para repetir a leitura específica, execute na raiz do projeto com Java 21 e GHIDRA_INSTALL_DIR configurados. Apenas o projeto temporário recém-criado é descartado.

~~~powershell
$dir = Join-Path $env:LOCALAPPDATA 'PilotoAnalysis'
$exe = Join-Path $dir '26.1215.5372.0/Skydive.exe'
if ((Get-FileHash $exe).Hash -ne (Get-FileHash "$sky/Skydive.exe").Hash) { throw 'Amostra divergente' }
$env:REA_GHIDRA_STARTUP_TIMEOUT_MS = '1800000'
node $rea inspect-native-dispatch-metadata $exe --provider ghidra --format json > obj/rea-dispatch-full.json
$previous = $env:REA_GHIDRA_DISABLED_ANALYZERS
try {
    $env:REA_GHIDRA_DISABLED_ANALYZERS = 'Decompiler Switch Analysis'
    node $rea inspect-native-dispatch-metadata $exe --provider ghidra --max-records 20000 --format json > obj/rea-dispatch-wide.json
} finally {
    $env:REA_GHIDRA_DISABLED_ANALYZERS = $previous
}
& "$env:GHIDRA_INSTALL_DIR/support/analyzeHeadless.bat" $dir "PilotoAudit$([guid]::NewGuid().ToString('N'))" -import $exe -noanalysis -scriptPath "$PWD/tools" -postScript SkydiveFeatures.java -deleteProject
~~~

## Verificação no Piloto

No teste --interaction-live, o modelo recebeu uma tela sintética e um pedido de aventura. Na primeira tentativa ele perdeu a referência à ilha selecionada. Após tornar a escolha explícita no retorno da ferramenta, gerou 42 marcas e duas regiões na primeira cena e 29 marcas e três regiões na segunda. A resposta final recuperou Aurora e Coroa, as duas escolhas simuladas. Uma repetição com a versão final criou outras duas cenas com 22 e 13 marcas e recuperou Solária e Coroa. Os desenhos ficam em obj/interaction-aurora.png e obj/interaction-coroa.png. O teste de janelas usa eventos do Windows e cobre áreas sem clique, troca local, arraste por destino, resposta por nome, retenção durante o próximo turno e cancelamento.

O teste --choice-live pediu ao gpt-6.3-astra três planetas em uma tela sintética. O modelo aguardou a escolha simulada de Marte e respondeu sobre o planeta escolhido. O teste --cursor-test também verifica a espera do jogo da velha, as opções clicáveis e a revanche de pedra, papel e tesoura. As transcrições de voz foram simuladas.

O modo --cursor-test usa janelas de teste no Windows. Ele abre um jogo, cria uma nota e uma cena, simula arraste e fechamento seletivo com mensagens de mouse, fecha a nota com Esc e comprova a indicação de Relatorio.pdf em uma lista de outro processo. A lista de teste é um controle WinForms, não uma sessão do Explorer.

O modo --ink-live usa a conexão real do Codex com imagens sintéticas. Ele aceita apenas desenhos, sem executar cliques ou abrir arquivos. O modelo gpt-6.3-astra indicou Relatorio.pdf entre quatro entradas e criou um diagrama com caixas, textos e setas. As imagens de teste ficam em obj/ink-real-model.png e obj/ink-real-flow.png. O X é uma janela independente e não aparece nessas imagens de renderização. A conversa com Gemini foi testada por eventos simulados de transcrição, resposta e delegação.

Ainda falta observar diretamente o Skydive em execução nos mesmos cenários, testar os limites da superfície em monitores diferentes e comparar respostas a pedidos ambíguos. Sem esses testes e sem visibilidade dos serviços remotos não é possível afirmar equivalência integral.

## Edição e observação da interface no Windows

No inventário local, InkTool enumera pen, pen2 até pen7, eraser, selection, bg e text1. InkSelectionEdit inclui paste, copy e cut. Os nomes indicam opções distintas. Não identificam a textura de cada caneta nem provam como a seleção é ativada. Os sete estilos, a borracha por objeto, a seleção por retângulo e o acesso pelo botão direito do X são decisões de implementação do Piloto.

Ao ativar o Skydive instalado, observei o indicador Listening. Depois de acionar o controle de parada, vi Working e confirmei a volta à barra compacta Control computer, no centro superior. A ativação pode ter aberto o microfone. Não enviei comandos de voz nem verifiquei captura ou transmissão de áudio. A observação não mediu o traçado original, a física ou a lógica do servidor.

A barra do Piloto usa 256 × 38 unidades em repouso quando não há conteúdo pendente. O estado de atividade simples usa 178 × 38. Digitação, sugestões e revisões podem ampliar a barra. As medidas são escolhas locais. A auditoria visual cobriu 956 controles em dois temas, com escala de 100% e projeções de 125% e 150%. As projeções não substituem testes físicos em vários monitores.

## Continuidade de uma anotação no Piloto

A presença de AnnotationClickHistory e annotationDismissal motivou um teste de continuidade. O Piloto agora usa endereços locais versionados e registra gestos concluídos. O protocolo é próprio. O inventário do REA não mostra quais dados o Skydive transmite ao modelo.

Em --ink-live --edit, o GPT-6.3 Astra inicialmente pediu confirmação. Após explicitar o alcance da edição de uma anotação temporária, ele respondeu com add@71.5 e erase de #2. O teste confirmou que preservou o retângulo e não editou a outra cena. O endereço é sorteado a cada execução. Esse teste usa imagem e indicações sintéticas. O teste separado --cursor-test verifica a parte nativa no Windows.

## Resposta desenhada pelo usuário

A superfície e os gestos identificados no inventário sugerem uma divisão entre desenho, interação e apresentação. Não há confirmação do formato de eventos do Skydive para desenhos livres. No Piloto, uma área sketch permite receber vários traços antes de devolver a vez ao agente. Desfazer, limpar e desenhar são operações locais. O envio conclui uma única chamada de ferramenta.

Em --interaction-live --sketch, o GPT-6.3 Astra criou uma área à direita com Desfazer, Limpar e Enviar. Na primeira execução ele pediu um novo envio mesmo após receber os pontos. Depois de explicitar que a vez de desenho já estava encerrada, o modelo respondeu “Triângulo” ao receber os quatro pontos de um traço fechado com três vértices. A captura sintética ficou em branco durante o teste. Em separado, --cursor-test exercitou a entrada real do componente por mensagens de janela, inclusive o cancelamento pelo X. Não foi um teste com fala nem uma medição da precisão para desenhos arbitrários.

## Testes de eventos físicos no Piloto

O formato de alvos físicos é uma implementação local. Não há prova de que o Skydive use essas regras. Em --motion-live --zones, o GPT-6.3 Astra criou uma esfera e duas regiões de 2 e 7 pontos em uma imagem sintética. O teste sorteou uma região, manteve a esfera sobre ela e simulou a soltura. A simulação gerou o evento Dois e o modelo respondeu 2. Em separado, --cursor-test usou mensagens de janela para passar de uma rodada de três pontos para uma de cinco e conferir o total de oito. A detecção por segmento para alvos finos não altera o método de colisão entre esferas.

## Entrada em duas janelas

No Piloto, o teste --cursor-test abriu dois processos auxiliares do Windows. O primeiro tinha um campo de destino e o outro permaneceu ativo com seu próprio texto. A implementação inicial por ValuePattern alterou o valor certo, mas o outro processo registrou perda de foco. Na versão seguinte, a validação por UI Automation foi mantida e o envio para controles Edit compatíveis em segundo plano passou a usar WM_SETTEXT com limite de tempo. O teste verificou o valor “olá-ação”, o texto e a ausência de perda de foco na segunda janela, a posição do cursor e a recusa de uma escrita depois que outra janela cobriu o campo.

Essas medições descrevem o Piloto. Não identifiquei evidência que confirme o mesmo método no Skydive. O teste verifica a manutenção do foco entre dois processos e não mede digitação humana simultânea em todas as aplicações.

## Indicação em outra janela

A busca de acessibilidade do Piloto prioriza a janela ativa. Caso não encontre o nome, o processo auxiliar pode verificar até oito outras janelas com pontos visíveis, com limite de tempo, de controles e de profundidade. O auxiliar retorna somente a linha correspondente, sem exportar o texto dos outros documentos. A identidade e a posição são verificadas antes da marcação. Correspondências ambíguas detectadas na busca secundária não produzem uma seta local. A amostragem e os limites de tempo podem deixar itens de fora.

O acompanhamento da seta de acessibilidade usa a posição da janela a cada 50 ms. Ele não precisa de capturas contínuas. A indicação é retirada na perda do alvo de janela, quando fica coberto ou ao redimensionar. Para listitem e treeitem, o auxiliar de UI Automation mantém uma referência ao elemento verificado e revalida visibilidade, identidade, nome e posição com uma pausa de 110 ms entre consultas. Ele devolve apenas coordenadas relativas à janela. O auxiliar termina ao perder a referência, ao fechar ou mover manualmente a seta ou após seu limite de tempo. Reordenações e listas virtualizadas podem invalidar a identidade. O comportamento depende do provedor de acessibilidade do aplicativo. Este mecanismo é próprio do Piloto e não prova a implementação do Skydive.


### Texto visível sem controle acessível

Quando o nome não aparece na busca por acessibilidade, o Piloto tenta a leitura local de uma captura sem ponteiro. A imagem de trabalho tem até quatro milhões de pixels. O Tesseract é executado em um processo auxiliar. Se não reconhecer uma linha ou se a confiança de alguma palavra ficar abaixo de 78%, o Piloto tenta também o OCR do Windows. Uma correspondência fraca deve coincidir espacialmente com a segunda leitura. Resultados duplicados detectados pelo primeiro leitor impedem a indicação. O mecanismo serve apenas para exibição e não fornece alvos de clique.

O Piloto guarda o recorte do texto enquanto exibe a seta. Confere os pixels antes da indicação, a cada 200 ms em repouso e após uma mudança de posição da janela. A seta e o botão de fechar ficam fora do recorte. O teste --cursor-test --pixel-only usa um nome pintado em uma janela auxiliar e não depende de acesso ao modelo nem do microfone. A busca por nomes ligados a OCR no inventário Swift local não confirmou o uso desses leitores no Skydive.

## Repetição da interação com a caneta

No Piloto, o teste --writing-live --interactive com o ChatGPT real levou 31 segundos em uma execução com uma imagem sintética. A primeira prévia de cada menu continha uma marca e cresceu até sete. O teste escolheu Praia, clicou em Outra rodada, escolheu Serra e clicou em Concluir. O Piloto escreveu as duas respostas na área da interação. Os controles de repetição e encerramento são locais. O modelo definiu os menus e o texto das respostas. O teste usou mensagens de clique na janela do Piloto. Não mede o tempo do Skydive.

## Um traço recebido em partes

InkPenTrace.Frame e InkMotion no inventário do REA motivaram o teste de avanço por distância em um caminho ainda incompleto. O protocolo de envio do Skydive permanece desconhecido.

No teste --writing-live --stroke com gpt-6.3-astra e uma imagem sintética, o pedido “Desenhe na tela uma onda senoidal azul” especificou três ciclos e 61 pontos. O Piloto iniciou a pintura com dois pontos após 7,883 s. Os comprimentos sucessivos foram 2, 4, 12, 20, 24, 32, 40, 44, 52 e 61. A última atualização começou aos 12,569 s. O teste verificou a janela visível durante a geração e a resposta final no quadro. Esses tempos incluem a espera pelo modelo. A [reprodução](../DemonstrarOnda.cmd) usa os comprimentos registrados e a [geometria final](onda.json), sem os tempos de rede.

O Piloto só antecipa pares completos e validados. O quadro seguinte conserva o caminho quando o estilo e as coordenadas anteriores coincidem. Ao receber uma correção, o cliente reconstrói a forma. Uma resposta final inválida cancela a prévia. Em cenas interativas, as regiões clicáveis continuam esperando a validação de toda a resposta.

## Continuidade da ponta durante a geração

O inventário local do REA em obj/rea-motion.json, linhas 18692 a 18716, lista entering e lingering em DesktopControl.InkCursorWindows e materialize e fade em Frame. A presença desses campos motivou separar o tempo de vida da ponta do de cada atualização. O inventário não revela a duração original.

No Piloto, a animação de uma atualização transmite a posição e a opacidade para a seguinte. Se a ponta ainda estiver visível, ela continua sobre o mesmo traço ou se desloca sem tinta até o próximo. A pausa de 340 ms e a saída em 160 ms são escolhas do Piloto. O relógio da pausa é descartado ao substituir o desenho ou fechar a janela.

Para conferir a continuidade, execute --pen-demo --stroke --export-writing. Nos 137 quadros da onda azul sobre fundo escuro, o máximo do canal vermelho identifica o corpo branco da caneta. Nesta execução, o máximo permaneceu em 245 entre os quadros 3 e 110 inclusive, atravessando as nove transições. Depois caiu até 52, o valor da linha azul. É uma medida da reprodução local. O modo --writing-live --stroke registra separadamente as transições em que a ponta estava visível ao iniciar o próximo trecho real.

## Próxima jogada gerada a partir de um clique

O teste --writing-live --adaptive executou o Piloto com gpt-6.3-astra e uma imagem sintética uniforme. Primeiro o modelo desenhou três destinos. Depois de um clique simulado em Praia, o modelo gerou outra cena com Mergulho, Caiaque e Pôr do sol. O segundo clique escolheu Caiaque. O resultado mencionou Praia e Caiaque e o teste clicou em Concluir. A execução levou 29,5 s, usou uma única captura e manteve a mesma janela. Os dados das duas cenas ficam em obj/adaptive-0.json e obj/adaptive-1.json e podem mudar a cada execução.

O Piloto envia cada escolha sem transição local como um evento na mesma conversa. A resposta pode ser um quadro declarativo validado ou um resultado em texto. Chamadas a ferramentas permanecem desativadas durante essa troca. A escolha entre nova cena e conclusão depende do modelo. O teste cobre esta atividade de duas escolhas. Ele não demonstra que o Skydive usa esse protocolo nem que todo jogo mantém regras e placar corretamente.

## Estado entre turnos gerados separadamente

O teste --writing-live --score com gpt-6.3-astra usou uma imagem sintética. O primeiro ensaio saiu do fluxo ao vivo porque o reconhecimento excluía qualquer pedido com “depois”. Após a correção, o mesmo pedido gerou três cenas em 40,6 s. O teste enviou cliques na janela do Piloto e verificou a soma antes e depois de cada escolha. Pérola, Esmeralda e Cálice valeram respectivamente 1, 2 e 3 pontos. O resultado exibiu 6. A geometria e os valores vieram do modelo, e o Piloto calculou o placar. A amostra offline usa os mesmos valores em três estados ligados localmente. A estratégia de armazenamento do Skydive permanece desconhecida.

## Retomar uma partida em outro processo

O inventário do REA em obj/rea-motion.json, linhas 5854 a 5885, mostra SkydiveSessions.AppCloseRecovery e TaskCheckpoint, com referências a journalStore, previews, database e generation. Esses nomes não comprovam a recuperação de jogos específicos no original. O Piloto usa arquivos locais por escolha do usuário.

Em um ensaio com gpt-6.3-astra, o primeiro processo salvou a cena do turno 2 com uma pérola e um ponto. O segundo processo carregou o arquivo e selecionou Safira. O modelo gerou o terceiro turno, a seleção Coroa elevou o total a seis e a resposta mencionou os três itens. O segundo processo não pediu imagens. O primeiro ensaio tinha gerado Cetro em vez de Coroa para o terceiro turno. O teste usou o leitor e o gravador diretamente, sem automatizar o seletor de arquivos do Windows.

## Continuidade da física em arquivos de partida

O campo opcional Physics do arquivo local mantém as dimensões da tela, o centro e a velocidade de cada corpo por identificador e a fração de passo acumulada pelo integrador de 240 Hz. O Piloto não restaura a captura do mouse nem um lançamento armado para pontuar. Arquivos anteriores sem Physics continuam válidos. Essa é uma decisão local. O inventário do REA não confirma o formato de recuperação da física do Skydive.

O teste SaveInFlight compara as posições e velocidades de duas peças e a fração de passo após gravação e leitura, inclusive depois da colisão. RestoredZones cobre mudança de resolução e exige uma nova soltura para pontuar. O teste de desktop --cursor-test salva obj/moving.pilotopartida e verifica o primeiro quadro restaurado antes de o relógio voltar a avançar.

## Velocidade por traço e mudanças de direção

Consultei de novo o executável instalado na versão 26.1215.5372.0 com inspect-native-exports do REA e refiz a leitura dos tipos Swift com tools/SwiftInventory.py. Os campos a seguir vêm do inventário Swift em obj/rea-speed.json. InkCommand.Stroke inclui speed e points. InkMotion.Waypoint inclui point e speed. InkMotion inclui incomingTangent, segmentSpeed e smoothing. Esses nomes indicam que a velocidade pode variar. Não estabelecem a escala, o algoritmo de interpolação ou a desaceleração usada no Skydive.

No Piloto, InkPacing usa o ângulo entre segmentos para distribuir tempo adicional pelos 32 pixels anteriores e posteriores a uma curva. Em um trecho recebido por partes, a direção anterior participa do cálculo. O teste BendSpeed verifica a desaceleração, a ordem dos pontos e a estabilidade em uma reta subdividida. O campo speed controla o ritmo geral de cada marca. Mudar apenas essa propriedade não repinta tinta já visível.

No ensaio --writing-live --pace o gpt-6.3-astra gerou duas estrelas de 11 pontos com velocidades 0,25 e 4. O teste recebeu uma imagem sintética e observou três atualizações na janela do Piloto. Em 1440 × 900, os tempos calculados para os traços completos foram 9,65 e 0,60 segundos. A reprodução offline usa essas formas completas. A entrega incremental e o limite de duração por atualização mudam os tempos ao vivo.

## Texto parcial dentro de uma marca de desenho

O inventário de tipos Swift em obj/rea-speed.json inclui InkText com confirmed, received e final, além de InkWriter com primary e secondary. Os campos não revelam o formato de transmissão do Skydive. No Piloto, a prévia usa palavras completas de uma marca text com coordenadas já conhecidas. O arquivo final passa pelo validador normal. A medição do texto na fonte final identifica retornos de linha. Durante o retorno, só a ponta se move.

Em --writing-live --caption, o primeiro pedido de teste incluiu a palavra “envie” e entrou no fluxo de ferramentas. O segundo pedido retirou a instrução sobre a ordem das propriedades. Com uma imagem sintética, o gpt-6.3-astra gerou um poema em uma única marca. O Piloto começou a pintar versões de 1, 32 e 125 caracteres aos 7,421 s, 7,816 s e 9,423 s. A janela ficou visível antes de a resposta terminar. A reprodução offline usa esses comprimentos com o relógio local.

## Regiões independentes no desenho ao vivo

No inventário local obj/rea-speed.json, InkCloseTargetWindows associa region a revision e frame. InkRegionWindows contém bounds e anchor. InkCloseWindows inclui highlighted, pressed e close. Esses campos sugerem controles por região. A análise estática não determina como o Skydive decide quais traços pertencem à mesma região nem quando mostra o X.

No Piloto, o modelo pode atribuir group às marcas. O conjunto de marcas continua num só quadro para preservar a ordem visual. Após a geração, o Piloto usa os limites de cada conjunto para posicionar os controles. O teste --writing-test envia mensagens de mouse no Windows e verifica que a legenda acompanha a seta, o segundo grupo fica intacto, a revisão muda e os controles voltam ao restaurar o quadro.

No teste --writing-live --pace com gpt-6.3-astra e imagem sintética, a pintura começou com 1 marca aos 8,906 s, passou para 2 aos 10,564 s e 4 aos 15,600 s. O resultado em obj/pace-live.json contém os grupos devagar e rapido e velocidades 0,25 e 4. A janela estava visível durante a geração e terminou com dois controles. Os tempos incluem a espera pelo modelo e variam entre execuções.

## Agrupamento local por proximidade

No mesmo inventário, RasterInkViewWindows.Layer registra regions, target, button, history e cursorPosition. A existência desses campos admite mais de uma interpretação, inclusive um botão que acompanha a região sob o cursor. Ainda falta medir a política de exibição do Skydive.

O Piloto mantém os controles visíveis e usa InkRegions.Resolve apenas no desenho estático concluído. A distância entre limites é medida em pixels. Traços e blocos de texto se conectam entre si por tipo até 6% do lado menor, com mínimo de 20 px. Cada bloco de texto pode se associar à forma compatível mais próxima até 12%, com mínimo de 30 px. Esses valores são escolhas do Piloto. Nomes explícitos distintos têm prioridade. A associação fica gravada mesmo ao apagar uma seta que conectava duas partes. O editor permite rever a escolha com desfazer e refazer.

## Movimento por trajetória no Piloto

InkMotion e InkPenTrace.Frame dão pistas sobre temporização da caneta. Os campos não demonstram que o Skydive use trajetórias de objetos com o mesmo formato. O campo track é uma implementação local do Piloto. O modelo escolhe o desenho e os pontos. O relógio da simulação interpola a posição e o Windows move a camada sem redesenhar o objeto. A reprodução independe de chamadas ao modelo por quadro.

Em --writing-live --track, o gpt-6.3-astra recebeu uma imagem sintética. A caneta acumulou 163 quadros em quatro prévias. A resposta incluiu um avião de papel, 31 destinos e um ciclo de 8000 ms. Foram medidos 36 avanços da interface em 900 ms. O teste acionou Concluir e recebeu a resposta final. A saída está em docs/voo.json. O vídeo em obj/voo.mp4 é uma reprodução com fundo sólido pelo renderizador local a 30 quadros por segundo. A demonstração em --motion-demo --track usa as janelas transparentes reais.

## Orientação durante as curvas

O inventário obj/rea-speed.json associa rotation a ComposerAnimationWindows.Frame e angle a SharedControlCursorsWindows. São componentes da barra e dos ponteiros. Não há evidência nesses campos de como o Skydive orienta objetos desenhados pelo usuário. A interpolação angular pelo arco mais curto é uma escolha local do Piloto.

No novo teste --writing-live --track, o gpt-6.3-astra desenhou o avião voltado à direita e incluiu facing igual a zero. A caneta gerou 190 quadros de prévia e a animação registrou 36 atualizações em 900 ms. A nova resposta substitui o exemplo docs/voo.json. O teste --motion-demo --track --verify-motion conferiu o centro da janela e o alvo do mouse sobre o avião. O vídeo de reprodução obj/voo-curvas.mp4 contém 485 quadros, incluindo a introdução e a volta de oito segundos.

## Escolha de objetos em movimento

O inventário obj/rea-speed.json mostra DrawingInteractionWindows com shapes, viewport, exclusions, hover e press, além de DrawingNodeWindows com id, mark, interactionOffset e surface. Isso não comprova suporte a trajetórias clicáveis no Skydive. A escolha por pixel em uma janela móvel é uma implementação do Piloto.

O teste --writing-live --tap enviou uma imagem sintética ao gpt-6.3-astra e recebeu duas bolas com trajetórias alternadas. A caneta produziu seis prévias. O Windows identificou o centro da bola azul como alvo e deixou o canto transparente livre. O teste enviou as mensagens de pressionar e soltar. O modelo respondeu “Você escolheu a bola azul!”. A demonstração local escolheu a verde no teste --motion-demo --tap --verify-motion.

## Fundo vinculado ao texto

Conferi novamente o SHA-256 do Skydive.exe em OpenAI.Codex 26.1215.5372.0. Ele coincide com o inventário obj/rea-speed.json. InkPlayback inclui textBackground, InkBacking inclui color, off e system, e InkPlatterMotion inclui body, dot, fontSize, multiline e emerging. Esses campos sugerem suporte a fundo e animação de entrada. A transparência, a duração e o algoritmo de contraste são escolhas do Piloto.

O teste --writing-live --backing usou o gpt-6.3-astra com uma imagem sintética. O modelo gerou duas marcas text com identificadores e grupos próprios, cada qual com uma cor de fundo. As atualizações começaram aos 7,797 s, 8,205 s e 10,574 s. A demonstração local usa a mesma resposta em docs/lembretes.json.

### Retomada de desenhos

O inventário do REA em `obj/rea-speed.json` identifica `DesktopCanvasStore` com `persistenceEnabled`, `restoring`, `pendingSave`, `needsSave`, `lastSaveError` e `archiveURL`. Em `CanvasDocumentContents` aparecem versão, posição, escala, fundo e desenho. Esses nomes sugerem restauração de documentos. Não estabelecem o intervalo de gravação, o formato em disco nem o comportamento padrão do Skydive.

O Piloto usa seu próprio formato validado e grava após 450 ms sem alterações quando a pessoa ativa a opção. O teste de desktop `--writing-test` abre dois quadros, encerra a sessão local, reabre os quadros e verifica a posição das letras e a remoção pelo X. A simulação usa o mesmo processo e uma pasta temporária.

### Escala de quadros e legendas

No inventário do REA, `DrawingSurfaceWindows` separa `viewBox`, `canvasScale` e `textScale`. Os nomes não especificam a fórmula de escala. O Piloto registra `CanvasWidth` e `CanvasHeight` em seus arquivos e usa uma escala uniforme para as fontes e a espessura dos traços ao restaurar. As posições continuam relativas a cada eixo. Os testes `RestoreButtonLayout` simulam mudanças de proporção. Eles não medem uma troca física de monitor nem a mudança de DPI com o quadro ainda aberto.

### Painéis interativos independentes

Os metadados locais de `DrawingGestureWindows` incluem `begin`, `move`, `close` e `end`. O inventário por si só não comprova como o Skydive coordena vários jogos. A agregação de eventos por painel é uma decisão do Piloto. Os painéis compartilham uma única solicitação ao modelo. Cada partida local avança com seus próprios gestos.

Em `--writing-test`, três painéis intercalam fechamento pelo X, opção repetida, clique e etapa local com pontos. O teste usa a barra com servidor simulado. Em `--writing-live --panels`, o GPT-6.3 Astra recebeu uma única imagem sintética de 1440 × 900, gerou os painéis Comida e Bebida e identificou Pão e Suco após os cliques simulados em ordem inversa. O teste com modelo usa duas janelas de interação diretamente. `--pen-demo --export-panels` renderiza a resposta de `obj/panels-live.json` em `obj/paineis.png`. A imagem mostra a arte final sobre fundo de teste e não inclui os controles do Windows.

### Destinatário do teclado e escrita em segundo plano

O inventário local do REA registra `virtualKeyboardInput` e `keyboardQuietPeriodMilliseconds`. Em `DesktopKeyboardWindows` aparecem `textRecipient`, `heldScans` e `sharesModifierCheck`. A estrutura `TextRecipient` contém `foreground`, `control`, `thread` e `process`. Esses nomes não estabelecem como o Skydive envia teclas ou quais aplicativos aceita.

No modo independente, o Piloto consulta o Windows antes da revisão de uma etapa global de teclado e confere novamente a janela ativa, o controle nativo com foco, a thread e o processo antes de cada bloco de digitação ou atalho. O ditado também protege os blocos. A conferência não distingue dois campos virtuais que compartilham o mesmo controle nativo e não elimina alterações de foco durante um bloco já enviado.

Para acrescentar texto em um campo visível de outro aplicativo, o modelo pode usar `append_text` com coordenadas e apenas o trecho novo, incluindo o separador. A ação segue a revisão de escrita e confere a identidade do alvo e o recorte antes de agir. Funciona em campos padrão Edit compatíveis em segundo plano. O auxiliar usa mensagens nativas para selecionar o fim, inserir texto e tentar restaurar a seleção anterior. Ele consulta comprimento e seleção, sem ler o conteúdo nem usar a área de transferência. O limite é de 5.000 unidades UTF-16 por trecho e 65.534 no campo após a operação, respeitando também o limite do controle.

Campos cobertos, protegidos, somente leitura ou incompatíveis são recusados. Uma falha de confirmação depois do envio pode significar que a edição ocorreu. O Piloto orienta conferir o resultado antes de repetir. O modo `--cursor-test` usa processos de teste separados para verificar os campos, o ponteiro e a janela ativa.

### Cursor preto e edição com posição própria

O inventário do REA distingue os tratamentos `cua` e `skydive` em `CursorTreatment`. Há referências a `press`, `ripples`, `scale` e `trail` em `SkydiveCursorFrame`. A referência solicitada é a seta preta com borda branca. O Piloto localiza `app/resources/skydive/CUACursor.tiff` no pacote OpenAI.Codex do usuário e lê o ícone em memória. O arquivo instalado contém imagens de 28 e 56 pixels. A posição de clique foi estimada pelo contorno a cinco pixels do canto superior esquerdo na versão de 28 pixels. O Piloto usa a escala do monitor, uma suavização local e um pulso de 300 ms ao clicar. Sem o recurso instalado, desenha uma seta preta vetorial. A demonstração `DemonstrarCursor.cmd` percorre uma rota por cerca de seis segundos e não envia cliques para os aplicativos.

No modo independente, um clique simples do modelo em um campo Edit compatível de segundo plano usa `EM_CHARFROMPOS` para determinar a posição de inserção. O Piloto guarda uma seleção própria para esse pedido. Home, End e Ctrl+A ajustam essa seleção. As ações seguintes de digitar e colar conferem o alvo por coordenadas, identidade do controle, comprimento anterior e área visível. A revisão indica se a operação insere texto ou substitui o campo inteiro. Nenhuma tecla global ou operação de área de transferência é necessária para esse fluxo. A edição nativa altera a seleção do controle por um instante e tenta restaurá-la ao fim.

O teste `--cursor-test --field-only` usa processos separados para a janela ativa e o campo de destino. Ele insere um prefixo, seleciona o conteúdo inteiro e substitui com uma colagem virtual. Um caractere enviado à janela ativa durante a etapa de revisão continua nessa janela. O teste também verifica o bloqueio de uma escrita quando o campo é coberto. Os dois programas de teste usam controles nativos do Windows. Isso não prova isolamento para navegadores, superfícies de jogos, aplicações elevadas ou editores personalizados. Uma troca do texto por outro do mesmo comprimento que não altere o recorte pode escapar à conferência.

### Entrada no navegador isolado

Em uma página local de teste, a escrita via UI Automation com `ValuePattern.SetValue` no Chrome visível em segundo plano inseriu o texto e ativou o navegador. A janela que simulava a digitação do usuário registrou perda de foco. Por isso o Piloto filtra os controles incompatíveis já na sondagem de campos em segundo plano e repete a verificação antes do envio.

No navegador temporário do Piloto, a ação `browser` aceita `click` com seletor CSS único e `insert` opcional. O Piloto localiza o centro visível, confere a posição depois de mover o ponteiro e envia os eventos de mouse pelo protocolo do navegador. Para inserir texto confere o tipo do campo e o foco após o clique. A página pode mudar entre as verificações. O clique já pode ter ocorrido se a inserção for recusada. A operação usa o perfil independente do Piloto, sem importar cookies ou abas pessoais. É uma implementação local. A análise estática não confirma qual mecanismo o Skydive usa para essa tarefa.

O teste `--cursor-test --web-field-only` usa um formulário local, um navegador descartável visível, uma janela com o texto do usuário e o navegador isolado. Verifica o clique, texto Unicode, seletor ambíguo, campo de senha, desvio de foco e a preservação da janela ativa e do ponteiro físico.

### Edição parcial com teclado independente

Após um clique simples em um Edit de segundo plano compatível, as setas, Home e End ajustam a posição privada do Piloto. Shift com essas teclas estende ou reduz a seleção. Ctrl+A seleciona todo o campo. Home e End usam os limites da linha. Ctrl+Home e Ctrl+End usam os limites do campo inteiro. As setas verticais preservam a coluna em caracteres visíveis mesmo ao atravessar linhas curtas. O Piloto segue as quebras de linha explícitas e a ordem lógica do texto. A quebra automática por largura e o alinhamento em pixels de fontes proporcionais não entram no cálculo. Backspace e Delete apagam a seleção ou o caractere adjacente e passam pela revisão normal quando ela está habilitada. O texto digitado substitui a seleção.

Para navegar por caracteres, o auxiliar de acessibilidade lê temporariamente o valor de um Edit verificado, confere o comprimento e calcula limites com `StringInfo.ParseCombiningCharacters`. O auxiliar devolve posições UTF-16 e a coluna desejada nessa consulta. Isso preserva sequências como emojis compostos, acentos combinados e CRLF. A seleção fica no Piloto até a escrita. Uma alteração simultânea de mesmo comprimento no mesmo campo pode escapar da verificação. O usuário e o agente devem trabalhar em campos distintos.

O teste `--cursor-test --field-only` usa Backspace após um emoji, seleciona com Shift+Esquerda, substitui a letra e usa Delete. Confere os dois textos, a janela em primeiro plano e a posição do mouse. Com a opção adicional `--multiline`, o teste escreve três linhas, sobe uma linha, seleciona de Home a Shift+End e substitui somente a linha central. Essa implementação é própria do Piloto. Os metadados do Skydive não comprovam como o produto resolve a edição parcial.

### Movimentos do ponteiro privado

No modo independente, a ação explícita `move` entrega `WM_MOUSEMOVE` na posição final dentro da área cliente de uma janela compatível. O movimento intermediário da seta é visual. Isso evita acionar menus ou alterar campos nas janelas que a seta atravessa. Sobre uma barra de título, a seta continua visível. Aplicativos que consultam diretamente a posição do mouse do sistema podem ignorar o evento ou não exibir uma dica.

O caminho de mensagens de clique, rolagem e início de arraste memoriza o processo, a janela filha, a raiz e o ponto na área cliente antes da aproximação. Se outra janela cobrir o destino ou a janela mudar de lugar antes do envio, a ação para. Durante um arraste, movimentos e soltura ficam vinculados à janela de origem. O Piloto verifica processo e raiz antes de cada envio. Esta conferência não identifica uma mudança de conteúdo dentro do mesmo controle. A revisão visual e a validação de acessibilidade continuam separadas.

O teste `--cursor-test --hover-only` usa duas janelas de processos de teste. Eventos de movimento enviados à janela ativa simulam a atividade do usuário enquanto o Piloto aponta na outra janela. Mede foco, posições e recebimento de eventos, depois cobre e desloca a janela de destino. O teste não move o ponteiro físico. O modo `--field-only --moving-pointer` continua reservado à validação com movimento físico simultâneo.

### Tempo nas interações

O inventário local do REA registra `SkydiveClock.DeadlineTimerWindows` com `queue`, `fire`, `strict`, `deadline`, `timer` e `fallback`, além do tipo aninhado `WaitableTimer`. Esses dados indicam suporte a prazos no executável. Eles não demonstram como o Skydive especifica tempos em jogos. O contrato `after` é uma escolha do Piloto.

O Piloto compara um prazo monotônico com o relógio do Windows e atualiza o texto da contagem quando muda o segundo. A atualização preserva o botão de fechar e não reinicia o traçado. Cada painel possui seu prazo. A mensagem de expiração é separada do evento de clique. O atraso do processamento da interface pode retardar a transição, em particular enquanto uma peça é arrastada. O teste `--cursor-test --timer-only` verifica o arquivo de memória, pontuação, prazo salvo, pausa, clique e expiração.

Em `--writing-live --timed`, o GPT-6.3 Astra recebeu uma tela sintética, gerou “Teste de reação”, uma contagem em segundos e o botão “Tocar”. O Piloto mostrou a prévia durante a geração. A expiração ocorreu em aproximadamente três segundos sem clique, e o modelo respondeu “Tempo esgotado.”. Esse ensaio cobre uma solicitação por texto.

### Variação de rodadas

A leitura de metadados do Skydive não comprova a existência de sorteios locais entre cenas. O campo `deal` é uma implementação do Piloto para responder ao pedido de jogos variados sem código por jogo. O arquivo de memória usa um conjunto de três cenas iniciais, cada uma com seu próprio caminho de pergunta e resposta. O teste de desktop lê a cor central realmente declarada na cena, envia a resposta e verifica a pontuação de cada rodada. A leitura é feita sobre os dados da arte e não por análise de pixels.

No teste `--writing-live --deal`, o GPT-6.3 Astra recebeu uma imagem sintética de 1440 × 900 e criou a cena inicial e as três cartas. Durante a geração houve prévias animadas de texto. A automação selecionou Sortear três vezes pelo identificador local. O Piloto mostrou Sol, Mar e Lua e, após Fim, o modelo concluiu a conversa. As cenas dessa execução estão em [tres-cartas.pilotopartida](tres-cartas.pilotopartida). O ensaio de cliques no arquivo é separado da geração.

### Convites de jogo e respostas visuais

O Piloto verifica o pedido de desenho antes de interpretar “em tempo real” como monitoramento. A escolha por texto consulta a geometria dos rótulos já diagramados no painel e devolve ao modelo o identificador original do alvo. A posição relativa só é usada em uma linha ou coluna de duas a seis opções estáticas. Uma referência explícita a um painel inexistente não é aplicada a outro. Essas regras são locais e não descrevem o reconhecimento interno do Skydive.

Em `--writing-live --deal`, um pedido começando por “Vamos jogar” sem mencionar a tela abriu a prévia com o GPT-6.3 Astra sobre uma imagem sintética. As três seleções “Eu escolho Sortear” produziram Lua, Mar e Sol. O modelo respondeu “Fim” após a última escolha. O teste usa texto e não mede a transcrição do microfone.

### Escolha falada em cenas geradas

O Piloto usa a mesma geometria para associar legendas aos alvos e sugerir vocabulário ao Whisper local em português. O teste com áudio sintético do Windows e cliente simulado reproduziu uma leitura incorreta de “o botão Praia” como “botar um praia”. Com os nomes visíveis como contexto, o reconhecedor transcreveu “o botão praia” e a cena devolveu A. Também selecionou B por posição ordinal e C por posição à direita, apesar da ordem C, A, B dos alvos na entrada. A opção inexistente “montanha” deixou a cena aberta. O teste não utiliza microfone físico nem demonstra qual transcritor o Skydive usa.

### Dois campos de texto na mesma janela

O Piloto pode editar um segundo controle Edit nativo enquanto o primeiro recebe a digitação do usuário na mesma janela ativa. O clique simples sobre o segundo campo cria uma seleção privada. O Piloto verifica o controle que recebe o teclado ao fixar o alvo, ao clicar e antes de escrever. Quando o usuário passa a trabalhar no campo do agente, a edição privada pendente é interrompida. A posição do mouse físico é independente dessa decisão.

O teste usa dois controles WinForms de um processo de teste. Envia um caractere ao campo do usuário por mensagem de janela e confere o foco, o comprimento desse campo, o conteúdo do segundo e a posição do mouse. Essa verificação não cobre editores web, campos personalizados nem duas pessoas digitando simultaneamente no mesmo documento. É uma implementação local do Piloto.

### Mudança de foco entre chamadas do modelo

Após um clique simples do agente em um Edit nativo que recebe o teclado, o Piloto registra a identidade do campo, a posição do clique, o comprimento do texto e os limites da seleção. A captura da seleção não lê o conteúdo. Se o usuário passar a outro campo ou aplicativo antes da próxima ação, o Piloto compara esses dados e verifica se o controle continua visível no ponto original. Se a verificação passar, a edição continua pelo cursor privado, com a revisão configurada para escrita. Uma nova solicitação descarta o vínculo.

O caminho foi testado com chamadas separadas de execução de ações no Windows, sem consulta a um modelo remoto. Uma seleção alterada entre chamadas causou uma pausa. O teste não detecta todas as alterações possíveis. Por exemplo, uma troca de texto que mantenha o comprimento e os limites da seleção pode passar pela comparação. A transferência ocorre entre etapas. Uma mudança durante o envio global de um bloco de texto continua sujeita à interrupção.

### Força contínua definida pelo modelo

A extensão `drive` pertence ao Piloto. A investigação não estabeleceu se o Skydive usa esse mecanismo. Em `--motion-live --drive`, o GPT-6.3 Astra recebeu uma imagem sintética de 1440 × 900 e criou uma cena com dois controles de aceleração oposta, uma esfera e uma saída. A simulação passou de 0 para cerca de 240 px/s após 300 ms à direita e caiu para 154 px/s após 100 ms na direção oposta. O arquivo [impulso.json](impulso.json) contém a cena dessa execução.

O teste separado de desktop envia eventos de mouse à camada de entrada, observa o deslocamento real da janela da esfera e consulta a velocidade da simulação após soltar o botão e inverter a direção. Também verifica a perda de captura e a escolha pelo nome. Não usa microfone físico. A demonstração local funciona com o arquivo salvo e não depende de uma nova geração.

### Movimento do cursor preto

A consulta ao inventário local `obj/rea-speed.json` confirmou os campos `position` e `progress` em `SkydiveCursorFrame.Ripple`, `point` e `radius` em `Node`, além de `lastTimestamp`, `driveVelocity`, `tail` e `reduced` no movimento. Esses nomes dão pistas sobre o desenho de cada quadro. Não revelam os parâmetros do Skydive.

No Piloto, [CursorFlight](../src/Piloto/Desktop/CursorFlight.cs) usa a resposta de uma mola com amortecimento crítico, normalizada para completar o deslocamento entre 80 e 245 ms conforme a distância e a escala do monitor. O cálculo usa tempo monotônico e a mesma trajetória pode ser amostrada em ritmos diferentes. O modo independente aguarda a chegada antes do gesto. Movimentos lentos e arrastes já possuem posições intermediárias e seguem esses pontos diretamente. Com a preferência de animações reduzidas do Windows, a seta vai diretamente ao alvo e dispensa o rastro e o anel.

O [overlay](../src/Piloto/Desktop/CursorOverlay.cs) desenha o rastro em sentido oposto à velocidade e centraliza o anel na ponta que clicou. O anel dura até 300 ms, desaparecendo antes se a seta se afastar mais de 20 pixels lógicos. `UpdateLayeredWindow` aplica a posição, o tamanho e os pixels na mesma chamada. O Piloto atualiza depois o retângulo que o WinForms mantém em memória. O ícone preto continua vindo do arquivo local `CUACursor.tiff` quando disponível. A [demonstração do cursor](../DemonstrarCursor.cmd) usa o mesmo deslocamento sem enviar cliques aos aplicativos.

### Escolha de tela

O inventário Swift local registra `DisplayOverview` com displays, activeIndex e strip, `DisplayThumbnails` com images, tiles e completeness e `DisplayCaptureSet` com targets e layout. Esses nomes sugerem uma visão geral das telas. A localização e o comportamento exatos do controle no Skydive permanecem sem confirmação.

O Piloto oferece prévias sob demanda no menu da bandeja. As imagens pequenas são mantidas apenas pelo seletor. A janela solicita exclusão de captura ao Windows e omite as miniaturas se a solicitação falhar. A seleção vale para a sessão em curso e volta ao modo automático quando o Windows anuncia mudança de tela. O modelo recebe os limites das áreas úteis em coordenadas globais e uma indicação separada para o espaço local da cena interativa quando há uma tela fixada.

No teste `--tray-test`, o Windows registrou a afinidade 0x11 no seletor e a prévia da tela conectada estava presente. Um clique no centro de uma cena na área útil produziu a escolha esperada. Os testes de unidade usaram dois monitores simulados com origens negativas e áreas úteis distintas. Não houve ensaio com duas telas físicas, mudança de DPI entre monitores ou verificação de todos os métodos de captura de terceiros.

### Recuperação de uma vez pendente

No inventário, `TaskCheckpoint` inclui journalStore, database, generation e dirtyNotes. `SessionRecovery` inclui reconnect, newConversation e waitingForAccess. Os registros não provam que o Skydive salve jogos nesse formato. O Piloto usa seu próprio arquivo local validado, com substituição atômica e limite de 1 MB. O arquivo se chama `pending-turn.pilotopartida` e a opção de salvamento usa o marcador `remember-games`. O comando de pausa avulsa não cria esse marcador.

Com a opção ativada, o Piloto verifica a mudança de vez no temporizador da interface. Cenas com relógio, movimentos, desenho manual ou mudança de posição recebem atualizações adicionais em intervalos de aproximadamente 2,5 segundos. Uma ação em curso, uma prévia ou uma cena de resultado não substitui um turno válido. Se houver interrupção durante um gesto, a recuperação pode levar à última atualização estável.

Dois processos de teste em sequência verificaram o encerramento durante a espera e a retomada local da vez 2 com 7 pontos. A resposta seguinte levou a 9 pontos. A execução também verificou que concluir ou fechar pelo X remove a cópia, que esquecer remove a preferência e que a pausa avulsa pode ser retomada pela bandeja mantendo o rascunho da barra.

### Pausa de tarefas do agente

O REA identificou os tipos TaskCommand, TaskListQuery e TaskCheckpoint. Esses nomes sugerem gerenciamento de tarefas e registro de progresso. O formato de armazenamento e as regras de retomada abaixo são decisões do Piloto.

Na barra, durante um pedido de texto em modo agente, use `pausar tarefa roteiro`. A pausa interrompe a atividade mesmo se a gravação falhar. Um nome já usado por outra tarefa preserva a cópia anterior. Use `listar tarefas`, `retomar tarefa roteiro` ou `esquecer tarefa roteiro`. Sem nome, a primeira pausa usa `principal`. Ao pausar novamente uma tarefa retomada, o nome é mantido por padrão.

O arquivo paused-tasks.dat fica ao lado das preferências e usa DPAPI do usuário do Windows. Há espaço para 16 tarefas com pedidos de até 16 mil caracteres. O pedido pode conter informações pessoais. A cópia inclui o plano informado pelo modelo e a identificação da conexão. Imagens, lotes de ações, autorizações e chaves de conexão ficam fora dessa cópia.

A retomada exige o mesmo provedor e, em conexão personalizada, o mesmo endereço. O Piloto inicia um novo cliente com novos limites e orienta o modelo a verificar a tela e perguntar se o efeito de uma ação anterior estiver incerto. A decisão do modelo de repetir uma etapa ainda exige validação em cenários reais. Se o turno terminar com STATUS: done, o Piloto remove a versão retomada. Esc e falhas de conexão preservam o último ponto salvo explicitamente.

### Verificação da retomada com modelo real

O teste `--resume-live` gravou um pedido e um plano de duas etapas em uma pasta temporária com a mesma proteção da barra. Em duas sessões novas do GPT-6.3 Astra, o modelo recebeu o pedido restaurado e imagens sintéticas de um lote de etiquetas. O teste sorteou a posição do botão de prévia e um código de cinco dígitos. A ferramenta simulada registrou as ações sem operar aplicativos reais.

Com a geração confirmada, o modelo clicou uma vez em Abrir prévia e informou o código lido na tela seguinte. Com falha de comunicação e resultado desconhecido, pediu confirmação sobre o risco de duplicação sem clicar. As consultas de leitura e ampliação foram registradas como observações. Esses casos verificam decisões específicas do modelo. A integração da barra e o cancelamento da conexão anterior foram testados separadamente com cliente simulado.

### Quebras de linha e seleção no teclado privado

O Piloto trata Enter e Shift+Enter como inserção de CRLF em controles Edit nativos de várias linhas com cursor privado. O usuário vê “Quebra de linha” na revisão. Espaço também passa pela revisão de escrita. Ctrl+Shift+Home e Ctrl+Shift+End estendem a seleção privada até os limites do texto. O mecanismo mantém as verificações de janela, controle, foco e tamanho do campo. Um Enter em campo privado de linha única não envia uma tecla global.

### Teclado privado em RichEdit 4.1

O Piloto reconhece a classe RICHEDIT50W e o controle equivalente do WinForms quando o Windows expõe um campo editável com identidade verificável, nome, ValuePattern e TextPattern. O teste usou um RichTextBox em um processo separado. O suporte foi implementado e medido no Piloto. Não foi possível confirmar se o Skydive usa o mesmo mecanismo.

Um clique simples em campo visível e sem foco posiciona o cursor privado por TextPattern.RangeFromPoint. No teste, o texto Alpha seguido de Beta em outra linha ocupou 11 unidades em WM_GETTEXTLENGTH e 10 no intervalo do documento. O Piloto usa uma posição por quebra de parágrafo na seleção e confere a contagem com CRLF para a janela. A edição parcial usa EM_REPLACESEL para preservar a formatação ao redor do trecho.

O auxiliar local de acessibilidade lê o texto do RichEdit para verificar posições, detectar conteúdo alterado e confirmar o resultado. A navegação privada devolve posições e um resumo SHA-256 temporário do texto ao processo principal. O resumo e o texto lido por essa operação não entram no retorno da ferramenta ao modelo. A captura de tela e a leitura explícita de controles são operações separadas. Alterações que afetam apenas estilos não mudam o resumo. A verificação de conteúdo vale para o cursor privado do RichEdit. Uma substituição completa com set_value pode mudar a formatação.

Por precaução, a escrita em segundo plano recusa textos iniciados por chave e barra invertida, inclusive após espaços. No teste sem essa verificação, o próprio controle interpretou a entrada como RTF. Objetos incorporados representados por U+FFFC e documentos com contagens de caracteres incompatíveis também são recusados. O campo tem de permanecer visível durante a operação.

A execução de `--cursor-test --rich-field` verificou seleção da segunda linha, troca por “ação”, Enter, inserção de “fim” e preservação de “Alpha” em vermelho enquanto a janela do usuário recebeu um caractere e manteve o foco. A troca externa de Alpha por Bravo durante a revisão impediu a escrita pendente. O teste também verificou a recusa de RTF e a substituição completa com texto simples de várias linhas.

### Resposta escrita dentro da interação

O Piloto aceita um campo de resposta livre por estado de um painel. O modelo desenha a pergunta e reserva um retângulo vazio com um único alvo do tipo `input`, com largura mínima de 300 e altura mínima de 100 na escala de 0 a 1000. A área em pixels precisa comportar pelo menos 255 por 58. O Piloto cria a caixa de texto identificada, limitada a 240 unidades UTF-16, e o botão Enviar. O campo aparece sem pedir foco, acompanha o deslocamento do desenho e solicita exclusão das capturas do Windows. Use apenas respostas sem dados sensíveis.

O botão envia a resposta ao modelo como dado da atividade. A primeira submissão apaga o texto do campo e desativa o botão enquanto aguarda. O X antes do envio cancela e descarta o rascunho. Partidas salvas guardam o desenho e a pergunta, sem o rascunho. A resposta não aceita temporizador, opção falada, transição local, pontuação automática ou movimento no mesmo estado. O modelo pode criar o próximo turno a partir dela. A interface do campo é uma implementação do Piloto. O inventário de tipos do REA não demonstrou uma implementação equivalente no Skydive.

Na execução com GPT-6.3 Astra e uma imagem sintética, o modelo gerou uma estrela e uma pergunta. O teste inseriu um número aleatório no controle real, aguardou e acionou Enviar. O modelo recebeu o evento sem outra captura e respondeu com o dobro correto. Duas execuções verificaram 666 → 1332 e 823 → 1646. O segundo teste também conferiu o bloqueio do campo durante a espera. A conta é apenas o critério de verificação do teste. O Piloto não tem uma regra local para esse desafio.

### Várias respostas no mesmo turno

O formato `input` aceita de um a quatro campos por painel. Cada alvo corresponde a um campo obrigatório com identificador único e até 240 unidades UTF-16. O modelo reserva os espaços e desenha as perguntas. O Piloto numera os campos de cima para baixo e da esquerda para a direita em caso de empate. Tab e Shift+Tab navegam entre as respostas. O último campo apresenta o botão de envio conjunto. Só é possível enviar depois de preencher todos. Os campos ficam bloqueados e vazios durante a espera. Ao fechar pelo X antes do envio, o Piloto descarta todos os rascunhos.

O evento com uma resposta mantém os atributos `id` e `value`. Com duas ou mais, `responses` contém pares de identificador e valor. O histórico local registra a conclusão do turno sem copiar os valores. Cada painel independente tem seu próprio conjunto de campos. O modo de painéis simultâneos continua reunindo os resultados quando todos terminam.

Em dois testes com o GPT-6.3 Astra, o agente desenhou um desafio de subtração com moedas e dois campos. O teste escolheu os números depois da criação da cena, preencheu os controles e acionou o envio. As respostas foram 343 para 694 menos 351 e 577 para 873 menos 296. A verificação local também colocou os campos em ordem inversa no JSON e conferiu a associação de cada valor ao identificador, a edição antes do envio e a navegação com Tab. A quantidade máxima de quatro foi verificada no validador. A prévia abaixo reúne o desenho e os controles do segundo teste sobre um fundo sintético.

![Desafio com dois campos e envio conjunto](images/piloto-respostas.png)
