# PRD — PC Control Hub (Nome Provisório)

> [!NOTE]
> Documento de Requisitos de Produto (PRD) para um aplicativo desktop Windows "All-in-One" de otimização, monitoramento de hardware, gestão de jogos e testes de diagnóstico, consolidando em uma única interface os fluxos de ferramentas como RAMMap, Process Lasso, MSI Afterburner, CPU-Z, HWMonitor, Ninite, UFO Test e comandos de manutenção do Windows.

---

## 1. Visão Geral e Proposta de Valor

### 1.1 Problema
Jogadores e entusiastas de PC no Windows hoje precisam instalar, configurar e manter **7 ou mais aplicativos separados** (além de rodar comandos manuais no PowerShell como administrador) para monitorar temperaturas, limpar memória, ajustar prioridade de CPU, testar monitor/mouse, instalar programas essenciais e manter o sistema otimizado. Isso gera:
- Fragmentação de interface e consumo excessivo de recursos em segundo plano.
- Risco de aplicar "otimizações" de internet irreversíveis ou que quebram recursos do Windows.
- Falta de visibilidade sobre o que realmente foi alterado no sistema.

### 1.2 Solução
Um aplicativo desktop nativo para Windows 10/11 que centraliza **monitoramento, otimização segura, gestão de desempenho em jogos, instalação em lote e testes de hardware/rede** em uma única interface moderna, leve e 100% transparente.

### 1.3 Pilares do Produto
1. **Reversibilidade Total:** Toda otimização cria/exige ponto de restauração e mantém log + backup do estado anterior para desfazer com 1 clique.
2. **Zero Placebo:** Apenas otimizações reais, mensuráveis e tecnicamente válidas (sem tweaks míticos ou perigosos).
3. **Anti-Cheat Friendly:** Métricas e overlay projetados para não injetar DLLs invasivas em jogos com anti-cheat kernel (Vanguard, EAC, BattlEye).
4. **Leveza:** Quando minimizado na bandeja do sistema, consumir < 1% de CPU e < 80 MB de RAM.

---

## 2. Público-Alvo

| Persona | Perfil | Principais Dores |
| :--- | :--- | :--- |
| **Gamer Competitivo** | Joga FPS/MOBA (CS2, Valorant, Warzone, Fortnite) buscando menor latência e frametime estável. | Stuttering, queda de FPS, perda de pacotes, apps rodando em segundo plano. |
| **Entusiasta / Power User** | Monitora temperaturas, clocks, specs e testa periféricos/monitores novos. | Precisa abrir 4 apps diferentes (CPU-Z, HWMonitor, UFO Test, Process Lasso). |
| **Usuário Pós-Formatação** | Acabou de formatar ou comprar um PC novo e quer configurar tudo rápido. | Instalar apps básicos um por um, remover bloatware e ajustar planos de energia. |

---

## 3. Escopo Funcional (Módulos)

### Módulo 1 — Dashboard & Check-up ("Painel")
- **Score de Saúde/Otimização (0–100%):** Calculado de forma transparente com base em critérios objetivos (temporários acumulados, apps pesados na inicialização, plano de energia, integridade de sistema, temperaturas em idle).
- **Ação Rápida "Boost / Check-up":** Executa em sequência segura: criação de ponto de restauração (se não houver recente), limpeza de temporários, flush de DNS e limpeza de Standby RAM.
- **Resumo em Tempo Real:** Mini-gráficos de CPU, GPU, RAM e temperatura + atalho para criar/gerenciar Pontos de Restauração.

### Módulo 2 — Hardware Monitor & Meu PC *(substitui HWMonitor + CPU-Z)*
- **Meu PC (Especificações):** Leitura via WMI/SMBIOS exibindo Processador (núcleos/threads/clock base), Placa-mãe (modelo + versão da BIOS), Memória RAM (capacidade, DDR, frequência, slots ocupados), GPU (VRAM, driver) e Armazenamento (NVMe/SSD, saúde SMART).
- **Sensores em Tempo Real:** Temperatura, uso (%), clock (MHz), consumo (W) e velocidade de ventoinhas (RPM) de CPU, GPU e SSDs, com gráfico histórico de linha e alertas configuráveis de superaquecimento.
- **Exportar Relatório:** Botão para copiar/exportar resumo de specs (útil para suporte técnico ou vendas).

