/* Header, list of parts, findings with their details, and the timeline. */

/** A long list of which only the visible rows exist. It is one tab stop: arrow keys move, Enter opens, space adds. */
class ListBox {
  constructor(host, {rowHeight, render, open, add = open}) {
    Object.assign(this, {host, rowHeight, render, open, add, items: [], active: -1});
    this.rows = el("div", {class: "rows", role: "presentation"});
    put(host, this.rows);
    host.addEventListener("scroll", () => this.paint());
    host.addEventListener("keydown", (e) => this.key(e));
    new ResizeObserver(() => this.paint()).observe(host);
  }

  set(items) {
    this.items = items;
    if (this.active >= items.length) this.active = -1;
    this.rows.style.height = `${items.length * this.rowHeight}px`;
    this.paint();
  }

  paint() {
    const {host, rowHeight, items} = this, first = Math.max(0, Math.floor(host.scrollTop / rowHeight) - 4);
    const last = Math.min(items.length, Math.ceil((host.scrollTop + host.clientHeight) / rowHeight) + 4);
    put(this.rows, ...items.slice(first, last).map((item, i) => {
      const node = this.render(item);
      node.id = `${host.id}-${first + i}`;
      node.style.top = `${(first + i) * rowHeight}px`;
      node.style.height = `${rowHeight}px`;
      node.classList.toggle("active", first + i === this.active);
      return node;
    }));
    if (this.active >= 0) host.setAttribute("aria-activedescendant", `${host.id}-${this.active}`);
    else host.removeAttribute("aria-activedescendant");
  }

  /** Make a row the active one and scroll it into sight. */
  reveal(index) {
    this.active = index;
    const top = index * this.rowHeight, {host} = this;
    if (index >= 0 && (top < host.scrollTop || top + this.rowHeight > host.scrollTop + host.clientHeight)) {
      host.scrollTop = Math.max(0, top - host.clientHeight / 2 + this.rowHeight);
    }
    this.paint();
  }

  key(event) {
    const page = Math.max(1, Math.floor(this.host.clientHeight / this.rowHeight) - 1), last = this.items.length - 1;
    const move = {ArrowDown: 1, ArrowUp: -1, PageDown: page, PageUp: -page, Home: -Infinity, End: Infinity}[event.key];
    if (move !== undefined) this.reveal(Math.max(0, Math.min(last, this.active + move)));
    else if (this.active < 0 || (event.key !== "Enter" && event.key !== " ")) return;
    else (event.key === " " ? this.add : this.open)(this.items[this.active]);
    event.preventDefault();
    event.stopPropagation();
  }
}

// ------------------------------------------------------------------ texts about a record
const where = (record) => (record.time_s === null ? record.time_note
  : `frame ${record.frame}${Math.abs(record.frame_exact - record.frame) > 1e-3 ? ` (exactly ${formatNumber(record.frame_exact)})` : ""}, ${record.time_s.toFixed(4)} s`);
/** What a row of the list is called. Several checks may be blocked by one defect, so a blocked result names its check as well. */
const titleOf = (record) => (record.code === "OK" ? `${record.check}: ${record.item}` : record.code.startsWith("BLOCKED_") ? `${record.code} (${record.check})` : record.code);
/** Names of nodes, parts and clips. They are shown as they are, because people look for them in the model and in the configuration. */
const KNOWN_NAMES = new Set();
const inWords = (key) => (KNOWN_NAMES.has(key) ? key : key.replaceAll("_", " "));
/** A title such as "own rotation of Arm_FL_Hand": what follows "of" is a name. */
const curveTitle = (name) => { const at = name.indexOf(" of "); return at < 0 ? inWords(name) : name.slice(0, at).replaceAll("_", " ") + name.slice(at); };
const partsText = (record) => (record.related.length > 2 ? `${record.component} + ${record.related.length} more` : namesOf(record).join(" + "));

