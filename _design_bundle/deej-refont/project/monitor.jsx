/* monitor.jsx — serial debug monitor (deej pipe-delimited frames) */

function MonLine({ line }) {
  const dirSym = line.dir === "rx" ? "←" : line.dir === "tx" ? "→" : "·";
  const renderData = () => {
    if (line.dir === "rx" && line.data.includes("|")) {
      const parts = line.data.split("|");
      return parts.map((p, i) => (
        <React.Fragment key={i}>
          {i > 0 && <span style={{ color: "var(--text-ghost)" }}>|</span>}
          <span className="v-hi">{p}</span>
        </React.Fragment>
      ));
    }
    return line.data;
  };
  return (
    <div className={"mon-line " + line.dir}>
      <span className="ts">{line.ts}</span>
      <span className="dir">{dirSym}</span>
      <span className="data">{renderData()}</span>
    </div>
  );
}

function MonitorPage({ channels, conn }) {
  const [autoscroll, setAutoscroll] = React.useState(true);
  const [showRaw, setShowRaw] = React.useState(true);
  const [cmd, setCmd] = React.useState("");
  const [log, setLog] = React.useState(() => buildSerialLog(channels));
  const consoleRef = React.useRef(null);

  React.useEffect(() => {
    if (autoscroll && consoleRef.current) consoleRef.current.scrollTop = consoleRef.current.scrollHeight;
  }, [log, autoscroll]);

  const send = () => {
    if (!cmd.trim() || conn.status !== "connected") return;
    const ts = new Date().toTimeString().slice(0, 8) + ".000";
    setLog(l => [...l, { dir: "tx", ts, data: cmd.trim() }]);
    setCmd("");
  };
  const clear = () => setLog([]);

  const connected = conn.status === "connected";

  return (
    <div className="page-wrap">
      <div className="page-head">
        <div>
          <div className="page-title">Serial monitor</div>
          <div className="page-sub">Raw traffic on the serial link — for debugging the firmware.</div>
        </div>
      </div>

      <div className="monitor-shell">
        <div className="mon-toolbar">
          <span className="mon-flag" style={{ color: connected ? "var(--green)" : "var(--text-faint)" }}>
            <span className="dot" style={{ width: 7, height: 7, borderRadius: "50%", background: connected ? "var(--green)" : "var(--red)", display: "inline-block" }} />
            {connected ? `${conn.port} @ ${conn.baud}` : "offline"}
          </span>
          <span className="sep" />
          <button className={"mon-flag" + (autoscroll ? " on" : "")} onClick={() => setAutoscroll(a => !a)}><span className="chk" />autoscroll</button>
          <button className={"mon-flag" + (showRaw ? " on" : "")} onClick={() => setShowRaw(r => !r)}><span className="chk" />show raw</button>
          <div className="grow" style={{ flex: 1 }} />
          <button className="btn sm ghost" onClick={clear}><Icon.trash2 />Clear</button>
          <button className="btn sm ghost"><Icon.download />Export log</button>
        </div>

        <div className="mon-console" ref={consoleRef}>
          {log.length === 0
            ? <div className="mon-line sys"><span className="dir">·</span><span className="data">— log cleared —</span></div>
            : log.map((l, i) => <MonLine key={i} line={l} />)}
        </div>

        <div className="mon-input">
          <span className="prompt">›</span>
          <input placeholder={connected ? "send a command to the device…" : "connect a device to send commands"}
            disabled={!connected} value={cmd} onChange={e => setCmd(e.target.value)} onKeyDown={e => e.key === "Enter" && send()} />
          <button className="btn sm" onClick={send} disabled={!connected || !cmd.trim()}>Send</button>
        </div>
      </div>

      <div className="hint-foot">
        Each <span style={{ color: "var(--green)" }}>← rx</span> frame is one reading per input, <code>0–1023</code>, pipe-delimited in slot order, terminated by <code>\r\n</code>. Encoder slots report the same absolute <code>0–1023</code> range as pots.
      </div>
    </div>
  );
}

Object.assign(window, { MonitorPage });
