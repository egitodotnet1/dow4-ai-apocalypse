/* The tabs below the views: motion comparison, pulses, measured curves, tables, coverage, before/after.
   Each tab is a function (app, width) that returns {node, tick(time)}. */

const NO_TICK = () => {};
const message = (...text) => ({node: el("p", {class: "hint"}, text), tick: NO_TICK});

// ------------------------------------------------------------------ comparison of motions
const QUANTITIES = [["auto", "Automatic"], ["rotation", "Own rotation about the main axis"], ["translation", "Own shift along the main direction"],
                    ["x", "World position X"], ["y", "World position Y"], ["z", "World position Z"], ["distance", "Distance from the first position"],
                    ["scale", "Own scale"], ["weight", "Morph weight"]];

/** The first quantity in which one of the parts moves noticeably. */
function telling(app, clip, parts) {
  const limits = {rotation: 0.5, translation: 1e-3 * app.stage.size, weight: 0.01, scale: 0.005};
  return Object.keys(limits).find((q) => parts.some((p) => {
    const r = extent(motionCurve(app, clip, p, q).values);
    return r && r[1] - r[0] > limits[q];
  })) ?? "distance";
}

/** Height of the graph: what the controls and the legend leave free, so that the values stay in sight. On a tablet the
    panel grows with its content and cannot be asked. */
const graphHeight = () => (window.innerWidth < 1200 ? 190 : Math.max(130, Math.min(320, $("dock").clientHeight - 106)));

function motionTab(app, width) {
  const {motion, picked} = app.state, clip = app.clips.current ?? app.clips.baseline;
  if (!clip?.count) return message(`There are no poses of this clip: ${app.clipProblem()}`);
  const parts = [...picked.keys()].map((n) => clip.model.byName.get(n)).filter((p) => p?.nodes.length);
  const controls = el("div", {class: "line"},
    el("label", {}, "Quantity ", choice(QUANTITIES, motion.quantity, (v) => { motion.quantity = v; app.refresh("dock"); }, {id: "quantity"})),
    toggle("Same height for all (compare shape and timing)", motion.same, (v) => { motion.same = v; app.refresh("dock"); }, {id: "same-height"}));
  if (!parts.length) return {node: el("div", {}, controls, el("p", {class: "hint"}, "Select parts in a view or in the list to compare their motion in one graph. Shift adds a part.")), tick: NO_TICK};
  const quantity = motion.quantity === "auto" ? telling(app, clip, parts) : motion.quantity;
  const units = motion.same ? "of its own range" : {rotation: "deg", scale: "x", weight: ""}[quantity] ?? app.data.unit;
  const layers = [["current", false], ["baseline", true]].filter(([key]) => app.clips[key]?.count && app.isShown(key));
  const chosen = new Map(), curves = parts.slice(0, SLOTS).flatMap((part) => layers.map(([key, dashed]) => {
    const own = app.clips[key], twin = own.model.byName.get(part.name);
    if (!twin) return null;
    const {values, of, still} = motionCurve(app, own, twin, quantity, chosen.get(part.name));
    if (!chosen.has(part.name)) chosen.set(part.name, of);
    const why = still ? (quantity === "weight" ? ", has no morph weights" : ", does not move by itself") : "";
    return {label: `${part.name}${of && of !== part.name ? ` (${of})` : ""}${why}${dashed ? ", before" : ""}`, color: app.colorOf(part.name),
            times: own.times, values: motion.same ? normalised(values) : values, dashed, onpick: () => app.reveal(part.name)};
  })).filter(Boolean);
  const chart = lineChart({title: QUANTITIES.find(([q]) => q === quantity)[1], units, curves, duration: app.duration, fps: app.data.fps, width,
                           height: graphHeight(), span: motion.same ? 0.1 : {rotation: 1, scale: 0.02, weight: 0.05}[quantity] ?? 2e-3 * app.stage.size, onseek: (t) => app.seek(t)});
  const rest = parts.length - SLOTS;
  return {node: el("div", {}, controls, chart.node, rest > 0 ? el("p", {class: "hint"}, `${rest} more selected parts are not drawn: eight colours are the most that can be told apart.`) : null,
                   el("p", {class: "hint"}, "0 is the first frame. Whether two motions count as shared is decided by the motion check, not by this graph.")), tick: chart.tick};
}

