/* connection.jsx — COM port, baud rate, connect/disconnect, status */

const AVAILABLE_PORTS = [
  { port: "COM3", desc: "Arduino Nano (CH340)" },
  { port: "COM5", desc: "USB Serial Device" },
  { port: "COM1", desc: "Communications Port" },
];
const BAUD_RATES = [9600, 19200, 38400, 57600, 115200];

function ConnectionPage({ conn, setConn }) {
  const isConnected = conn.status === "connected";
  const isBusy = conn.status === "connecting";

  const connect = () => {
    setConn({ ...conn, status: "connecting" });
    setTimeout(() => setConn(c => ({ ...c, status: "connected" })), 1100);
  };
  const disconnect = () => setConn({ ...conn, status: "disconnected" });

  return (
    <div className="page-wrap">
      <div className="page-head">
        <div>
          <div className="page-title">Connection</div>
          <div className="page-sub">Open a serial link to the deej device.</div>
        </div>
        <button className="btn sm"><Icon.refresh />Rescan ports</button>
      </div>

      <div className={"conn-status-card " + conn.status}>
        <div className="conn-ring"><div className="core" /></div>
        <div className="conn-info">
          <div className="ct">{isConnected ? "Connected" : isBusy ? "Opening port…" : "Not connected"}</div>
          <div className="cs">{isConnected ? `${conn.port} · ${conn.baud} baud · 8N1 · link stable` : isBusy ? `Handshaking on ${conn.port}` : "Select a port and baud rate, then connect"}</div>
        </div>
        {isConnected || isBusy
          ? <button className="btn danger" onClick={disconnect}><Icon.power />Disconnect</button>
          : <button className="btn primary" onClick={connect}><Icon.plug />Connect</button>}
      </div>

      {isConnected && (
        <div className="kv" style={{ marginBottom: 14 }}>
          <div className="kv-cell"><div className="k">Port</div><div className="v">{conn.port}</div></div>
          <div className="kv-cell"><div className="k">Baud</div><div className="v">{conn.baud}</div></div>
          <div className="kv-cell"><div className="k">Framing</div><div className="v">8N1</div></div>
          <div className="kv-cell"><div className="k">Throughput</div><div className="v">~30 Hz</div></div>
        </div>
      )}

      <div className="panel">
        <div className="panel-title">Serial port</div>
        <div className="panel-desc">Detected devices on this PC. The deej board usually appears as a CH340 or Arduino serial device.</div>
        <div className="port-list">
          {AVAILABLE_PORTS.map(p => (
            <button key={p.port} className={"port-item" + (conn.port === p.port ? " active" : "")} disabled={isConnected || isBusy}
              onClick={() => setConn({ ...conn, port: p.port })}>
              <span className="radio" />
              <div>
                <div className="pn">{p.port}</div>
                <div className="pd">{p.desc}</div>
              </div>
            </button>
          ))}
        </div>
      </div>

      <div className="panel">
        <div className="panel-title">Baud rate</div>
        <div className="panel-desc">Must match the rate set in the device firmware's <code style={{fontFamily:"var(--mono)"}}>Serial.begin()</code>.</div>
        <div className="field-row">
          <div className="field" style={{ marginBottom: 0 }}>
            <div className="seg full" style={{ flexWrap: "wrap" }}>
              {BAUD_RATES.map(b => (
                <button key={b} className={"seg-btn" + (conn.baud === b ? " active accent" : "")} disabled={isConnected || isBusy}
                  style={{ fontFamily: "var(--mono)", fontSize: 12 }} onClick={() => setConn({ ...conn, baud: b })}>{b}</button>
              ))}
            </div>
          </div>
        </div>
      </div>

      <div className="panel">
        <div className="panel-title">Auto-reconnect</div>
        <div className="panel-desc">Reopen the port automatically when the device is plugged back in or the app starts.</div>
        <label className="mon-flag on" style={{ fontSize: 13, cursor: "pointer" }}>
          <span className="chk" /> Reconnect to last device on startup
        </label>
      </div>
    </div>
  );
}

Object.assign(window, { ConnectionPage });
