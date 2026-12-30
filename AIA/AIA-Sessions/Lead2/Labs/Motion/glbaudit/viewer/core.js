/* Reading the embedded data, and every calculation on it.
   Nothing in this file touches the document, so the tests can run it in Node. */

const VERDICTS = ["FAIL", "UNSUPPORTED", "UNKNOWN", "WARN", "PASS"];     // most important first, as in records.py
const SEVERITIES = ["critical", "major", "minor", "info"];
const WHOLE_MODEL = "(model)";                                           // scope of records about the file as a whole

// ------------------------------------------------------------------ embedded arrays (see pack.py)
const ARRAY_TYPES = {f8: Float64Array, f4: Float32Array, i4: Int32Array, i2: Int16Array, u4: Uint32Array,
                     u2: Uint16Array, u1: Uint8Array};

function bytesFromBase64(text) {
  const raw = atob(text), bytes = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
  return bytes;
}

/** The array behind a reference. 16 bit steps ("q2") are turned back into numbers, their marker into NaN. */
function unpack(bytes, ref) {
  if (ref.t !== "q2") return new ARRAY_TYPES[ref.t](bytes.buffer, ref.at, ref.n);
  const steps = new Int16Array(bytes.buffer, ref.at, ref.n), low = unpack(bytes, ref.low), size = unpack(bytes, ref.step);
  const out = new Float32Array(ref.n), columns = low.length;
  for (let i = 0; i < ref.n; i++) {
    const c = i % columns;
    out[i] = steps[i] === -32768 ? NaN : low[c] + (steps[i] + 32767) * size[c];
  }
  return out;
}

// ------------------------------------------------------------------ 3x4 matrices, stored row by row
/** out = a * b. The implied last row of every matrix is 0 0 0 1. */
function multiply(a, ai, b, bi, out, oi) {
  for (let r = 0; r < 12; r += 4) {
    const x = a[ai + r], y = a[ai + r + 1], z = a[ai + r + 2];
    out[oi + r] = x * b[bi] + y * b[bi + 4] + z * b[bi + 8];
    out[oi + r + 1] = x * b[bi + 1] + y * b[bi + 5] + z * b[bi + 9];
    out[oi + r + 2] = x * b[bi + 2] + y * b[bi + 6] + z * b[bi + 10];
    out[oi + r + 3] = x * b[bi + 3] + y * b[bi + 7] + z * b[bi + 11] + a[ai + r + 3];
  }
}

function inverse(m) {
  const [a, b, c, x, d, e, f, y, g, h, i, z] = m;
  const A = e * i - f * h, B = f * g - d * i, C = d * h - e * g, det = a * A + b * B + c * C;
  const n = [A, c * h - b * i, b * f - c * e, 0, B, a * i - c * g, c * d - a * f, 0, C, b * g - a * h, a * e - b * d, 0]
    .map((v) => v / det);                                                // a flattened parent gives NaN, never a guess
  for (let r = 0; r < 12; r += 4) n[r + 3] = -(n[r] * x + n[r + 1] * y + n[r + 2] * z);
  return n;
}

// ------------------------------------------------------------------ models and clips
/** One model of the page: parts, thinned-out meshes, and its clips on demand. */
class Model {
  /** `readBlock(id)` returns the bytes of an embedded block. */
  constructor(data, readBlock) {
    Object.assign(this, {data, readBlock, parents: data.parents, nodes: data.nodes, loaded: new Map()});
    const bytes = readBlock(data.block);
    this.meshes = data.meshes.map((m) => ({...m, points: unpack(bytes, m.points), edges: unpack(bytes, m.edges),
                                           dots: unpack(bytes, m.dots), deltas: unpack(bytes, m.deltas)}));
    this.meshes.forEach(measureLines);
    let start = 0;
    this.instances = data.instances.map(({node, mesh}, index) => {
      const item = {index, node, mesh: this.meshes[mesh], start};        // start: first point in the arrays of a pose
      start += item.mesh.count;
      return item;
    });
    this.pointCount = start;
    this.childCount = data.parents.map(() => 0);
    for (const p of data.parents) if (p >= 0) this.childCount[p]++;
    const drawn = new Map(this.instances.map((it) => [it.node, it]));
    this.partsOfNode = data.nodes.map(() => []);                         // most specific part first
    this.parts = data.parts.map((p, index) => ({...p, index, instances: p.nodes.filter((n) => drawn.has(n))
                                                                               .map((n) => drawn.get(n))}));
    this.byName = new Map();
    for (const part of this.parts) {
      if (part.targets && part.instances.length) part.mask = touchedPoints(part.instances[0].mesh, part.targets);     // a mesh without a vertex is not drawn
      if (!this.byName.has(part.name)) this.byName.set(part.name, part);
      for (const n of part.nodes) part.kind === "surface" ? this.partsOfNode[n].unshift(part) : this.partsOfNode[n].push(part);
    }
  }