// ------------------------------------------------------------------ pulses
/** Rows of the measurement table that belong to a surface group in the clip on screen, by surface name. */
function pulseRows(app, item) {
  return new Map((app.data.measurements.surfaces ?? []).filter((r) => r.clip === app.clipName && r.item === item).map((r) => [r.component, r]));
}

function pulsesTab(app, width) {
  const series = app.seriesNow().filter((s) => s.check === "surfaces"), items = [...new Set(series.map((s) => s.item))];
  if (!items.length) return weightsInstead(app, width);
  const item = items.includes(app.state.group) ? app.state.group : items[0], own = series.filter((s) => s.item === item);
  const curves = own.filter((s) => s.name === own[0].name), measured = pulseRows(app, item), setup = app.data.surface_checks[item];
  const known = ({component}) => { const row = measured.get(component); return typeof row?.phase_deg === "number" && typeof row.period_s === "number"; };
  const groups = groupByPeriod(curves.filter(known).map((s) => ({s, period: measured.get(s.component).period_s, phase: measured.get(s.component).phase_deg})));
  for (const g of groups) g.sort((a, b) => a.phase - b.phase);
  const without = curves.filter((s) => !known(s)), sorted = [...groups.flat().map((g) => g.s), ...without];
  const verdictOf = (name) => worstVerdict(app.recordsNow().filter((r) => r.check === "surfaces" && r.item === item && namesOf(r).includes(name)).map((r) => r.verdict));
  const color = (name) => (app.state.picked.has(name) ? app.colorOf(name) : null), pick = (name, e) => app.pick([name], e.shiftKey || e.ctrlKey || e.metaKey);
  const size = 176, across = Math.max(1, Math.min(groups.length, Math.floor(width * 0.5 / size))), wide = width - across * size - 24, strips = pulseStrips({
    rows: sorted.map((s) => ({name: s.component, times: s.times, values: s.values, picked: app.state.picked.has(s.component), verdict: verdictOf(s.component)})),
    duration: app.duration, width: wide, ramp: app.ramp, onpick: pick, onseek: (t) => app.seek(t)});
  // One wheel per period: phases of different periods cannot be compared. A surface that is alone with its period needs no wheel.
  const shared = groups.filter((g) => g.length > 1), alone = groups.filter((g) => g.length === 1).flat();
  const wheels = shared.map((g) => el("figure", {class: "phases"}, el("figcaption", {}, el("strong", {}, `Period ${formatNumber(g[0].period)} s`), `, ${g.length} surfaces`),
    phaseWheel({size, tolerance: setup?.phase_tolerance_deg, onpick: pick, items: g.map(({s, phase, period}) => (
      {name: s.component, phase, color: color(s.component), verdict: verdictOf(s.component), detail: `phase ${formatNumber(phase)}\u00b0, period ${formatNumber(period)} s`}))})));
  const names = (list) => `${list.slice(0, 12).join(", ")}${list.length > 12 ? ` and ${list.length - 12} more` : ""}`;
  const left = el("div", {}, strips.node, el("p", {class: "hint"}, `${curves[0].name.replaceAll("_", " ")}, each row from its own smallest`, el("span", {class: "key"}),
    "to its own largest value, sorted by period and phase. Rows with the same pattern pulsate together. Hatched: not evaluated."));
  left.style.width = `${wide}px`;
  const chosen = curves.filter((s) => app.state.picked.has(s.component)), charts = chosen.length ? seriesCharts(app, chosen, {width: width - 10}) : [];
  const columns = [...new Set([...measured.values()].flatMap(Object.keys))].filter((k) => k !== "clip" && k !== "item");
  return {
    node: el("div", {},
      el("div", {class: "line"}, items.length > 1 ? el("label", {}, "Group ", choice(items.map((i) => [i, i]), item, (v) => { app.state.group = v; app.refresh("dock"); }, {id: "pulse-group"})) : el("strong", {}, item),
         el("span", {}, `${curves.length} surface${curves.length === 1 ? "" : "s"}${setup ? `, unison is ${{forbid: "not allowed", allow: "allowed", require: "required"}[setup.mode]}` : ""}`)),
      el("div", {class: "pulses"}, left, el("div", {}, el("div", {class: "wheels"}, wheels),
            el("p", {class: "hint"}, wheels.length ? `Phase of each surface, later peaks clockwise, one wheel per period. Dots that pile up share a phase.${setup ? ` The short arc is the tolerance for unison, ${setup.phase_tolerance_deg}\u00b0.` : ""}` : "No two surfaces with a phase have the same period."),
            alone.length ? el("p", {class: "hint"}, `Alone with their period: ${names(alone.map((g) => `${g.s.component} (${formatNumber(g.period)} s)`))}.`) : null,
            without.length ? el("p", {class: "hint"}, `Without a phase: ${names(without.map((s) => s.component))}.`) : null)),
      charts.map((c) => c.node),
      columns.length ? el("details", {}, el("summary", {}, "Measured values"), table(columns.map((c) => c.replaceAll("_", " ")), [...measured.values()].map((r) => columns.map((c) => cellText(r[c]))))) : null),
    tick(time) { strips.tick(time); charts.forEach((c) => c.tick(time)); },
  };
}