### Módulo 3 — Memória RAM & Controle de CPU por Jogo *(substitui RAMMap + Process Lasso)*
- **Limpeza de Memória (Standby List):**
  - Liberação sob demanda via API nativa do Windows (`NtSetSystemInformation` / `SystemMemoryListInformation`).
  - Modo automático opcional: limpa o standby cache quando a RAM livre cair abaixo de um limite configurável (ex.: < 2 GB) enquanto um jogo estiver aberto.
- **Perfis de Jogos (Auto-Boost):**
  - Detecção automática de executáveis de jogos (Steam, Epic, Riot, Battle.net ou seleção manual).
  - Ao detectar o jogo rodando, aplica automaticamente:
    - **Prioridade de processo** (`Alta` / `Acima do Normal`).
    - **Afinidade de núcleos da CPU** (ex.: isolar núcleos P-cores / evitar Core 0).
    - **Plano de energia** de alto desempenho.
  - Ao fechar o jogo, restaura automaticamente o plano de energia padrão.

### Módulo 4 — Otimização, Debloat & Manutenção do Windows *(substitui comandos manuais)*
Todos os itens devem exibir **nível de impacto** e **nível de risco (Baixo / Médio / Avançado)**, com descrição clara do que é alterado e botão individual de **Reverter**.

- **Restauração & Backup:** Criar ponto de restauração do Windows e exportar snapshot das configurações antes da primeira otimização.
- **Reparo & Comandos de Manutenção:** Interface visual com log em tempo real para:
  - `sfc /scannow` (verificação de arquivos do sistema)
  - `DISM /Online /Cleanup-Image /RestoreHealth` (reparo da imagem)
  - `ipconfig /flushdns` (limpeza de cache DNS)
  - `cleanmgr` / limpeza segura de `%TEMP%`, Windows Update Cache e Shader Cache (NVIDIA/AMD/DirectX).
- **Debloat & Privacidade (Sem IA & Telemetria):**
  - Desativar/reverter telemetria não essencial, Copilot, Recall, sugestões do Menu Iniciar e apps em segundo plano.
  - Desinstalador seletivo de apps UWP pré-instalados (com lista segura — nunca permitir remoção de componentes críticos sem aviso).
- **Inicialização Limpa:** Gerenciador de programas que iniciam com o Windows (Registry Run, Startup folder, Scheduled Tasks) com estimativa de impacto no boot.
- **Ajustes de Sistema & Periféricos:**
  - Planos de energia (`powercfg` — Alto Desempenho / Desempenho Máximo).
  - **Mouse:** Desativar "Aprimorar precisão do ponteiro" (aceleração do Windows), ajuste rápido de sensibilidade.
  - **Teclado:** Ajuste de *repeat delay* e *repeat rate* no registro.
  - **GPU / Windows Gaming:** Game Mode, HAGS (Hardware-Accelerated GPU Scheduling), otimizações de tela cheia.
- **Revisão Semanal (Opcional):** Rotina agendada leve (limpeza de temporários + checagem de saúde) com notificação discreta.

### Módulo 5 — Instalador em Lote *(substitui Ninite)*
- Catálogo organizado por categorias (**Navegadores, Gaming, Comunicação, Utilidades, Mídia, Runtimes/Drivers**).
- Exemplos: Chrome, Brave, Firefox, Discord, Steam, Epic, OBS Studio, VLC, 7-Zip, Spotify, Visual C++ Redistributables, DirectX.
- Execução baseada em **`winget`** nativo do Windows (`--silent --accept-package-agreements --accept-source-agreements`), com barra de progresso individual, status de instalação e opção de atualizar apps já instalados.

