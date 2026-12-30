/* The application: its state, and the actions that change it. Panels call actions, actions update the panels. */

const SPEEDS = [0.1, 0.25, 0.5, 1, 2];
const TABS = [["motion", "Motion", motionTab, "Compare how selected parts move"], ["pulses", "Pulses", pulsesTab, "Pulsating surfaces and their phases"],
              ["curves", "Curves", curvesTab, "What the checks measured, with their limits"], ["tables", "Tables", tablesTab, "All measured values"],
              ["coverage", "Coverage", coverageTab, "What was examined, and what was not"], ["compare", "Before and after", compareTab, "Differences from the earlier version"]];
const KEYS = [
  ["Space", "Play or pause"], ["Left, Right", "Previous or next frame"], ["Shift + Left, Right", "Ten frames back or forward"],
  [", and .", "Previous or next stored sample, keyframes between frames included"], ["Home, End", "First or last frame"],
  ["[ and ]", "Previous or next clip"], ["- and +", "Slower or faster (in a view: zoom)"], ["N, P", "Next or previous finding in the list"],
  ["1, 2, 3, 4", "Front, side, top or free view alone; again for all"], ["0", "All four views"], ["F", "Fit the selected parts, or everything"],
  ["B, X, L, T, M", "Bones, node axes, names, paths, problem marks on or off"], ["R", "Follow the root on or off"],
  ["O", "Both versions, only this one, or only the earlier one"], ["G", "Next tab of graphs"], ["/", "Search a part"],
  ["Esc", "Clear the selection, close this help"], ["?", "This help"],
  ["W, A, S, D in a view", "Move the picture, or turn the free view"], ["Up, Down in a list", "Move; Enter opens, Space adds to the selection"],
];

class App {
  constructor(data, readBlock) {
    this.data = data;
    const model = (key) => (data[key] ? new Model(data[key], readBlock) : null);
    this.models = {current: model("current"), baseline: model("baseline")};
    this.parts = (this.models.current ?? this.models.baseline)?.parts ?? [];
    this.status = new StatusIndex(data.records);
    const nodes = this.models.current?.nodes ?? [];
    for (const name of [...nodes, ...this.parts.map((p) => p.name), ...data.audited_clips]) KNOWN_NAMES.add(name);
    this.blame = new StatusIndex(data.records, (r) => blamedBy(r, (name) => (this.models.current?.byName.get(name)?.nodes ?? []).map((n) => nodes[n])));
    this.clipList = this.collectClips();
    this.clipNames = [...new Set(this.clipList.map((c) => c.name))];
    this.memory = new WeakMap();                                         // clip -> results of slow calculations
    this.state = {
      clip: 0, sample: 0, time: 0, playing: false, speed: 1, repeat: true, picked: new Map(), finding: null, tab: data.comparison ? "compare" : "motion", versions: "both", group: "",
      filter: {verdicts: new Set(VERDICTS.slice(0, 4)), clip: "*", check: "*", text: "", pickedOnly: false},
      motion: {quantity: "auto", same: false}, curves: {check: "*", pickedOnly: false, count: 12}, tables: {section: "", thisClip: true},
    };
    this.stage = new Stage(this);
    this.partsPanel = new PartsPanel(this);
    this.findings = new FindingsPanel(this);
    this.timeline = new Timeline(this);
    this.charts = [];
    this.buildControls();
    this.applyTheme("");
    buildHeader(this);
    this.selectClip(Math.max(0, this.clipList.findIndex((c) => c.poses)));
    this.stage.fit();
    this.findings.detail(null);
    new ResizeObserver(() => { this.refresh("dock"); this.invalidate(); }).observe($("dock"));
    // Drawn at once and not with the next frame: a canvas of the old size would be shown squeezed.
    new ResizeObserver(() => { this.stage.arrange(); this.draw(); }).observe($("views"));
  }