/** Without a surface check the morph weights are all there is to show. They are not judged. */
function weightsInstead(app, width) {
  const clip = app.clips.current, rows = [];
  for (const [node, w] of clip?.weights ?? []) for (let k = 0; k < w.targets; k++) {
    const values = Float32Array.from({length: clip.count}, (_, s) => w.values[s * w.targets + k]), range = extent(values);
    if (!range || range[1] > range[0]) rows.push({name: clip.model.partsOfNode[node][0]?.name ?? clip.model.nodes[node], times: clip.times, values, verdict: null});
  }
  if (!rows.length) return message("No surface check reported a curve for this clip, and no morph weight changes in it.");
  const strips = pulseStrips({rows, duration: app.duration, width: width - 10, ramp: app.ramp, onpick: (n, e) => app.pick([n], e.shiftKey), onseek: (t) => app.seek(t)});
  return {node: el("div", {}, el("p", {class: "warning"}, "No surface check reported anything for this clip. These are the morph weights as animated; nobody has judged them."), strips.node), tick: strips.tick};
}

// ------------------------------------------------------------------ curves of the checks
const cellText = (v) => (v === null || v === undefined || v === "" ? "\u2013" : typeof v === "number" || typeof v === "string" ? v : evidenceTree(v));

/** One chart per check item and quantity, with one curve per part. */
function seriesCharts(app, series, {width, marks = () => []}) {
  const groups = new Map();
  for (const s of series) {
    const key = [s.check, s.item, s.name, s.units].join("\n");
    groups.has(key) ? groups.get(key).push(s) : groups.set(key, [s]);
  }
  const before = app.seriesNow("baseline");
  return [...groups.values()].map((members) => {
    const {check, item, name, units} = members[0], {picked} = app.state, few = members.length <= SLOTS && !members.some((m) => picked.has(m.component));
    const color = (m, i) => (picked.has(m.component) ? app.colorOf(m.component) : few ? `--slot-${i + 1}` : "--slot-other");
    const curves = members.flatMap((m, i) => {
      const own = {label: m.component, color: color(m, i), times: m.times, values: m.values, onpick: app.partNamed(m.component) ? (e) => app.pick([m.component], e.shiftKey || e.ctrlKey) : null};
      const twin = before.find((b) => b.check === check && b.item === item && b.name === name && b.component === m.component);
      return twin ? [own, {...own, label: `${m.component}, before`, times: twin.times, values: twin.values, dashed: true}] : [own];
    });
    const limits = [["low", "min"], ["high", "max"]].flatMap(([side, label]) => [...new Set(members.map((m) => m[side]).filter((v) => v !== null))].slice(0, 2).map((value) => ({value, label})));
    return lineChart({title: `${item}: ${curveTitle(name)}`, units, curves, limits, marks: marks(members), duration: app.duration, fps: app.data.fps, width, height: 140,
                      span: units === "deg" ? 0.5 : units === app.data.unit ? 1e-3 * app.stage.size : 0, onseek: (t) => app.seek(t)});
  });
}

