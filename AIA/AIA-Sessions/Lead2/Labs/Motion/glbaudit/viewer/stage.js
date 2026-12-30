/* The stage: the four views and everything they show at the current moment. */

class Stage {
  constructor(app) {
    const {up, forward, ground, unit} = app.data;
    Object.assign(this, {app, ground, unit, layers: [], strokes: [], marks: [], paths: [], gauges: [], named: [], size: 1,
                         focus: [0, 0, 0], follow: [0, 0, 0], alone: null, lastClick: null, milliseconds: 0,
                         show: {bones: true, axes: false, names: true, paths: true, problems: true, follow: false}});
    this.directions = {up, forward, left: crossProduct(up, forward)};
    this.views = VIEWS.map((spec) => new View(spec, this));
    put($("views"), ...this.views.map((v) => v.node));
    this.theme = readTheme();
    this.arrange();
  }

  /** Views side by side or two by two, whichever shows the model larger. */
  arrange() {
    const host = $("views"), views = this.alone ? [this.alone] : this.views, box = this.bounds ?? [[0, 0, 0], [1, 1, 1]];
    const size = (columns) => views.reduce((product, v) => product * v.scaleFor(box, host.clientWidth / columns, host.clientHeight / Math.ceil(views.length / columns)), 1);
    const best = [1, 2, 4].filter((n) => n <= views.length).reduce((a, b) => (size(b) > size(a) ? b : a));
    host.style.gridTemplateColumns = `repeat(${best}, minmax(0, 1fr))`;
  }

  layerOf(part) { return this.layers.find((l) => l.model.parts[part.index] === part); }

  /** Take over the clip of the application: one layer per model that is shown. */
  load() {
    const {app} = this;
    this.layers = [];
    for (const [key, earlier] of [["baseline", true], ["current", false]]) {
      const clip = app.clips[key];
      if (!clip?.count || !app.isShown(key)) continue;
      const {model} = clip, matrix = new Float64Array(12);
      const scales = model.instances.map(({node}) => {                   // world size of one mesh unit, for the line density
        clip.matrix(0, node, matrix);
        return clip.skins.has(node) ? 1 : Math.hypot(matrix[0], matrix[4], matrix[8]) || 1;
      });
      this.layers.push({model, clip, earlier, scales, sample: 0, positions: new Float32Array(3 * model.pointCount),
                        origins: new Float32Array(3 * model.nodes.length), strokes: [], pickedNodes: new Set(),
                        unchanged: earlier ? this.unchangedNodes(clip) : new Set()});
    }
    this.views.forEach((v) => v.projected.clear());
    const boxes = this.layers.map((l) => l.clip.info.bounds).filter(Boolean);
    this.bounds = boxes.length ? [boxes.map((b) => b[0]).reduce((a, b) => a.map((v, i) => Math.min(v, b[i]))),
                                  boxes.map((b) => b[1]).reduce((a, b) => a.map((v, i) => Math.max(v, b[i])))] : null;
    if (this.show.follow) this.bounds = this.followedBox() ?? this.bounds;
    if (this.bounds) {
      this.size = Math.hypot(...this.bounds[1].map((v, i) => v - this.bounds[0][i])) || 1;
      this.focus = this.bounds[0].map((v, i) => (v + this.bounds[1][i]) / 2);
    }
    this.arrange();
    this.restyle();
    if (this.bounds) for (const view of this.views) if (view.whole) view.fit(this.bounds, true);
  }

  /** Nodes of the earlier version that move as they do now. Side by side they are drawn once, so the differences stand out. */
  unchangedNodes({model, info}) {
    const {motion} = this.app.data.comparison, {versions} = this.app.state;
    if (versions !== "both" || !motion?.clips.some((c) => c.name === info.name && c.frames)) return new Set();
    const changed = new Set([...motion.rows.filter((r) => r.clip === info.name).map((r) => r.part), ...motion.removed]);
    return new Set([...model.nodes.keys()].filter((n) => !model.partsOfNode[n].some((p) => changed.has(p.name))));
  }