  /** All clips by name: those of the file, those the configuration misses, and those only the earlier version has. */
  collectClips() {
    const list = [], {current, baseline} = this.models, seen = new Map();
    const place = (clips) => (clips ?? []).map((c, index) => ({c, index}));
    for (const {c, index} of place(current?.data.clips)) {
      const nth = (seen.get(c.name) ?? 0) + 1;
      seen.set(c.name, nth);
      list.push({name: c.name, label: nth > 1 ? `${c.name} (${nth})` : c.name, current: index, baseline: baseline?.clipIndex(c.name) ?? -1,
                 poses: c.samples > 0, note: c.configured ? "" : "not in the configuration, not audited"});
    }
    for (const name of this.data.audited_clips) if (!seen.has(name)) {
      seen.set(name, 1);
      const earlier = baseline?.clipIndex(name) ?? -1;
      list.push({name, label: name, current: -1, baseline: earlier, poses: baseline?.data.clips[earlier]?.samples > 0,
                 note: current ? "not in this file" : "the file could not be read"});
    }
    for (const {c, index} of place(baseline?.data.clips)) if (!seen.has(c.name)) {
      list.push({name: c.name, label: c.name, current: -1, baseline: index, poses: c.samples > 0, note: "only in the earlier version"});
    }
    return list.length ? list : [{name: WHOLE_MODEL, label: "(no clip)", current: -1, baseline: -1, poses: false, note: ""}];
  }

  // -------------------------------------------------------------- questions
  get clipName() { return this.clipList[this.state.clip].name; }
  isShown(key) { return !this.models.baseline || !this.models.current || this.state.versions === "both" || this.state.versions === key; }
  partNamed(name) { return this.models.current?.byName.get(name) ?? this.models.baseline?.byName.get(name); }
  colorOf(name) { const slot = this.state.picked.get(name) ?? SLOTS; return slot < SLOTS ? `--slot-${slot + 1}` : "--slot-other"; }
  seriesNow(key = "current") { return this.clips[key]?.series ?? []; }
  recordsNow() { return this.data.records.filter((r) => r.clip === this.clipName); }
  /** No check says anything about the part in the clip on screen. */
  unexamined(name) { return this.status.silent(this.partNamed(name) ?? {name}, this.clipName); }
  record(id) { return this.data.records.find((r) => r.id === id); }
  earlierRecord(id) { return this.data.comparison.records.find((r) => r.id === id); }

  clipProblem() {
    const entry = this.clipList[this.state.clip];
    return (this.clips.current ?? this.clips.baseline)?.info.missing || entry.note || "the file could not be read";
  }

  remember(clip, key, compute) {
    if (!this.memory.has(clip)) this.memory.set(clip, new Map());
    const known = this.memory.get(clip);
    if (!known.has(key)) known.set(key, compute());
    return known.get(key);
  }

  pathOf(clip, part) { return this.remember(clip, `path\n${part.name}`, () => clip.path(part)); }

  /** When a part has a problem in this clip: spans [from, to] in seconds. */
  moments(name) {
    return this.recordsNow().filter((r) => r.verdict !== "PASS" && r.time_s !== null && namesOf(r).includes(name))
      .map((r) => r.interval_s ?? [r.time_s, r.time_s]);
  }

  timeText() {
    const {time} = this.state, fps = this.data.fps, frame = frameOf(time, fps), exact = time * fps, last = Math.floor(this.duration * fps + 1e-6);
    return `frame ${frame} of ${last}, ${time.toFixed(4)} s${Math.abs(exact - frame) > 1e-3 ? ` (between frames, at ${formatNumber(exact)})` : ""}`;
  }

  // ---------------------------------------------------------------- actions
  selectClip(index) {
    const entry = this.clipList[index], open = (key) => (entry[key] >= 0 ? this.models[key].clip(entry[key]) : null);
    this.play(false);
    this.state.clip = index;
    this.clips = {current: open("current"), baseline: open("baseline")};
    const posed = [this.clips.current, this.clips.baseline].find((c) => c?.count), fps = this.data.fps;
    const length = (this.clips.current ?? this.clips.baseline)?.info.duration ?? 0;
    this.times = posed ? posed.times : Float64Array.from({length: Math.floor(length * fps + 1e-6) + 1}, (_, k) => k / fps);
    this.onFrame = posed ? posed.onFrame : new Uint8Array(this.times.length).fill(1);
    this.duration = Math.max(length, this.times.at(-1) ?? 0);
    this.controls.clip.value = String(index);
    this.state.curves.count = 12;
    this.stage.load();
    this.stageNote();
    this.showSample(0);
    this.refresh("parts", "findings", "timeline", "dock");
  }