const crossesLimit = (s) => s.values.some((v) => (s.high !== null && v > s.high) || (s.low !== null && v < s.low));

function curvesTab(app, width) {
  const all = app.seriesNow(), {curves, picked} = app.state, checks = [...new Set(all.map((s) => s.check))];
  if (!all.length) return message(app.data.records.length ? "The checks recorded no curve for this clip." : "Nothing was measured.");
  const mine = all.filter((s) => (curves.check === "*" || s.check === curves.check) && (!curves.pickedOnly || picked.has(s.component)));
  const order = (s) => (crossesLimit(s) ? 0 : picked.has(s.component) ? 1 : 2), sorted = mine.map((s, i) => [order(s), i, s]).sort((a, b) => a[0] - b[0] || a[1] - b[1]).map((x) => x[2]);
  const keys = [...new Set(sorted.map((s) => [s.check, s.item, s.name, s.units].join("\n")))], shown = new Set(keys.slice(0, curves.count));
  const half = width > 900 ? (width - 16) / 2 : width - 4;
  const charts = seriesCharts(app, sorted.filter((s) => shown.has([s.check, s.item, s.name, s.units].join("\n"))), {width: half});
  return {
    node: el("div", {}, el("div", {class: "line"},
        el("label", {}, "Check ", choice([["*", "All checks"], ...checks.map((c) => [c, c.replaceAll("_", " ")])], curves.check, (v) => { curves.check = v; app.refresh("dock"); }, {id: "curve-check"})),
        toggle("Selected parts only", curves.pickedOnly, (v) => { curves.pickedOnly = v; app.refresh("dock"); }, {id: "curve-picked"}),
        el("span", {}, `${keys.length} graph${keys.length === 1 ? "" : "s"}, those that cross a limit first`)),
      charts.length ? el("div", {class: "charts"}, charts.map((c) => c.node)) : el("p", {class: "hint"}, "No curve matches."),
      keys.length > curves.count ? button(`Show ${Math.min(12, keys.length - curves.count)} more of ${keys.length}`, () => { curves.count += 12; app.refresh("dock"); }) : null),
    tick(time) { charts.forEach((c) => c.tick(time)); },
  };
}

// ------------------------------------------------------------------ tables
function tablesTab(app) {
  const {measurements, observations} = app.data, {tables} = app.state;
  const sections = {...measurements, ...(observations.length ? {observations} : {})}, names = Object.keys(sections).filter((n) => sections[n].length);
  if (!names.length) return message("There are no measurement tables.");
  const name = names.includes(tables.section) ? tables.section : names[0], here = sections[name].filter((r) => !tables.thisClip || r.clip === undefined || r.clip === app.clipName);
  const columns = [...new Set(here.flatMap(Object.keys))];
  return {node: el("div", {}, el("div", {class: "line"},
      el("label", {}, "Table ", choice(names.map((n) => [n, `${n.replaceAll("_", " ")} (${sections[n].length})`]), name, (v) => { tables.section = v; app.refresh("dock"); }, {id: "table-section"})),
      toggle("This clip only", tables.thisClip, (v) => { tables.thisClip = v; app.refresh("dock"); }, {id: "table-clip"})),
    here.length ? table(columns.map((c) => c.replaceAll("_", " ")), here.map((r) => columns.map((c) => cellText(r[c])))) : el("p", {class: "hint"}, "No row for this clip.")), tick: NO_TICK};
}