  clipIndex(name) { return this.data.clips.findIndex((c) => c.name === name); }

  /** A clip with its arrays. The three used last stay in memory. */
  clip(index) {
    let clip = this.loaded.get(index);
    if (clip) this.loaded.delete(index);
    else clip = new Clip(this, this.data.clips[index]);
    this.loaded.set(index, clip);
    if (this.loaded.size > 3) this.loaded.delete(this.loaded.keys().next().value);
    return clip;
  }
}

/** 1 for every point of a mesh that one of these morph targets moves: the region of a surface that shares its mesh. */
function touchedPoints(mesh, targets) {
  const mask = new Uint8Array(mesh.count), d = mesh.deltas;
  for (const k of targets) for (let i = 0; i < mesh.count; i++) {
    const at = 3 * (k * mesh.count + i);
    if (d[at] || d[at + 1] || d[at + 2]) mask[i] = 1;
  }
  return mask;
}

/** Size of a mesh and total length of its outlines and other lines. The views use them to decide how many lines
    of a dense mesh can be told apart at the current zoom. */
function measureLines(mesh) {
  const p = mesh.points, low = [Infinity, Infinity, Infinity], high = [-Infinity, -Infinity, -Infinity];
  for (let i = 0; i < p.length; i++) {
    low[i % 3] = Math.min(low[i % 3], p[i]);
    high[i % 3] = Math.max(high[i % 3], p[i]);
  }
  mesh.size = p.length ? Math.hypot(high[0] - low[0], high[1] - low[1], high[2] - low[2]) : 0;
  mesh.outlineLength = mesh.innerLength = 0;
  for (let e = 0; e < mesh.edges.length; e += 2) {
    const i = 3 * mesh.edges[e], j = 3 * mesh.edges[e + 1];
    mesh[e < 2 * mesh.outlines ? "outlineLength" : "innerLength"] += Math.hypot(p[i] - p[j], p[i + 1] - p[j + 1], p[i + 2] - p[j + 2]);
  }
}

/** The audited poses of one clip and the curves its checks recorded. */
class Clip {
  constructor(model, info) {
    const bytes = model.readBlock(info.block), get = (ref) => unpack(bytes, ref);
    Object.assign(this, {model, info, count: info.samples, matrix_: new Float64Array(12)});
    this.series = info.series.map((s) => ({...s, times: get(s.times), values: get(s.values)}));
    if (!info.samples) return;                                           // no poses: info.missing says why
    this.times = get(info.times);
    this.onFrame = get(info.on_frame);
    this.matrices = get(info.matrices);
    this.movers = new Set(info.movers);                                  // nodes that move against what carries them
    this.base = get(info.base);                                          // which mover carries a node, -1 = none
    this.offset = get(info.offset);                                      // pose of a node relative to its mover
    this.weights = new Map(info.weights.map((w) => [w.node, {targets: w.targets, values: get(w.values)}]));
    this.skins = new Map(info.skins.map((s) => [s.node, get(s.points)]));
    this.tracked = info.tracked && get(info.tracked);
    this.trackedCount = info.tracked ? info.tracked.n / 3 / info.samples : 0;
    this.poison = new Map(info.poison.map((p) => [p.node, p.why]));
  }

  /** World matrix of a node. NaN where the audit could not evaluate the pose. */
  matrix(sample, node, out = new Float64Array(12)) {
    const base = this.base[node], at = 12 * node;
    if (base < 0) for (let i = 0; i < 12; i++) out[i] = this.offset[at + i];
    else multiply(this.matrices, 12 * (sample * this.movers.size + base), this.offset, at, out, 0);
    return out;
  }