  /** Box around everything in the clip as it looks while the views follow the root. */
  followedBox() {
    const low = [Infinity, Infinity, Infinity], high = [-Infinity, -Infinity, -Infinity];
    for (let i = 0; i <= 24; i++) {
      this.place(this.app.duration * i / 24);
      const shift = this.rootShift();
      for (const {positions} of this.layers) for (let p = 0; p < positions.length; p++) {
        const v = positions[p] - shift[p % 3];
        if (v < low[p % 3]) low[p % 3] = v;
        if (v > high[p % 3]) high[p % 3] = v;
      }
    }
    return low[0] <= high[0] ? [low, high] : null;
  }

  /** Colours and line weights after a change of selection, clip or theme. */
  restyle() {
    const {app, theme} = this, {picked} = app.state, slot = (part) => theme.rgb[slotKey(picked.get(part.name))];
    for (const layer of this.layers) {
      layer.pickedNodes = new Set(layer.model.parts.filter((p) => picked.has(p.name)).flatMap((p) => p.nodes));
      layer.strokes = [];
      for (const instance of layer.model.instances) {
        const parts = layer.model.partsOfNode[instance.node], whole = parts.filter((p) => !p.mask);
        const chosen = whole.find((p) => picked.has(p.name));
        layer.strokes.push({instance, mask: null, style: chosen ? {color: slot(chosen), alpha: 1, wide: true, pass: 2}
                                                                : this.plainStyle(layer, whole[0], picked.size > 0)});
        for (const region of parts.filter((p) => p.mask)) {              // part of a mesh, moved by its own morph target
          const verdict = this.problemOf(region.name);
          if (picked.has(region.name)) layer.strokes.push({instance, mask: region.mask, style: {color: slot(region), alpha: 1, wide: true, pass: 2}});
          else if (verdict && !layer.earlier) layer.strokes.push({instance, mask: region.mask, style: {color: theme.rgb[verdict], alpha: 0.9, pass: 1}});
        }
      }
    }
    const shown = this.layers.find((l) => !l.earlier) ?? this.layers[0];
    this.named = shown ? [...picked.keys()].map((n) => shown.model.byName.get(n)).filter(Boolean)
      .map((part) => ({part, color: theme.css[slotKey(picked.get(part.name))]})) : [];
    this.marks = !shown || shown.earlier ? [] : shown.model.parts.filter((p) => p.nodes.length && this.problemOf(p.name))
      .map((part) => ({part, verdict: this.problemOf(part.name), spans: app.moments(part.name), active: false,
                       faint: picked.size > 0 && !picked.has(part.name)}));
    this.paths = this.layers.flatMap((layer) => [...picked.keys()].slice(0, SLOTS).map((name) => layer.model.byName.get(name)).filter(Boolean)
      .map((part) => ({layer, points: app.pathOf(layer.clip, part), color: theme.css[slotKey(picked.get(part.name))], earlier: layer.earlier, current: 0})));
    this.gauges = this.chooseGauges(shown);
  }

  problemOf(name) {
    const {verdict} = this.app.blame.of(name, this.app.clipName);
    return this.show.problems && verdict && verdict !== "PASS" ? verdict : null;
  }

  plainStyle(layer, part, dimmed) {
    const {rgb} = this.theme;
    if (layer.earlier) return {color: rgb.earlier, alpha: dimmed ? 0.4 : 0.85, pass: 0};
    const verdict = part && this.problemOf(part.name);
    if (verdict) return {color: rgb[verdict], alpha: dimmed ? 0.45 : 0.95, pass: 1};
    // Pale means that nobody looked. It must not be taken for a part that passed.
    const pale = this.show.problems && (!part || this.app.unexamined(part.name));
    return {color: rgb.ink, alpha: (dimmed ? 0.28 : 0.75) * (pale ? 0.4 : 1), pass: 0};
  }

  /** Measuring points: those of the open finding, else those of the selected parts. */
  chooseGauges(layer) {
    if (!layer || layer.earlier) return [];
    const {finding, picked} = this.app.state, all = layer.model.data.gauges;
    const exact = finding ? all.filter((g) => g.check === finding.check && g.item === finding.item && g.component === finding.component) : [];
    return (exact.length ? exact : all.filter((g) => picked.has(g.component))).slice(0, 12)
      .map((gauge) => ({gauge, layer, named: exact.length > 0, points: gauge.points.map(() => [NaN, NaN, NaN])}));
  }

  /** Pose all layers at a time. */
  place(time) {
    for (const layer of this.layers) {
      layer.sample = sampleAt(layer.clip.times, time);
      layer.clip.pose(layer.sample, layer.positions);
      layer.clip.origins(layer.sample, layer.origins);
    }
  }

