# Changelog

Todas as mudanças relevantes do **PC Control Hub** são documentadas neste arquivo.

## [v2.1.0]

### Monitor de Desempenho e Sensores de CPU sem UAC
- Novo serviço de telemetria em segundo plano (`PCControlHubTelemetry`), instalado e atualizado automaticamente pelo instalador do PC Control Hub e removido na desinstalação.
- O **Monitor de Desempenho (Overlay + FPS)** e os sensores protegidos de **temperatura, clock e pico de clock da CPU** agora funcionam normalmente em **modo de usuário padrão (sem pedir UAC)**, mantendo captura via ETW (100% compatível com anti-cheats, sem injeção de DLL).
- Economia de recursos em repouso: o serviço ativa a sessão ETW e a coleta de sensores somente sob demanda e desliga automaticamente após 10 segundos de inatividade.
- Adicionado controle de **Opacidade geral** (20% a 100%) ao lado da **Opacidade do fundo**, aplicado em tempo real na pré-visualização e no overlay sobre jogos.
- Para uso portátil, foi adicionado o botão **Ativar serviço de telemetria** quando o serviço ainda não estiver instalado.

### Auditoria e Ajustes de Privilégios (UAC)
- **Removido UAC desnecessário:** alternar o **Plano de Energia** agora funciona diretamente sem solicitar UAC.
- **Elevação sob demanda corrigida onde faltava:** ajustes do sistema em `HKLM` (mantendo aceleração do mouse em `HKCU` sem UAC), itens de sistema na **Inicialização Limpa** (`HKLM`, Pasta Inicializar comum e tarefas agendadas elevadas), reversão de alterações de `HKLM` no histórico de auditoria e limpeza de cache DNS ao executar a **Revisão Semanal** manualmente.
- Removida a opção de limpeza automática de memória standby ao iniciar jogos nos **Perfis de Jogos**, mantendo o serviço de telemetria estritamente somente leitura e sem interrupções durante jogos.

### Qualidade
- **62/62 testes unitários** aprovados em `Release`.

## [v2.1.0-beta2]

### Sensores de CPU sem UAC
- Estendido o serviço de telemetria (`PCControlHubTelemetry`) com coleta sob demanda de sensores de hardware (`SENSORS`), restaurando a exibição de **temperatura, clock e pico de clock da CPU** no **Painel**, **Hardware Monitor** e **Monitor de Desempenho** em modo usuário padrão (sem UAC).

### Monitor de Desempenho
- Adicionado controle de **Opacidade geral** (20% a 100%) ao lado da **Opacidade do fundo**, aplicado em tempo real na pré-visualização e no overlay sobre jogos e persistido automaticamente.

### Auditoria e Ajustes de Privilégios (UAC)
- **Removido UAC desnecessário:** alternar o **Plano de Energia** agora funciona diretamente sem solicitar UAC.
- **Elevação sob demanda corrigida onde faltava:**
  - Ajustes do sistema em `HKLM` (mantendo o ajuste de aceleração do mouse em `HKCU` sem UAC).
  - Itens de sistema na **Inicialização Limpa** (`HKLM`, Pasta Inicializar de todos os usuários e tarefas agendadas elevadas), mantendo itens do usuário sem UAC.
  - Reversão de alterações de `HKLM` no histórico de auditoria.
  - Limpeza de cache DNS ao executar a **Revisão Semanal** manualmente.
- Removida a opção de limpeza automática de memória standby ao iniciar jogos nos **Perfis de Jogos**, mantendo o serviço de telemetria estritamente somente leitura e sem interrupções de UAC durante jogos.

### Qualidade
- **62/62 testes unitários** aprovados em `Release`.

## [v2.1.0-beta1]

### Monitor de Desempenho sem UAC (Serviço em Segundo Plano)
- Novo serviço de telemetria em segundo plano (`PCControlHubTelemetry`), instalado e atualizado automaticamente pelo instalador do PC Control Hub e removido na desinstalação.
- O **Monitor de Desempenho (Overlay + FPS)** agora funciona normalmente com a interface em **modo de usuário padrão (sem pedir UAC)**, mantendo captura via ETW (100% compatível com anti-cheats, sem injeção de DLL).
- Economia de recursos em repouso: o serviço ativa a sessão ETW somente enquanto o Monitor de Desempenho está consultando quadros e desliga automaticamente após 10 segundos de inatividade.
- Para uso portátil, foi adicionado o botão **Ativar serviço de telemetria** na seção de pré-visualização quando o serviço ainda não estiver instalado.

