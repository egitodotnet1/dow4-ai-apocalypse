/* Graphs over the time of a clip, the pulse strips and the phase wheel.
   Every graph returns {node, tick(time)}: tick moves the playhead and writes the values at that moment
   into the legend, so all values can be read with the keyboard as well as by pointing. */

const CHART = {left: 58, right: 14, top: 8, bottom: 20};

/** Path data of a curve. A value that was not evaluated leaves a gap. */
function curvePath(times, values, x, y) {
  let path = "", open = false;
  for (let i = 0; i < times.length; i++) {
    const good = Number.isFinite(values[i]);
    if (good) path += `${open ? "L" : "M"}${x(times[i]).toFixed(1)} ${y(values[i]).toFixed(1)}`;
    open = good;
  }
  return path;
}

/** Curves on one axis.
    curves: {label, color, times, values, dashed, onpick}; limits: {value, label}; marks: {time, value, verdict, label}; a mark
    without a value only shows the moment.
    `span` is the smallest height of the axis, so that rounding noise does not look like motion. */
function lineChart({title, units, curves, limits = [], marks = [], duration, fps, width, height = 150, span = 0, onseek}) {
  const right = width - CHART.right, bottom = height - CHART.bottom;
  const ranges = curves.map((c) => extent(c.values)).filter(Boolean);
  let low = Math.min(...ranges.map((r) => r[0])), high = Math.max(...ranges.map((r) => r[1]));
  if (!ranges.length) [low, high] = [0, 1];                              // not a scale, only a place for the playhead
  const beyond = [];                                                     // limits too far away to be drawn to scale
  const reach = Math.max(high - low, span, 1e-9);
  for (const limit of limits) {
    if (limit.value < low - 4 * reach || limit.value > high + 4 * reach) beyond.push(limit);
    else { low = Math.min(low, limit.value); high = Math.max(high, limit.value); }
  }
  if (high - low < span) { const middle = (low + high) / 2; low = middle - span / 2; high = middle + span / 2; }
  const pad = (high - low || 1) * 0.06;
  low -= pad; high += pad;
  const x = (t) => CHART.left + (duration > 0 ? t / duration : 0) * (right - CHART.left);
  const y = (v) => bottom - (v - low) / (high - low) * (bottom - CHART.top);

  const grid = svg("g", {class: "grid"});
  if (!ranges.length) grid.append(svg("text", {class: "nothing", x: (CHART.left + right) / 2, y: (CHART.top + bottom) / 2, "text-anchor": "middle"}, "Not evaluated in this clip"));
  for (const v of ranges.length ? niceTicks(low, high, height > 120 ? 4 : 3) : []) {
    grid.append(svg("line", {x1: CHART.left, x2: right, y1: y(v), y2: y(v)}),
                svg("text", {x: CHART.left - 6, y: y(v) + 4, "text-anchor": "end"}, formatNumber(v)));
  }
  const last = duration * fps;
  for (const f of niceTicks(0, last, Math.max(2, (right - CHART.left) / 70)).filter((f) => Number.isInteger(f))) {
    grid.append(svg("line", {class: "tick", x1: x(f / fps), x2: x(f / fps), y1: bottom, y2: bottom + 4}),
                svg("text", {x: x(f / fps), y: bottom + 15, "text-anchor": "middle"}, f));
  }
  const lines = limits.filter((l) => !beyond.includes(l)).map((l) => svg("g", {class: "limit"},
    svg("line", {x1: CHART.left, x2: right, y1: y(l.value), y2: y(l.value)}),
    svg("text", {x: right, y: y(l.value) + (y(l.value) < CHART.top + 14 ? 13 : -4), "text-anchor": "end"},
        `${l.label} ${formatNumber(l.value)}`)));
  const drawn = curves.map((c) => svg("path", {class: `curve${c.dashed ? " dashed" : ""}`, d: curvePath(c.times, c.values, x, y),
                                               stroke: `var(${c.color})`}));
  const points = marks.map((m) => svg("g", {class: "found"}, svg("line", {x1: x(m.time), x2: x(m.time), y1: CHART.top, y2: bottom}),
    Number.isFinite(m.value) ? svg("g", {transform: `translate(${x(m.time) - 7} ${y(m.value) - 7})`}, placedMark(m.verdict, m.label)) : null));
  const cross = svg("line", {class: "cross", y1: CHART.top, y2: bottom, visibility: "hidden"});
  const playhead = svg("line", {class: "playhead", y1: CHART.top, y2: bottom});
  const area = svg("rect", {class: "area", x: CHART.left, y: 0, width: Math.max(1, right - CHART.left), height: bottom,
                            onpointermove: point, onpointerleave: leave, onclick: (e) => onseek(timeAt(e))});
  const picture = svg("svg", {class: "chart", width, height, role: "img", "aria-label": `${title} (${units})`},
                      grid, drawn, lines, points, cross, playhead, area);

  const values = curves.map(() => el("span", {class: "value"}));
  const legend = el("ul", {class: "legend"}, curves.map((c, i) => el("li", {},
    svg("svg", {width: 18, height: 8, "aria-hidden": "true"},
        svg("path", {class: `curve${c.dashed ? " dashed" : ""}`, d: "M1 4H17", stroke: `var(${c.color})`})),
    c.onpick ? button(c.label, c.onpick, {class: "plain"}) : el("span", {}, c.label), values[i])));
  const notes = beyond.map((l) => `${l.label} ${formatNumber(l.value)} ${units} is ${l.value > high ? "above" : "below"} the plotted range`);
  if (curves.some((c) => c.values.some((v) => !Number.isFinite(v)))) notes.push("gaps: not evaluated");

  function timeAt(event) {
    const box = picture.getBoundingClientRect();
    return Math.max(0, Math.min(1, (event.clientX - box.left - CHART.left) / (right - CHART.left))) * duration;
  }
  function read(curve, time) { return curve.times.length ? curve.values[sampleAt(curve.times, time)] : NaN; }
  function written(value) { return formatNumber(Math.abs(value) < 1e-5 * (high - low) ? 0 : value); }     // rounding noise is no value
  function point(event) {
    const time = timeAt(event);
    cross.setAttribute("visibility", "visible");
    cross.setAttribute("x1", x(time));
    cross.setAttribute("x2", x(time));
    tip.show(event.clientX, event.clientY, [`frame ${formatNumber(Number((time * fps).toFixed(1)))}`, `${time.toFixed(3)} s`],
             ...curves.slice(0, 12).map((c) => [`${written(read(c, time))} ${units}`, c.label]));
  }
  function leave() { cross.setAttribute("visibility", "hidden"); tip.hide(); }

  return {
    node: el("figure", {class: "graph"}, el("figcaption", {}, el("strong", {}, title), ` ${units}`, notes.map((n) => el("span", {class: "hint"}, n))),
             picture, legend),
    tick(time) {
      playhead.setAttribute("x1", x(time));
      playhead.setAttribute("x2", x(time));
      curves.forEach((c, i) => { values[i].textContent = written(read(c, time)); });
    },
  };
}