/** Evidence of any shape as nested lists. Everything ends up in text nodes. */
function evidenceTree(value, depth = 0) {
  if (value === null || value === undefined) return "none";
  if (typeof value === "boolean") return value ? "yes" : "no";
  if (typeof value !== "object") return formatNumber(value);
  if (Array.isArray(value)) {
    if (value.every((v) => v === null || typeof v !== "object")) {
      return value.length ? value.slice(0, 60).map((v) => evidenceTree(v)).join(", ") + (value.length > 60 ? ` ... (${value.length} values)` : "") : "none";
    }
    return el("ol", {}, value.slice(0, 40).map((v) => el("li", {}, evidenceTree(v, depth + 1))),
              value.length > 40 ? el("li", {}, `... ${value.length - 40} more`) : null);
  }
  const entries = Object.entries(value);
  return entries.length ? el("dl", {class: depth ? "inner" : ""}, entries.map(([key, v]) => [el("dt", {}, inWords(key)), el("dd", {}, evidenceTree(v, depth + 1))])) : "none";
}

// ------------------------------------------------------------------ header
function buildHeader(app) {
  const {data} = app, {overall} = data;
  put($("overall"), verdictLabel(overall.verdict));
  $("title").textContent = data.title;
  const basis = data.model.animation_basis?.statement;
  $("subtitle").textContent = [data.input.glb.file, basis ?? "The file could not be read, so there is nothing to draw."].join(" \u00b7 ");
  $("subtitle").title = `Configuration ${data.input.config?.file ?? "unknown"}, ${formatNumber(data.fps)} frames per second`;
  put($("counts"), ...VERDICTS.map((v) => button([verdictMark(v), ` ${overall.counts[v]}`, el("span", {class: "word"}, ` ${v}`)], () => app.showOnly(v),
    {class: "count", title: `${overall.counts[v]} results ${v}. Click to list them.`, disabled: !overall.counts[v]})));
  const gaps = coverageGaps(app);
  put($("coverage-open"), verdictMark(gaps.length ? null : "PASS", gaps.length ? "not examined" : "complete"),
    gaps.length ? ` ${data.coverage.summary || `${gaps.length} gap${gaps.length > 1 ? "s" : ""} in what was examined`}` : " All configured scope examined");
  $("coverage-open").title = gaps.join("\n").slice(0, 2000);
  $("coverage-open").addEventListener("click", () => app.openTab("coverage"));
  const cmp = data.comparison;
  $("compare-open").hidden = !cmp;
  if (cmp) {
    const open = cmp.not_comparable.length + (cmp.not_examined_before ?? []).length;
    $("compare-open").textContent = `Compared with ${cmp.input.glb.file}: ${cmp.resolved.length} resolved, ${cmp.new.length} new, ${cmp.unchanged.length} still there${open ? `, ${open} not comparable` : ""}`;
    $("compare-open").title = $("compare-open").textContent;
    $("compare-open").addEventListener("click", () => app.openTab("compare"));
  }
  const messages = [...data.notes, ...data.reductions];
  $("notice").hidden = !messages.length;
  put($("notice"), el("summary", {}, `About this page: ${messages.length} note${messages.length > 1 ? "s" : ""} on what was simplified or left out`),
                              el("ul", {}, messages.map((m) => el("li", {}, m))));
}

/** Everything that was not looked at or could not be answered, as sentences. An empty list means the configured scope is complete. */
function coverageGaps({data}) {
  const {families, left_out: leftOut = []} = data.coverage;
  const gaps = Object.entries(families).filter(([, state]) => state !== "examined").map(([f, state]) => `${f.replaceAll("_", " ")}: ${state}`);
  for (const verdict of ["UNKNOWN", "UNSUPPORTED"]) for (const check of new Set(data.records.map((r) => r.check))) {
    const open = data.records.filter((r) => r.check === check && r.verdict === verdict).length;
    if (open) gaps.push(`${check.replaceAll("_", " ")}: ${open} result${open > 1 ? "s are" : " is"} ${verdict}, which is no answer`);
  }
  gaps.push(...leftOut);
  const optional = new Set(data.coverage.optional_parts_missing ?? []);                                // these are named in a sentence already
  for (const [name, why] of Object.entries(data.model.components_not_available ?? {})) if (!optional.has(name)) gaps.push(`component ${name} is not available: ${why}`);
  return gaps;
}