  /** Number of samples in which a node, its morph weights or its skinned points could not be evaluated. */
  gaps(node) {
    const morph = this.weights.get(node), skin = this.skins.get(node), width = skin && skin.length / this.count;
    let missing = 0;
    for (let s = 0; s < this.count; s++) {
      const unknown = Number.isNaN(this.matrix(s, node, this.matrix_)[3]) || (skin && Number.isNaN(skin[s * width]))
        || (morph && morph.values.subarray(s * morph.targets, (s + 1) * morph.targets).some(Number.isNaN));
      if (unknown) missing++;
    }
    return missing;
  }

  /** Pose of a node relative to its parent. */
  local(sample, node) {
    const parent = this.model.parents[node], world = this.matrix(sample, node), out = new Float64Array(12);
    if (parent < 0) return world;
    multiply(inverse(this.matrix(sample, parent)), 0, world, 0, out, 0);
    return out;
  }

  /** World positions of all points of an instance, written to `out` from point `start` on. */
  place(sample, instance, out, start) {
    const {mesh, node} = instance, n = mesh.count, skin = this.skins.get(node);
    if (skin) return void out.set(skin.subarray(3 * n * sample, 3 * n * (sample + 1)), 3 * start);
    const p = this.shape(sample, instance), m = this.matrix(sample, node, this.matrix_);
    for (let i = 0, j = 3 * start; i < 3 * n; i += 3, j += 3) {
      const x = p[i], y = p[i + 1], z = p[i + 2];
      out[j] = m[0] * x + m[1] * y + m[2] * z + m[3];
      out[j + 1] = m[4] * x + m[5] * y + m[6] * z + m[7];
      out[j + 2] = m[8] * x + m[9] * y + m[10] * z + m[11];
    }
  }

  /** Mesh points after morphing: base + sum of weight * delta. */
  shape(sample, {mesh, node}) {
    const morph = this.weights.get(node);
    if (!morph || !mesh.deltas.length) return mesh.points;
    const out = Float64Array.from(mesh.points), size = out.length;
    for (let k = 0; k < morph.targets; k++) {
      const weight = morph.values[sample * morph.targets + k];
      if (weight === 0) continue;                                        // NaN is not 0: an unknown weight spoils the shape
      for (let i = 0, d = k * size; i < size; i++, d++) out[i] += weight * mesh.deltas[d];
    }
    return out;
  }

  /** World positions of everything that is drawn. */
  pose(sample, out) {
    for (const it of this.model.instances) this.place(sample, it, out, it.start);
    return out;
  }

  /** World positions of all node origins, NaN for nodes outside the scene. */
  origins(sample, out) {
    for (let n = 0; n < this.model.nodes.length; n++) {
      const m = this.matrix(sample, n, this.matrix_);
      out[3 * n] = m[3]; out[3 * n + 1] = m[7]; out[3 * n + 2] = m[11];
    }
    return out;
  }

  /** Path of the point of a part that travels farthest. */
  path(part) {
    const steps = Math.max(1, Math.floor(this.count / 24)), candidates = [];
    const consider = (count, read, mask) => {                            // read(sample) -> count positions
      const low = new Float64Array(3 * count).fill(Infinity), high = new Float64Array(3 * count).fill(-Infinity);
      for (let s = 0; s < this.count; s += steps) {
        const p = read(s);
        for (let i = 0; i < p.length; i++) { low[i] = Math.min(low[i], p[i]); high[i] = Math.max(high[i], p[i]); }
      }
      let best = 0, reach = -1;
      for (let i = 0; i < count; i++) {
        if (mask && !mask[i]) continue;
        const d = Math.hypot(high[3 * i] - low[3 * i], high[3 * i + 1] - low[3 * i + 1], high[3 * i + 2] - low[3 * i + 2]);
        if (d > reach) { reach = d; best = i; }
      }
      candidates.push({reach, read, at: 3 * best});
    };
    for (const it of part.instances) {
      const buffer = new Float64Array(3 * it.mesh.count);
      consider(it.mesh.count, (s) => (this.place(s, it, buffer, 0), buffer), part.mask);
    }
    if (!part.instances.length) {
      for (const n of part.nodes) consider(1, (s) => { const m = this.matrix(s, n); return [m[3], m[7], m[11]]; });
    }
    const winner = candidates.reduce((a, b) => (b.reach > a.reach ? b : a), {reach: -1});
    const path = new Float64Array(3 * this.count).fill(NaN);
    if (winner.read) for (let s = 0; s < this.count; s++) {
      const p = winner.read(s);
      for (let a = 0; a < 3; a++) path[3 * s + a] = p[winner.at + a];
    }
    return path;
  }

