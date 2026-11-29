import { useEffect, useRef, useState, type ReactNode } from 'react';

type IconName = 'grid' | 'chip' | 'bolt' | 'apps' | 'tool' | 'settings' | 'arrow' | 'shield' | 'check' | 'clock' | 'close' | 'activity';
function Icon({ name, className = '' }: { name: IconName; className?: string }) {
  const paths: Record<IconName, ReactNode> = {
    grid: <><rect x="3" y="3" width="7" height="7" rx="1" /><rect x="14" y="3" width="7" height="7" rx="1" /><rect x="3" y="14" width="7" height="7" rx="1" /><rect x="14" y="14" width="7" height="7" rx="1" /></>,
    chip: <><rect x="6" y="6" width="12" height="12" rx="2" /><path d="M9 1v5m6-5v5M9 18v5m6-5v5M1 9h5m-5 6h5m12-6h5m-5 6h5M9 9h6v6H9z" /></>,
    bolt: <path d="m13 2-9 12h7l-1 8 10-13h-7l1-7Z" />,
    apps: <><rect x="3" y="3" width="7" height="7" rx="2" /><rect x="14" y="3" width="7" height="7" rx="2" /><rect x="3" y="14" width="7" height="7" rx="2" /><path d="M17.5 14v7M14 17.5h7" /></>,
    tool: <path d="M14 6a5 5 0 0 0-6 6L3 17a3 3 0 0 0 4 4l5-5a5 5 0 0 0 6-6l-3 3-4-4 3-3Z" />,
    settings: <><path d="m9 3-1 3-3 1-2 4 2 3v4l4 3 3-1 3 1 4-3v-4l2-3-2-4-3-1-1-3Z" /><circle cx="12" cy="12" r="3" /></>,
    arrow: <path d="M5 12h14m-5-5 5 5-5 5" />,
    shield: <><path d="m12 3 8 3v6c0 5-8 9-8 9s-8-4-8-9V6l8-3Z" /><path d="m8 12 3 3 5-6" /></>,
    check: <path d="m5 12 4 4L19 6" />,
    clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
    close: <path d="m6 6 12 12M6 18 18 6" />,
    activity: <path d="M2 12h4l3-8 5 16 3-8h5" />,
  };
  return <svg aria-hidden="true" className={`h-5 w-5 shrink-0 ${className}`} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round">{paths[name]}</svg>;
}