// ------------------------------------------------------------------ parts
class PartsPanel {
  constructor(app) {
    Object.assign(this, {app, text: "", onlyProblems: false});
    $("part-search").addEventListener("input", (e) => { this.text = e.target.value.toLowerCase(); this.update(); });
    $("part-problems").addEventListener("change", (e) => { this.onlyProblems = e.target.checked; this.update(); });
    this.list = new ListBox($("part-list"), {rowHeight: 26, render: (i) => this.row(i),
                                             open: (i) => i.part && app.pick([i.part.name]), add: (i) => i.part && app.pick([i.part.name], true)});
  }

  groups() {
    const {parts} = this.app, groups = new Map([["Components", []]]);
    for (const part of parts) {
      const title = part.kind === "surface" ? `Surfaces: ${part.group}` : part.kind === "other" ? "In no component" : "Components";
      groups.has(title) ? groups.get(title).push(part) : groups.set(title, [part]);
    }
    return groups;
  }

  update() {
    const {app} = this, items = [], words = this.text.split(/\s+/).filter(Boolean);
    let shown = 0;
    for (const [title, parts] of this.groups()) {
      const hits = parts.filter((p) => words.every((w) => `${p.name} ${p.role} ${p.group}`.toLowerCase().includes(w))
        && (!this.onlyProblems || app.status.of(p.name).problems > 0 || p.kind === "missing"));
      if (hits.length) items.push({title: `${title} (${hits.length})`}, ...hits.map((part) => ({part})));
      shown += hits.length;
    }
    $("part-count").textContent = `${shown} of ${app.parts.length}`;
    this.list.set(items);
    $("part-none").hidden = items.length > 0;
  }

  row({title, part}) {
    if (title) return el("div", {class: "row heading", role: "presentation"}, title);
    const {app} = this, {picked} = app.state, slot = picked.get(part.name), on = slot !== undefined;
    const now = app.status.of(part.name, app.clipName), all = app.status.of(part.name);
    const add = el("span", {class: "swatch", title: on ? "Remove from the selection" : "Add to the selection",
                            onclick: (e) => { e.stopPropagation(); app.pick([part.name], true); }});
    if (on) add.style.background = `var(${app.colorOf(part.name)})`;
    return el("div", {class: "row part", role: "option", "aria-selected": on ? "true" : "false",
                      title: [part.name, part.role, part.why && `not available: ${part.why}`].filter(Boolean).join(" \u00b7 "),
                      onclick: (e) => app.pick([part.name], e.shiftKey || e.ctrlKey || e.metaKey)},
              add, el("span", {class: "name"}, part.name), el("span", {class: "role"}, {missing: "missing", absent: "optional, absent"}[part.kind] ?? part.role),
              all.problems ? el("span", {class: "number", title: `${all.problems} problems in all clips`}, all.problems) : null,
              verdictMark(now.verdict, `${now.verdict ?? NOT_EXAMINED} in this clip`), verdictMark(all.verdict, `${all.verdict ?? NOT_EXAMINED} over all clips`));
  }

  reveal(name) { this.list.reveal(this.list.items.findIndex((i) => i.part?.name === name)); }
}

// ------------------------------------------------------------------ findings
class FindingsPanel {
  constructor(app) {
    Object.assign(this, {app, shown: []});
    const {filter} = app.state, clips = app.clipNames.filter((n) => n !== WHOLE_MODEL);
    const change = (key) => (value) => { filter[key] = value; app.filterChanged(); };
    this.toggles = VERDICTS.map((v) => button([verdictMark(v), el("span", {})], () => {
      filter.verdicts.has(v) ? filter.verdicts.delete(v) : filter.verdicts.add(v);
      app.filterChanged();
    }, {class: "count", title: v, "aria-pressed": "false"}));
    const checks = [...new Set(app.data.records.map((r) => r.check))];
    this.clip = choice([["*", "All clips"], ["now", "Clip on screen"], ...clips.map((c) => [`=${c}`, c]), [`=${WHOLE_MODEL}`, "Whole file"]],
                       "*", change("clip"), {"aria-label": "Clip"});
    this.check = choice([["*", "All checks"], ...checks.map((c) => [c, c.replaceAll("_", " ")])], "*", change("check"), {"aria-label": "Check"});
    this.text = el("input", {type: "search", placeholder: "Search findings", "aria-label": "Search findings", id: "finding-search",
                             oninput: (e) => change("text")(e.target.value)});
    this.only = toggle("Selected parts only", false, change("pickedOnly"), {id: "finding-picked"});
    put($("finding-filters"), el("div", {class: "line", role: "group", "aria-label": "Verdicts"}, this.toggles),
                                         el("div", {class: "line"}, this.clip, this.check), el("div", {class: "line"}, this.text, this.only));
    this.list = new ListBox($("finding-list"), {rowHeight: 42, render: (r) => this.row(r), open: (r) => app.openFinding(r)});
  }

