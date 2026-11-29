# PC Control Hub *(Codinome)*

> Utilitário desktop nativo para Windows 10/11 focado em monitoramento de hardware, otimização segura, gestão de memória/CPU para jogos, manutenção do sistema e diagnósticos integrados.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6.svg)](#stack-tecnológica)
[![Stack](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4.svg)](#stack-tecnológica)

---

## Visão Geral

O **PC Control Hub** consolida em uma única interface leve e transparente fluxos que normalmente exigem múltiplas ferramentas separadas (monitoramento de sensores, limpeza de *Standby RAM*, perfis de CPU por jogo, manutenção `sfc`/`DISM`, instalador em lote via `winget`, testes de monitor/mouse/rede e overlay seguro).

### Pilares
- **Reversibilidade Total:** Criação preventiva de Ponto de Restauração e histórico auditável para desfazer alterações.
- **Zero Placebo & Zero Hardcoding:** Todas as informações de hardware, discos, planos de energia e sensores são detectadas dinamicamente do sistema.
- **Dependências Sob Demanda:** Drivers opcionais (como o **PawnIO** para leitura de sensores protegidos) só são solicitados quando uma funcionalidade realmente precisa deles, sempre com permissão explícita do usuário.
- **Leveza:** Construído nativamente em **C# (.NET 8) + WPF**, sem processos pesados de navegador em segundo plano.

---

## Stack Tecnológica

- **Linguagem & Runtime:** C# / .NET 8 (`net8.0-windows`)
- **Interface:** WPF (XAML nativo adaptado do Design System em `docs/figma`)
- **Hardware & Telemetria:** `LibreHardwareMonitorLib` (com suporte opcional a PawnIO), WMI (`System.Management`), Win32 API (`NtSetSystemInformation`)
- **Pacotes & Manutenção:** `winget` CLI, `VSS` (Pontos de Restauração), PowerShell/Process wrappers auditáveis
- **Atualizações:** Verificação automática via GitHub Releases

---

## Estrutura do Repositório

```text
pc-control-hub/
├── src/                 # Código-fonte da solução .NET 8 WPF (em breve)
├── .gitignore
├── LICENSE
└── README.md
```

---

## Licença

Distribuído sob a licença **MIT**. Veja [LICENSE](LICENSE) para mais informações.
