/* app.jsx — window chrome, navigation, app state, tweaks */

const TWEAK_DEFAULTS = /*EDITMODE-BEGIN*/{
  "layout": "tabs",
  "viz": "rows",
  "statusStyle": "pill",
  "accent": "#f97316"
}/*EDITMODE-END*/;

const TABS = [
  { id: "mixer",      label: "Mixer",      icon: "mixer" },
  { id: "channels",   label: "Channels",   icon: "channels" },
  { id: "connection", label: "Connection", icon: "plug" },
  { id: "monitor",    label: "Monitor",    icon: "monitor" },
];

function WinControls() {
  return (
    <div className="win-controls">
      <button className="win-btn" title="Minimize"><svg viewBox="0 0 10 10"><line x1="0" y1="5" x2="10" y2="5" stroke="currentColor" strokeWidth="1" /></svg></button>
      <button className="win-btn" title="Maximize"><svg viewBox="0 0 10 10" fill="none"><rect x="0.5" y="0.5" width="9" height="9" stroke="currentColor" strokeWidth="1" /></svg></button>
      <button className="win-btn close" title="Close"><svg viewBox="0 0 10 10"><line x1="0" y1="0" x2="10" y2="10" stroke="currentColor" strokeWidth="1" /><line x1="10" y1="0" x2="0" y2="10" stroke="currentColor" strokeWidth="1" /></svg></button>
    </div>
  );
}

function App() {
  const [t, setTweak] = useTweaks(TWEAK_DEFAULTS);
  const [tab, setTab] = React.useState("mixer");
  const [channels, setChannels] = React.useState(DEFAULT_CHANNELS);
  const [conn, setConn] = React.useState({ status: "disconnected", port: "COM3", baud: 9600 });

  const toggleMute = (id) => setChannels(cs => cs.map(c => c.id === id ? { ...c, muted: !c.muted } : c));

  // apply accent override
  React.useEffect(() => {
    const root = document.documentElement;
    root.style.setProperty("--accent", t.accent);
    // derive soft + line + bright from accent
    root.style.setProperty("--accent-soft", t.accent + "22");
    root.style.setProperty("--accent-line", t.accent + "59");
    root.style.setProperty("--accent-bright", t.accent);
  }, [t.accent]);

  const NavItem = ({ tabDef, mode }) => {
    const I = Icon[tabDef.icon];
    const count = tabDef.id === "channels" ? channels.length : null;
    const cls = (mode === "side" ? "side-item" : "tab") + (tab === tabDef.id ? " active" : "");
    return (
      <button className={cls} onClick={() => setTab(tabDef.id)}>
        <I className="ticon" />{tabDef.label}
        {count != null && <span className="tab-count">{count}</span>}
      </button>
    );
  };

  return (
    <div className="win" data-layout={t.layout} data-viz={t.viz}>
      <div className="titlebar">
        <div className="brand">
          <span className="brand-mark" />
          <span className="brand-name">deej<b>·</b>studio</span>
          <span className="brand-tag">v2.1-enc</span>
        </div>
        <div className="spacer" />
        {t.layout === "tabs" && (
          <div style={{ paddingRight: 12 }}><StatusPill conn={conn} style={t.statusStyle} /></div>
        )}
        <WinControls />
      </div>

      {t.layout === "tabs" ? (
        <div className="tabbar">
          {TABS.map(td => <NavItem key={td.id} tabDef={td} mode="tab" />)}
        </div>
      ) : null}

      <div className="app-body">
        {t.layout === "sidebar" && (
          <div className="sidebar">
            <div className="side-label">Workspace</div>
            {TABS.map(td => <NavItem key={td.id} tabDef={td} mode="side" />)}
            <div style={{ flex: 1 }} />
            <div className="side-label">Device</div>
            <div style={{ padding: "4px 6px" }}><StatusPill conn={conn} style={t.statusStyle} /></div>
          </div>
        )}

        <div className="page">
          {tab === "mixer" && <MixerPage channels={channels} conn={conn} onMute={toggleMute} goConfig={() => setTab("channels")} viz={t.viz} />}
          {tab === "channels" && <ChannelsPage channels={channels} setChannels={setChannels} />}
          {tab === "connection" && <ConnectionPage conn={conn} setConn={setConn} />}
          {tab === "monitor" && <MonitorPage channels={channels} conn={conn} />}
        </div>
      </div>

      <TweaksPanel>
        <TweakSection label="Layout" />
        <TweakRadio label="Navigation" value={t.layout} options={["tabs", "sidebar"]} onChange={v => setTweak("layout", v)} />
        <TweakSection label="Channel rows" />
        <TweakRadio label="Visualization" value={t.viz} options={["rows", "compact", "cards"]} onChange={v => setTweak("viz", v)} />
        <TweakSection label="Connection indicator" />
        <TweakSelect label="Style" value={t.statusStyle} options={["pill", "led", "minimal", "bar"]} onChange={v => setTweak("statusStyle", v)} />
        <TweakSection label="Accent" />
        <TweakColor label="Color" value={t.accent} options={["#f97316", "#3b82f6", "#10b981", "#a855f7", "#e11d48"]} onChange={v => setTweak("accent", v)} />
      </TweaksPanel>
    </div>
  );
}

ReactDOM.createRoot(document.getElementById("root")).render(<App />);
