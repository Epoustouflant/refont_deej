/* data.jsx — icons, mock data, small shared atoms (exported to window) */

/* ---------- icons (simple geometric line icons) ---------- */
const Icon = {
  mixer: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" {...p}>
      <line x1="5" y1="4" x2="5" y2="20" /><line x1="12" y1="4" x2="12" y2="20" /><line x1="19" y1="4" x2="19" y2="20" />
      <circle cx="5" cy="15" r="2.2" fill="currentColor" stroke="none" /><circle cx="12" cy="9" r="2.2" fill="currentColor" stroke="none" /><circle cx="19" cy="13" r="2.2" fill="currentColor" stroke="none" />
    </svg>
  ),
  channels: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}>
      <rect x="3" y="4" width="18" height="5" rx="1.5" /><rect x="3" y="14.5" width="18" height="5" rx="1.5" />
      <line x1="7" y1="6.5" x2="7" y2="6.5" /><line x1="7" y1="17" x2="7" y2="17" />
    </svg>
  ),
  plug: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}>
      <path d="M9 2v6M15 2v6" /><path d="M6 8h12v3a6 6 0 0 1-12 0V8Z" /><path d="M12 17v5" />
    </svg>
  ),
  monitor: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}>
      <rect x="3" y="4" width="18" height="16" rx="2" /><path d="m7 9 3 3-3 3" /><line x1="13" y1="15" x2="17" y2="15" />
    </svg>
  ),
  pot: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" {...p}>
      <line x1="4" y1="12" x2="20" y2="12" /><rect x="9" y="6" width="6" height="12" rx="2" fill="currentColor" stroke="none" />
    </svg>
  ),
  encoder: (p) => (
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" {...p}>
      <circle cx="12" cy="12" r="8" /><line x1="12" y1="12" x2="12" y2="5" strokeWidth="2" />
    </svg>
  ),
  plus: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" {...p}><line x1="12" y1="5" x2="12" y2="19" /><line x1="5" y1="12" x2="19" y2="12" /></svg>),
  x: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" {...p}><line x1="6" y1="6" x2="18" y2="18" /><line x1="18" y1="6" x2="6" y2="18" /></svg>),
  check: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" {...p}><polyline points="20 6 9 17 4 12" /></svg>),
  search: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" {...p}><circle cx="11" cy="11" r="7" /><line x1="21" y1="21" x2="16.5" y2="16.5" /></svg>),
  edit: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M12 20h9" /><path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z" /></svg>),
  trash: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M3 6h18M8 6V4h8v2m-9 0 1 14h8l1-14" /></svg>),
  mute: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M11 5 6 9H2v6h4l5 4V5Z" /><line x1="22" y1="9" x2="16" y2="15" /><line x1="16" y1="9" x2="22" y2="15" /></svg>),
  vol: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M11 5 6 9H2v6h4l5 4V5Z" /><path d="M15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13" /></svg>),
  refresh: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M21 12a9 9 0 1 1-3-6.7L21 8" /><path d="M21 3v5h-5" /></svg>),
  alert: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M12 9v4M12 17h.01" /><path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0Z" /></svg>),
  power: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M12 2v10" /><path d="M18.4 6.6a9 9 0 1 1-12.8 0" /></svg>),
  trash2: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M3 6h18M8 6V4h8v2m-9 0 1 14h8l1-14" /></svg>),
  download: (p) => (<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" {...p}><path d="M12 3v12m0 0 4-4m-4 4-4-4" /><path d="M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" /></svg>),
};

/* ---------- mock "running audio sessions" (what WASAPI would return) ---------- */
const RUNNING_APPS = [
  { proc: "chrome.exe",    name: "Google Chrome",   color: "#4285F4", glyph: "C" },
  { proc: "spotify.exe",   name: "Spotify",         color: "#1DB954", glyph: "S" },
  { proc: "discord.exe",   name: "Discord",         color: "#5865F2", glyph: "D" },
  { proc: "valorant.exe",  name: "VALORANT",        color: "#FF4655", glyph: "V" },
  { proc: "steam.exe",     name: "Steam",           color: "#1b2838", glyph: "St" },
  { proc: "firefox.exe",   name: "Mozilla Firefox", color: "#FF7139", glyph: "Fx" },
  { proc: "code.exe",      name: "VS Code",         color: "#0078D4", glyph: "<>" },
  { proc: "obs64.exe",     name: "OBS Studio",      color: "#302E31", glyph: "O" },
  { proc: "vlc.exe",       name: "VLC",             color: "#FF8800", glyph: "▶" },
  { proc: "ts3client.exe", name: "TeamSpeak 3",     color: "#2580C3", glyph: "TS" },
  { proc: "slack.exe",     name: "Slack",           color: "#611f69", glyph: "#" },
  { proc: "msedge.exe",    name: "Microsoft Edge",  color: "#0C59A4", glyph: "e" },
];