### Qualidade
- **59/59 testes unitários** aprovados em `Release`.

## [v2.0.3]

### Atualização e Privilégios
- Corrigida a reabertura do aplicativo após instalação e atualização silenciosa (`runasoriginaluser`), garantindo que ele volte a abrir em modo de usuário padrão em vez de permanecer elevado como Administrador.

### Monitor de Desempenho
- Reduzidas as bordas e o recuo interno da caixa de fundo para `1 px` fixo (com borda transparente quando a opacidade está desativada), impedindo qualquer deslocamento do texto ao ligar ou alterar a opacidade do fundo.

### Qualidade
- **56/56 testes unitários** aprovados em `Release`.

## [v2.0.2]

### Monitor de Desempenho
- Ajustado o fundo do Monitor de Desempenho para acompanhar os limites do texto sem margem interna extra, eliminando o recuo quando a opacidade está em `0%` e reduzindo o espaçamento interno nos layouts horizontal e vertical (`#21`).
- Corrigidas as barras deslizantes de **Layout & Posição** (incluindo opacidade, intervalo, fonte e margens) e **Escala de texto** para acompanhar diretamente o ponto clicado na trilha, sem alternar indevidamente entre os extremos (`#22`).
- Padronizados em maiúsculas (`FPS`, `CPU`, `GPU`, `RAM`) os nomes exibidos na lista de ordenação do Monitor de Desempenho, preservando a ordem salva (`#22`).

### Qualidade
- **56/56 testes unitários** aprovados em `Release`.

## [v2.0.1]

### Tema Claro e Troca Imediata
- Corrigido o contraste do modo claro em todas as páginas, eliminando cartões escuros sobre texto escuro no **Painel** e ajustando bordas, gráficos, notificações, caixas de seleção e janelas auxiliares (`#20`).
- A alternância entre **Tema Escuro** e **Tema Claro** agora é aplicada imediatamente em toda a interface, sem precisar fechar ou reiniciar o aplicativo, preservando a escolha ao reabrir.

### Atualização e Privilégios
- O instalador silencioso agora reabre o aplicativo em modo de usuário padrão após concluir uma atualização, mantendo a consistência com a execução sem elevação permanente.

### Consolidado da Série 2.0 (Estável)
- Execução em modo de usuário padrão com elevação sob demanda apenas para ações administrativas (`#14`).
- Inicialização com o Windows e opção **Iniciar minimizado** via pasta Inicializar do usuário, sem solicitar UAC e sincronizadas com o menu da bandeja (`#16`, `#19`).
- Renomeação completa de **Overlay** para **Monitor de Desempenho**, com indicador de ativo/inativo na bandeja (`#17`, `#18`).
- Seletor de **Tema (Escuro / Claro)**, **Escala de texto** (90% a 125%) e posicionamento de janela compatível com múltiplos monitores (`#11`).

### Qualidade
- **54/54 testes unitários** aprovados em `Release`.

## [v2.0.1-beta2]

### Inicialização com o Windows sem Elevação
- A opção **Iniciar com o Windows** (com ou sem **Iniciar minimizado**) agora cria, atualiza e remove um atalho na pasta **Inicializar** do usuário (`shell:startup`), funcionando sem solicitar UAC e sem gravar no Registro do Windows (`#19`).
- Compatibilidade preservada para limpar automaticamente entradas legadas em `HKLM` de instalações anteriores ao desativar a inicialização, sem alterar itens de terceiros.

### Qualidade
- **52/52 testes unitários** aprovados em `Release`.

## [v2.0.1-beta1]

### Bandeja do Sistema e Inicialização com o Windows
- Adicionadas opções marcáveis **Iniciar com o Windows** e **Iniciar minimizado** (habilitada apenas quando *Iniciar com o Windows* estiver ativa) no menu da bandeja, sincronizadas em tempo real com **Configurações** (`#16`).
- Corrigida a atualização das preferências de inicialização com o Windows para usar elevação sob demanda em todas as alterações (incluindo alternância de `--minimized`), persistindo apenas após sucesso no registro e restaurando o estado real em caso de falha ou cancelamento do UAC (`#19`).
- Removido o atalho **Limpar memória RAM** do menu da bandeja, mantendo a limpeza disponível no **Painel** e em **Otimizar** (`#18`).

