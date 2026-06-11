/* channels.jsx — channel configuration list + editor + process picker */

function ProcIcon({ app }) {
  const known = RUNNING_APPS.find(a => a.proc === app.proc);
  const color = (known || app).color || "#3a3f4a";
  const glyph = (known || app).glyph || app.proc.charAt(0).toUpperCase();
  return <span className="proc-ico" style={{ background: color }}>{glyph}</span>;
}

function ProcessPicker({ selected, onAdd, onRemove }) {
  const [q, setQ] = React.useState("");
  const [custom, setCustom] = React.useState("");
  const filtered = RUNNING_APPS.filter(a =>
    a.proc.toLowerCase().includes(q.toLowerCase()) || a.name.toLowerCase().includes(q.toLowerCase()));

  const addCustom = () => {
    const v = custom.trim().toLowerCase();
    if (!v) return;
    onAdd(v.endsWith(".exe") ? v : v + ".exe");
    setCustom("");
  };

  return (
    <div>
      <div className="picker">
        <div className="picker-search">
          <Icon.search />
          <input placeholder="Search detected audio sessions…" value={q} onChange={e => setQ(e.target.value)} />
        </div>
        <div className="picker-list">
          {filtered.map(a => {
            const added = selected.includes(a.proc);
            return (
              <button key={a.proc} className={"proc-item" + (added ? " added" : "")} onClick={() => added ? onRemove(a.proc) : onAdd(a.proc)}>
                <ProcIcon app={a} />
                <span className="proc-name">{a.proc}</span>
                {added ? <span className="proc-check"><Icon.check /></span> : <span className="proc-desc">{a.name}</span>}
              </button>
            );
          })}
          {filtered.length === 0 && <div style={{ padding: "14px", fontFamily: "var(--mono)", fontSize: 12, color: "var(--text-ghost)" }}>No running session matches “{q}”.</div>}
        </div>
      </div>

      <div className="add-custom">
        <input className="input mono" placeholder="add by name e.g. game.exe" value={custom}
          onChange={e => setCustom(e.target.value)} onKeyDown={e => e.key === "Enter" && addCustom()} />
        <button className="btn sm" onClick={addCustom}><Icon.plus />Add</button>
      </div>

      {selected.length ? (
        <div className="chips">
          {selected.map(p => (
            <span key={p} className="chip">{p}<button onClick={() => onRemove(p)}><Icon.x /></button></span>
          ))}
        </div>
      ) : <div className="chips-empty">No processes mapped — this channel will be unmapped.</div>}
    </div>
  );
}

function ChannelEditor({ draft, setDraft, onSave, onCancel, isNew }) {
  const set = (k, v) => setDraft({ ...draft, [k]: v });
  return (
    <div className="editor">
      <div className="editor-head">
        <div className="et">{isNew ? "New channel" : "Edit channel"}</div>
        <button className="icon-btn" onClick={onCancel}><Icon.x /></button>
      </div>

      <div className="field">
        <label className="field-label">Channel name</label>
        <input className="input" placeholder="e.g. Voice" value={draft.name} onChange={e => set("name", e.target.value)} />
      </div>

      <div className="field-row">
        <div className="field">
          <label className="field-label">Hardware input</label>
          <div className="seg full">
            <button className={"seg-btn" + (draft.hw === "pot" ? " active accent" : "")} onClick={() => set("hw", "pot")}><Icon.pot />Pot</button>
            <button className={"seg-btn" + (draft.hw === "encoder" ? " active accent" : "")} onClick={() => set("hw", "encoder")}><Icon.encoder />Encoder</button>
          </div>
        </div>
        <div className="field" style={{ maxWidth: 110 }}>
          <label className="field-label">Slot <span className="opt">index</span></label>
          <input className="input mono" type="number" min="0" value={draft.slot} onChange={e => set("slot", parseInt(e.target.value || "0"))} />
        </div>
      </div>

      <div className="field">
        <label className="field-label">Controls</label>
        <div className="seg full">
          <button className={"seg-btn" + (draft.target === "master" ? " active" : "")} onClick={() => set("target", "master")}>Master output</button>
          <button className={"seg-btn" + (draft.target === "process" ? " active" : "")} onClick={() => set("target", "process")}>Specific app(s)</button>
        </div>
      </div>

      {draft.target === "process" ? (
        <div className="field">
          <label className="field-label">Mapped processes</label>
          <ProcessPicker
            selected={draft.processes}
            onAdd={(p) => !draft.processes.includes(p) && set("processes", [...draft.processes, p])}
            onRemove={(p) => set("processes", draft.processes.filter(x => x !== p))}
          />
        </div>
      ) : (
        <div className="banner ok" style={{ margin: "4px 0 0" }}><Icon.vol />Controls the system master volume device.</div>
      )}

      <div style={{ display: "flex", gap: 9, marginTop: 22 }}>
        <button className="btn primary" style={{ flex: 1, justifyContent: "center" }} onClick={onSave} disabled={!draft.name.trim()}><Icon.check />{isNew ? "Add channel" : "Save changes"}</button>
        <button className="btn ghost" onClick={onCancel}>Cancel</button>
      </div>
    </div>
  );
}