/* ---------- default channels (slot = hardware index on the Arduino) ---------- */
const DEFAULT_CHANNELS = [
  { id: "c1", slot: 0, name: "Master",  hw: "encoder", target: "master",  processes: [],                              volume: 82, muted: false },
  { id: "c2", slot: 1, name: "Games",   hw: "pot",     target: "process", processes: ["valorant.exe", "steam.exe"],   volume: 67, muted: false },
  { id: "c3", slot: 2, name: "Voice",   hw: "pot",     target: "process", processes: ["discord.exe", "ts3client.exe"],volume: 74, muted: false },
  { id: "c4", slot: 3, name: "Music",   hw: "encoder", target: "process", processes: ["spotify.exe"],                 volume: 45, muted: false },
  { id: "c5", slot: 4, name: "Browser", hw: "pot",     target: "process", processes: ["chrome.exe", "firefox.exe"],   volume: 60, muted: true  },
];

/* ---------- mock serial log (deej pipe-delimited frames) ---------- */
function buildSerialLog(channels) {
  const t = (s) => { const d = new Date(2026, 5, 9, 21, 14, s % 60, (s * 137) % 1000); return d.toTimeString().slice(0, 8) + "." + String(Math.floor((s * 137) % 1000)).padStart(3, "0"); };
  const frame = (vals) => vals.map(v => Math.round((v / 100) * 1023)).join("|");
  const v = channels.map(c => c.volume);
  const lines = [
    { dir: "sys", ts: t(58), data: "Serial port opened · 9600 baud · 8N1" },
    { dir: "sys", ts: t(58), data: "deej firmware v2.1-enc · 5 inputs (3 pot, 2 encoder)" },
    { dir: "rx", ts: t(59), data: frame(v) },
    { dir: "rx", ts: t(0),  data: frame([v[0], v[1] + 1, v[2], v[3], v[4]]) },
    { dir: "rx", ts: t(0),  data: frame([v[0], v[1] + 2, v[2], v[3], v[4]]) },
    { dir: "rx", ts: t(1),  data: frame([v[0], v[1] + 2, v[2] - 1, v[3], v[4]]) },
    { dir: "tx", ts: t(1),  data: "deej.req.firmware" },
    { dir: "rx", ts: t(1),  data: "deej.firmware=v2.1-enc" },
    { dir: "rx", ts: t(2),  data: frame([v[0] + 3, v[1] + 2, v[2] - 1, v[3], v[4]]) },
    { dir: "rx", ts: t(2),  data: frame([v[0] + 3, v[1] + 2, v[2] - 1, v[3] + 4, v[4]]) },
    { dir: "rx", ts: t(3),  data: frame(v) },
  ];
  return lines;
}

/* ---------- small shared atoms ---------- */
function TypeChip({ hw, size }) {
  const G = hw === "encoder" ? Icon.encoder : Icon.pot;
  return <div className={"type-chip " + hw}><G /></div>;
}

function StatusPill({ conn, style }) {
  const cls = "status " + conn.status + (style === "led" ? " s-led" : style === "minimal" ? " s-min" : style === "bar" ? " s-bar" : "");
  const label = conn.status === "connected" ? `${conn.port} · ${conn.baud}`
    : conn.status === "connecting" ? `Connecting ${conn.port}…`
    : "Disconnected";
  return (
    <div className="statuswrap">
      <span className={cls}><span className="dot" />{label}</span>
    </div>
  );
}

Object.assign(window, { Icon, RUNNING_APPS, DEFAULT_CHANNELS, buildSerialLog, TypeChip, StatusPill });
