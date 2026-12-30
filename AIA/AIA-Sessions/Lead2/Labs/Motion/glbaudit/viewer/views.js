/* The schematic views: projection, drawing, picking and pointer control.
   All views are orthographic, so lengths can be compared anywhere in a picture. */

const VIEWS = [
  {id: "front", title: "Front", hint: "it faces you"},
  {id: "side", title: "Side", hint: "from its right, it faces right"},
  {id: "top", title: "Top", hint: "from above, it faces up"},
  {id: "free", title: "Free", hint: "drag to turn"},
];
const CLICK_RADIUS = 9;                                                  // pixels around the pointer that count as a hit

const crossProduct = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const dotProduct = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const combine = (a, s, b, t) => a.map((v, i) => v * s + b[i] * t);

class View {
  constructor(spec, stage) {
    Object.assign(this, {spec, stage, centre: [0, 0, 0], scale: 100, box: null, whole: true, yaw: 35, pitch: 18, projected: new Map()});
    this.canvas = el("canvas", {tabindex: 0, role: "img", "aria-label": `${spec.title} view of the schematic model`});
    this.context = this.canvas.getContext("2d", {willReadFrequently: true, alpha: false});
    this.raster = new Raster(this.context);
    this.enlarge = button("Enlarge", () => stage.solo(this), {class: "plain enlarge"});
    this.node = el("figure", {class: "view", "data-view": spec.id}, this.canvas,
                   el("figcaption", {}, el("strong", {}, spec.title), el("span", {}, ` ${spec.hint}`)), this.enlarge);
    this.listen();
  }

  /** Directions of the picture in world space: right, up, and towards the viewer. */
  axes() {
    const {left, up, forward} = this.stage.directions, minus = (v) => v.map((x) => -x);
    if (this.spec.id === "front") return [left, up, forward];
    if (this.spec.id === "side") return [forward, up, minus(left)];
    if (this.spec.id === "top") return [minus(left), forward, up];
    const yaw = this.yaw * Math.PI / 180, pitch = this.pitch * Math.PI / 180;
    const level = combine(forward, Math.cos(yaw), left, Math.sin(yaw)), toward = combine(level, Math.cos(pitch), up, Math.sin(pitch));
    const right = combine(left, Math.cos(yaw), forward, -Math.sin(yaw));
    return [right, crossProduct(toward, right), toward];
  }

  /** Adapts the canvas to the size of the view. false while the view is hidden. */
  resize() {
    const ratio = Math.min(window.devicePixelRatio || 1, 2), width = this.canvas.clientWidth, height = this.canvas.clientHeight;
    if (!width || !height) return false;
    if (this.width !== width || this.height !== height || this.ratio !== ratio) {
      // The same section stays in sight, measured on the shorter side, so that enlarging a view and returning changes nothing.
      const zoom = this.width ? Math.min(width, height) / Math.min(this.width, this.height) : 1;
      Object.assign(this, {width, height, ratio, scale: this.scale * zoom});
      this.canvas.width = Math.round(width * ratio);
      this.canvas.height = Math.round(height * ratio);
      this.raster.resize(this.canvas.width, this.canvas.height);
    }
    return true;
  }

  /** Centre a box [low, high] and fill the view with it, also after the view got another size, until somebody zooms
      or moves the picture. `whole` says that the box is that of everything: then the view also goes along with the clip. */
  fit(box, whole) {
    Object.assign(this, {box, whole, framedFor: ""});
    if (this.resize()) this.frame();
  }

  frame() {
    const size = `${this.width} ${this.height}`;
    if (!this.box || this.framedFor === size) return;
    this.framedFor = size;
    this.centre = this.box[0].map((v, a) => (v + this.box[1][a]) / 2);
    this.scale = this.scaleFor(this.box, this.width, this.height);
  }

  /** Pixels per unit at which a box fills a view of this size. */
  scaleFor([low, high], width, height) {
    // Something flat is only a line or a point from one side. That is no reason to zoom in without end.
    const [right, up] = this.axes(), least = 0.02 * (Math.max(...low.map((v, a) => high[a] - v)) || 1);
    const reach = (axis) => Math.max(least, axis.reduce((sum, v, a) => sum + Math.abs(v * (high[a] - low[a])), 0));
    return Math.max(1e-3, 0.88 * Math.min(width / reach(right), (height - 30) / reach(up)));
  }