  /** Points of a gauge (see model.py): landmarks between which a check measured. */
  gaugePoints(sample, gauge) {
    return gauge.points.map((p) => {
      if (p.tracked !== undefined) {
        const at = 3 * (sample * this.trackedCount + p.tracked);
        return [this.tracked[at], this.tracked[at + 1], this.tracked[at + 2]];
      }
      const m = this.matrix(sample, p.node), [x, y, z] = p.at;
      return [0, 4, 8].map((r) => m[r] * x + m[r + 1] * y + m[r + 2] * z + m[r + 3]);
    });
  }
}

// ------------------------------------------------------------------ time
/** Index of the stored sample nearest to a time. */
function sampleAt(times, time) {
  let low = 0, high = times.length - 1;
  while (high - low > 1) {
    const middle = (low + high) >> 1;
    if (times[middle] <= time) low = middle; else high = middle;
  }
  return time - times[low] <= times[high] - time ? low : high;
}

/** The next stored frame in a direction, skipping samples between frames. Stays put at the ends. */
function stepFrame(onFrame, sample, direction) {
  let i = sample + direction;
  while (i >= 0 && i < onFrame.length && !onFrame[i]) i += direction;
  return i >= 0 && i < onFrame.length ? i : direction < 0 ? 0 : onFrame.length - 1;
}

const frameOf = (time, fps) => Math.floor(time * fps + 0.5);             // as in records.py

// ------------------------------------------------------------------ motion curves
/** Quaternion [x, y, z, w] of a rotation matrix given as three rows. */
function quaternion([[a, b, c], [d, e, f], [g, h, i]]) {
  const trace = a + e + i;
  if (trace > 0) { const s = 2 * Math.sqrt(1 + trace); return [(h - f) / s, (c - g) / s, (d - b) / s, s / 4]; }
  if (a > e && a > i) { const s = 2 * Math.sqrt(1 + a - e - i); return [s / 4, (b + d) / s, (c + g) / s, (h - f) / s]; }
  if (e > i) { const s = 2 * Math.sqrt(1 + e - a - i); return [(b + d) / s, s / 4, (f + h) / s, (c - g) / s]; }
  const s = 2 * Math.sqrt(1 + i - a - e);
  return [(c + g) / s, (f + h) / s, s / 4, (d - b) / s];
}

/** Rotation from matrix a to matrix b. Lengths of the columns, that is the scale, do not matter. */
function turnBetween(a, b) {
  const columns = (m) => [0, 1, 2].map((c) => {
    const length = Math.hypot(m[c], m[c + 4], m[c + 8]);
    return [m[c] / length, m[c + 4] / length, m[c + 8] / length];
  });
  const A = columns(a), B = columns(b);
  return quaternion(A.map((u) => B.map((v) => u[0] * v[0] + u[1] * v[1] + u[2] * v[2])));
}

/** Rotation about the main axis in degrees: signed, without jumps, 0 at the first sample.
    The main axis is the one of the rotation that leads farthest away from the first pose. */
function signedAngles(quaternions) {
  let last = [0, 0, 0, 1], axis = null, farthest = 0;
  const aligned = quaternions.map((q) => {
    if (Number.isNaN(q[0] + q[1] + q[2] + q[3])) return q;
    if (q[0] * last[0] + q[1] * last[1] + q[2] * last[2] + q[3] * last[3] < 0) q = q.map((v) => -v);
    last = q;
    const reach = Math.hypot(q[0], q[1], q[2]);
    if (reach > farthest + 1e-9) { farthest = reach; axis = [q[0] / reach, q[1] / reach, q[2] / reach]; }
    return q;
  });
  let previous = 0;
  return Float64Array.from(aligned, (q) => {
    if (Number.isNaN(q[0] + q[3])) return NaN;
    if (!axis) return 0;
    let angle = 2 * Math.atan2(q[0] * axis[0] + q[1] * axis[1] + q[2] * axis[2], q[3]) * 180 / Math.PI;
    angle -= 360 * Math.round((angle - previous) / 360);
    return previous = angle;
  });
}