function ConfigRow({ ch, selected, onEdit, onDelete }) {
  const meta = ch.target === "master" ? "master output"
    : ch.processes.length ? ch.processes.join(", ") : "unmapped";
  return (
    <div className={"cfg-row" + (selected ? " selected" : "")} onClick={onEdit}>
      <div className="slot-num">{ch.slot}</div>
      <TypeChip hw={ch.hw} />
      <div className="cfg-id">
        <div className="nm">{ch.name}</div>
        <div className="meta">{meta}</div>
      </div>
      <span className={"badge" + (ch.hw === "encoder" ? " encoder" : "")}>{ch.hw}</span>
      <div style={{ display: "flex", gap: 4 }}>
        <button className="icon-btn" onClick={(e) => { e.stopPropagation(); onEdit(); }}><Icon.edit /></button>
        <button className="icon-btn" onClick={(e) => { e.stopPropagation(); onDelete(); }}><Icon.trash /></button>
      </div>
    </div>
  );
}

function ChannelsPage({ channels, setChannels }) {
  const [editing, setEditing] = React.useState(null); // id | "new" | null
  const [draft, setDraft] = React.useState(null);

  const startNew = () => {
    const nextSlot = channels.length ? Math.max(...channels.map(c => c.slot)) + 1 : 0;
    setDraft({ id: "c" + Date.now(), slot: nextSlot, name: "", hw: "pot", target: "process", processes: [], volume: 50, muted: false });
    setEditing("new");
  };
  const startEdit = (ch) => { setDraft({ ...ch }); setEditing(ch.id); };
  const cancel = () => { setEditing(null); setDraft(null); };
  const save = () => {
    if (editing === "new") setChannels([...channels, draft]);
    else setChannels(channels.map(c => c.id === draft.id ? draft : c));
    cancel();
  };
  const del = (id) => { setChannels(channels.filter(c => c.id !== id)); if (editing === id) cancel(); };

  return (
    <div className="page-wrap">
      <div className="page-head">
        <div>
          <div className="page-title">Channels</div>
          <div className="page-sub">Map each hardware input to what it should control.</div>
        </div>
        {!editing && <button className="btn primary" onClick={startNew}><Icon.plus />Add channel</button>}
      </div>

      {editing ? (
        <div className="split">
          <div className="cfg-grid">
            {channels.map(ch => (
              <ConfigRow key={ch.id} ch={ch} selected={editing === ch.id} onEdit={() => startEdit(ch)} onDelete={() => del(ch.id)} />
            ))}
          </div>
          <ChannelEditor draft={draft} setDraft={setDraft} onSave={save} onCancel={cancel} isNew={editing === "new"} />
        </div>
      ) : channels.length === 0 ? (
        <div className="empty">
          <Icon.channels className="e-ico" />
          <div className="e-title">No channels configured</div>
          <div className="e-sub">Add a channel to bind a pot or encoder to the master output or specific apps.</div>
        </div>
      ) : (
        <div className="cfg-grid">
          {channels.map(ch => (
            <ConfigRow key={ch.id} ch={ch} selected={false} onEdit={() => startEdit(ch)} onDelete={() => del(ch.id)} />
          ))}
        </div>
      )}

      {!editing && channels.length > 0 && (
        <div className="hint-foot">
          Channels are ordered by <code>slot</code> — the index of the input in the device's serial frame. The first value in <code>{channels.map(c=>"·").join("|")}</code> maps to slot 0.
        </div>
      )}
    </div>
  );
}

Object.assign(window, { ChannelsPage });
