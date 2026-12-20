# Piloto e Skydive — pendências para a paridade 1:1

**Ponto de pausa em 20/12/2026.** A referência analisada foi o Skydive para Windows do pacote OpenAI.Codex 26.1215.5372.0. A paridade ainda está em aberto. As prioridades abaixo seguem os problemas relatados pelo usuário.

## Prioridade 1 — uso simultâneo do computador

| Área | O que ainda falta | Como verificar |
|---|---|---|
| Mouse e teclado independentes | Ampliar o suporte a aplicativos com controles personalizados e a abas já abertas. Hoje há um ponteiro virtual, edição privada em campos Edit e RichEdit compatíveis e um navegador isolado. Ações que dependem do teclado global ainda compartilham o foco. | Digitar em uma janela enquanto o Piloto clica, arrasta e escreve em outra. Trocar de aplicativo e mover o mouse durante a tarefa. Conferir foco, seleção, ponteiro e conteúdo dos dois lados. |
| Conflitos de entrada | Tratar mudanças de foco no meio de uma escrita e alterações externas do mesmo tamanho nos campos Edit simples. A verificação de conteúdo feita no RichEdit ainda não cobre mudanças exclusivas de formatação. | Alterar o campo durante a revisão, encobrir a janela e interromper um arraste com Esc. Confirmar que nenhuma tecla ou botão fica pressionado e que nenhum texto vai para o campo errado. |
| Cursor preto | Comparar a aparência e o movimento com o Skydive em vídeo. O Piloto já usa o ícone local CUACursor.tiff quando disponível. Faltam confirmar e ajustar a reação ao pressionar, segurar, soltar, dar clique duplo e voltar à barra. | Filmar o mesmo percurso nos dois aplicativos e comparar a ponta, os anéis, o rastro e a resposta em diferentes escalas. |
| Piscadas e vários monitores | Verificar a estabilidade do desenho e do ponteiro durante capturas repetidas, mudança de janela e passagem entre telas físicas com escalas diferentes. | Usar duas telas com DPI distinto. Observar a tela diretamente durante as capturas, pois o próprio overlay pode ficar fora da gravação. Conferir a posição de setas, botões e X. |

## Prioridade 2 — desenhos e interações gerados pelo agente

| Área | O que ainda falta |
|---|---|
| Apontar arquivos | Validar a seta no Explorador de Arquivos real em modos de lista, detalhes e ícones, com itens homônimos, rolagem e janelas sobrepostas. Definir como conduzir a busca quando o arquivo está fora da tela. Os testes com listas controladas não cobrem todos esses casos. |
| Caneta e texto | Comparar velocidade, pressão, entrada e saída da ponta, curvas, fontes e fundos com a referência. Conferir centralização de textos longos, acentuados e multilinha em botões de diferentes formatos, inclusive durante a animação. |
| X e edição individual | Validar agrupamento em desenhos próximos ou sobrepostos. Confirmar que fechar ou mover um desenho durante a geração preserva os demais e que o modelo respeita a mudança no turno seguinte. Ampliar o histórico de alterações, hoje limitado a oito eventos vetoriais. |
| Interações livres | O modelo já gera cenas com botões, arraste, desenho, texto, movimento, tempo e pontuação. O formato ainda limita cada atividade a 24 estados e quatro painéis. Um turno com texto aceita até quatro campos obrigatórios, sem outros tipos de alvo, física ou temporizador no mesmo estado. Falta combinar esses recursos em atividades inéditas. |
| Jogos e turnos | Jogo da velha e pedra, papel e tesoura ainda têm caminhos específicos. Verificar a mesma experiência com regras inéditas geradas pelo modelo, sem código por jogo. Comparar o tempo de resposta, a espera pela vez do usuário, o tratamento de cliques repetidos e a continuidade após interrupções. |
| Física e animação | A simulação atual tem regras locais e limites de corpos, colisões e trajetórias. Medir fluidez sob carga e continuidade entre turnos. O REA ainda não confirmou como o Skydive implementa a física ou quais recursos oferece. |
| Quadros persistentes | Falta fundo global do quadro. Confirmar se há formato original acessível para intercâmbio. Verificar restauração de atividades com vários painéis e posições após mudanças de monitor. Rascunhos de resposta ficam de fora intencionalmente. |

## Prioridade 3 — continuidade, voz e equivalência geral

- **Tarefas.** Já é possível pausar, listar, retomar e esquecer tarefas de texto por nome. Faltam fila persistente, pesquisa paginada, alternância por voz e recuperação após falha sem pausa manual. Validar tarefas reais com efeitos externos incertos, sem repetir ações nem reaproveitar aprovações.
- **Voz.** Testar com microfone físico, ruído, interrupções, mudança de dispositivo e fala simultânea à reprodução. Conferir se a escolha falada chega ao painel e ao turno corretos. Os ensaios com áudio sintético cobrem apenas parte desse fluxo.
- **Barra, captura e mídia.** Comparar a barra em repouso, escuta, execução e revisão, incluindo transições e indicadores. Medir cadência de captura, áudio e codificação nas mesmas condições.
- **Histórico e diagnóstico.** Faltam linha do tempo multimídia, notas com limites por tarefa e inspeção visual da sequência de desenhos e eventos.
- **Inteligência e serviços.** Comparar os mesmos pedidos nos dois aplicativos, incluindo pedidos ambíguos, correções e mudanças de ideia. A análise local não identifica integralmente os modelos, as instruções do servidor, o roteamento, as políticas por conta nem o escopo dos arquivos virtuais.

## Evidências para retomar

A última suíte registrou **773 testes aprovados**. Os testes com GPT-6.3 Astra usaram telas sintéticas em vários cenários. Esses resultados demonstram capacidades do Piloto e ainda não comprovam equivalência entre os dois aplicativos.

Ao retomar, começar pelo teste de digitação simultânea em duas janelas. Registrar a versão de cada aplicativo, o pedido, o que ocorreu em cada um e a diferença observada. Os nomes encontrados pelo REA são pistas para investigação. Uma função só deve ser considerada equivalente depois de observada nos dois produtos.

- [Relatório do REA, matriz de capacidades e testes realizados](rea-skydive-windows.md)
- [Modos de teste do Windows](../tests/Piloto.DesktopTests/README.md)
- [Prévia do painel de duas respostas gerado pelo modelo](images/piloto-respostas.png)