/** Displacements from the first sample, signed along the direction of the largest one. */
function signedShift(points) {
  const first = points.find((p) => !Number.isNaN(p[0] + p[1] + p[2]));
  if (!first) return Float64Array.from(points, () => NaN);
  let axis = [0, 0, 0], farthest = 0;
  const moved = points.map((p) => p.map((v, a) => v - first[a]));
  for (const d of moved) {
    const reach = Math.hypot(...d);
    if (reach > farthest + 1e-12) { farthest = reach; axis = d.map((v) => v / reach); }
  }
  return Float64Array.from(moved, (d) => d[0] * axis[0] + d[1] * axis[1] + d[2] * axis[2]);
}

/** How a node moves against its parent: rotation (degrees), translation (world length) and scale (factor). */
function ownMotion(clip, node) {
  const locals = Array.from({length: clip.count}, (_, s) => clip.local(s, node)), first = locals[0];
  const parent = clip.model.parents[node], carrier = parent < 0 ? [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0] : clip.matrix(0, parent);
  const lengths = (m) => [0, 1, 2].map((c) => Math.hypot(m[c], m[c + 4], m[c + 8])), rest = lengths(first);
  let widest = 0, axis = 0;
  for (const m of locals) lengths(m).forEach((v, a) => {
    if (Math.abs(v / rest[a] - 1) > widest) { widest = Math.abs(v / rest[a] - 1); axis = a; }
  });
  return {
    rotation: signedAngles(locals.map((m) => turnBetween(first, m))),
    translation: signedShift(locals.map((m) => [0, 4, 8].map((r) => carrier[r] * m[3] + carrier[r + 1] * m[7]
                                                                   + carrier[r + 2] * m[11]))),
    scale: Float64Array.from(locals, (m) => lengths(m)[axis] / rest[axis]),
  };
}

/** Smallest and largest number, NaN ignored; null when there is none. */
function extent(values) {
  let low = Infinity, high = -Infinity;
  for (const v of values) { if (v < low) low = v; if (v > high) high = v; }
  return low <= high ? [low, high] : null;
}

/** Curve moved to its middle and scaled to -1 .. 1, to compare shapes. A flat curve stays at 0. */
function normalised(values) {
  const range = extent(values);
  if (!range) return values;
  const middle = (range[0] + range[1]) / 2, half = (range[1] - range[0]) / 2;
  return Float64Array.from(values, (v) => (half > 1e-9 ? (v - middle) / half : v - middle));
}

/** One quantity of one part over the clip. The node or morph target that moves most speaks for the part, or the one called `like` if the
    part has it, even if it stands still here: the hand of one version must not be compared with the shoulder of the other. */
function motionCurve(app, clip, part, quantity, like = "") {
  return app.remember(clip, `${quantity}\n${part.name}\n${like}`, () => {
    if (["x", "y", "z", "distance"].includes(quantity)) {
      const p = app.pathOf(clip, part), axis = "xyz".indexOf(quantity);
      return {values: Float64Array.from({length: clip.count}, (_, s) => (axis >= 0 ? p[3 * s + axis] : Math.hypot(p[3 * s] - p[0], p[3 * s + 1] - p[1], p[3 * s + 2] - p[2]))), of: ""};
    }
    const candidates = [], flat = (of) => ({of, values: new Float64Array(clip.count).fill(quantity === "scale" ? 1 : 0), still: true});
    if (quantity === "weight") {
      for (const n of part.nodes) {
        const w = clip.weights.get(n);
        for (let k = 0; k < (w?.targets ?? 0); k++) {
          if (!part.targets || part.targets.includes(k)) candidates.push({of: `target ${k}`, values: Float64Array.from({length: clip.count}, (_, s) => w.values[s * w.targets + k])});
        }
      }
    } else {
      for (const n of part.nodes.filter((n) => clip.movers.has(n) || clip.poison.has(n))) candidates.push({of: clip.model.nodes[n], values: ownMotion(clip, n)[quantity]});
    }
    const wanted = like && candidates.find((c) => c.of === like);
    if (wanted) return wanted;
    if (like && quantity !== "weight" && part.nodes.some((n) => clip.model.nodes[n] === like)) return flat(like);
    if (!candidates.length) return flat("");
    const span = ({values}) => { const r = extent(values); return r ? r[1] - r[0] : Infinity; };       // not evaluated wins: it must be seen
    return candidates.reduce((a, b) => (span(b) > span(a) ? b : a));
  });
}

// ------------------------------------------------------------------ records
const withUnits = (value, units) => `${formatNumber(value)}${units === "n/a" ? "" : ` ${units}`}`;