### Monitor de Desempenho
- Renomeados os rótulos e textos visíveis de **Overlay** para **Monitor de Desempenho** em toda a interface, preservando total compatibilidade com os dados salvos em `.pch` (`#17`).
- O item **Monitor de Desempenho** no menu da bandeja agora exibe marcador visual de ativo/inativo atualizado imediatamente por qualquer ação (bandeja, atalho, interface, perfil de jogo ou inicialização).

### Qualidade
- **51/51 testes unitários** aprovados em `Release`.

## [v2.0.0-beta.1]

### Execução sem Elevação Permanente (Elevação sob Demanda)
- A interface agora inicia em **modo de usuário padrão (`asInvoker`)**, sem solicitar UAC ao abrir o aplicativo (`#14`).
- Operações que exigem privilégios administrativos solicitam elevação sob demanda por meio de auxiliar com lista fechada (*allowlist*) e validação estrita de argumentos; cancelar o UAC interrompe a ação sem deixar alterações parciais.
- Novo indicador de privilégios em **Configurações** com botão opcional **Reiniciar como administrador** para uso contínuo de captura ETW/sensores protegidos.

### Aparência, Janela e Acessibilidade
- Novo seletor de **Tema (Escuro / Claro)** com contraste ajustado e controle de **Escala de texto** (90% a 125%) em **Configurações** (`#11`).
- Persistência de tamanho, posição e estado maximizado da janela com validação automática de área visível ao desconectar/reconectar monitores.
- Foco visível por teclado e rótulos de acessibilidade aprimorados nos controles principais.

### Base Consolidada
- Inclui integralmente todas as melhorias da `v1.5.0` e `v1.5.1` (modal de atualização sem linha de origem, notas completas formatadas sem Markdown bruto e barra de rolagem).

### Qualidade
- **50/50 testes unitários** aprovados em `Release`.

## [v1.5.1]