  /** What is missing in the picture: said above the views, so that an empty place is not taken for a missing part. */
  stageNote() {
    const {current} = this.clips, entry = this.clipList[this.state.clip], notes = [];
    if (!current?.count) notes.push(`No poses to draw for ${entry.label}: ${this.clipProblem()}.`);
    else {
      const never = new Set(), partly = new Set();
      for (const n of current.poison.keys()) {
        const gaps = current.gaps(n);
        if (gaps) (gaps === current.count ? never : partly).add(current.model.partsOfNode[n][0]?.name ?? current.model.nodes[n]);
      }
      const list = (names) => `${[...names].slice(0, 12).join(", ")}${names.size > 12 ? ` and ${names.size - 12} more` : ""}`;
      if (never.size) notes.push(`Not evaluated in this clip and therefore not drawn: ${list(never)}.`);
      if (partly.size) notes.push(`Not evaluated at some moments and not drawn then: ${list(partly)}.`);
      if (!current.info.configured) notes.push("This clip is not in the configuration. Nothing about it was audited.");
      const pale = new Set(current.model.parts.filter((p) => p.instances.length && this.unexamined(p.name)).map((p) => p.name));
      if (pale.size && current.info.configured && this.stage.show.problems) notes.push(`Never examined in this clip and drawn pale: ${list(pale)}.`);
    }
    $("stage-note").hidden = !notes.length;
    $("stage-note").textContent = notes.join(" ");
  }

  showSample(sample) {
    const {state} = this;
    state.sample = sample;
    state.time = this.times[sample] ?? 0;
    this.timeline.tick();
    for (const chart of this.charts) chart.tick(state.time);
    this.detailCurves?.tick(state.time);
    this.invalidate();
  }

  seek(time) {
    this.play(false);
    const nearest = sampleAt(this.times, Math.max(0, Math.min(this.duration, time)));
    this.showSample(this.onFrame[nearest] ? nearest : this.nearestFrame(nearest));
  }

  nearestFrame(sample) {
    const before = stepFrame(this.onFrame, sample, -1), after = stepFrame(this.onFrame, sample, 1), t = this.times[sample];
    return t - this.times[before] <= this.times[after] - t ? before : after;
  }

  step(frames) {
    this.play(false);
    let {sample} = this.state;
    for (let i = 0; i < Math.abs(frames); i++) sample = stepFrame(this.onFrame, sample, Math.sign(frames));
    this.showSample(sample);
  }

  stepSample(direction) {
    this.play(false);
    this.showSample(Math.max(0, Math.min(this.times.length - 1, this.state.sample + direction)));
  }

  play(on) {
    const {state} = this;
    if (on && this.duration <= 0) return;
    if (on && state.time >= this.duration - 1e-9) this.showSample(0);
    state.playing = on;
    this.clock = state.time;
    this.last = null;
    this.controls.play.textContent = on ? "Pause" : "Play";
    this.controls.play.setAttribute("aria-pressed", String(on));
    if (on) this.invalidate();
  }

  setSpeed(speed) { this.state.speed = speed; this.controls.speed.value = String(speed); }

  /** Moves the clock on and shows the last frame that has begun. */
  advance(seconds) {
    this.clock += seconds * this.state.speed;
    if (this.clock > this.duration) {
      if (!this.state.repeat) { this.play(false); return this.showSample(this.times.length - 1); }
      this.clock %= this.duration;
    }
    let sample = sampleAt(this.times, this.clock);
    while (sample > 0 && (this.times[sample] > this.clock || !this.onFrame[sample])) sample--;
    if (sample !== this.state.sample) this.showSample(sample);
  }

  /** Select parts by name; with `add` switch them on or off one by one. A part keeps its colour while it is selected. */
  pick(names, add = false) {
    const {picked} = this.state, known = [...new Set(names)].filter((n) => this.partNamed(n));
    if (!add) for (const name of [...picked.keys()]) if (!known.includes(name)) picked.delete(name);
    for (const name of known) {
      if (add && picked.has(name)) { picked.delete(name); continue; }
      if (picked.has(name)) continue;
      const used = new Set(picked.values());
      let slot = 0;
      while (used.has(slot)) slot++;
      picked.set(name, slot);
    }
    this.stage.restyle();
    this.refresh("parts", "timeline", "dock", ...(this.state.filter.pickedOnly ? ["findings"] : []));
    this.controls.clear.disabled = !picked.size;
    this.invalidate();
    announce(picked.size ? `Selected: ${[...picked.keys()].slice(0, 5).join(", ")}` : "Nothing selected");
  }

  reveal(name) { this.pick([name]); this.partsPanel.reveal(name); }

