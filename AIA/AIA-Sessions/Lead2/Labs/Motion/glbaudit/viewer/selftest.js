/* Built-in self test. page.html#selftest operates the page with the events a person would cause, compares its
   state with the embedded data, and replaces the page by the result as JSON. What is expected comes from that
   data, not from the function under test, which would agree with itself. page.html#selftest=timing measures
   how long drawing takes. tools/viewer_check.py runs both. */

async function runSelfTest(app) {
  const checks = [], errors = [], {data, state, stage} = app;
  const check = (name, good, detail = "") => checks.push({name, ok: Boolean(good), detail: String(detail)});
  addEventListener("error", (e) => errors.push(`${e.message} (line ${e.lineno})`));
  addEventListener("unhandledrejection", (e) => errors.push(String(e.reason?.stack ?? e.reason)));
  document.addEventListener("securitypolicyviolation", (e) => errors.push(`the security policy blocked ${e.violatedDirective} ${e.blockedURI}`));
  Element.prototype.setPointerCapture = () => {};                        // a browser refuses to capture pointers that a script invented
  window.requestAnimationFrame = (paint) => setTimeout(() => paint(performance.now()), 16);     // without a screen, frames hardly ever come

  // ------------------------------------------------------------ hands and eyes
  const click = (node, more = {}) => node.dispatchEvent(new MouseEvent("click", {bubbles: true, cancelable: true, ...more}));
  const press = (key, more = {}, target = document.body) => target.dispatchEvent(new KeyboardEvent("keydown", {key, bubbles: true, cancelable: true, ...more}));
  const choose = (id, value) => { $(id).value = value; $(id).dispatchEvent(new Event("change")); };
  const type = (id, text) => { $(id).value = text; $(id).dispatchEvent(new Event("input")); };
  const point = (node, kind, x, y, more = {}) => {
    const box = node.getBoundingClientRect();
    node.dispatchEvent(new PointerEvent(kind, {bubbles: true, cancelable: true, pointerId: 1, button: 0, buttons: kind === "pointerup" ? 0 : 1, clientX: box.left + x, clientY: box.top + y, ...more}));
  };
  const tap = (view, x, y, more) => { point(view.canvas, "pointerdown", x, y, more); point(view.canvas, "pointerup", x, y, more); };
  const frame = () => new Promise((done) => requestAnimationFrame(done));
  const picture = (view) => view.context.getImageData(0, 0, view.canvas.width, view.canvas.height).data;
  const differing = (a, b) => { let n = 0; for (let i = 0; i < a.length; i += 4) n += a[i] !== b[i] || a[i + 1] !== b[i + 1] || a[i + 2] !== b[i + 2]; return n; };
  /** Texts that only appear when a value was forgotten. */
  const stray = (root) => {
    const found = [], walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    while (walker.nextNode()) {
      const {data: text, parentElement} = walker.currentNode;
      if (parentElement.tagName !== "SCRIPT" && /^(null|undefined|NaN|false|true)$|\[object /.test(text.trim())) found.push(text);
    }
    return found;
  };
  const pickedNames = () => [...state.picked.keys()].sort().join("\n");
  const known = (record) => [...new Set(namesOf(record))].filter((n) => app.partNamed(n)).sort().join("\n");
  const showEverything = () => { click(document.querySelector("#counts button:enabled")); state.filter.verdicts = new Set(VERDICTS); type("finding-search", ""); app.filterChanged(); };
  const every = (list, count) => list.filter((_, i) => i % Math.ceil(list.length / count) === 0);
  const posed = () => app.clips.current?.count > 0;
  const drawable = app.parts.filter((p) => p.instances.length);

  const steps = {
    "page is inert"() {
      const foreign = document.querySelectorAll("img, iframe, object, embed, link, base, form, audio, video, source, [src], [href], [style*=url]");
      check("no element that could load something", !foreign.length, [...foreign].map((n) => n.tagName));
      check("one script and data blocks", [...document.scripts].filter((s) => !s.type).length === 1);
      check("no event handler attributes", ![...document.querySelectorAll("*")].some((n) => [...n.attributes].some((a) => a.name.startsWith("on"))));
      check("nothing was requested", performance.getEntriesByType("resource").length === 0);
      check("no stray words", !stray(document.body).length, stray(document.body));
      check("it says that it is a schematic", $("schematic").offsetHeight > 0 && $("schematic").textContent.includes("not a rendering"));
    },

    "header and lists show the data"() {
      check("overall verdict", $("overall").textContent.includes(data.overall.verdict));
      check("the name of the model can be read", $("title").clientWidth >= Math.min($("title").scrollWidth, 100), `${$("title").clientWidth} of ${$("title").scrollWidth} px`);
      check("counts", VERDICTS.every((v, i) => $("counts").children[i].textContent.includes(String(data.overall.counts[v]))));
      check("reductions are stated", [...data.reductions, ...data.notes].every((r) => $("notice").textContent.includes(r)));
      check("all parts are listed", app.partsPanel.list.items.filter((i) => i.part).length === app.parts.length);
      const examined = new Set(data.records.filter((r) => r.check !== "inventory" || r.verdict !== "PASS").flatMap(namesOf)), unknown = app.parts.find((p) => !examined.has(p.name));
      if (unknown) {
        app.partsPanel.reveal(unknown.name);
        const row = [...document.querySelectorAll(".row.part")].find((r) => r.title.startsWith(unknown.name));
        check("a part without a result is marked as not examined", row.querySelectorAll(".mark.NONE").length === 2, unknown.name);
      }
      const gaps = coverageGaps(app), idle = data.coverage.components_in_no_check ?? [];
      check("gaps in the coverage are named", $("coverage-open").textContent.includes(gaps.length ? data.coverage.summary || String(gaps.length) : "All configured scope examined"));
      check("components that no check is about are a gap", !idle.length || idle.slice(0, 20).every((name) => gaps.some((g) => g.includes(name))), idle);
      check("verdicts are written out where there is room", window.innerWidth < 1500 || $("counts").textContent.includes("UNSUPPORTED"));
      check("a comparison is announced", $("compare-open").hidden === !data.comparison && (!data.comparison || $("compare-open").textContent.includes(`${data.comparison.resolved.length} resolved`)));
    },

    "every clip can be chosen"() {
      app.clipList.forEach((entry, i) => {
        choose("clip", String(i));
        const {current} = app.clips;
        check(`clip ${entry.label}`, state.clip === i && state.sample === 0 && (current ? current.info.name === entry.name : entry.current < 0));
        if (!current?.count) return check(`${entry.label}: says why there are no poses`, $("stage-note").offsetHeight > 0 && $("stage-note").textContent.includes(entry.label));
        for (const s of [0, current.count >> 1, current.count - 1]) {
          app.showSample(s);
          app.draw();
          const layer = stage.layers.at(-1);
          for (const [node] of current.poison) {
            const it = current.model.instances.find((x) => x.node === node);
            const shown = it && [...layer.positions.subarray(3 * it.start, 3 * (it.start + it.mesh.count))].some(Number.isFinite);
            const weightsOnly = !Number.isNaN(current.matrix(s, node)[3]);
            if (shown && !weightsOnly) check(`${entry.label}: ${current.model.nodes[node]} is not evaluated and must not be drawn`, false);
          }
        }
        if (current.poison.size) check(`${entry.label}: parts that are not evaluated are named`, $("stage-note").textContent.includes("Not evaluated"));
      });
      choose("clip", String(Math.max(0, app.clipList.findIndex((c) => c.poses))));
    },

    "all views show the model"() {
      if (!posed()) return;
      const {layers} = stage, usual = {...stage.show}, pictures = () => { app.draw(); return stage.views.map(picture); };
      const only = (...keys) => { for (const key of Object.keys(usual)) if ($(`show-${key}`)) app.setShow(key, keys.includes(key)); return pictures(); };
      const meshes = only(), bones = only("bones"), axes = only("axes");
      app.setShow("axes", false);
      stage.layers = [];
      const empty = pictures();
      stage.layers = layers;
      stage.views.forEach((v, i) => {
        for (const [what, seen, without, exists] of [["meshes", meshes, empty, drawable.length > 0], ["bones", bones, meshes, layers.some((l) => l.model.parents.some((p) => p >= 0))],
                                                     ["node axes", axes, meshes, true]]) {
          const n = differing(seen[i], without[i]);
          check(`${v.spec.title} view shows ${what}${exists ? "" : ", of which there are none"}`, exists ? n >= 9 : n === 0, `${n} pixels`);      // a bone without length is a dot
        }
      });
      for (const [key, on] of Object.entries(usual)) if ($(`show-${key}`)) app.setShow(key, on);
      app.draw();
    },

    "views look from the right side"() {
      const {up, forward} = data, left = crossProduct(up, forward), way = (view, d) => { const m = view.mapper(), a = m([0, 0, 0]), b = m(d); return [b[0] - a[0], a[1] - b[1]].map((v) => Math.sign(Math.round(v))).join(); };
      const seen = Object.fromEntries(stage.views.map((v) => [v.spec.id, [forward, left, up].map((d) => way(v, d)).join(" ")]));
      check("front: it faces you, its left is on your right", seen.front === "0,0 1,0 0,1", seen.front);          // each as right,up in the picture
      check("side: it faces right", seen.side === "1,0 0,0 0,1", seen.side);
      check("top: it faces up, its left is on the left", seen.top === "0,1 -1,0 0,0", seen.top);
    },

    "views keep showing everything"() {
      const boxed = (view) => { const m = view.mapper(); return [0, 1, 2, 3, 4, 5, 6, 7].map((c) => m([0, 1, 2].map((a) => stage.bounds[c >> a & 1][a]))); };
      const inside = (view) => boxed(view).every(([x, y]) => x > -1 && x < view.width + 1 && y > -1 && y < view.height + 1), filled = (view) => {
        const [wide, high] = [0, 1].map((k) => { const r = extent(boxed(view).map((p) => p[k])); return r[1] - r[0]; });
        return Math.max(wide / view.width, high / view.height) > 0.6 || Math.max(wide, high) < 0.021 * stage.size * view.scale;       // or it is a point from this side
      };
      const visit = (what) => { app.draw(); if (stage.bounds) check(`${what}: everything is in sight and fills the view`, stage.views.every((v) => v.node.hidden || (inside(v) && filled(v))), stage.views.map((v) => `${v.spec.id} ${inside(v)} ${filled(v)}`)); };
      app.pick([]); stage.fit();
      app.clipList.forEach((entry, i) => { choose("clip", String(i)); visit(entry.label); });
      choose("clip", String(Math.max(0, app.clipList.findIndex((c) => c.poses))));
      visit("back at the first clip");
      for (const view of stage.views) { click(view.enlarge); visit(`${view.spec.title} alone`); click(view.enlarge); }
      visit("all four again");
      const [view] = stage.views, other = app.clipList.findIndex((c, i) => i !== state.clip && c.poses);
      const section = () => [...view.centre, view.scale / Math.min(view.width, view.height)].map((v) => v.toPrecision(8)).join(" ");
      view.zoom(3); const zoomed = section();
      if (other >= 0) { choose("clip", String(other)); app.draw(); check("a view somebody zoomed keeps its section", section() === zoomed, `${zoomed}, now ${section()}`); }
      const {scale} = view;
      click(view.enlarge); app.draw(); click(view.enlarge); app.draw();
      check("enlarging a zoomed view and returning changes nothing", Math.abs(view.scale / scale - 1) < 1e-6, view.scale / scale);
      stage.fit(); visit("after Fit");
      choose("clip", String(Math.max(0, app.clipList.findIndex((c) => c.poses))));
    },

    "the root can be held in place"() {
      const model = app.models.current, root = model?.data.root, first = state.clip;
      if (!$("show-follow") || !posed()) return;
      const travel = (entry) => { const clip = entry.current >= 0 && model.clip(entry.current); if (!clip?.count) return -1; const [a, b] = [0, clip.count - 1].map((s) => clip.matrix(s, root)); return Math.hypot(a[3] - b[3], a[7] - b[7], a[11] - b[11]) || 0; };
      const reach = app.clipList.map(travel), farthest = Math.max(...reach);
      choose("clip", String(reach.indexOf(farthest)));                   // only a root that moves shows whether it is held
      check("clip whose root travels farthest", true, `${app.clipName}, ${farthest}`);
      app.pick([]); $("show-follow").click(); stage.fit();
      const places = [0, app.times.length >> 1, app.times.length - 1].map((s) => { app.showSample(s); app.draw(); const m = app.clips.current.matrix(s, root); return stage.views.map((v) => v.mapper()([m[3], m[7], m[11]])).flat(); });
      check("root stays where it is in the picture", places.every((p) => p.every((v, i) => !(Math.abs(v - places[0][i]) > 0.01))), JSON.stringify(places.map((p) => p.map(Math.round))));
      $("show-follow").click(); choose("clip", String(first)); stage.fit();
    },

    "transport"() {
      const frames = [...app.times].filter((_, i) => app.onFrame[i]);    // times of the stored frames, without samples between them
      if (frames.length < 2) return;
      click($("first")); check("first", state.sample === 0);
      click($("next")); check("next frame", state.time === frames[1], state.time);
      click($("next")); check("and the next", state.time === (frames[2] ?? frames[1]), state.time);
      click($("back")); click($("back")); check("previous frame", state.sample === 0);
      click($("last")); check("last frame", state.time === frames.at(-1), state.time);
      check("time is written", $("time").textContent.startsWith(`frame ${Math.round(frames.at(-1) * data.fps)} of `) && $("time").textContent.includes(`${frames.at(-1).toFixed(4)} s`), $("time").textContent);
      press("Home"); check("key Home", state.sample === 0);
      press("ArrowRight"); press("ArrowRight"); press("ArrowLeft"); check("arrow keys", state.time === (frames.length > 2 ? frames[1] : frames[0]), state.time);
      press("Home"); press("ArrowRight", {shiftKey: true}); check("ten frames", state.time === frames[Math.min(10, frames.length - 1)], state.time);
      press("Home"); press("."); check("next sample", state.sample === 1); press(","); check("previous sample", state.sample === 0);
      press("End"); check("key End", state.sample > 0);
      choose("speed", "0.5"); check("speed", state.speed === 0.5); press("+"); check("faster", state.speed === 1 && $("speed").value === "1");
    },

    async "play and pause"() {
      if (app.duration <= 0) return;
      press("Home");
      click($("play"));
      const seen = new Set();
      for (let i = 0; i < 400 && seen.size < 4; i++) { await frame(); seen.add(state.sample); }
      check("time runs", seen.size >= 4, `${seen.size} samples`);
      check("only frames are shown while playing", [...seen].every((s) => app.onFrame[s]));
      press(" "); const {sample} = state;
      await frame(); await frame();
      check("space pauses", !state.playing && state.sample === sample && $("play").textContent === "Play");
      app.clock = app.duration; state.playing = true; app.advance(0.01); check("repeats", state.playing && state.time < app.duration / 2);
      click($("repeat")); app.clock = app.duration; app.advance(0.01); check("stops at the end without repeat", !state.playing && state.sample === app.times.length - 1);
      click($("repeat"));
      press("Home");
    },

    "parts are searched and selected"() {
      const names = app.parts.map((p) => p.name);
      if (names.length < 3) return;
      type("part-search", names.at(-1));
      const listed = app.partsPanel.list.items.filter((i) => i.part).map((i) => i.part.name);
      check("search by name", listed.includes(names.at(-1)) && listed.length <= names.length, `${listed.length} of ${names.length}`);
      type("part-search", "no part has this name"); check("nothing found is said", $("part-none").offsetHeight > 0);
      type("part-search", "");
      $("part-problems").click();
      check("only parts with problems", app.partsPanel.list.items.every((i) => !i.part || i.part.kind === "missing" || app.status.of(i.part.name).problems > 0));
      $("part-problems").click();
      $("part-list").scrollTop = 0; app.partsPanel.list.paint();
      const rows = () => [...document.querySelectorAll("#part-list .row.part")], nameOf = (row) => row.querySelector(".name").textContent;
      const [first, second] = rows().map(nameOf);
      click(rows()[0]); check("click selects", pickedNames() === first);
      click(rows()[1], {shiftKey: true}); check("shift adds", state.picked.size === 2);
      const color = app.colorOf(second);
      click(rows()[0].querySelector(".swatch")); check("the swatch removes, the other keeps its colour", pickedNames() === second && app.colorOf(second) === color);
      $("part-list").focus(); press("Home", {}, $("part-list")); press("ArrowDown", {}, $("part-list")); press("Enter", {}, $("part-list"));
      check("keyboard in the list", pickedNames() === first, pickedNames());
      app.pick(names.slice(0, 12)); app.draw(); check("more parts than colours", new Set([...state.picked.keys()].map((n) => app.colorOf(n))).size === Math.min(SLOTS + 1, state.picked.size));
      press("Escape"); check("Escape clears", state.picked.size === 0 && $("clear").disabled);
    },

    "parts are selected in the views"() {
      if (!posed()) return;
      stage.fit();
      app.draw();
      const layer = stage.layers.at(-1);
      for (const view of stage.views) {
        const at = view.projected.get(layer), it = layer.model.instances.find(({mesh, start}) => mesh.edges.length && Number.isFinite(at.x[start + mesh.edges[0]]));
        if (!it) continue;
        const [i, j] = it.mesh.edges, x = (at.x[it.start + i] + at.x[it.start + j]) / 2 / view.ratio, y = (at.y[it.start + i] + at.y[it.start + j]) / 2 / view.ratio;
        const wanted = layer.model.partsOfNode[it.node].map((p) => p.name), under = view.pick(x, y);
        check(`${view.spec.title}: the part under the pointer is found`, wanted.some((n) => under.includes(n)), wanted.join(", "));
        point(view.canvas, "pointermove", x, y, {buttons: 0}); check(`${view.spec.title}: tooltip`, !$("tip").hidden && $("tip").textContent.includes(under[0]));
        app.pick([]); stage.lastClick = null; tap(view, x, y); check(`${view.spec.title}: click selects`, pickedNames() === under[0], pickedNames());
        if (under.length > 1) { app.draw(); tap(view, x, y); check(`${view.spec.title}: second click takes the next part`, pickedNames() === under[1], pickedNames()); }
        let empty = null;
        for (let k = 0; k < 400 && !empty; k++) { const p = [10 + (k % 20) / 20 * (view.width - 20), 24 + Math.floor(k / 20) / 20 * (view.height - 40)]; if (!view.pick(...p).length) empty = p; }
        if (empty) { tap(view, ...empty); check(`${view.spec.title}: click beside the model clears`, state.picked.size === 0); }
      }
    },

    "views are moved, turned and enlarged"() {
      for (const view of stage.views) {
        const before = view.scale, box = view.canvas.getBoundingClientRect(), {title} = view.spec;
        view.canvas.dispatchEvent(new WheelEvent("wheel", {deltaY: -200, clientX: box.left + 30, clientY: box.top + 40, bubbles: true, cancelable: true}));
        check(`${title}: wheel zooms`, view.scale > before * 1.2);
        const wide = view.scale, chosen = [...state.picked.keys()].join();                             // a second finger moves from 100 to 200 pixels beside the first
        point(view.canvas, "pointerdown", 20, 60); point(view.canvas, "pointerdown", 120, 60, {pointerId: 2}); point(view.canvas, "pointermove", 220, 60, {pointerId: 2});
        point(view.canvas, "pointerup", 220, 60, {pointerId: 2}); point(view.canvas, "pointerup", 20, 60);
        check(`${title}: two fingers zoom and pick nothing`, Math.abs(view.scale / wide - 2) < 1e-6 && [...state.picked.keys()].join() === chosen, view.scale / wide);
        const old = [...view.centre, view.yaw];
        point(view.canvas, "pointerdown", 50, 50); point(view.canvas, "pointermove", 90, 60); point(view.canvas, "pointerup", 90, 60);
        check(`${title}: dragging moves or turns`, [...view.centre, view.yaw].some((v, i) => Math.abs(v - old[i]) > 1e-9) && (view.spec.id !== "free" || view.yaw !== old[3]));
        press("+", {}, view.canvas); press("a", {}, view.canvas); press("w", {}, view.canvas);
        click(view.enlarge); app.draw(); check(`${title}: alone`, stage.views.every((v) => v.node.hidden === (v !== view)));
        click(view.enlarge); check(`${title}: together again`, stage.views.every((v) => !v.node.hidden));
      }
      press("1"); check("key 1", stage.alone === stage.views[0]); press("4"); check("key 4", stage.alone === stage.views[3]); press("0"); check("key 0", stage.alone === null);
      click($("fit")); app.draw();
      if (!stage.bounds) return;
      const map = stage.views.map((v) => [v, v.mapper()]), corners = [0, 1, 2, 3, 4, 5, 6, 7].map((c) => [0, 1, 2].map((a) => stage.bounds[c >> a & 1][a]));
      check("fit shows everything", map.every(([v, m]) => corners.every((p) => { const [x, y] = m(p); return x > -1 && x < v.width + 1 && y > -1 && y < v.height + 1; })));
    },

    "switches"() {
      for (const key of ["bones", "axes", "names", "paths", "problems", "follow"]) {
        if (!$(`show-${key}`)) continue;
        const before = stage.show[key];
        $(`show-${key}`).click(); app.draw(); check(`${key} by mouse`, stage.show[key] === !before);
        press({bones: "b", axes: "x", names: "l", paths: "t", problems: "m", follow: "r"}[key]); app.draw(); check(`${key} by key`, stage.show[key] === before && $(`show-${key}`).checked === before);
      }
      const colors = [];
      for (let i = 0; i < 3; i++) { click($("theme")); app.draw(); colors.push(stage.theme.css.surface); }
      check("light and dark", new Set(colors).size === 2, colors);
      click($("help-open")); check("help opens", $("help").open && KEYS.every(([k]) => $("help").textContent.includes(k))); click($("help-close")); check("help closes", !$("help").open);
      press("?"); check("key for help", $("help").open); $("help").close();
      if ($("versions")) for (const which of ["current", "baseline", "both"]) {
        choose("versions", which); app.draw();
        check(`earlier version only where it differs: ${which}`, stage.layers.every((l) => !l.unchanged.size || (which === "both" && l.earlier)));
        check(`versions: ${which}`, stage.layers.length === (which === "both" ? ["current", "baseline"].filter((k) => app.clips[k]?.count).length : app.clips[which]?.count ? 1 : 0), stage.layers.length);
      }
    },

    "every kind of finding opens"() {
      showEverything();
      const {shown} = app.findings, chosen = new Set(every(shown, 40));
      for (const code of new Set(shown.map((r) => r.code))) chosen.add(shown.find((r) => r.code === code));
      for (const record of chosen) {
        app.findings.list.reveal(shown.indexOf(record));
        click($(`finding-list-${shown.indexOf(record)}`));
        const detail = $("finding-detail").textContent, inFile = app.clipList.some((c) => c.name === record.clip), problems = [];
        if (state.finding !== record) problems.push("another finding is open");
        if (inFile && app.clipName !== record.clip) problems.push(`clip ${app.clipName}`);
        if (inFile && record.time_s !== null) {
          const nearest = Math.min(...app.times.map((t) => Math.abs(t - record.time_s))), off = Math.abs(state.time - record.time_s);
          if (off > nearest + 1e-9) problems.push(`time ${state.time} instead of ${record.time_s}`);
          if (off > 1e-6 !== detail.includes("nearest sample")) problems.push("the page must say when it shows a neighbouring sample");
        }
        if (pickedNames() !== known(record)) problems.push(`selected ${pickedNames()}`);
        for (const text of [record.id, record.message, limitText(record), formatNumber(record.measured), record.confidence, ...record.limitations]) if (!detail.includes(text)) problems.push(`missing text: ${text}`);
        if (stray($("finding-detail")).length) problems.push(`stray text ${stray($("finding-detail"))}`);
        if (record.check === "clipping" && !detail.includes("was not verified")) problems.push("visibility is not mentioned");
        for (const mark of stage.marks) if (record.time_s !== null && record.verdict !== "PASS" && namesOf(record).includes(mark.part.name)) { app.draw(); if (!mark.active) problems.push("its mark is not active"); }
        if (problems.length) check(`finding ${record.id}`, false, problems.join("; "));
      }
      check("findings opened", true, `${chosen.size} of ${shown.length}`);
      if (shown.length > 1) { app.openFinding(shown[0]); press("n"); check("next finding", state.finding === shown[1]); press("p"); check("previous finding", state.finding === shown[0]); }
    },

    "findings are filtered"() {
      showEverything();
      const {records} = data, buttons = [...document.querySelectorAll("#finding-filters button.count")], count = () => app.findings.shown.length;
      check("all findings", count() === records.length);
      buttons.forEach((b, i) => { const n = records.filter((r) => r.verdict !== VERDICTS[i]).length; click(b); check(`without ${VERDICTS[i]}`, count() === n && b.getAttribute("aria-pressed") === "false", count()); click(b); });
      const [byClip, byCheck] = document.querySelectorAll("#finding-filters select"), select = (node, value) => { node.value = value; node.dispatchEvent(new Event("change")); };
      for (const option of [...byClip.options].slice(2)) { select(byClip, option.value); check(`clip ${option.text}`, count() === records.filter((r) => r.clip === option.value.slice(1)).length); }
      select(byClip, "now"); check("clip on screen", app.findings.shown.every((r) => r.clip === app.clipName)); select(byClip, "*");
      for (const option of [...byCheck.options].slice(1)) { select(byCheck, option.value); check(`check ${option.text}`, count() === records.filter((r) => r.check === option.value).length); }
      select(byCheck, "*");
      if (records.length) { type("finding-search", records[0].id); check("search", app.findings.shown.includes(records[0])); type("finding-search", ""); }
      if (drawable.length) { app.pick([drawable[0].name]); $("finding-picked").click(); check("selected parts only", app.findings.shown.every((r) => namesOf(r).includes(drawable[0].name))); $("finding-picked").click(); app.pick([]); }
    },

    "timeline"() {
      if (app.duration <= 0) return;
      const {timeline} = app, y = 5;
      point($("timeline"), "pointerdown", timeline.left + timeline.wide / 2, y); point($("timeline"), "pointermove", timeline.left + timeline.wide * 0.75, y); point($("timeline"), "pointerup", 0, y);
      check("dragging moves the time", Math.abs(state.time - app.duration * 0.75) <= 1.01 * (data.reductions.length ? 4 : 1) / data.fps, state.time);
      const clip = app.clipList.findIndex((c) => data.records.some((r) => r.clip === c.name && r.verdict !== "PASS" && r.time_s !== null));
      if (clip < 0) return;
      choose("clip", String(clip));
      const marker = document.querySelector("#timeline .found");
      check("findings have marks", marker);
      click(marker); check("a mark opens its finding", state.finding?.clip === app.clipName && Math.abs(state.time - state.finding.time_s) < 1e-6);
    },

    "links open a state"() {
      const {shown} = app.findings, record = shown.find((r) => r.time_s !== null), before = {...stage.show};
      app.follow(`#bones=off&axes&tab=coverage&view=side${record ? `&finding=${record.id}` : ""}`);
      check("link", !stage.show.bones && stage.show.axes && state.tab === "coverage" && stage.alone === stage.views[1] && (!record || state.finding === record));
      for (const [key, on] of Object.entries(before)) if ($(`show-${key}`)) app.setShow(key, on);
      press("0"); app.pick([]);
    },

    "tabs"() {
      const incomplete = app.clipList.findIndex((c) => app.models.current?.data.clips[c.current]?.poison.length);
      choose("clip", String(Math.max(0, incomplete >= 0 ? incomplete : app.clipList.findIndex((c) => c.poses))));
      const clip = app.clips.current, lost = (p) => p.nodes.some((n) => clip.poison.has(n) && Number.isNaN(clip.matrix(0, n)[3]));
      const moving = posed() ? drawable.filter((p) => p.nodes.some((n) => clip.movers.has(n)) && !lost(p)).slice(0, 3) : [];
      if (posed()) moving.push(...drawable.filter(lost).slice(0, 1));    // a part without poses must give a gap, not a curve
      app.pick(moving.map((p) => p.name));
      for (const tab of [...$("tabs").children].map((t) => t.dataset.tab)) {
        click(document.querySelector(`[data-tab=${tab}]`));
        const clean = () => !stray($("dock")).length && ![...$("dock").querySelectorAll("path")].some((p) => /NaN|undefined|Infinity/.test(p.getAttribute("d")));
        check(`tab ${tab}`, state.tab === tab && $("dock").textContent.trim().length > 20 && clean(), $("dock").textContent.slice(0, 80));
        const inner = $("dock").getBoundingClientRect(), outside = [...$("dock").querySelectorAll(`svg.chart, svg.wheel, canvas, p, input, select${tab === "coverage" ? ", table" : ""}`)].filter((n) => n.getBoundingClientRect().right > inner.right + 1);
        check(`tab ${tab}: nothing is cut off at the side`, !outside.length, outside.slice(0, 3).map((n) => `${n.tagName} ${n.getAttribute("class")} ${n.textContent.slice(0, 40)}`));
        for (const box of [...$("dock").querySelectorAll("select")].map((s) => s.id)) {
          const values = [...$(box).options].map((o) => o.value), initial = $(box).value;
          for (const value of every(values, 12)) { choose(box, value); check(`${tab}: ${box} ${value}`, $(box).value === value && clean()); }
          choose(box, initial);
        }
        for (const box of [...$("dock").querySelectorAll("input")].map((s) => s.id)) { $(box).click(); check(`${tab}: ${box}`, clean()); $(box).click(); }
      }
      click(document.querySelector("[data-tab=motion]"));
      if (moving.length) {
        const layers = ["current", "baseline"].filter((k) => app.clips[k]?.count).length;
        check("one curve per part and version", document.querySelectorAll("#dock .chart .curve").length >= moving.length && document.querySelectorAll("#dock .chart .curve").length <= moving.length * layers);
        const area = document.querySelector("#dock .area"), box = area.getBoundingClientRect();
        if (moving.some(lost)) check("a part without poses is written as not evaluated", $("dock").querySelector(".legend").textContent.includes("not evaluated"), $("dock").querySelector(".legend").textContent);
        click(area, {clientX: box.left + box.width / 2, clientY: box.top + 20}); check("a click on a graph moves the time", Math.abs(state.time - app.duration / 2) <= 1.01 * (data.reductions.length ? 4 : 1) / data.fps);
        area.dispatchEvent(new PointerEvent("pointermove", {clientX: box.left + 60, clientY: box.top + 20})); check("graphs have a tooltip", !$("tip").hidden && $("tip").textContent.includes("frame"));
        area.dispatchEvent(new PointerEvent("pointerleave")); check("and it goes away", $("tip").hidden);
      }
      if (moving.some(lost) && !app.clips.baseline?.count) {         // the curve of an earlier version has a scale of its own
        app.pick([moving.find(lost).name]);
        const scale = [...$("dock").querySelectorAll('.chart .grid text[text-anchor="end"]')].map((t) => t.textContent);
        check("a part without poses alone gets no scale", !scale.length && $("dock").textContent.includes("Not evaluated in this clip"), scale);
      }
      app.pick([]);
    },

    "surfaces deform"() {
      const {current} = app.clips;
      if (!posed()) return;
      const alive = current.model.instances.find(({node, mesh}) => { const w = current.weights.get(node); const r = w && mesh.deltas.length && extent(w.values); return r && r[1] - r[0] > 0.05; });
      if (!alive) return;
      const shapes = [...Array(current.count).keys()].map((s) => current.shape(s, alive)), first = shapes[0];
      check("points of a morphing surface move against each other", shapes.some((s) => s.some((v, i) => Math.abs(v - first[i]) > 1e-6)), current.model.nodes[alive.node]);
    },

    "pulses are compared within one period"() {
      const surfaces = [...new Set(app.seriesNow().filter((s) => s.check === "surfaces").map((s) => s.item))];
      app.openTab("pulses");
      for (const item of surfaces) {
        if (surfaces.length > 1) choose("pulse-group", item);
        const rows = [...pulseRows(app, item).values()].filter((r) => typeof r.period_s === "number" && typeof r.phase_deg === "number"), partners = (r) => rows.filter((o) => Math.abs(o.period_s - r.period_s) < 1e-3 * r.period_s).length;
        const dots = $("dock").querySelectorAll(".wheel .dot").length, shared = rows.filter((r) => partners(r) > 1).length;
        check(`${item}: every phase that can be compared has a dot`, dots === shared, `${dots} dots, ${shared} surfaces`);
        const mixed = [...$("dock").querySelectorAll(".phases")].filter((f) => new Set([...f.querySelectorAll(".dot")].map((d) => measuredPeriod(rows, d.getAttribute("aria-label")).toFixed(3))).size !== 1);
        check(`${item}: no wheel mixes periods`, !mixed.length, mixed.map((f) => f.textContent.slice(0, 40)));
      }
    },

    "before and after"() {
      if (!data.comparison) return check("no comparison without an earlier version", !document.querySelector("[data-tab=compare]"));
      app.openTab("compare");
      const cmp = data.comparison, first = cmp.resolved[0] ?? cmp.not_comparable[0];
      for (const key of ["new", "resolved", "unchanged", "not_comparable", "not_examined_before"]) check(`count of ${key}`, $("dock").textContent.includes(`(${cmp[key].length})`));
      if (first) { app.openFinding(app.earlierRecord(first.id), true); check("a resolved finding says that it is an old one", $("finding-detail").textContent.includes("earlier version")); }
      const row = cmp.motion?.rows.find((r) => r.frame !== null);
      if (row) { app.showDifference(row); check("a difference leads to its part and frame", pickedNames() === row.part && app.clipName === row.clip && frameOf(state.time, data.fps) === row.frame, `${row.part} ${row.frame}`); }
    },
  };

  const measuredPeriod = (rows, label) => rows.find((r) => label.startsWith(`${r.component}, `)).period_s;
  for (const [name, step] of Object.entries(steps)) {
    try { await step(); } catch (error) { check(name, false, error.stack); }
    await frame();
  }
  steps["page is inert"]();                                              // again, after everything was shown once
  report({checks, errors});
}

/** Median time in milliseconds for posing the model, for drawing all four views, and for the labels within that;
    `usable` is the time from opening the file until all scripts have run. */
function measureDrawing(app) {
  const usable = Math.round(performance.now()), {stage} = app, {count} = app.clips.current ?? {}, runs = 25, times = {pose: [], draw: [], labels: []}, {annotate} = View.prototype, {line} = Raster.prototype;
  if (!count) return report({checks: [], errors: [], timing: null});
  let labels = 0, lines = 0;
  View.prototype.annotate = function (map) { const start = performance.now(); annotate.call(this, map); labels += performance.now() - start; };
  for (let i = 0; i < runs; i++) {
    app.state.time = app.times[Math.floor(i / runs * count)];
    const start = performance.now();
    labels = 0;
    stage.pose();
    const middle = performance.now();
    stage.draw();
    times.pose.push(middle - start);
    times.draw.push(performance.now() - middle);
    times.labels.push(labels);
  }
  Raster.prototype.line = function (...values) { lines++; line.apply(this, values); };
  stage.draw();
  const median = (list) => Number([...list].sort((a, b) => a - b)[runs >> 1].toFixed(2)), sum = (list) => list.reduce((a, b) => a + b, 0);
  report({checks: [], errors: [], timing: {usable, pose: median(times.pose), draw: median(times.draw), labels: median(times.labels), first: Math.round(times.draw[0]), lines_drawn: lines,
                                           lines_stored: sum(stage.layers.flatMap((l) => l.model.instances.map((it) => it.mesh.edges.length / 2))),
                                           points: sum(stage.layers.map((l) => l.model.pointCount)), pixels: sum(stage.views.map((v) => v.canvas.width * v.canvas.height))}});
}

/** Replace the page by the result, which keeps the text that the browser prints short. */
function report(result) {
  const {data} = app, size = {title: data.title, records: data.records.length, parts: app.parts.length, clips: app.clipList.length, width: innerWidth, height: innerHeight};
  document.querySelector("style").remove();
  document.body.replaceChildren(el("pre", {id: "selftest-result"}, JSON.stringify({...result, page: size})));
}