  /** Take over the time of the application. */
  pose() {
    const {time} = this.app.state;
    this.place(time);
    for (const path of this.paths) path.current = path.layer.sample;
    for (const g of this.gauges) g.points = g.layer.clip.gaugePoints(g.layer.sample, g.gauge);
    const half = 0.5 / this.app.data.fps + 1e-6;
    for (const mark of this.marks) mark.active = mark.spans.some(([a, b]) => time >= a - half && time <= b + half);
    this.follow = this.rootShift();
  }

  rootShift() {
    const layer = this.layers.at(-1), root = layer?.model.data.root;
    if (!this.show.follow || root === null || root === undefined) return [0, 0, 0];
    const now = layer.clip.matrix(layer.sample, root), first = layer.clip.matrix(0, root);
    const shift = [3, 7, 11].map((i) => now[i] - first[i]);
    return shift.some(Number.isNaN) ? [0, 0, 0] : shift;
  }

  draw() {
    const start = performance.now();
    for (const view of this.views) view.draw();
    this.milliseconds = performance.now() - start;
  }

  touched() { this.app.invalidate(); }

  // ----------------------------------------------------------------- framing
  fit() {
    const parts = this.boxOf(this.named.map((n) => n.part)), box = parts ?? this.bounds;
    if (box) this.views.forEach((v) => v.fit(box, !parts));
    this.touched();
  }

  /** Box around parts at the current moment, with some of their surroundings. */
  boxOf(parts) {
    const low = [Infinity, Infinity, Infinity], high = [-Infinity, -Infinity, -Infinity];
    const add = (p, at) => { for (let a = 0; a < 3; a++) { low[a] = Math.min(low[a], p[at + a]); high[a] = Math.max(high[a], p[at + a]); } };
    for (const part of parts) {
      const layer = this.layerOf(part);
      if (!layer) continue;
      for (const {start, mesh} of part.instances) {
        for (let i = 0; i < mesh.count; i++) if (!part.mask || part.mask[i]) add(layer.positions, 3 * (start + i));
      }
      for (const n of part.own) add(layer.origins, 3 * n);
    }
    if (!(low[0] <= high[0])) return null;
    const margin = 0.35 * Math.hypot(...high.map((v, a) => v - low[a])) + 0.01 * this.size;
    return [low.map((v, a) => v - margin - this.follow[a]), high.map((v, a) => v + margin - this.follow[a])];
  }

  /** Show one view alone, or all four again. */
  solo(view) {
    this.alone = this.alone === view ? null : view;
    for (const v of this.views) {
      v.node.hidden = this.alone !== null && v !== this.alone;
      v.enlarge.textContent = v === this.alone ? "Show all views" : "Enlarge";
    }
    this.arrange();
    this.app.draw();
  }

  // ----------------------------------------------------------------- pointer
  /** A click selects the part under it. Clicking again in the same place goes through the parts behind it. */
  click(view, [x, y], event) {
    const names = view.pick(x, y), last = this.lastClick;
    const again = last && last.view === view && Math.hypot(last.x - x, last.y - y) < 4 && last.names.join("\n") === names.join("\n");
    const turn = again ? (last.turn + 1) % Math.max(1, names.length) : 0;
    this.lastClick = {view, x, y, names, turn};
    if (names.length) this.app.pick([names[turn]], event.shiftKey || event.ctrlKey || event.metaKey);
    else if (!event.shiftKey && !event.ctrlKey && !event.metaKey) this.app.pick([]);
  }

  hover(view, [x, y], event) {
    const {app} = this;
    if (app.state.playing) return;
    const names = view.pick(x, y);
    view.canvas.classList.toggle("over", names.length > 0);
    if (!names.length) return tip.hide();
    tip.show(event.clientX, event.clientY, ...names.slice(0, 4).map((name, i) => {
      const part = app.partNamed(name), {verdict, problems} = app.status.of(name, app.clipName);
      return [name, [part?.role, verdict ? `${verdict}${problems ? `, ${problems} problems` : ""}` : NOT_EXAMINED,
                     i === 0 && names.length > 1 ? "click again for the next" : ""].filter(Boolean).join(" \u00b7 ")];
    }));
  }
}