  /** Go to a finding: its clip, its exact moment, its parts, its record. */
  openFinding(record, earlier = false) {
    if (!record) return;
    this.state.finding = record;
    const index = this.clipList.findIndex((c) => c.name === record.clip);
    if (index >= 0 && index !== this.state.clip) this.selectClip(index);
    this.play(false);
    if (record.time_s !== null && index >= 0) this.showSample(sampleAt(this.times, record.time_s));
    this.pick(namesOf(record));
    this.partsPanel.reveal(record.component);
    this.detailCurves = this.findings.detail(record, earlier);
    this.detailCurves?.tick(this.state.time);
    this.findings.update();
    this.findings.reveal(record);
    announce(`${record.verdict} ${titleOf(record)}, ${partsText(record)}, ${record.clip}, ${where(record)}`);
  }

  nextFinding(direction) {
    const {shown} = this.findings, now = shown.indexOf(this.state.finding);
    if (shown.length) this.openFinding(shown[(now < 0 && direction < 0 ? shown.length - 1 : now + direction + shown.length) % shown.length]);
  }

  showDifference(row) {
    if (row.frame !== null) {
      this.setVersions("both");
      this.selectClip(this.clipList.findIndex((c) => c.name === row.clip));
      this.seek(row.time_s);
    }
    this.reveal(row.part);
  }

  filterChanged() { this.refresh("findings", "timeline"); }

  showOnly(verdict) {
    Object.assign(this.state.filter, {verdicts: new Set([verdict]), clip: "*", check: "*"});
    this.filterChanged();
  }

  setVersions(which) {
    if (!this.controls.versions) return;
    this.state.versions = this.controls.versions.value = which;
    this.stage.load();
    this.refresh("dock");
    this.invalidate();
  }

  setShow(key, on) {
    this.stage.show[key] = on;
    this.controls[key].checked = on;
    key === "follow" ? this.stage.load() : this.stage.restyle();
    if (key === "problems") this.stageNote();
    this.invalidate();
  }

  openTab(name) {
    this.state.tab = name;
    this.refresh("dock");
    $("dock").scrollTop = 0;
  }

  // ----------------------------------------------------------------- drawing
  refresh(...what) {
    if (what.includes("parts")) this.partsPanel.update();
    if (what.includes("findings")) this.findings.update();
    if (what.includes("timeline")) this.timeline.build();
    if (what.includes("dock")) this.buildDock();
  }

  buildDock() {
    const host = $("dock"), tabs = TABS.filter(([name]) => name !== "compare" || this.data.comparison), top = host.scrollTop;
    const [, , render] = tabs.find(([name]) => name === this.state.tab) ?? tabs[0];
    put($("tabs"), ...tabs.map(([name, label, , title]) => button(label, () => this.openTab(name),
      {role: "tab", "data-tab": name, title, "aria-selected": name === this.state.tab ? "true" : "false"})));
    const content = render(this, Math.max(320, host.clientWidth - 30));
    put(host, content.node);
    host.scrollTop = top;
    this.charts = [content];
    content.tick(this.state.time);
  }

  invalidate() {
    if (this.scheduled) return;
    this.scheduled = true;
    requestAnimationFrame((now) => {
      this.scheduled = false;
      if (this.state.playing) {
        if (this.last !== null) this.advance(Math.min(0.25, (now - this.last) / 1000));
        this.last = now;
        if (this.state.playing) this.invalidate();
      }
      this.draw();
    });
  }

  draw() { this.stage.pose(); this.stage.draw(); }