  /** Function that maps a world position to [x, y] in CSS pixels. */
  mapper() {
    const [right, up] = this.axes(), c = combine(this.centre, 1, this.stage.follow, 1), {scale, width, height} = this;
    return ([x, y, z]) => {
      const d = [x - c[0], y - c[1], z - c[2]];
      return [width / 2 + dotProduct(d, right) * scale, height / 2 + 6 - dotProduct(d, up) * scale];
    };
  }

  /** Screen positions of all points of a layer in device pixels; z is 0 far away and 1 near the viewer. */
  project(layer) {
    const count = layer.model.pointCount;
    let out = this.projected.get(layer);
    if (!out) this.projected.set(layer, out = {x: new Float32Array(count), y: new Float32Array(count), z: new Float32Array(count)});
    const [r, u, t] = this.axes(), c = combine(this.centre, 1, this.stage.follow, 1), p = layer.positions;
    const s = this.scale * this.ratio, ox = this.width / 2 * this.ratio, oy = (this.height / 2 + 6) * this.ratio, depth = 1 / this.stage.size;
    for (let i = 0, j = 0; i < count; i++, j += 3) {
      const x = p[j] - c[0], y = p[j + 1] - c[1], z = p[j + 2] - c[2];
      out.x[i] = ox + (x * r[0] + y * r[1] + z * r[2]) * s;
      out.y[i] = oy - (x * u[0] + y * u[1] + z * u[2]) * s;
      out.z[i] = Math.min(1, Math.max(0, 0.5 + (x * t[0] + y * t[1] + z * t[2]) * depth));
    }
    return out;
  }

  // ---------------------------------------------------------------- drawing
  draw() {
    if (!this.resize()) return;
    this.frame();
    const {stage, raster} = this, map = this.mapper();
    raster.clear(stage.theme.rgb.surface);
    this.drawGround(map);
    for (const layer of stage.layers) {
      const at = this.project(layer);
      for (const pass of [0, 1, 2]) for (const {instance, mask, style} of layer.strokes) {
        if (style.pass === pass && !layer.unchanged.has(instance.node)) this.drawMesh(instance, layer, at, style, mask);
      }
      if (stage.show.bones) this.drawBones(layer, map);
      if (stage.show.axes) this.drawNodeAxes(layer, map);
    }
    raster.show();
    this.context.setTransform(this.ratio, 0, 0, this.ratio, 0, 0);
    this.annotate(map);
    this.context.setTransform(1, 0, 0, 1, 0, 0);
  }

  drawMesh({mesh, start, index}, layer, {x, y, z}, style, mask) {
    if (Number.isNaN(x[start])) return;                                  // not evaluated; the stage lists these parts
    const {edges, outlines, dots} = mesh, [r, g, b] = style.color, {raster} = this, dashed = layer.earlier, size = style.wide ? 2 : 1;
    const lines = (from, to, alpha) => {
      for (let e = 2 * from; e < 2 * to; e += 2) {
        const i = edges[e], j = edges[e + 1];
        if (mask && !(mask[i] && mask[j])) continue;
        const p = start + i, q = start + j, depth = alpha * (0.45 + 0.55 * (z[p] + z[q]) / 2);
        raster.line(x[p], y[p], x[q], y[q], r, g, b, depth, dashed);
        if (style.wide) raster.line(x[p] + 0.7, y[p] + 0.7, x[q] + 0.7, y[q] + 0.7, r, g, b, depth, dashed);
      }
    };
    // Zoomed out, a dense mesh has more line than picture. Then its vertices are drawn as fine dots, and everything
    // so pale that the mesh keeps its shape instead of becoming a blot. Zooming in brings the lines back.
    const pixels = layer.scales[index] * this.scale * this.ratio, area = (style.wide ? 0.4 : 0.2) * (mesh.size * pixels) ** 2 + 8;
    const pale = (most, ink) => style.alpha * Math.min(most, 0.4 * area / (ink || 1));
    lines(0, outlines, pale(1, mesh.outlineLength * pixels));
    if (mesh.innerLength * pixels < area) lines(outlines, edges.length / 2, style.alpha * (outlines ? 0.45 : 0.6));
    else for (let i = 0; i < mesh.count; i++) if (!mask || mask[i]) raster.dot(x[start + i], y[start + i], size, r, g, b, pale(0.6, mesh.count));
    for (const i of dots) raster.dot(x[start + i], y[start + i], size + 1, r, g, b, style.alpha);
  }