/** A verdict mark as part of another drawing. */
function placedMark(verdict, title) {
  const mark = verdictMark(verdict, title);
  mark.setAttribute("width", 14);
  mark.setAttribute("height", 14);
  return mark;
}

// ------------------------------------------------------------------ pulses
/** One horizontal strip per surface: pale at its smallest, strong at its largest displacement. Surfaces that
    pulsate in unison show the same pattern, which stays visible with forty of them.
    rows: {name, times, values, picked, verdict}. */
function pulseStrips({rows, duration, width, ramp, onpick, onseek}) {
  const label = 118, line = Math.max(12, Math.min(16, Math.floor(290 / rows.length))), right = width - 8, columns = Math.max(1, Math.floor(right - label));
  const canvas = el("canvas", {width: columns, height: rows.length * line, class: "strips"});
  const context = canvas.getContext("2d", {willReadFrequently: true}), image = context.createImageData(columns, rows.length * line);
  rows.forEach((row, r) => {
    const range = extent(row.values), flat = !range || range[1] - range[0] < 1e-9;
    for (let c = 0; c < columns; c++) {
      const value = row.values.length ? row.values[sampleAt(row.times, c / columns * duration)] : NaN;
      const level = flat ? 0 : (value - range[0]) / (range[1] - range[0]);
      for (let k = 1; k < line; k++) {
        // Not evaluated: diagonal hatching instead of a colour, so it cannot be mistaken for "small".
        const color = Number.isFinite(value) ? ramp(level) : (c + k) % 6 < 1 ? [140, 140, 140] : null;
        if (color) image.data.set([...color, 255], 4 * ((r * line + k) * columns + c));
      }
    }
  });
  context.putImageData(image, 0, 0);
  const playhead = el("div", {class: "strip-head"});
  const seek = (e) => onseek((e.clientX - canvas.getBoundingClientRect().left) / columns * duration);
  canvas.addEventListener("click", seek);
  const names = el("div", {class: "strip-names"}, rows.map((row) => {
    const item = button([verdictMark(row.verdict), el("span", {}, row.name)], (e) => onpick(row.name, e),
                        {class: "plain", title: row.name, "aria-pressed": row.picked ? "true" : "false"});
    item.style.height = `${line}px`;
    return item;
  }));
  return {
    node: el("div", {class: "strip-chart"}, names, el("div", {class: "strip-area"}, canvas, playhead)),
    tick(time) { playhead.style.left = `${(duration > 0 ? time / duration : 0) * columns}px`; },
  };
}