### Atualizador
- Removida a linha técnica de origem do instalador no modal de atualização.
- Notas da versão agora são exibidas completas e formatadas sem sintaxe bruta de Markdown (`##`, `**`, `` ` ``).
- Adicionada barra de rolagem (`ScrollViewer`) ao modal para comportar notas extensas sem cortar o texto.

### Qualidade
- **48/48 testes unitários** aprovados em `Release`.

## [v1.5.0]

### Monitor de FPS e Overlay
- Compatibilidade ampliada do monitor de FPS com suporte ao provedor ETW `DxgKrnl` (cobrindo caminhos WDDM usados por **DX12** e **Vulkan**), além de DXGI e D3D9 (`#4`).
- Detecção clara de estado de captura no Overlay (*Captura ativa*, *Aguardando jogo em foco* e *Permissão insuficiente para sessão ETW*).
- Expiração automática de amostras antigas e limpeza de processos encerrados para evitar leituras desatualizadas.

### Saúde do Sistema
- Indicadores expandidos avaliando espaço livre e integridade **SMART** dos discos, status de bateria em notebooks, temperatura da GPU e processos com maior uso de memória (`#6`).
- Recomendações contextualizadas (por exemplo, não sugerir troca de plano de energia para Alto Desempenho enquanto o notebook estiver na bateria) e explicação clara da pontuação no **Painel**.

### Inicialização com o Windows
- Gerenciamento ampliado de inicialização cobrindo **Registro (`Run`)**, **Pastas de Inicialização** (com backup reversível) e **Tarefas Agendadas** de usuário (`#5`).
- Identificação visual da origem de cada entrada na lista de inicialização.

### Diagnósticos de Rede
- Novo diagnóstico completo de conectividade com etapas de **Resolução DNS**, **ICMP (Ping)**, **TCP/HTTPS (porta 443)** e **Rota (Traceroute)** cancelável, diferenciando falhas de DNS, bloqueio de ICMP por firewall/VPN e indisponibilidade do serviço remoto (`#10`).

### Qualidade
- **47/47 testes unitários** aprovados em `Release`.

## [v1.4.0]

### Hardware Monitor
- Monitoramento de GPU expandido com exibição de consumo de VRAM (MB/GB e percentual) e temperaturas de CPU e GPU com indicação clara quando indisponíveis (`#3`).
- Seleção inteligente de GPU principal em sistemas com vídeo integrado e dedicado, sem misturar sensores entre adaptadores diferentes.
- Nova seção **Adaptadores de Vídeo (GPU)** exibindo uso, temperatura, clock e VRAM individualmente por adaptador, com isolamento de falhas por sensor.

### Atualizador
- Verificação automática configurável de atualizações ao iniciar, exibindo um banner discreto no **Painel** sem interromper o uso (`#9`).
- Modal de atualização aprimorado mostrando versão atual e destino, canal (Estável/Beta), origem do instalador e resumo das notas da release.
- Cancelamento e tratamento de falhas de download/instalação mantendo o aplicativo totalmente utilizável.

### Instalar Apps (winget)
- Busca e instalação mais robustas com parser alinhado por cabeçalho (independente de idioma), exibição de ID, versão e origem antes da instalação, timeout e botão **Cancelar** (`#8`).
- Mensagens de diagnóstico distintas para ausência do `winget`, erro de fonte, timeout e cancelamento, além de resumo por aplicativo em operações em lote.

### Revisão Semanal
- Agendamento configurável de **dia da semana**, **horário** e opção **Executar apenas quando estiver conectado**, além de botão **Executar agora** (`#7`).
- Registro explícito de sucesso ou falha da última execução e exibição do resultado diretamente em **Configurações**.

### Qualidade
- **43/43 testes unitários** aprovados em `Release`.

## [v1.3.0]

### Segurança nas Atualizações
- Validação obrigatória de integridade (**SHA-256**) do instalador baixado contra o manifesto `SHA256SUMS.txt` da release antes de iniciar qualquer atualização.
- Verificação de assinatura digital **Authenticode** e publicador do instalador, recusando artefatos adulterados, corrompidos ou com assinatura inválida.
- Limpeza automática de arquivos temporários em caso de falha, rejeição de segurança ou cancelamento do download.

### Backups e Armazenamento (.pch)
- Versionamento explícito de esquema no cofre `data.pch` (esquema v2) com migração automática a partir de versões anteriores e bloqueio seguro de arquivos criados por versões futuras incompatíveis.
- Validação de estrutura e limites de tamanho antes da importação, com pré-visualização detalhada no modal de confirmação (versão do backup, data e o que será substituído).
- Importação e gravação transacionais com snapshot temporário e restauração automática em caso de falha, preservando os dados atuais intactos.

### CI/CD no Windows
- Pipeline automático de validação em Windows (`Release` + testes unitários) em pushes e pull requests.
- Pipeline automático de release por tags SemVer (canais Estável e Beta) com geração do instalador, pacote portátil e manifesto `SHA256SUMS.txt`.

### Qualidade
- **39/39 testes unitários** aprovados em `Release`.

## [v1.2.1]

### Overlay
- Corrigida a persistência do estado ativo/desativado do **Overlay** no cofre `data.pch` e nos backups `.pch` (`#2`).
- O estado salvo agora é restaurado automaticamente e de forma silenciosa ao reiniciar o aplicativo ou o Windows (inclusive ao iniciar minimizado na bandeja).
- Ativações automáticas por **Perfil de Jogo** não sobrescrevem mais a preferência manual do usuário.

### Qualidade
- **35/35 testes unitários** aprovados em `Release`.

## [v1.2.0]

### Armazenamento Unificado (.pch)
- Configurações, overlay, perfis de jogos, histórico de aplicativos, lista de ignorados, resumo do check-up semanal e logs de auditoria consolidados em um único arquivo binário comprimido e criptografado (`data.pch` com cabeçalho `PCH1`, GZip e AES-256-GCM).
- **Exportar / Importar backup** utilizando exclusivamente o formato `.pch` (`PCControlHub-Backup-yyyyMMdd.pch`), incluindo histórico de apps e lista de ignorados.

### Instalar Apps: Histórico, Apps do Sistema e Lista de Ignorados
- Nova sub-aba **Instalados** com histórico dos aplicativos instalados pelo PC Control Hub e listagem dos aplicativos instalados no sistema (`No sistema`).
- Filtros rápidos (**Todos**, **Pelo PC Control Hub**, **No sistema**), busca instantânea, ordenação de atualizações no topo, ação **Reinstalar** e ação **Ignorar / Reativar**.

### Revisão Semanal (Check-up)
- O check-up semanal automático verifica atualizações disponíveis dos aplicativos instalados (exceto ignorados), registra nos logs, exibe notificação na bandeja do Windows e mostra um banner acionável no **Painel**.

### Qualidade
- **35/35 testes unitários** aprovados em `Release`.