  /** The filter as core.js wants it. The clip "now" follows the clip on screen. */
  query(overrides = {}) {
    const {filter, picked} = this.app.state, clip = filter.clip === "*" ? "*" : filter.clip === "now" ? this.app.clipName : filter.clip.slice(1);
    return {...filter, clip, names: filter.pickedOnly ? new Set(picked.keys()) : null, ...overrides};
  }

  update() {
    const {app} = this, all = filterRecords(app.data.records, this.query({verdicts: new Set(VERDICTS)}));
    VERDICTS.forEach((v, i) => {
      this.toggles[i].setAttribute("aria-pressed", String(app.state.filter.verdicts.has(v)));
      this.toggles[i].lastChild.textContent = ` ${all.filter((r) => r.verdict === v).length}`;
    });
    this.clip.value = app.state.filter.clip;
    this.check.value = app.state.filter.check;
    this.shown = sortRecords(all.filter((r) => app.state.filter.verdicts.has(r.verdict)), app.clipNames);
    this.list.active = this.shown.indexOf(app.state.finding);
    $("finding-list").hidden = !this.shown.length;
    this.list.set(this.shown);
    const hidden = all.length - this.shown.length;
    $("finding-count").textContent = `${this.shown.length} listed${hidden ? `, ${hidden} more with other verdicts` : ""}`;
    $("finding-none").hidden = this.shown.length > 0;
    const passed = all.filter((r) => r.verdict === "PASS").length;
    $("finding-none").textContent = !all.length ? "No result matches. No result does not mean that something was checked."
      : passed === all.length ? `No problems here, ${passed} result${passed > 1 ? "s" : ""} passed. Press the PASS mark above to list them.` : "Nothing with the chosen verdicts. Other results are hidden by the filter.";
  }

  row(record) {
    return el("div", {class: "row finding", role: "option", "aria-selected": record === this.app.state.finding ? "true" : "false",
                      title: record.message, onclick: () => this.app.openFinding(record)},
              verdictMark(record.verdict),
              el("div", {}, el("span", {class: "name"}, titleOf(record)), el("span", {class: "number"}, record.time_s === null ? "" : `frame ${record.frame}`)),
              el("div", {}, el("span", {class: "role"}, `${partsText(record)} \u00b7 ${record.clip}`),
                 el("span", {class: "number"}, withUnits(record.measured, record.units))));
  }

  reveal(record) { this.list.reveal(this.shown.indexOf(record)); }

  /** The complete record: what was measured, against which limit, how sure, and what it does not say. */
  detail(record, earlier = false) {
    const {app} = this, {data} = app, host = $("finding-detail");
    if (!record) {
      put(host, el("p", {class: "hint"}, "Choose a finding to jump to its clip, frame and parts, and to read its evidence and its limits."));
      return null;
    }
    const line = (name, ...content) => [el("dt", {}, name), el("dd", {}, content)];
    const chip = (name) => (app.partNamed(name) ? button(name, (e) => app.pick([name], e.shiftKey || e.ctrlKey), {class: "chip"}) : el("span", {class: "chip"}, name));
    const curves = earlier ? null : findingCurves(app, record, host.clientWidth - 26);
    const shown = record.time_s !== null && record.clip === app.clipName ? app.state.time : null, beside = shown !== null && Math.abs(shown - record.time_s) > 1e-6;
    put(host, el("h3", {}, verdictMark(record.verdict), ` ${record.verdict}: ${titleOf(record)}`),
      earlier ? el("p", {class: "warning"}, "This finding belongs to the earlier version of the model.") : null,
      el("p", {class: "hint"}, data.codes[record.code] ? `${data.codes[record.code]}.` : "Measured and within its limit."),
      el("p", {}, record.message),
      el("div", {class: "line"}, button("Zoom to parts", () => app.stage.fit(), {disabled: !app.stage.named.length}),
         button("Previous", () => app.nextFinding(-1), {title: "Previous finding (P)"}), button("Next", () => app.nextFinding(1), {title: "Next finding (N)"})),
      el("dl", {class: "facts"},
         line("Measured", el("strong", {}, withUnits(record.measured, record.units))), line("Expected", limitText(record)),
         line("When", where(record), beside ? el("p", {class: "hint"}, `The views show the nearest sample, ${shown.toFixed(4)} s.`) : null), record.interval_s ? line(el("span", {title: "How long it goes on around this time, within one round of the clip"}, "Interval"), intervalText(record.interval_s)) : null,
         line("Clip", record.clip), line(record.related.length ? "Parts" : "Part", namesOf(record).map(chip)),
         line("Severity", record.severity), line("Confidence", record.confidence), line("Check", `${record.check} / ${record.item}, record ${record.id}`)),
      curves?.node ?? null,
      el("h4", {}, "Limits of this result"), el("ul", {}, record.limitations.map((l) => el("li", {}, l)),
        record.check === "clipping" ? el("li", {}, "This is a result about geometry. Whether it is visible in the game was not verified.") : null),
      el("h4", {}, "Evidence"), record.evidence ? evidenceTree(record.evidence) : el("p", {class: "hint"}, "Left out to keep this page small. See report.json."));
    host.scrollTop = 0;
    return curves;
  }
}