/** Phases on a circle, 0 at the top, later peaks clockwise. Equal phases pile up towards the centre.
    items: {name, phase, detail, color, verdict}. `tolerance` is the phase difference that counts as unison. */
function phaseWheel({items, tolerance, onpick, size}) {
  const middle = size / 2, outer = middle - 30, rings = stackAngles(items.map((i) => i.phase), 12);
  const step = Math.min(12, (outer - 8) / Math.max(1, ...rings));
  const at = (phase, radius) => [middle + radius * Math.sin(phase * Math.PI / 180), middle - radius * Math.cos(phase * Math.PI / 180)];
  const spokes = [0, 90, 180, 270].map((a) => {
    const [x, y] = at(a, outer + (a % 180 ? 5 : 11)), [x2, y2] = at(a, outer);
    return svg("g", {class: "grid"}, svg("line", {x1: middle, y1: middle, x2, y2}),
               svg("text", {x, y: y + 4, "text-anchor": {90: "start", 270: "end"}[a] ?? "middle"}, `${a}\u00b0`));
  });
  const dots = items.map((item, i) => {
    const [x, y] = at(item.phase, outer - step * rings[i]);
    const show = (e) => { const b = e.currentTarget.getBoundingClientRect(); tip.show(b.right, b.top, [item.name, item.detail]); };
    return svg("g", {class: `dot${item.color ? " picked" : ""}`, tabindex: 0, role: "button", "aria-label": `${item.name}, ${item.detail}`,
                     onclick: (e) => onpick(item.name, e), onkeydown: (e) => { if (e.key === "Enter") onpick(item.name, e); },
                     onpointerenter: show, onfocus: show, onpointerleave: () => tip.hide(), onblur: () => tip.hide()},
               svg("circle", {class: "hit", cx: x, cy: y, r: 9}),
               svg("circle", {class: item.verdict === "FAIL" ? "failed" : "", cx: x, cy: y, r: 5, fill: item.color ? `var(${item.color})` : null}));
  });
  const [sx, sy] = at(0, outer + 4), [ex, ey] = at(tolerance, outer + 4);
  const gap = tolerance ? svg("path", {class: "tolerance", d: `M${sx} ${sy}A${outer + 4} ${outer + 4} 0 0 1 ${ex} ${ey}`}) : null;
  return svg("svg", {class: "wheel", width: size, height: size, role: "group", "aria-label": "Phase of every surface"},
             svg("circle", {class: "rim", cx: middle, cy: middle, r: outer}), spokes, gap, dots);
}