const nav: { label: string; icon: IconName; sub: string }[] = [
  { label: 'Painel', icon: 'grid', sub: 'Visão geral do sistema' },
  { label: 'Hardware Monitor', icon: 'activity', sub: 'Sensores & meu PC' },
  { label: 'Otimizar', icon: 'bolt', sub: 'Desempenho com controle' },
  { label: 'Instalar Apps', icon: 'apps', sub: 'Seu setup, simplificado' },
  { label: 'Ferramentas & Testes', icon: 'tool', sub: 'Diagnósticos do sistema' },
  { label: 'Configurações & Logs', icon: 'settings', sub: 'Preferências e histórico' },
];
const sensors = [
  { name: 'CPU', model: 'AMD Ryzen 7 7800X3D', value: 12, unit: '%', temp: 46, detail: '4.250 MHz', points: [20, 24, 19, 35, 22, 27, 23, 50, 29, 33, 23, 27, 20, 26, 18, 24, 20, 23, 17, 22] },
  { name: 'GPU', model: 'NVIDIA GeForce RTX 4070', value: 3, unit: '%', temp: 38, detail: '210 MHz', points: [8, 8, 12, 9, 9, 17, 10, 12, 10, 9, 13, 9, 10, 8, 10, 9, 8, 11, 8, 9] },
  { name: 'Memória RAM', model: '32 GB DDR5 · 6.000 MT/s', value: 38, unit: '%', temp: null, detail: '12,2 / 32 GB', points: [34, 34, 35, 34, 36, 35, 38, 37, 38, 38, 37, 38, 37, 39, 38, 37, 38, 38, 37, 38] },
];
const tasks = [
  { title: 'Memória em standby', desc: 'Libere memória reservada sem encerrar seus apps.', amount: '2,4 GB', risk: 'Baixo', change: 'A lista de memória standby seria esvaziada. O Windows a recompõe automaticamente; não há restauração do cache anterior.' },
  { title: 'Arquivos temporários', desc: 'Remova arquivos temporários que não estão em uso.', amount: '1,8 GB', risk: 'Baixo', change: 'Arquivos da pasta temporária do usuário seriam removidos. Exclusões são irreversíveis; documentos e downloads são preservados.' },
  { title: 'Apps de inicialização', desc: 'Revise os aplicativos que iniciam com o Windows.', amount: '4 apps', risk: 'Médio', change: 'A inicialização automática dos aplicativos selecionados seria desativada. A configuração anterior pode ser restaurada.' },
];
const apps = [
  { name: 'Google Chrome', cat: 'Navegadores', letter: 'C' }, { name: 'Mozilla Firefox', cat: 'Navegadores', letter: 'F' },
  { name: 'Discord', cat: 'Comunicação', letter: 'D' }, { name: 'Steam', cat: 'Jogos', letter: 'S' },
  { name: 'Visual Studio Code', cat: 'Desenvolvimento', letter: 'V' }, { name: '7-Zip', cat: 'Utilitários', letter: '7' },
];
type Log = { title: string; time: string; reverted: boolean };
const button = 'inline-flex min-h-11 items-center justify-center gap-2 rounded-md px-4 text-sm font-medium transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent disabled:cursor-not-allowed disabled:opacity-60';
const secondary = `${button} border border-line bg-panel hover:bg-raised text-ink`;
const primary = `${button} bg-accent text-basebg hover:bg-blue-200`;
function Panel({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <section className={`rounded-lg border border-line bg-panel ${className}`}>{children}</section>;
}
function Badge({ children, amber = false }: { children: ReactNode; amber?: boolean }) {
  return <span className={`inline-flex items-center gap-1.5 rounded border px-2 py-1 text-xs ${amber ? 'border-warning/25 bg-warning/5 text-warning' : 'border-success/20 bg-success/5 text-success'}`}><span className="h-1 w-1 rounded-full bg-current" />{children}</span>;
}
function Chart({ points, large = false }: { points: number[]; large?: boolean }) {
  const line = points.map((v, i) => `${i * 300 / (points.length - 1)},${90 - v}`).join(' ');
  return <svg role="img" aria-label={`Histórico demonstrativo: mínimo ${Math.min(...points)}%, máximo ${Math.max(...points)}%`} viewBox="0 0 300 100" preserveAspectRatio="none" className={`w-full ${large ? 'h-40' : 'h-16'}`}><path d="M0 30H300M0 60H300M0 90H300" stroke="#2B3038" strokeWidth=".6" /><polygon points={`0,100 ${line} 300,100`} fill="#A8C7FA" fillOpacity=".045" /><polyline points={line} fill="none" stroke="#A8C7FA" strokeWidth="1.5" vectorEffect="non-scaling-stroke" /></svg>;
}
function Modal({ title, children, onClose, onConfirm, confirm = 'Confirmar simulação' }: { title: string; children: ReactNode; onClose: () => void; onConfirm: () => void; confirm?: string }) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const previous = document.activeElement as HTMLElement;
    ref.current?.querySelector<HTMLElement>('button')?.focus();
    const key = (e: KeyboardEvent) => {
      if (e.key === 'Escape') onClose();
      if (e.key === 'Tab') {
        const els = ref.current?.querySelectorAll<HTMLElement>('button, input, select');
        if (!els?.length) return;
        if (e.shiftKey && document.activeElement === els[0]) { e.preventDefault(); els[els.length - 1].focus(); }
        else if (!e.shiftKey && document.activeElement === els[els.length - 1]) { e.preventDefault(); els[0].focus(); }
      }
    };
    document.addEventListener('keydown', key);
    return () => { document.removeEventListener('keydown', key); previous?.focus(); };
  }, []);
  return <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/75 p-5"><div ref={ref} role="dialog" aria-modal="true" aria-labelledby="modal-title" className="w-full max-w-lg rounded-xl border border-line bg-panel p-6 shadow-2xl"><div className="mb-5 flex items-center justify-between gap-4"><h2 id="modal-title" className="text-lg font-semibold">{title}</h2><button aria-label="Fechar" onClick={onClose} className={`${secondary} px-3`}><Icon name="close" /></button></div>{children}<div className="mt-7 flex justify-end gap-3"><button className={secondary} onClick={onClose}>Cancelar</button><button className={primary} onClick={onConfirm}>{confirm}</button></div></div></div>;
}