### Módulo 6 — Overlay de Jogo *(alternativa segura ao MSI Afterburner/RTSS)*
- **Coleta de Métricas:** Uso do **Intel PresentMon (ETW)** para capturar FPS, frametime (ms) e 1% low **sem injetar DLLs no processo do jogo** (totalmente compatível com anti-cheats).
- **Renderização:** Janela *always-on-top / click-through* (transparente a cliques) otimizada para modo *Borderless Windowed*, com:
  - Layout compacto (horizontal ou vertical), escolha de métricas (FPS, Frametime, CPU %, CPU °C, GPU %, GPU °C, RAM), cor, escala e opacidade.
  - Atalho global de teclado (ex.: `Alt + O`) para mostrar/ocultar.
- *(Futuro / Opcional)*: Integração de leitura/escrita com RivaTuner (RTSS) caso o usuário queira suporte a *Fullscreen Exclusivo*.

### Módulo 7 — Suíte de Testes Integrados *(substitui UFO Test + sites avulsos)*
- **Teste de Monitor (Hz & Ghosting):** Canvas de alta taxa de atualização sincronizado ao VSync exibindo faixas comparativas (ex.: 60 Hz vs taxa nativa 144/240 Hz), detecção de *frame skipping* e padrão de teste de *ghosting/overshoot* + teste de *dead pixels*.
- **Teste de Mouse:** Medidor de *polling rate* em tempo real (125 / 500 / 1000 / 4000 / 8000 Hz), teste de clique duplo involuntário (*double-click test*) e tempo de resposta.
- **Perda de Pacotes & Ping (Jogos):** Monitor contínuo de latência (ms), *jitter* e *packet loss* (%) para destinos configuráveis (DNS Cloudflare/Google e servidores regionais de jogos em SP/BR).
- **Teste de Velocidade:** Medição de download, upload e ping sob carga (bufferbloat).

---

## 4. Requisitos Não-Funcionais e Segurança

| Categoria | Requisito |
| :--- | :--- |
| **Sistema Operacional** | Windows 10 (21H2+) e Windows 11 (x64). |
| **Privilégios (UAC)** | Solicitar elevação de Administrador de forma transparente apenas quando necessário (ou iniciar elevado com manifesto UAC explícito). |
| **Auditoria / Logs** | Registrar em log local (`%LOCALAPPDATA%`) todo comando, serviço ou chave de registro alterada, com valor anterior e novo. |
| **Segurança do SO** | Proibido desativar Windows Defender/Firewall silenciosamente; qualquer ajuste sensível exige aviso destacado e confirmação explícita. |
| **Performance** | Tempo de abertura < 2s; uso de CPU em idle < 1% (quando sensores não estão em tela ativa). |
| **Empacotamento e Atualização** | Executável standalone ou instalador leve, assinado/verificável, sem adware ou telemetria invasiva, com **atualizador integrado** (verificação de novas versões via GitHub Releases). |
| **Zero Hardcoding** | Nenhuma configuração, caminho de disco, especificação, plano de energia ou limite deve ser *hardcoded*. Tudo deve ser descoberto dinamicamente do sistema operacional e hardware em tempo de execução. |
| **Gestão de Dependências** | Caso alguma funcionalidade exija driver ou runtime externo (ex.: driver **PawnIO** para sensores de hardware em baixo nível, ou `winget`), o app não deve exibir avisos permanentes na interface: o card/modal de instalação só deve aparecer **sob demanda, quando a funcionalidade realmente precisar da dependência ausente**, solicitando permissão explícita ao usuário antes de baixar/instalar. |

---

## 5. Arquitetura Técnica Sugerida

```mermaid
flowchart TD
    UI["Interface Desktop (Dark Mode UI)"]
    Core["Core Engine / Orquestrador"]
    
    UI <--> Core
    
    Core --> HW["Hardware Service (LibreHardwareMonitorLib + WMI)"]
    Core --> Proc["Process & RAM Service (Win32 API / NtSetSystemInformation)"]
    Core --> Opt["Optimization & Restore Service (Registry / PowerShell / VSS)"]
    Core --> Pkg["App Installer Service (winget CLI wrapper)"]
    Core --> Ovl["Overlay Engine (PresentMon ETW + Click-through Window)"]
    Core --> Diag["Diagnostics Suite (VSync Canvas / RawInput Mouse / ICMP-UDP Net)"]
```