/** The limit of a record. Only a bare number still needs its unit, as in limit_text of records.py. */
const endsWithNumber = /(^|\s)[-+]?\d+(\.\d*)?(e[-+]?\d+)?$/i;
const limitText = ({expected, units}) => (units !== "n/a" && endsWithNumber.test(expected) ? `${expected} ${units}` : expected);

/** What a finding of the comparison measured, and what was different before: each value in its own unit, as in report.md. */
function changeText(r) {
  const now = withUnits(r.measured, r.units), earlier = withUnits(r.measured_before ?? r.measured, r.units_before ?? r.units);
  const sorted = (names) => [...names].sort().join("\n"), before = r.related_before ?? r.related;
  const group = `${before.slice(0, 4).join(" + ")}${before.length > 4 ? ` and ${before.length - 4} more` : ""}`;
  return `${earlier === now ? "" : `${earlier} before, now `}${now}`                 // values that only differ by rounding read the same
    + (r.code_before && r.code_before !== r.code ? `; was ${r.code_before}` : "")
    + (before.length && sorted(before) !== sorted(r.related) ? `; before with ${group}` : "");
}

/** The stretch around the moment of a finding. As in markdown_report.py. */
const intervalText = ([first, last]) => (last > first ? `${first.toFixed(4)} s to ${last.toFixed(4)} s` : `${first.toFixed(4)} s, a single sample`);

/** The most important of some verdicts, or null for none. */
function worstVerdict(verdicts) {
  let best = VERDICTS.length;
  for (const v of verdicts) best = Math.min(best, VERDICTS.indexOf(v));
  return VERDICTS[best] ?? null;
}

const namesOf = (record) => [record.component, ...record.related];

/** Parts that a record is about. A pair that was not compared, because one of the two cannot be evaluated, says nothing against
    the other one: only parts with a node that the evidence names as affected are to blame. `nodesOf` gives the names of the nodes of a part. */
function blamedBy(record, nodesOf) {
  const names = namesOf(record), affected = new Set((record.evidence?.issues ?? []).flatMap((issue) => issue?.affects ?? []));
  if (!record.code.startsWith("BLOCKED_") || !affected.size) return names;
  const guilty = names.filter((name) => nodesOf(name).some((node) => affected.has(node)));
  return guilty.length ? guilty : names;
}

/** Problems first, within a verdict the defects of the file, which are the reason for much else; then by severity, clip, time and number. */
function sortRecords(records, clipNames) {
  const order = new Map(clipNames.map((n, i) => [n, i])), place = (r) => order.get(r.clip) ?? -1;
  return [...records].sort((a, b) => VERDICTS.indexOf(a.verdict) - VERDICTS.indexOf(b.verdict) || (b.check === "integrity") - (a.check === "integrity")
    || SEVERITIES.indexOf(a.severity) - SEVERITIES.indexOf(b.severity) || place(a) - place(b)
    || (a.time_s ?? -1) - (b.time_s ?? -1) || (a.id < b.id ? -1 : 1));
}

/** Records that pass a filter {verdicts: Set, clip, check, text, names: Set or null}; "*" means any. */
function filterRecords(records, filter) {
  const words = filter.text.toLowerCase().split(/\s+/).filter(Boolean);
  return records.filter((r) => filter.verdicts.has(r.verdict) && (filter.clip === "*" || r.clip === filter.clip)
    && (filter.check === "*" || r.check === filter.check) && (!filter.names || namesOf(r).some((n) => filter.names.has(n)))
    && (!words.length || words.every((w) => [r.code, r.message, r.item, r.id, r.clip, ...namesOf(r)].join(" ").toLowerCase()
                                                .includes(w))));
}

/** Worst verdict and number of problems per clip and name. Records about the whole file count for every clip.
    Passes of the inventory do not count: that a part exists does not mean that anybody examined it. */
class StatusIndex {
  constructor(records, partsOf = namesOf) {
    this.map = new Map();
    for (const r of records) for (const name of r.check === "inventory" && r.verdict === "PASS" ? [] : new Set(partsOf(r))) {
      for (const key of [`${r.clip}\n${name}`, `\n${name}`]) {
        const entry = this.map.get(key) ?? {verdict: null, problems: 0};
        entry.verdict = worstVerdict(entry.verdict ? [entry.verdict, r.verdict] : [r.verdict]);
        entry.problems += r.verdict !== "PASS";
        this.map.set(key, entry);
      }
    }
  }