  /** Lines between the origins of parent and child nodes, fainter where many of them start at one node. */
  drawBones({model, origins, earlier, pickedNodes, unchanged}, map) {
    const {theme} = this.stage, k = this.ratio, [r, g, b] = earlier ? theme.rgb.earlier : theme.rgb.soft;
    for (let n = 0; n < model.nodes.length; n++) {
      const p = model.parents[n];
      if (p < 0 || unchanged.has(n)) continue;
      const a = map(origins.subarray(3 * p, 3 * p + 3)), c = map(origins.subarray(3 * n, 3 * n + 3));
      const strength = pickedNodes.has(n) ? 0.9 : 0.5 * Math.min(1, Math.sqrt(5 / model.childCount[p]));
      this.raster.line(a[0] * k, a[1] * k, c[0] * k, c[1] * k, r, g, b, strength, earlier);
      this.raster.dot(c[0] * k, c[1] * k, 3, r, g, b, pickedNodes.has(n) ? 1 : 0.55);
    }
  }

  /** The local x, y and z directions of nodes: those of the selected parts, or of all nodes. */
  drawNodeAxes({model, clip, sample, earlier, pickedNodes}, map) {
    const {theme, size} = this.stage, k = this.ratio, length = 0.035 * size;
    if (earlier) return;
    for (let n = 0; n < model.nodes.length; n++) {
      if (pickedNodes.size && !pickedNodes.has(n)) continue;
      const m = clip.matrix(sample, n), o = [m[3], m[7], m[11]], from = map(o);
      ["x", "y", "z"].forEach((name, c) => {
        const d = [m[c], m[c + 4], m[c + 8]], l = Math.hypot(...d), to = map(o.map((v, a) => v + d[a] / l * length));
        this.raster.line(from[0] * k, from[1] * k, to[0] * k, to[1] * k, ...theme.rgb[name], 1, false);
      });
    }
  }

  /** The ground plane of the configuration: a line from the side, a grid in the free view. */
  drawGround(map) {
    const {stage, raster, ratio: k} = this, {up, left, forward} = stage.directions, {ground, size, theme, focus} = stage;
    const base = combine(focus, 1, up, ground - dotProduct(focus, up)), [r, g, b] = theme.rgb.axis;
    if (this.spec.id === "front" || this.spec.id === "side") {
      const y = map(base)[1] * k;
      raster.line(0, y, this.width * k, y, r, g, b, 1, false);
    } else if (this.spec.id === "free") {
      const step = roundBelow(size / 4), reach = 5 * step;
      for (let i = -5; i <= 5; i++) for (const [a, c] of [[left, forward], [forward, left]]) {
        const from = map(combine(combine(base, 1, a, i * step), 1, c, -reach)), to = map(combine(combine(base, 1, a, i * step), 1, c, reach));
        raster.line(from[0] * k, from[1] * k, to[0] * k, to[1] * k, r, g, b, 0.55, false);
      }
    }
  }

