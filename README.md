# PC Control Hub

Utilitário desktop para Windows 10 e Windows 11 (x64) voltado para monitoramento de hardware, otimização do sistema, gerenciamento de aplicativos, overlay de desempenho em jogos e testes de diagnóstico.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6.svg)](#requisitos)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4.svg)](#compilação-e-testes)

---

## Download e Instalação

Baixe o instalador (`.exe`) ou a versão portátil (`.zip`) na página de [Releases do GitHub](https://github.com/MathAmorim/PC-Control-Hub/releases/latest).

O aplicativo também conta com verificador e instalador integrado de atualizações (com opção de canal Estável ou Beta).

---

## Recursos

- **Painel:** pontuação de saúde do sistema, recomendações acionáveis, telemetria em tempo real (CPU, GPU e RAM), plano de energia ativo, alertas da revisão semanal e criação de ponto de restauração.
- **Hardware Monitor:** leitura em tempo real de temperaturas, frequências e uso de componentes, especificações do sistema e instalação opcional do driver PawnIO somente quando necessário.
- **Otimizar:**
  - Limpeza de memória RAM em standby.
  - Perfis de jogos com prioridade de processo, afinidade de núcleos da CPU e overlay por jogo.
  - Manutenção do Windows (limpeza de arquivos temporários, cache DNS, verificação de integridade de arquivos e ponto de restauração).
  - Ajustes reversíveis do sistema, remoção de aplicativos pré-instalados e gerenciamento de programas na inicialização.
  - Alternância entre os planos de energia disponíveis no sistema.
- **Instalar Apps:**
  - Catálogo curado e busca aberta via `winget` com instalação silenciosa em lote.
  - Aba **Instalados** com histórico dos aplicativos instalados pelo PC Control Hub e listagem dos aplicativos instalados no sistema.
  - Busca e aplicação de atualizações (individual ou em lote), reinstalação e opção para ignorar atualizações de aplicativos específicos.
- **Overlay:** barra horizontal ou lista vertical personalizável (FPS, 1% low, mín/máx, frametime, CPU, GPU, VRAM e RAM), pré-visualização ao vivo, seletor de cores, reordenação de métricas, atalho global configurável, exibição automática em jogos e persistência do estado ao reiniciar.
- **Ferramentas & Testes:** teste de monitor (taxa de atualização e movimento), teste de mouse (polling rate e detecção de clique duplo com trava de cursor), teste de ping/jitter/perda de pacotes e teste de velocidade de rede.
- **Configurações & Logs:** inicialização com o Windows, bandeja do sistema com atalhos rápidos, revisão semanal automática (limpeza + verificação de atualizações de aplicativos), histórico auditável com reversão, armazenamento unificado em arquivo `.pch` protegido e exportação/importação de backup `.pch`.

---

## Requisitos

- Windows 10 ou Windows 11 (64 bits)
- `winget` (Instalador de Aplicativo do Windows) para a aba **Instalar Apps**

### Modelo de Privilégios e Elevação sob Demanda

A interface do **PC Control Hub** inicia em **contexto de usuário padrão (`asInvoker`)**, sem exigir elevação administrativa permanente.

- **Operações em contexto padrão:** monitoramento geral, especificações do sistema, testes de monitor/mouse/rede, gerenciamento de backups `.pch`, preferências e busca de atualizações.
- **Operações privilegiadas (elevação sob demanda via UAC):** limpeza de memória standby, criação de ponto de restauração, alteração de planos de energia, manutenção `sfc`/`DISM`/`flushdns`, configuração de inicialização global (`HKLM`) e agendamento de revisão semanal. A elevação usa uma lista fechada (*allowlist*) com validação estrita de argumentos; cancelar o UAC interrompe a ação sem deixar alterações parciais.
- **Modo administrador opcional:** em **Configurações**, é possível reiniciar a interface como administrador quando desejar uso contínuo de recursos que exigem sessão ETW/driver (como captura de FPS via ETW ou sensores protegidos).

---

## Compilação e Testes

Para compilar e executar a suíte de testes a partir do código-fonte (requer **.NET 8 SDK**):

```powershell
dotnet test PCControlHub.sln -c Release
```

Para gerar o executável standalone:

```powershell
dotnet publish src/PCControlHub/PCControlHub.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

### Publicação de Releases (CI/CD)

1. Atualize `<Version>` em `src/PCControlHub/PCControlHub.csproj` seguindo SemVer (`X.Y.Z` para estável ou `X.Y.Z-beta.N` para pré-lançamento).
2. Faça o commit e crie uma tag anotada com o mesmo valor (`git tag -a vX.Y.Z -m "..."`).
3. Envie o commit e a tag (`git push origin main --tags`).

O workflow `Release (Windows)` executa os testes em `Release`, valida a correspondência entre a tag e o `.csproj`, gera o instalador `.exe`, o `.zip` portátil e o arquivo `SHA256SUMS.txt`, e publica automaticamente no canal **Estável** ou **Beta** (quando a tag contém `-`).

---

## Estrutura do Repositório

```text
pc-control-hub/
├── src/PCControlHub/          # Aplicação desktop WPF (.NET 8)
├── tests/PCControlHub.Tests/  # Testes unitários (xUnit)
├── installer/                 # Script do instalador (Inno Setup)
├── PCControlHub.sln
├── LICENSE
└── README.md
```

---

## Licença

Distribuído sob a licença **MIT**. Consulte [LICENSE](LICENSE) para mais detalhes.