/** The curves of the check behind a finding. The one from which the measured number was read comes first and carries
    the mark of the finding; the others only show its moment. */
function findingCurves(app, record, width) {
  const names = new Set(namesOf(record)), {measured, time_s: time} = record;
  const value = (s) => (time === null ? NaN : s.values[sampleAt(s.times, time)]);
  const source = (s) => s.units === record.units && Math.abs(Math.abs(value(s)) - Math.abs(measured)) <= 1e-3 * Math.abs(measured) + 1e-9;
  const curves = app.seriesNow().filter((s) => record.clip === app.clipName && s.check === record.check && s.item === record.item && names.has(s.component));
  if (!curves.length) return null;
  const mark = (s) => ({time, value: s ? value(s) : NaN, verdict: record.verdict, label: `${record.id}, frame ${record.frame}`});
  const charts = seriesCharts(app, [...curves].sort((a, b) => source(b) - source(a)), {width, marks: (members) => (time === null ? [] : [mark(members.find(source))])}).slice(0, 4);
  return {node: el("div", {}, el("h4", {}, curves.some(source) ? "Measured curve" : "Curves of this check"), charts.map((c) => c.node)), tick: (t) => charts.forEach((c) => c.tick(t))};
}

// ------------------------------------------------------------------ timeline
class Timeline {
  constructor(app) {
    Object.assign(this, {app, host: $("timeline")});
    new ResizeObserver(() => this.build()).observe(this.host);
    const seek = (e) => app.seek((e.clientX - this.host.getBoundingClientRect().left - this.left) / this.wide * app.duration);
    this.host.addEventListener("pointerdown", (e) => {
      if (e.target.closest(".found")) return;                            // a click on a finding opens it instead
      this.host.setPointerCapture(e.pointerId);
      this.drag = true;
      seek(e);
    });
    this.host.addEventListener("pointermove", (e) => this.drag && seek(e));
    for (const end of ["pointerup", "pointercancel"]) this.host.addEventListener(end, () => { this.drag = false; });
  }