  // ------------------------------------------------------------- annotations
  annotate(map) {
    const {context: c, stage} = this, {theme} = stage;
    c.font = "11px system-ui, sans-serif";
    c.lineJoin = "round";
    this.taken = [];                                                     // boxes that labels must not cover
    if (stage.show.paths) for (const path of stage.paths) this.drawPath(path, map);
    const named = new Map(stage.show.names ? stage.named.slice(0, 14).map((n) => [n.part, n]) : []);
    for (const mark of stage.show.problems ? stage.marks : []) {
      const at = this.centreOf(mark.part), size = mark.active ? 14 : 10;
      if (!at || named.has(mark.part)) continue;                         // a named part has its mark in its label, so that it stays visible itself
      this.taken.push({x: at[0] - size / 2, y: at[1] - size / 2, width: size, height: size});
      c.globalAlpha = mark.faint ? 0.4 : 1;
      drawVerdictMark(c, mark.verdict, at[0], at[1], size, theme);
      c.globalAlpha = 1;
    }
    for (const gauge of stage.gauges) this.drawGauge(gauge, map);
    for (const {part, color} of named.values()) {
      const at = this.centreOf(part), mark = stage.show.problems && stage.marks.find((m) => m.part === part);
      if (at) this.label(part.name, at, {color, mark});
    }
    this.drawRuler();
    c.fillStyle = theme.css.soft;
    c.textAlign = "right";
    c.fillText("schematic", this.width - 8, this.height - 8);
    c.textAlign = "left";
  }

  /** Text that stays readable on top of lines. */
  write(text, x, y, color) {
    const {context: c, stage: {theme}} = this;
    c.lineWidth = 3;
    c.strokeStyle = theme.css.surface;
    c.strokeText(text, x, y);
    c.fillStyle = color ?? theme.css.ink;
    c.fillText(text, x, y);
  }

  /** Text beside a point, where it covers no mark and no other label. If it has to stand apart, a line leads back.
      `color` puts the swatch of a selected part in front, `mark` its verdict. */
  label(text, [px, py], {color = null, mark = null} = {}) {
    const {context: c, stage: {theme}} = this, lead = (color ? 12 : 0) + (mark ? 15 : 0), width = c.measureText(text).width + lead, height = 13;
    const free = ([x, y]) => x > 2 && x + width < this.width - 2 && y > 20 && y + height < this.height - 18
      && !this.taken.some((t) => x < t.x + t.width && t.x < x + width && y < t.y + t.height && t.y < y + height);
    const spots = [0, 1, -1, 2, -2, 3, -3, 4, -4, 5, -5].flatMap((row) => [[px + 9, py - 7 + 14 * row], [px - 9 - width, py - 7 + 14 * row]]);
    const [x, y] = spots.find(free) ?? spots[0], apart = Math.abs(y + 7 - py) > 10;
    this.taken.push({x, y, width, height});
    if (apart) {
      c.strokeStyle = theme.css.soft;
      c.lineWidth = 1;
      c.beginPath(); c.moveTo(px, py); c.lineTo(x > px ? x - 2 : x + width + 2, y + 7); c.stroke();
    }
    if (color) { c.fillStyle = color; c.fillRect(x, y + 3, 8, 8); }
    if (mark) drawVerdictMark(c, mark.verdict, x + lead - 9, y + 7, mark.active ? 13 : 10, theme);
    this.write(text, x + lead, y + 10);
  }

  drawPath({points, color, earlier, current}, map) {
    const c = this.context;
    c.strokeStyle = color;
    c.lineWidth = 1.5;
    c.setLineDash(earlier ? [4, 3] : []);
    c.beginPath();
    let open = false;
    for (let i = 0; i < points.length; i += 3) {
      if (Number.isNaN(points[i])) { open = false; continue; }
      const [x, y] = map(points.subarray(i, i + 3));
      open ? c.lineTo(x, y) : c.moveTo(x, y);
      open = true;
    }
    c.stroke();
    c.setLineDash([]);
    const now = points.subarray(3 * current, 3 * current + 3);
    if (now.length < 3 || Number.isNaN(now[0])) return;
    const [x, y] = map(now);
    c.beginPath();
    c.arc(x, y, 4, 0, 7);
    c.fillStyle = color;
    c.fill();
    c.strokeStyle = this.stage.theme.css.surface;
    c.stroke();
  }