export default function App() {
  const [page, setPage] = useState(0);
  const [dataState, setDataState] = useState('demo');
  const [tab, setTab] = useState('Memória RAM');
  const [modal, setModal] = useState<{ title: string; desc: string; risk?: string } | null>(null);
  const [notice, setNotice] = useState('');
  const [checked, setChecked] = useState<string[]>([]);
  const [query, setQuery] = useState('');
  const [running, setRunning] = useState(false);
  const [scanned, setScanned] = useState(false);
  const [overlay, setOverlay] = useState(['FPS', 'CPU', 'GPU']);
  const [logs, setLogs] = useState<Log[]>(() => { try { return JSON.parse(localStorage.getItem('pch-logs') || '[]'); } catch { return []; } });
  const demo = dataState === 'demo';
  const score = Math.round((1 - tasks.length * .04) * 100);
  const addLog = (title: string) => {
    const next = [{ title, time: new Date().toLocaleString('pt-BR'), reverted: false }, ...logs];
    setLogs(next);
    try { localStorage.setItem('pch-logs', JSON.stringify(next)); } catch { setNotice('Armazenamento local indisponível. Histórico apenas nesta sessão.'); }
  };
  function scan() {
    setRunning(true); setNotice('');
    window.setTimeout(() => { setRunning(false); setScanned(true); setNotice('Check-up demonstrativo concluído. 3 recomendações disponíveis; nenhuma alteração realizada.'); }, 1400);
  }
  function action(title: string, desc: string, risk = 'Baixo') { setModal({ title, desc, risk }); }
  const empty = <div className="flex min-h-48 flex-col items-center justify-center gap-3 text-center text-muted"><Icon name="activity" /><p>{dataState === 'loading' ? 'Aguardando leitura dos sensores…' : dataState === 'empty' ? 'Nenhum dispositivo encontrado' : 'Sensores indisponíveis neste navegador'}</p><p className="text-sm">Selecione “Demonstração” para explorar a interface.</p></div>;

  return <div className="min-h-screen overflow-x-hidden bg-basebg font-sans text-sm text-ink selection:bg-accent/25">
    <aside className="fixed inset-y-0 left-0 z-20 hidden w-60 flex-col border-r border-line bg-sidebar lg:flex">
      <div className="flex h-24 items-center gap-3 px-6"><div className="flex h-9 w-9 items-center justify-center rounded-lg border border-accent/40 bg-accent/10 text-accent"><Icon name="chip" /></div><div><p className="font-semibold tracking-tight">PC Control Hub</p><p className="mt-1 font-mono text-xs text-muted">DESKTOP UTILITY</p></div></div>
      <div className="px-6 pb-3 pt-5 text-xs font-medium tracking-widest text-muted">WORKSPACE</div>
      <nav aria-label="Navegação principal" className="space-y-1 px-3">{nav.map((n, i) => <button key={n.label} onClick={() => setPage(i)} aria-current={page === i ? 'page' : undefined} className={`flex min-h-12 w-full items-center gap-3 rounded-md border px-3 text-left focus-visible:ring-2 focus-visible:ring-accent ${page === i ? 'border-line bg-raised text-accent' : 'border-transparent text-muted hover:bg-panel hover:text-ink'}`}><Icon name={n.icon} /><span>{n.label}</span>{i === 2 && <span className="ml-auto rounded bg-white/5 px-1.5 font-mono text-xs">3</span>}</button>)}</nav>
      <div className="mx-4 mt-auto mb-5 rounded-lg border border-line bg-panel p-4"><div className="mb-2 flex items-center gap-2 text-xs text-success"><span className="h-1.5 w-1.5 rounded-full bg-success" />AMBIENTE DE DEMONSTRAÇÃO</div><p className="text-xs leading-5 text-muted">Você está no controle.<br />Nenhuma alteração automática.</p><div className="mt-4 flex items-center justify-between border-t border-line pt-3 font-mono text-xs text-muted"><span>v0.9.0-beta</span><span>↗</span></div></div>
    </aside>

    <div className="flex min-h-screen flex-col lg:ml-60">
      <header className="flex min-h-16 flex-wrap items-center justify-between gap-3 border-b border-line px-5 md:px-8">
        <div className="flex items-center gap-2 text-muted"><span className="lg:hidden font-semibold text-ink">PC Control Hub /</span><span>Workspace</span><span className="px-1 text-muted">/</span><span className="text-ink">{nav[page].label}</span></div>
        <div className="flex items-center gap-4 text-xs text-muted"><span className="hidden md:flex items-center gap-2"><span className="h-1.5 w-1.5 rounded-full bg-success" />Modo seguro</span><span className="hidden md:block h-4 w-px bg-line" /><Icon name="chip" /><span className="font-mono">DESKTOP / DEMO</span></div>
      </header>
      <nav aria-label="Navegação móvel" className="flex gap-1 overflow-x-auto border-b border-line p-2 lg:hidden">{nav.map((n, i) => <button key={n.label} onClick={() => setPage(i)} className={`${button} shrink-0 ${page === i ? 'bg-raised text-accent' : 'text-muted'}`}>{n.label}</button>)}</nav>
      <main className="mx-auto w-full max-w-screen-2xl flex-1 p-5 md:p-8">
        <div className="mb-7 flex flex-wrap items-center justify-between gap-4"><div><div className="mb-2 flex items-center gap-3"><h1 className="text-2xl font-semibold tracking-tight">{page === 0 ? 'Seu PC, sob controle.' : nav[page].label}</h1>{page === 0 && <span className="rounded border border-line px-2 py-0.5 font-mono text-xs text-muted">OVERVIEW</span>}</div><p className="text-muted">{page === 0 ? 'Uma visão clara da saúde e do desempenho do seu sistema.' : nav[page].sub + ' · Ambiente de demonstração'}</p></div><button className={secondary} onClick={() => action('Ponto de restauração', 'No aplicativo Windows, criará um ponto de restauração antes de alterações. Neste protótipo, apenas um registro local será criado.')}><Icon name="shield" />Ponto de restauração</button></div>
        {notice && <div role="status" className="mb-5 flex items-center justify-between gap-3 rounded-md border border-accent/30 bg-accent/5 px-4 py-3 text-accent"><span>{notice}</span><button className="min-h-11 min-w-11" aria-label="Dispensar mensagem" onClick={() => setNotice('')}>×</button></div>}

        {(page === 0 || page === 1) && <>
          {page === 0 && <Panel className="mb-7 grid overflow-hidden md:grid-cols-[1fr_1.15fr]">
            <div className="flex items-center gap-7 p-6 md:p-7">
              <div className="relative flex h-36 w-36 shrink-0 items-center justify-center">
                <svg viewBox="0 0 140 140" className="absolute inset-0 h-full w-full -rotate-90" role="img" aria-label={`Saúde demonstrativa: ${demo ? score : 'indisponível'} de 100`}><circle cx="70" cy="70" r="61" fill="none" stroke="#2B3038" strokeWidth="6" /><circle cx="70" cy="70" r="61" fill="none" stroke="#A8C7FA" strokeWidth="6" strokeDasharray={`${demo ? score * 3.83 : 0} 384`} strokeLinecap="round" /></svg>
                <div className="text-center"><span className="font-mono text-4xl tracking-tighter">{demo ? score : '—'}<span className="text-lg text-muted">%</span></span><p className="mt-1 text-xs text-muted">SAÚDE DO PC</p></div>
              </div>
              <div><Badge>Seu sistema está saudável</Badge><h2 className="mt-4 text-xl font-medium">Pronto para o próximo nível.</h2><p className="mt-2 max-w-xs leading-6 text-muted">{demo ? `${tasks.length} oportunidades para deixar seu PC ainda melhor. Você decide o que aplicar.` : 'Conecte o aplicativo desktop para analisar seu sistema.'}</p><p className="mt-4 flex items-center gap-2 text-xs text-muted"><Icon name="clock" className="h-3.5 w-3.5" />{scanned ? 'Check-up realizado nesta sessão' : 'Dados ilustrativos · sem leitura do sistema'}</p></div>
            </div>
            <div className="flex flex-col justify-center border-t border-line bg-raised/30 p-7 md:border-t-0 md:border-l"><div className="mb-3 flex items-center gap-2 text-accent"><Icon name="bolt" /><h2 className="font-medium text-ink">Menos ruído. Mais desempenho.</h2></div><p className="mb-5 max-w-md leading-6 text-muted">Analise memória, armazenamento e inicialização.<br className="hidden xl:block" /> Sem processos encerrados. Sem surpresas.</p><button disabled={running || !demo} className={`${primary} self-start px-6`} onClick={scan}><Icon name="bolt" />{running ? 'Analisando sistema…' : 'Executar check-up'}{!running && <Icon name="arrow" className="ml-5 h-4 w-4" />}</button><p className="mt-3 flex items-center gap-1.5 text-xs text-muted"><Icon name="shield" className="h-3.5 w-3.5" />A análise não altera nenhuma configuração.</p></div>
          </Panel>}

          <div className="mb-4 flex flex-wrap items-center justify-between gap-3"><h2 className="flex items-center gap-2 text-base font-medium"><Icon name="activity" />{page === 1 ? 'Sensores de hardware' : 'Telemetria em tempo real'}<span className="ml-2 rounded bg-success/10 px-2 py-1 font-mono text-xs text-success">{demo ? 'DEMO' : 'OFFLINE'}</span></h2><div className="flex items-center gap-4"><select aria-label="Estado dos dados de telemetria" className="min-h-11 rounded border border-line bg-basebg px-2 text-xs text-muted focus-visible:ring-2 focus-visible:ring-accent" value={dataState} onChange={e => setDataState(e.target.value)}><option value="demo">Demonstração</option><option value="loading">Carregando</option><option value="empty">Sem dispositivos</option><option value="unavailable">Indisponível</option></select>{page === 0 && <button onClick={() => setPage(1)} className="flex min-h-11 items-center gap-2 text-xs text-muted hover:text-accent">Abrir monitor<Icon name="arrow" className="h-4 w-4" /></button>}</div></div>
          {demo ? <div className="mb-7 grid gap-4 md:grid-cols-3">{sensors.map(s => <Panel key={s.name} className="min-w-0 overflow-hidden"><div className="px-5 pt-5"><div className="flex items-center justify-between"><span className="flex items-center gap-2 font-medium"><Icon name={s.name === 'Memória RAM' ? 'grid' : 'chip'} className="h-4 w-4 text-muted" />{s.name}</span><span className="font-mono text-xs text-muted">{s.temp ? `${s.temp} °C` : 'DUAL CHANNEL'}</span></div><div className="mt-5 flex items-end justify-between"><span className="font-mono text-3xl tracking-tight">{s.value}<span className="ml-1 text-base text-muted">{s.unit}</span></span><span className="pb-1 font-mono text-xs text-muted">{s.detail}</span></div></div><div className="mt-3"><Chart points={s.points} large={page === 1} /></div><div className="truncate border-t border-line px-5 py-3 text-xs text-muted">{s.model}</div></Panel>)}</div> : <Panel className="mb-7">{empty}</Panel>}
          {page === 1 && <Panel className="mb-6 p-5"><h2 className="mb-4 text-base font-medium">Meu PC <span className="ml-2 text-xs text-muted">CONFIGURAÇÃO ILUSTRATIVA</span></h2>{[['Placa-mãe / BIOS', 'ASUS TUF B650-PLUS · BIOS 2613'], ['Armazenamento', 'Samsung 990 PRO · 1 TB · NVMe'], ['Sistema operacional', 'Windows 11 Pro · 23H2'], ['Rede', 'Realtek 2.5GbE · Ethernet']].map(([label, val]) => <div key={label} className="flex flex-wrap justify-between gap-2 border-t border-line py-4"><span className="text-muted">{label}</span><span className="font-mono text-sm">{demo ? val : '—'}</span></div>)}</Panel>}
          {page === 0 && <div className="mb-6 grid gap-5 xl:grid-cols-[1.5fr_1fr]"><Panel><div className="flex items-center justify-between border-b border-line px-5 py-4"><h2 className="font-medium">Recomendações</h2><span className="font-mono text-xs text-muted">03 SUGESTÕES</span></div>{tasks.map((t, i) => <button key={t.title} onClick={() => action(t.title, t.change, t.risk)} className="group flex min-h-24 w-full items-center gap-4 border-b border-line px-5 py-4 text-left last:border-0 hover:bg-raised focus-visible:ring-2 focus-visible:ring-accent"><span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-md border border-line bg-basebg text-muted"><Icon name={i === 0 ? 'chip' : i === 1 ? 'apps' : 'bolt'} /></span><div className="min-w-0 flex-1"><div className="flex flex-wrap items-center gap-2 font-medium">{t.title}<span className={`text-xs ${t.risk === 'Médio' ? 'text-warning' : 'text-success'}`}>Risco {t.risk.toLowerCase()}</span></div><p className="mt-1 text-sm text-muted">{t.desc}</p></div><span className="hidden shrink-0 font-mono text-sm text-muted md:block">{t.amount}</span><Icon name="arrow" className="h-4 w-4 text-muted group-hover:text-accent" /></button>)}</Panel>
            <Panel className="flex flex-col p-5"><div className="mb-5 flex items-center justify-between"><h2 className="font-medium">Perfil de desempenho</h2><Icon name="bolt" className="h-4 w-4 text-accent" /></div><div className="mb-4 flex items-center gap-3"><span className="flex h-11 w-11 items-center justify-center rounded-full border border-line bg-basebg text-accent"><Icon name="shield" /></span><div><p className="font-medium">Equilibrado</p><p className="mt-1 text-xs text-muted">Demonstração de plano de energia</p></div><Badge>Ativo</Badge></div><p className="leading-6 text-muted">O equilíbrio ideal entre desempenho, temperatura e consumo de energia.</p><div className="mt-auto pt-5"><button onClick={() => { setPage(2); setTab('Perfis de Jogos'); }} className={`${secondary} w-full justify-between`}>Gerenciar perfis<Icon name="arrow" className="h-4 w-4" /></button></div></Panel></div>}
          <div className="flex flex-wrap items-center gap-4 rounded-lg border border-line bg-panel px-5 py-4"><span className="flex h-9 w-9 items-center justify-center rounded-md bg-accent/10 text-accent"><Icon name="chip" /></span><div className="min-w-0 flex-1"><p className="font-medium">Mais detalhes do seu hardware, com sua permissão.</p><p className="mt-1 text-sm text-muted">O driver opcional PawnIO permite acesso a sensores avançados. Nada é instalado automaticamente.</p></div><button className={secondary} onClick={() => setModal({ title: 'Driver opcional PawnIO', desc: 'O aplicativo nativo usa o PawnIO para ler temperatura, tensão e frequência de sensores protegidos. A instalação exige administrador e consentimento. Você pode continuar sem ele. Este navegador não instala drivers.' })}>Entender dependência<Icon name="arrow" className="h-4 w-4" /></button></div>
        </>}

        {page === 2 && <>
          <div role="tablist" aria-label="Categorias de otimização" className="mb-6 flex gap-1 overflow-x-auto border-b border-line">{['Memória RAM', 'Perfis de Jogos', 'Manutenção Windows', 'Debloat & Inicialização', 'Periféricos/GPU'].map(t => <button role="tab" aria-selected={tab === t} key={t} onClick={() => setTab(t)} className={`min-h-12 shrink-0 border-b-2 px-4 ${tab === t ? 'border-accent text-accent' : 'border-transparent text-muted'}`}>{t}</button>)}</div>
          <Panel className="mb-5 flex items-start gap-3 p-5"><Icon name="shield" className="text-accent" /><div><h2 className="font-medium">Segurança antes de desempenho.</h2><p className="mt-1 text-muted">Revise o impacto de cada ação. Alterações reversíveis mantêm a configuração anterior no histórico.</p></div></Panel>
          {tab === 'Memória RAM' ? <Panel className="p-6"><div className="flex flex-wrap items-start justify-between gap-5"><div><Badge>Risco baixo</Badge><h2 className="mt-4 text-xl">Limpeza da memória em standby</h2><p className="mt-2 max-w-xl leading-6 text-muted">A memória standby é um cache reutilizável do Windows. Limpá-la não aumenta necessariamente o desempenho e pode tornar a próxima abertura de apps mais lenta.</p></div><span className="font-mono text-4xl">2,4 <span className="text-lg text-muted">GB · demo</span></span></div><div className="my-7 flex h-3 overflow-hidden rounded bg-line"><div className="w-[38%] bg-accent" /><div className="w-[8%] bg-warning" /></div><div className="mb-6 flex flex-wrap gap-6 font-mono text-sm text-muted"><span>Em uso: 12,2 GB</span><span>Standby: 2,4 GB</span><span>Disponível: 17,4 GB</span></div><button className={primary} onClick={() => action(tasks[0].title, tasks[0].change)}>Revisar limpeza</button></Panel> : <Panel className="divide-y divide-line">{(tab === 'Perfis de Jogos' ? ['Perfil competitivo', 'Perfil equilibrado', 'Afinidade de núcleos'] : tab === 'Manutenção Windows' ? ['Verificar arquivos do sistema (SFC)', 'Reparar imagem do Windows (DISM)', 'Limpar cache DNS', 'Arquivos temporários'] : tab === 'Debloat & Inicialização' ? ['Revisar aplicativos de inicialização', 'Revisar aplicativos opcionais'] : ['Aceleração do mouse', 'Agendamento de GPU']).map((t, i) => <div key={t} className="flex flex-wrap items-center justify-between gap-4 p-6"><div><h2 className="mb-2 font-medium">{t}</h2><p className="text-muted">{tab === 'Perfis de Jogos' ? 'Prioridade normal · Todos os núcleos · Configuração demonstrativa' : 'Aplicação manual, com revisão e consentimento.'}</p></div><Badge amber={i > 0}>{i > 1 ? 'Avançado' : i ? 'Médio' : 'Baixo'}</Badge><button className={secondary} onClick={() => action(t, `${t}: no app nativo, o valor atual será registrado antes da alteração. No protótipo, apenas o histórico local será atualizado. Operações de reparo e exclusão não podem ser desfeitas.`, i > 1 ? 'Avançado' : i ? 'Médio' : 'Baixo')}>Configurar<Icon name="arrow" className="h-4 w-4" /></button></div>)}</Panel>}
        </>}

        {page === 3 && <>
          <Panel className="mb-6 flex flex-wrap items-center justify-between gap-4 p-5"><div><h2 className="font-medium">Instalação em lote com winget</h2><p className="mt-1 text-muted">Selecione os apps. Nesta prévia, a fila é apenas demonstrativa.</p></div><button disabled={!checked.length} className={primary} onClick={() => action('Revisar fila de instalação', `${checked.join(', ')}. O aplicativo Windows usaria o winget e os termos de cada fornecedor. Nenhum pacote será baixado nesta prévia.`)}>Revisar fila ({checked.length})</button></Panel>
          <input aria-label="Buscar aplicativos" placeholder="Buscar por nome ou categoria…" value={query} onChange={e => setQuery(e.target.value)} className="mb-6 min-h-12 w-full rounded-md border border-line bg-panel px-4 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-accent" />
          <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">{apps.filter(a => `${a.name} ${a.cat}`.toLowerCase().includes(query.toLowerCase())).map(a => <Panel key={a.name} className="p-5"><label className="flex min-h-16 cursor-pointer items-center gap-4"><span className="flex h-12 w-12 items-center justify-center rounded-lg border border-line bg-raised font-mono text-xl text-accent">{a.letter}</span><span className="flex-1"><span className="block font-medium">{a.name}</span><span className="mt-1 block text-muted">{a.cat}</span></span><input type="checkbox" aria-label={`Selecionar ${a.name}`} checked={checked.includes(a.name)} onChange={e => setChecked(e.target.checked ? [...checked, a.name] : checked.filter(n => n !== a.name))} className="h-5 w-5 accent-accent" /></label></Panel>)}</div>
          {!apps.some(a => `${a.name} ${a.cat}`.toLowerCase().includes(query.toLowerCase())) && <p className="py-16 text-center text-muted">Nenhum aplicativo encontrado.</p>}
        </>}

        {page === 4 && <div className="grid gap-5 xl:grid-cols-2"><Panel className="p-6"><h2 className="mb-2 text-lg font-medium">Overlay de jogo</h2><p className="mb-6 text-muted">Preview visual · integração nativa não conectada.</p><div className="mb-6 flex min-h-48 items-start rounded border border-line bg-basebg p-5"><div className="space-y-2 rounded border border-line bg-sidebar p-4 font-mono text-success">{overlay.length ? overlay.map((o, i) => <p key={o}>{o.padEnd(5, ' ')} <span className="ml-6">{[144, 12, 3, 46][['FPS', 'CPU', 'GPU', 'Temp'].indexOf(o)]}{o === 'FPS' ? ' fps' : i === 3 ? ' °C' : ' %'}</span></p>) : <span className="text-muted">Nenhuma métrica selecionada</span>}</div></div><div className="grid grid-cols-2 gap-2">{['FPS', 'CPU', 'GPU', 'Temp'].map(o => <button key={o} aria-pressed={overlay.includes(o)} onClick={() => setOverlay(overlay.includes(o) ? overlay.filter(x => x !== o) : [...overlay, o])} className={`${secondary} justify-between`}>{o}<span className={overlay.includes(o) ? 'text-success' : 'text-muted'}>{overlay.includes(o) ? 'Ativo' : 'Inativo'}</span></button>)}</div></Panel><div className="space-y-4">{[['Monitor', 'Padrão de ghosting e taxa de atualização.'], ['Mouse', 'Contagem de cliques e teste de double-click.'], ['Rede', 'Ping e perda de pacotes exigem o agente Windows.']].map(([t, d]) => <Panel key={t} className="p-5"><h2 className="mb-2 text-base font-medium">Teste de {t.toLowerCase()}</h2><p className="mb-4 text-muted">{d}</p><button className={secondary} onClick={() => action(`Teste de ${t.toLowerCase()}`, `Prévia do diagnóstico de ${t.toLowerCase()}. A medição de hardware confiável depende do aplicativo Windows. Este protótipo não gera resultados de teste fictícios.`)}>Abrir diagnóstico<Icon name="arrow" className="h-4 w-4" /></button></Panel>)}</div></div>}

        {page === 5 && <><Panel className="mb-6 flex flex-wrap items-center justify-between gap-4 p-5"><div><h2 className="font-medium">PC Control Hub · v0.9.0-beta</h2><p className="mt-1 text-muted">Canal beta · preferências e histórico salvos somente neste navegador.</p></div><button className={secondary} onClick={() => setNotice('Verificação indisponível: nenhum repositório GitHub Releases foi conectado.')}>Verificar atualizações</button></Panel><Panel><div className="border-b border-line p-5"><h2 className="text-base font-medium">Histórico de simulações</h2><p className="mt-1 text-muted">Registro local auditável. Nenhuma ação foi executada no Windows.</p></div>{logs.length === 0 ? <div className="py-20 text-center text-muted">Nenhuma alteração nesta instalação do protótipo.</div> : logs.map((l, i) => <div key={`${l.time}-${i}`} className="flex flex-wrap items-center justify-between gap-3 border-b border-line p-5 last:border-0"><div><p>{l.title} {l.reverted && <span className="text-success">· Simulação revertida</span>}</p><p className="mt-1 font-mono text-xs text-muted">{l.time} · Registro demonstrativo</p></div><button disabled={l.reverted} className={secondary} onClick={() => { const next = logs.map((x, j) => j === i ? { ...x, reverted: true } : x); setLogs(next); try { localStorage.setItem('pch-logs', JSON.stringify(next)); } catch { /* session only */ } }}>{l.reverted ? 'Revertido' : 'Reverter simulação'}</button></div>)}</Panel></>}
      </main>
      <footer className="mt-3 flex flex-wrap items-center justify-between gap-3 border-t border-line px-5 py-3 text-xs text-muted md:px-8"><div className="flex items-center gap-2"><span className="h-1.5 w-1.5 rounded-full bg-success" />Protótipo interativo<span className="mx-2 text-line">|</span>Sem acesso ao sistema operacional</div><div className="flex gap-5 font-mono"><span>LOCAL ONLY</span><span>PC CONTROL HUB © 2025</span></div></footer>
    </div>
    {modal && <Modal title={modal.title} onClose={() => setModal(null)} confirm={modal.risk ? 'Confirmar simulação' : 'Entendi, continuar sem instalar'} onConfirm={() => { if (modal.risk) { addLog(modal.title); setNotice('Simulação registrada localmente. Nenhuma alteração foi feita no Windows.'); } setModal(null); }}><div className="space-y-4">{modal.risk && <Badge amber={modal.risk !== 'Baixo'}>Risco {modal.risk}</Badge>}<p className="leading-7 text-muted">{modal.desc}</p><div className="rounded-md border border-line bg-basebg p-4 text-sm text-muted"><span className="font-medium text-ink">Transparência e controle</span><p className="mt-2">Esta é uma demonstração de interface. Reverter o registro local não restaura arquivos nem configurações reais do Windows.</p></div></div></Modal>}
  </div>;
}
