/* mixer.jsx — live channel rows with level bars */

function TargetTags({ ch }) {
  if (ch.target === "master") return <span className="target-tag master">master output</span>;
  if (!ch.processes.length) return <span className="target-tag more">unmapped</span>;
  const shown = ch.processes.slice(0, 2);
  const rest = ch.processes.length - shown.length;
  return (
    <React.Fragment>
      {shown.map(p => <span key={p} className="target-tag">{p}</span>)}
      {rest > 0 && <span className="target-tag more">+{rest}</span>}
    </React.Fragment>
  );
}

function ChannelRow({ ch, viz, onMute }) {
  const meter = (
    <div className="c-meter">
      <div className="meter-track"><div className={"meter-fill" + (ch.muted ? " muted" : "")} style={{ width: (ch.muted ? 0 : ch.volume) + "%" }} /></div>
    </div>
  );
  const val = (
    <div className={"c-val" + (ch.muted ? " muted" : "")}>{ch.muted ? "—" : ch.volume}<small>{ch.muted ? "" : "%"}</small></div>
  );
  const muteBtn = (
    <button className={"icon-btn" + (ch.muted ? " muted" : "")} onClick={() => onMute(ch.id)} title={ch.muted ? "Unmute" : "Mute"}>
      {ch.muted ? <Icon.mute /> : <Icon.vol />}
    </button>
  );

  if (viz === "cards") {
    return (
      <div className="crow">
        <div className="c-head">
          <TypeChip hw={ch.hw} />
          <div className="c-id">
            <div className="c-name">{ch.name}</div>
            <div className="c-type-label">{ch.hw}</div>
          </div>
          {muteBtn}
        </div>
        <div className="c-target"><TargetTags ch={ch} /></div>
        <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
          <div style={{ flex: 1 }}>{meter}</div>{val}
        </div>
      </div>
    );
  }

  return (
    <div className="crow">
      <TypeChip hw={ch.hw} />
      <div className="c-id">
        <div className="c-name">{ch.name}</div>
        <div className="c-type-label">{ch.hw}</div>
      </div>
      <div className="c-target"><TargetTags ch={ch} /></div>
      {meter}
      {val}
      {muteBtn}
    </div>
  );
}

function MixerPage({ channels, conn, onMute, goConfig, viz }) {
  const pots = channels.filter(c => c.hw === "pot").length;
  const encs = channels.filter(c => c.hw === "encoder").length;
  return (
    <div className="page-wrap">
      <div className="page-head">
        <div>
          <div className="page-title">Mixer</div>
          <div className="page-sub">Live channel levels streamed from the device.</div>
        </div>
        <button className="btn" onClick={goConfig}><Icon.edit />Configure channels</button>
      </div>

      {conn.status !== "connected" && (
        <div className="banner"><Icon.alert />Device not connected — showing last known levels. Connect on the Connection tab to go live.</div>
      )}

      <div className="mixer-toolbar">
        <span className="mixer-meta">{channels.length} channels</span>
        <span className="mixer-meta">·</span>
        <span className="mixer-meta">{pots} pot · {encs} encoder</span>
      </div>

      {channels.length === 0 ? (
        <div className="empty">
          <Icon.mixer className="e-ico" />
          <div className="e-title">No channels yet</div>
          <div className="e-sub">Add channels on the Channels tab to map hardware inputs to audio sessions.</div>
        </div>
      ) : (
        <div className="channel-list">
          {channels.map(ch => <ChannelRow key={ch.id} ch={ch} viz={viz} onMute={onMute} />)}
        </div>
      )}
    </div>
  );
}

Object.assign(window, { MixerPage });