  /** {verdict, problems} of a name in a clip, or in all clips when `clip` is empty. verdict null = never examined. */
  of(name, clip = "") {
    const own = this.map.get(`${clip}\n${name}`), whole = clip && this.map.get(`${WHOLE_MODEL}\n${name}`);
    if (!own || !whole) return own || whole || {verdict: null, problems: 0};
    return {verdict: worstVerdict([own.verdict, whole.verdict]), problems: own.problems + whole.problems};
  }

  /** Whether no check says anything about a part in a clip. That must not look like a pass. A skinned mesh is where its joints are, so
      what is said of the parts that hold them is said of the mesh as well. */
  silent(part, clip) { return [part.name, ...(part.moved_by ?? [])].every((name) => this.of(name, clip).verdict === null); }
}

// ------------------------------------------------------------------ numbers and scales
/** A number with four significant digits; anything else as it is. */
function formatNumber(value) {
  if (typeof value !== "number") return String(value);
  if (!Number.isFinite(value)) return Number.isNaN(value) ? "not evaluated" : String(value);
  if (Number.isInteger(value) && Math.abs(value) < 1e6) return String(value);
  const size = Math.abs(value);
  if (size !== 0 && (size < 1e-4 || size >= 1e6)) return value.toExponential(2);
  return String(Number(value.toPrecision(4)));
}

/** Round numbers that cover low .. high with about `count` steps. */
function niceTicks(low, high, count) {
  const raw = (high - low) / Math.max(1, count);
  if (!(raw > 0)) return [low];
  const power = 10 ** Math.floor(Math.log10(raw)), step = power * [1, 2, 5, 10].find((m) => m * power >= raw * 0.999);
  const ticks = [];
  for (let i = Math.ceil(low / step - 1e-9); i * step <= high + step * 1e-9; i++) ticks.push(Number((i * step).toPrecision(12)));
  return ticks;
}

/** The largest of 1, 2, 5, 10, 20 ... that is not above a value. */
function roundBelow(value) {
  const power = 10 ** Math.floor(Math.log10(value) + 1e-9);
  return Number((power * [5, 2, 1].find((m) => m * power <= value * (1 + 1e-9))).toPrecision(12));
}

/** Ring for every angle so that dots on one ring are at least `gap` degrees apart. Equal phases pile up inwards. */
function stackAngles(angles, gap) {
  const rings = [];
  return angles.map((angle) => {
    const free = rings.findIndex((ring) => ring.every((other) => {
      const d = Math.abs(angle - other) % 360;
      return Math.min(d, 360 - d) >= gap;
    }));
    const ring = free < 0 ? rings.push([]) - 1 : free;
    rings[ring].push(angle);
    return ring;
  });
}

/** Groups of rows {period, ...} with the same period, largest group first. Phases can only be compared within one. */
function groupByPeriod(rows) {
  const groups = [];
  for (const row of [...rows].sort((a, b) => a.period - b.period)) {
    const last = groups.at(-1);
    if (last && row.period <= 1.01 * last[0].period) last.push(row); else groups.push([row]);
  }
  return groups.sort((a, b) => b.length - a.length || a[0].period - b[0].period);
}

/** Distance of a point from a segment. */
function distanceToSegment(px, py, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, square = dx * dx + dy * dy;
  const t = square > 0 ? Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / square)) : 0;
  return Math.hypot(px - ax - t * dx, py - ay - t * dy);
}

/** Point of the segment a-b that is closest to p, in space. */
function nearestOnSegment(p, a, b) {
  const d = b.map((v, i) => v - a[i]), square = d[0] ** 2 + d[1] ** 2 + d[2] ** 2;
  const t = square > 0 ? Math.max(0, Math.min(1, d.reduce((sum, v, i) => sum + v * (p[i] - a[i]), 0) / square)) : 0;
  return a.map((v, i) => v + t * d[i]);
}

if (typeof module !== "undefined") {
  module.exports = {Clip, Model, StatusIndex, blamedBy, bytesFromBase64, changeText, distanceToSegment, extent, filterRecords, formatNumber, frameOf,
                    groupByPeriod, intervalText, inverse, limitText, motionCurve, multiply, nearestOnSegment, niceTicks, normalised, ownMotion, quaternion, roundBelow,
                    sampleAt, signedAngles, signedShift, sortRecords, stackAngles, stepFrame, turnBetween, unpack, withUnits, worstVerdict};
}