  /** "" follows the system, else "light" or "dark". */
  applyTheme(theme) {
    this.theme = theme;
    document.documentElement.dataset.theme = theme || (matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");
    $("theme").textContent = {"": "Theme: system", light: "Theme: light", dark: "Theme: dark"}[theme];
    this.stage.theme = readTheme();
    if (this.clips) { this.stage.restyle(); this.refresh("dock"); this.invalidate(); }
  }

  /** Colour of a level 0..1 between the smallest and the largest value of a pulse. */
  ramp = (level) => {
    const stops = this.stage.theme.ramp, at = Math.max(0, Math.min(1, level)) * 2, i = at < 1 ? 0 : 1;
    return stops[i].map((v, c) => Math.round(v + (stops[i + 1][c] - v) * (at - i)));
  };

  // ---------------------------------------------------------------- controls
  buildControls() {
    const c = this.controls = {}, {show} = this.stage;
    c.clip = choice(this.clipList.map((e, i) => [String(i), e.note ? `${e.label} \u2013 ${e.note}` : e.label]), "0", (v) => this.selectClip(Number(v)), {id: "clip", "aria-label": "Clip"});
    c.play = button("Play", () => this.play(!this.state.playing), {id: "play", class: "main", title: "Play or pause (Space)"});
    c.speed = choice(SPEEDS.map((s) => [String(s), `${s}\u00d7`]), "1", (v) => this.setSpeed(Number(v)), {id: "speed", "aria-label": "Speed", title: "Speed (- and +)"});
    c.clear = button("Clear selection", () => this.pick([]), {id: "clear", disabled: true, title: "Esc"});
    put($("transport"), el("label", {}, "Clip ", c.clip), button("|\u2039", () => this.showSample(0), {id: "first", title: "First frame (Home)", "aria-label": "First frame"}),
      button("\u2039 Frame", () => this.step(-1), {id: "back", title: "Previous frame (Left)"}), c.play, button("Frame \u203a", () => this.step(1), {id: "next", title: "Next frame (Right)"}),
      button("\u203a|", () => this.step(this.times.length), {id: "last", title: "Last frame (End)", "aria-label": "Last frame"}), c.speed,
      toggle("Repeat", true, (v) => { this.state.repeat = v; }, {id: "repeat"}));
    const option = (key, label, title) => {
      const node = toggle(label, show[key], (v) => this.setShow(key, v), {id: `show-${key}`});
      node.title = title;
      c[key] = node.firstChild;
      return node;
    };
    if (this.models.baseline && this.models.current) {
      c.versions = choice([["both", "Both, earlier dashed"], ["current", "This version"], ["baseline", "Earlier version"]], "both", (v) => this.setVersions(v), {id: "versions", "aria-label": "Versions"});
    }
    put($("stage-tools"), c.versions, button("Fit", () => this.stage.fit(), {id: "fit", title: "Fit the selected parts, or everything (F)"}), c.clear,
      option("bones", "Bones", "Lines from each node to its parent (B)"), option("axes", "Node axes", "Local axes of the selected nodes, or of all (X)"),
      option("names", "Names", "Names of the selected parts (L)"), option("paths", "Paths", "Path of the farthest moving point of each selected part (T)"),
      option("problems", "Problems", "Colours and marks of parts with problems in this clip (M)"),
      (this.models.current?.data.root ?? null) !== null && option("follow", "Follow root", "Keep the root in place (R)"));
    $("theme").addEventListener("click", () => this.applyTheme({"": "light", light: "dark", dark: ""}[this.theme]));
    $("help-open").addEventListener("click", () => this.help(true));
    this.buildHelp();
    this.listenToGrip();
    document.addEventListener("keydown", (e) => this.key(e));
    matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => this.applyTheme(this.theme));
  }

  buildHelp() {
    put($("help"), el("div", {class: "line"}, el("h2", {id: "help-title"}, "Help"), button("Close", () => this.help(false), {id: "help-close"})),
      el("p", {}, "Click a part in a view or in the list. Click again in the same place to reach the part behind it. Hold Shift to add parts. Drag to move, or to turn the free view (with Shift: move). Scroll to zoom. Click a graph to go to that moment."),
      this.controls.versions ? el("p", {}, "With both versions on, the earlier one is drawn dashed, and only where it moves differently or where it has a part that is gone now.") : null,
      el("h3", {}, "Marks"), el("ul", {class: "marks"}, [["FAIL", "measured outside its limit"], ["UNSUPPORTED", "the file uses something this tool cannot evaluate; not a pass"],
        ["UNKNOWN", "the check could not decide; not a pass"], ["WARN", "worth a look"], ["PASS", "measured and within its limit"], [null, "no check looked at it"]]
        .map(([v, text]) => el("li", {}, verdictLabel(v), ` \u2013 ${text}`))),
      el("h3", {}, "Keys"), el("ul", {class: "keys"}, KEYS.map(([key, text]) => el("li", {}, el("kbd", {}, key), el("span", {}, text)))));
  }

  help(open) { open ? $("help").showModal() : $("help").close(); }