  /** The points and lines between which a contact or foot check measured. */
  drawGauge({gauge, points, named}, map) {
    const {context: c, stage: {theme}} = this, at = points.map(map), bad = (i) => Number.isNaN(points[i][0]);
    const stroke = (from, to, dash) => {
      c.strokeStyle = theme.css.ink;
      c.lineWidth = 1.5;
      c.setLineDash(dash);
      c.beginPath(); c.moveTo(...from); c.lineTo(...to); c.stroke();
      c.setLineDash([]);
    };
    for (const [i, j] of gauge.lines) if (!bad(i) && !bad(j)) stroke(at[i], at[j], []);
    if (gauge.drop) {
      const [p, a, b] = gauge.drop;
      if (!bad(p) && !bad(a) && !bad(b)) stroke(at[p], map(nearestOnSegment(points[p], points[a], points[b])), [3, 2]);
    }
    at.forEach(([x, y], i) => {
      if (bad(i)) return;
      stroke([x - 4, y - 4], [x + 4, y + 4], []);
      stroke([x - 4, y + 4], [x + 4, y - 4], []);
      if (named) this.label(gauge.points[i].label, [x, y]);
    });
  }

  /** Directions of the world axes and a scale bar. */
  drawRuler() {
    const {context: c, stage} = this, {theme} = stage, [right, up] = this.axes();
    const ox = 14 + 24 * Math.max(0, ...right.map((v) => -v)), oy = this.height - 34;                  // room for an axis that points left
    ["X", "Y", "Z"].forEach((name, a) => {
      const dx = right[a] * 16, dy = -up[a] * 16;
      if (Math.hypot(dx, dy) < 3) return;                                // points at the viewer
      c.strokeStyle = theme.css[name.toLowerCase()];
      c.lineWidth = 1.5;
      c.beginPath(); c.moveTo(ox, oy); c.lineTo(ox + dx, oy + dy); c.stroke();
      this.write(name, ox + dx * 1.45 - 3, oy + dy * 1.45 + 4, theme.css.soft);
    });
    const length = roundBelow(Math.min(120, this.width * 0.4) / this.scale), width = length * this.scale;
    c.strokeStyle = theme.css.soft;
    c.lineWidth = 1;
    c.beginPath();
    c.moveTo(8.5, this.height - 11); c.lineTo(8.5, this.height - 7.5); c.lineTo(8.5 + width, this.height - 7.5); c.lineTo(8.5 + width, this.height - 11);
    c.stroke();
    this.write(`${formatNumber(length)} ${stage.unit}`, 14 + width, this.height - 6, theme.css.soft);
  }

  /** Middle of a part in CSS pixels, or null when it is not evaluated or has nothing to show. */
  centreOf(part) {
    const layer = this.stage.layerOf(part), at = layer && this.projected.get(layer);
    let x = 0, y = 0, n = 0;
    if (at) for (const {mesh, start} of part.instances) {
      const step = Math.max(1, Math.floor(mesh.count / 24));
      for (let i = 0; i < mesh.count; i += step) {
        if ((part.mask && !part.mask[i]) || Number.isNaN(at.x[start + i])) continue;
        x += at.x[start + i]; y += at.y[start + i]; n++;
      }
    }
    if (n) return [x / n / this.ratio, y / n / this.ratio];
    if (!layer || !part.own.length) return null;
    const o = layer.origins.subarray(3 * part.own[0], 3 * part.own[0] + 3);
    return Number.isNaN(o[0]) ? null : this.mapper()(o);
  }

  // ----------------------------------------------------------------- pointer
  /** Parts under the pointer: nearest first, and in front before behind when they are equally near. */
  pick(px, py) {
    const hits = [], limit = CLICK_RADIUS * this.ratio, qx = px * this.ratio, qy = py * this.ratio;
    for (const layer of this.stage.layers) {
      const at = this.projected.get(layer);
      if (!at) continue;
      for (const it of layer.model.instances) {
        const {edges, dots} = it.mesh, s = it.start;
        let best = limit, depth = 0, point = -1;
        const consider = (d, p) => { if (d < best) { best = d; depth = at.z[s + p]; point = p; } };
        for (let e = 0; e < edges.length; e += 2) {
          const i = edges[e], j = edges[e + 1];
          consider(distanceToSegment(qx, qy, at.x[s + i], at.y[s + i], at.x[s + j], at.y[s + j]), i);
        }
        for (const i of dots) consider(Math.hypot(at.x[s + i] - qx, at.y[s + i] - qy), i);
        if (point < 0) continue;
        for (const part of layer.model.partsOfNode[it.node]) {
          if (!part.mask || part.mask[point]) hits.push({part, distance: best, depth});
        }
      }
    }
    hits.sort((a, b) => Math.round((a.distance - b.distance) / (3 * this.ratio)) || b.depth - a.depth);
    return [...new Set(hits.map((h) => h.part.name))];
  }