### Stack Definida
- **C# (.NET 8) + WPF:** Acesso direto e sem fricção a Win32 APIs, `LibreHardwareMonitorLib` (com driver **PawnIO** instalado sob permissão), WMI/SMBIOS, `Process.ProcessorAffinity`, janelas transparentes para Overlay e excelente performance/memória (~40–70 MB RAM, < 1% CPU em idle).
- **Fluxo de Design:** Protótipo visual e Design System gerados em **React/Figma** como referência de UI, e **adaptados nativamente para WPF (XAML)** para preservar a leveza nativa sem depender de WebView2.

---

## 6. Diretrizes de UX / Design

- **Tema:** Dark Mode de alto contraste (fundo grafite/azul-escuro profundo, cards com bordas sutis, acento azul elétrico ou laranja para ações primárias e status verde/amarelo/vermelho para sensores e riscos).
- **Navegação Lateral Fixa (Sidebar):**
  - `Painel` (Dashboard + Boost + Restauração)
  - `Hardware Monitor` & `Meu PC`
  - `Otimizar` (Windows, Debloat, Jogos/CPU, Memória RAM, Mouse/Teclado, GPU, Inicialização, Limpeza)
  - `Instalar Apps` (Winget em lote)
  - `Ferramentas & Testes` (Overlay, Teste de Monitor, Teste de Mouse, Perda de Pacotes, Velocidade)
  - `Configurações & Logs` (Histórico de alterações, Reverter tudo, Idioma, Iniciar com Windows)

---

## 7. Roadmap Sugerido

### Fase 1 — MVP (Fundação Segura + Core)
- Estrutura do app (`.NET 8 + WPF`) + sistema de logs auditáveis + Ponto de Restauração automático.
- Gestor de dependências na inicialização (ex.: detecção do driver **PawnIO** e instalação guiada com permissão explícita do usuário) + verificador de atualizações via GitHub Releases.
- Dashboard com Score real (100% dinâmico, zero hardcoding) + Limpeza de RAM (Standby List) + Limpeza de Temporários.
- Hardware Monitor + Meu PC (specs e sensores em tempo real).
- Manutenção guiada (`sfc`, `DISM`, `flushdns`, planos de energia detectados dinamicamente).

### Fase 2 — Gaming & Produtividade (v1.0)
- Perfis de Jogos (prioridade e afinidade de CPU automática).
- Instalador em lote via `winget`.
- Debloat & Inicialização Limpa (com reversão total).
- Suíte de Testes (Monitor, Mouse, Perda de Pacotes).

### Fase 3 — Overlay & Polimento (v1.5+)
- Overlay de FPS/Frametime baseado em Intel PresentMon (ETW).
- Teste de Velocidade completo + Revisão Semanal agendada.
- Exportação/importação de perfis de otimização (JSON).

---

## 8. Decisões Definidas (PRD Fechado)

- **Nome do App:** Codinome `PC Control Hub` por enquanto.
- **Stack Tecnológica:** **C# (.NET 8) + WPF** (com adaptação nativa em XAML a partir do protótipo React/Figma).
- **Modelo do Projeto:** Gratuito / open-source para portfólio e uso pessoal, incluindo **atualizador automático** (GitHub Releases).
- **Repositório:** Repositório totalmente novo do zero (`pc-control-hub`).
- **Diretriz de Implementação:** Zero valores *hardcoded* (detecção 100% dinâmica do sistema) e instalação guiada de dependências/drivers (ex.: **PawnIO**) apenas mediante permissão do usuário.
- **Escopo da Fase 1 (MVP):** Fundação segura, gestor de dependências/atualizador, Dashboard/Boost, Limpeza de RAM, Hardware Monitor & Meu PC, e Manutenção do Windows. Módulos de Jogos/Winget/Testes seguem na Fase 2 e Overlay na Fase 3.