  build() {
    const {app, host} = this, {duration} = app, fps = app.data.fps, width = host.clientWidth;
    if (!width) return;
    this.left = 92;
    this.wide = Math.max(1, width - this.left - 14);
    const x = (t) => this.left + (duration > 0 ? t / duration : 0) * this.wide;
    const records = filterRecords(app.data.records, app.findings.query({clip: app.clipName, names: null})), timed = records.filter((r) => r.time_s !== null);
    const lanes = VERDICTS.filter((v) => timed.some((r) => r.verdict === v)), rows = [];
    let y = 4;
    for (const verdict of lanes) {
      const own = timed.filter((r) => r.verdict === verdict), buckets = new Map();
      for (const r of own) {
        const key = Math.round(x(r.time_s) / 13);
        buckets.has(key) ? buckets.get(key).push(r) : buckets.set(key, [r]);
      }
      rows.push(svg("text", {x: 6, y: y + 11}, `${verdict} ${own.length}`),
                own.filter((r) => r.interval_s).slice(0, 200).map((r) => svg("line", {class: `interval ${verdict}`, x1: x(r.interval_s[0]), x2: Math.max(x(r.interval_s[0]) + 2, x(r.interval_s[1])), y1: y + 7, y2: y + 7})),
                [...buckets.values()].map((bucket) => this.marker(bucket, x(bucket[0].time_s), y)));
      y += 17;
    }
    const chosen = app.data.observations.filter((o) => o.clip === app.clipName && o.time_s !== null && app.state.picked.has(o.component));
    if (chosen.length) {
      rows.push(svg("text", {x: 6, y: y + 10}, "Events"), chosen.slice(0, 600).map((o) => svg("line", {class: "event", x1: x(o.time_s), x2: x(o.time_s), y1: y + 1, y2: y + 12},
                svg("title", {}, `${o.component}: ${o.kind.replaceAll("_", " ")}, frame ${o.frame}${o.detail ? `, ${o.detail}` : ""}`))));
      y += 15;
    }
    const last = duration * fps, ruler = y + 4, every = this.wide / Math.max(1, last);
    if (every >= 4) for (let f = 0; f <= last + 1e-6; f++) rows.push(svg("line", {class: "tick", x1: x(f / fps), x2: x(f / fps), y1: ruler, y2: ruler + 4}));
    for (const f of niceTicks(0, last, this.wide / 60).filter((f) => Number.isInteger(f))) {
      rows.push(svg("line", {class: "tick", x1: x(f / fps), x2: x(f / fps), y1: ruler, y2: ruler + 7}), svg("text", {x: x(f / fps), y: ruler + 18, "text-anchor": "middle"}, f));
    }
    const height = ruler + 23;
    this.x = x;
    this.head = svg("g", {class: "playhead"}, svg("line", {y1: 0, y2: ruler + 6}), svg("path", {d: `M-5 ${ruler - 4}h10v5l-5 6-5-6z`}));
    put(host, svg("svg", {width, height}, svg("text", {x: 6, y: ruler + 18}, "frame"), svg("line", {class: "base", x1: this.left, x2: this.left + this.wide, y1: ruler, y2: ruler}), rows, this.head));
    const problems = app.recordsNow().filter((r) => r.verdict !== "PASS"), whole = app.data.records.filter((r) => r.clip === WHOLE_MODEL && r.verdict !== "PASS").length;
    const untimed = VERDICTS.map((v) => [v, problems.filter((r) => r.verdict === v && r.time_s === null).length]).filter(([, n]) => n);
    $("timeline-note").textContent = [
      !problems.length ? (app.recordsNow().length ? "No problem in this clip." : "Nothing about this clip was audited.") : timed.length || untimed.length ? "" : "The filter hides the problems of this clip.",
      untimed.length ? `Without a moment in time, see Findings: ${untimed.map(([v, n]) => `${n} ${v}`).join(", ")}.` : "", whole ? `${whole} about the whole file.` : ""].filter(Boolean).join(" ");
    this.tick();
  }

  /** One mark for all findings within a few pixels. Clicking again opens the next one of them. */
  marker(bucket, x, y) {
    const {app} = this, label = bucket.slice(0, 6).map((r) => `${titleOf(r)}: ${partsText(r)}, frame ${r.frame}`).join("\n") + (bucket.length > 6 ? `\n... ${bucket.length - 6} more` : "");
    const open = () => app.openFinding(bucket[(bucket.indexOf(app.state.finding) + 1) % bucket.length]);
    return svg("g", {class: `found${bucket.includes(app.state.finding) ? " open" : ""}`, transform: `translate(${x - 7} ${y})`, onclick: open},
               placedMark(bucket[0].verdict, label), bucket.length > 1 ? svg("text", {class: "many", x: 15, y: 11}, bucket.length) : null);
  }

  tick() {
    const {app} = this, {time} = app.state;
    $("time").textContent = app.timeText();
    this.head?.setAttribute("transform", `translate(${this.x(time)} 0)`);
    this.host.setAttribute("aria-valuemax", app.duration.toFixed(4));
    this.host.setAttribute("aria-valuenow", time.toFixed(4));
    this.host.setAttribute("aria-valuetext", app.timeText());
  }
}