// ------------------------------------------------------------------ coverage
/** Worst result of a part in a check family for the clip on screen. A result about the whole clip or file counts, but is marked as such. */
function coverageCell(app, results, family, name) {
  const own = results.get(`${family}\n${name}`), whole = results.get(`${family}\n${WHOLE_MODEL}`);
  if (own) return el("td", {class: "cell"}, verdictMark(own));
  if (whole) return el("td", {class: "cell whole"}, verdictMark(whole, `${whole}: one result for the whole clip or file, not for this part alone`));
  return el("td", {class: "cell none", title: NOT_EXAMINED}, "\u2013");
}

/** Whether a check family gave answers: "yes" only if none of its results is open. */
function examined(state, counts) {
  const total = counts.reduce((a, b) => a + b, 0), [unsupported, unknown] = ["UNSUPPORTED", "UNKNOWN"].map((v) => counts[VERDICTS.indexOf(v)]), open = unsupported + unknown;
  if (state !== "examined" || !total) return verdictLabel(null);
  return open ? el("span", {}, verdictMark(unsupported ? "UNSUPPORTED" : "UNKNOWN"), ` ${open} of ${total} without an answer`) : "yes";
}

function coverageTab(app) {
  const {data} = app, families = [...data.families, "inventory", "integrity"], gaps = coverageGaps(app), results = new Map();
  for (const r of data.records) {
    if (r.clip !== app.clipName && r.clip !== WHOLE_MODEL) continue;
    for (const n of namesOf(r)) { const key = `${r.check}\n${n}`; results.set(key, worstVerdict([results.get(key) ?? r.verdict, r.verdict])); }
  }
  const counts = families.map((f) => VERDICTS.map((v) => data.records.filter((r) => r.check === f && r.verdict === v).length));
  const drawn = app.models.current, undrawable = drawn ? drawn.data.undrawable.map((u) => `${drawn.nodes[u.node]}: ${u.why}`) : [];
  const parts = app.parts.filter((p) => p.kind !== "missing" && p.kind !== "absent");
  const list = (items) => el("ul", {}, items.map((g) => el("li", {}, g)));
  return {node: el("div", {class: "coverage"},
    el("section", {}, el("p", {class: "hint"}, `Configuration ${data.input.config?.file ?? "unknown"}, ${formatNumber(data.fps)} frames per second.`), el("h3", {}, "Not examined"), gaps.length ? list(gaps) : el("p", {}, "Every check family is configured, and every clip and animated node is covered by the configuration."),
       undrawable.length ? [el("h3", {}, "Not drawn"), list(undrawable)] : null,
       el("h3", {}, "Limits of the audit"), list(data.limitations), data.reductions.length ? [el("h3", {}, "Simplified on this page"), list(data.reductions)] : null),
    el("section", {}, el("h3", {}, "Results per check, all clips"), table(["Check", ...VERDICTS.map((v) => verdictMark(v)), "Examined"], families.map((f, i) => [f.replaceAll("_", " "), ...counts[i], examined(data.coverage.families[f] ?? "examined", counts[i])])),
       el("p", {class: "hint"}, `${data.coverage.promised_results ?? 0} results were promised by the configuration, not counting optional clips and parts that are absent. A promised result that is missing is listed as UNKNOWN.`)),
    el("section", {class: "wide"}, el("h3", {}, `Parts and checks in ${app.clipName}`),
       el("p", {class: "hint"}, "A dash means that this check says nothing about the part. Faint marks are results for the whole clip or file. UNKNOWN and UNSUPPORTED are not passes."),
       table(["Part", ...families.map((f) => f.replaceAll("_", " "))], parts.map((p) => el("tr", {onclick: () => app.reveal(p.name)},
             el("th", {scope: "row"}, button(p.name, () => app.pick([p.name]), {class: "plain"})), families.map((f) => coverageCell(app, results, f, p.name)))), 150))), tick: NO_TICK};
}