  /** The border between views and graphs can be dragged, or moved with the arrow keys. */
  listenToGrip() {
    const grip = $("grip"), work = $("work"), set = (height) => work.style.setProperty("--dock", `${Math.round(Math.max(120, Math.min(work.clientHeight - 260, height)))}px`);
    grip.addEventListener("pointerdown", (e) => grip.setPointerCapture(e.pointerId));
    grip.addEventListener("pointermove", (e) => grip.hasPointerCapture(e.pointerId) && set(work.getBoundingClientRect().bottom - e.clientY - 34));
    grip.addEventListener("keydown", (e) => {
      const change = {ArrowUp: 30, ArrowDown: -30}[e.key];
      if (change) { set($("dock").clientHeight + change); e.preventDefault(); e.stopPropagation(); }
    });
  }

  key(event) {
    const {target, key} = event;
    if ($("help").open || event.ctrlKey || event.metaKey || event.altKey) return;
    if (key === "Escape") { target.blur(); this.pick([]); return; }
    if (target.matches("input[type=search], select, textarea")) return;
    if (target.matches("button, input, summary") && (key === " " || key === "Enter")) return;          // the control itself reacts
    const shortcut = this.shortcuts()[key.length === 1 ? key.toLowerCase() : key];
    if (!shortcut) return;
    shortcut(event);
    event.preventDefault();
  }

  shortcuts() {
    const {state, stage} = this, flip = (key) => () => this.controls[key] && this.setShow(key, !stage.show[key]);
    const clip = (d) => () => this.selectClip((state.clip + d + this.clipList.length) % this.clipList.length);
    const speed = (d) => () => this.setSpeed(SPEEDS[Math.max(0, Math.min(SPEEDS.length - 1, SPEEDS.indexOf(state.speed) + d))]);
    const view = (i) => () => stage.solo(stage.views[i]);
    return {
      " ": () => this.play(!state.playing), ArrowLeft: (e) => this.step(e.shiftKey ? -10 : -1), ArrowRight: (e) => this.step(e.shiftKey ? 10 : 1),
      ",": () => this.stepSample(-1), ".": () => this.stepSample(1), Home: () => this.showSample(0), End: () => this.step(this.times.length),
      "[": clip(-1), "]": clip(1), "-": speed(-1), "+": speed(1), "=": speed(1), n: () => this.nextFinding(1), p: () => this.nextFinding(-1),
      1: view(0), 2: view(1), 3: view(2), 4: view(3), 0: () => stage.alone && stage.solo(stage.alone), f: () => stage.fit(),
      b: flip("bones"), x: flip("axes"), l: flip("names"), t: flip("paths"), m: flip("problems"), r: flip("follow"),
      o: () => this.controls.versions && this.setVersions({both: "current", current: "baseline", baseline: "both"}[state.versions]),
      g: () => { const tabs = [...$("tabs").children].map((t) => t.dataset.tab); this.openTab(tabs[(tabs.indexOf(state.tab) + 1) % tabs.length]); },
      "/": () => $("part-search").focus(), "?": () => this.help(true),
    };
  }

  /** Opens the page in a given state, for links: #finding=R00012&tab=curves&clip=Walk&frame=12&pick=arm&view=front&theme=dark
      What the check boxes above the views do can be given as &follow or &bones=off, and &help opens the help. */
  follow(hash) {
    const wanted = new URLSearchParams(hash.replace(/^#/, "")), get = (key) => wanted.get(key);
    if (get("theme") !== null) this.applyTheme(get("theme"));
    for (const key of Object.keys(this.stage.show)) if (wanted.has(key) && this.controls[key]) this.setShow(key, get(key) !== "off");
    const clip = this.clipList.findIndex((c) => c.name === get("clip"));
    if (clip >= 0) this.selectClip(clip);
    if (get("frame") !== null) this.seek(Number(get("frame")) / this.data.fps);
    if (wanted.has("pick")) this.pick(wanted.getAll("pick"));
    if (get("finding")) this.openFinding(this.record(get("finding")));
    if (TABS.some(([name]) => name === get("tab"))) this.openTab(get("tab"));
    const view = this.stage.views.find((v) => v.spec.id === get("view"));
    if (view) this.stage.solo(view);
    if (wanted.has("fit")) this.stage.fit();
    if (wanted.has("help")) this.help(true);
    if (wanted.has("selftest")) get("selftest") === "timing" ? measureDrawing(this) : runSelfTest(this);
  }
}

const app = new App(JSON.parse($("data").textContent), (id) => bytesFromBase64($(id).textContent));
app.follow(location.hash);
window.addEventListener("hashchange", () => app.follow(location.hash));