  listen() {
    const {canvas, stage} = this, pointers = new Map(), place = (e) => {
      const box = canvas.getBoundingClientRect();
      return [e.clientX - box.left, e.clientY - box.top];
    };
    let moved = false;
    canvas.addEventListener("pointerdown", (e) => {
      canvas.setPointerCapture(e.pointerId);
      pointers.set(e.pointerId, place(e));
      moved = false;
      tip.hide();
    });
    canvas.addEventListener("pointermove", (e) => {
      const before = pointers.get(e.pointerId), now = place(e);
      if (!before) return stage.hover(this, now, e);
      const dx = now[0] - before[0], dy = now[1] - before[1];
      if (!moved && Math.hypot(dx, dy) < 4) return;
      moved = true;
      const other = [...pointers].find(([id]) => id !== e.pointerId)?.[1];
      pointers.set(e.pointerId, now);
      if (other) {                                                       // two fingers: zoom around the resting one
        this.zoom(Math.hypot(now[0] - other[0], now[1] - other[1]) / Math.hypot(before[0] - other[0], before[1] - other[1]), other);
      } else if (this.spec.id === "free" && !e.shiftKey && e.buttons !== 2) this.turn(dx * 0.5, dy * 0.5);
      else this.pan(dx, dy);
    });
    const release = (e) => {
      if (pointers.delete(e.pointerId) && !moved && e.type === "pointerup" && e.button === 0) stage.click(this, place(e), e);
    };
    canvas.addEventListener("pointerup", release);
    canvas.addEventListener("pointercancel", release);
    canvas.addEventListener("pointerleave", () => tip.hide());
    canvas.addEventListener("contextmenu", (e) => e.preventDefault());
    canvas.addEventListener("wheel", (e) => { e.preventDefault(); this.zoom(Math.exp(-e.deltaY * 0.0015), place(e)); }, {passive: false});
    canvas.addEventListener("keydown", (e) => {
      const act = {"+": () => this.zoom(1.25), "-": () => this.zoom(0.8), w: () => this.nudge(0, 1), s: () => this.nudge(0, -1),
                   a: () => this.nudge(1, 0), d: () => this.nudge(-1, 0)}[e.key];
      if (act && !e.ctrlKey && !e.metaKey && !e.altKey) { act(); e.preventDefault(); e.stopPropagation(); }
    });
  }

  turn(degreesX, degreesY) {
    this.yaw = (this.yaw - degreesX) % 360;
    this.pitch = Math.max(-89, Math.min(89, this.pitch + degreesY));
    this.stage.touched();
  }

  pan(dx, dy) {
    const [right, up] = this.axes();
    this.leaveFrame();
    this.centre = combine(combine(this.centre, 1, right, -dx / this.scale), 1, up, dy / this.scale);
    this.stage.touched();
  }

  leaveFrame() { Object.assign(this, {box: null, whole: false}); }

  nudge(x, y) { this.spec.id === "free" ? this.turn(-12 * x, -8 * y) : this.pan(40 * x, 40 * y); }

  /** Zoom around a point of the picture, by default its middle. */
  zoom(factor, [x, y] = [this.width / 2, this.height / 2]) {
    if (!(factor > 0)) return;
    const next = Math.max(1e-3, Math.min(1e6, this.scale * factor)), k = 1 / next - 1 / this.scale, [right, up] = this.axes();
    this.centre = combine(combine(this.centre, 1, right, -(x - this.width / 2) * k), 1, up, (y - this.height / 2 - 6) * k);
    this.scale = next;
    this.leaveFrame();
    this.stage.touched();
  }
}