// ------------------------------------------------------------------ before and after
function compareTab(app) {
  const cmp = app.data.comparison, {motion} = cmp, unit = app.data.unit;
  const jump = (r, earlier) => el("li", {}, verdictMark(r.verdict), " ", button(`${r.code}: ${partsText(r)} in ${r.clip}`, () => app.openFinding(earlier ? app.earlierRecord(r.id) : app.record(r.id), earlier), {class: "plain"}),
    `, ${changeText(r)}`);
  const group = (title, list, earlier, note) => el("section", {}, el("h3", {}, `${title} (${list.length})`), note ? el("p", {class: "hint"}, note) : null,
    el("ul", {class: "findings"}, list.slice(0, 80).map((r) => jump(r, earlier))), list.length > 80 ? el("p", {class: "hint"}, `${list.length - 80} more are in report.json.`) : null);
  const seconds = (length) => (length === null ? "an unknown time" : `${formatNumber(length)} s`);
  const rows = motion ? [...motion.rows].sort((a, b) => (b.difference ?? Infinity) - (a.difference ?? Infinity) || 0) : [], noted = rows.some((r) => r.notes.length);
  const changes = motion ? [["Parts only in this version", motion.added], ["Parts only in the earlier version", motion.removed], ["Clips only in this version", motion.added_clips],
                            ["Clips only in the earlier version", motion.removed_clips]].filter(([, l]) => l.length).map(([t, l]) => el("li", {}, `${t}: ${l.join(", ")}`)) : [];
  return {node: el("div", {class: "coverage"},
    el("section", {class: "wide"}, el("p", {}, "Earlier version ", el("strong", {}, cmp.input.glb.file), ": ", verdictLabel(cmp.overall.verdict), ". This version ", el("strong", {}, app.data.input.glb.file), ": ", verdictLabel(app.data.overall.verdict), "."),
       cmp.configurations_differ ? el("p", {class: "warning"}, "The two audits used different configurations. A finding may be gone or new because a limit changed, not the model.") : null,
       cmp.readable ? null : el("p", {class: "warning"}, "The earlier version could not be read, so only findings are compared."), changes.length ? el("ul", {}, changes) : null),
    group("New", cmp.new, false), group("Resolved", cmp.resolved, true, "The same question was asked again and has a good answer now."),
    group("Still there", cmp.unchanged, false), group("Not comparable", cmp.not_comparable, true, "Reported before, but the check gave no answer about it this time. That is not a repair."),
    group("Not examined before", cmp.not_examined_before ?? [], false, "Reported now, but the earlier audit gave no answer there. It may be old."),
    motion ? el("section", {class: "wide"}, el("h3", {}, "Parts that move differently"),
      el("p", {class: "hint"}, `Largest distance between matching points at equal frames. ${motion.clips.map((c) => `${c.name}: ${c.same} parts equal within ${formatNumber(c.same_below)} ${unit}${c.duration !== c.duration_before ? `, lasts ${seconds(c.duration)} instead of ${seconds(c.duration_before)}` : ""}`).join(". ")}.${motion.nameless ? ` Parts without names are left out (${motion.nameless}): a number means another node where the files have different numbers of nodes.` : ""}`),
      rows.length ? table(["Part", "Clip", `Difference (${unit})`, "Frame", "Before", "Now", ...(noted ? ["Note"] : [])], rows.map((r) => [button(r.part, () => app.showDifference(r), {class: "plain"}), r.clip, r.difference ?? "not evaluated", r.frame ?? "\u2013",
        verdictMark(cmp.verdicts[r.clip]?.[r.part] ?? cmp.verdicts[WHOLE_MODEL]?.[r.part] ?? null), verdictMark(app.status.of(r.part, r.clip).verdict), ...(noted ? [r.notes.join("; ")] : [])])) : el("p", {}, "No part moves differently.")) : null), tick: NO_TICK};
}
