/* Small helpers to build the page. Text always becomes a text node: names come from untrusted files. */

const $ = (id) => document.getElementById(id);
const SVG_SPACE = $("icons").namespaceURI;

function fill(node, attributes, children) {
  for (const [name, value] of Object.entries(attributes)) {
    if (value === null || value === undefined || value === false) continue;
    if (name.startsWith("on")) node.addEventListener(name.slice(2), value);
    else node.setAttribute(name, value === true ? "" : value);
  }
  put(node, children);
  return node;
}

/** Replaces the content of an element. null, undefined and false stand for "nothing here". */
function put(node, ...children) {
  node.replaceChildren(...children.flat(4).filter((c) => c !== null && c !== undefined && c !== false));
}

const el = (tag, attributes = {}, ...children) => fill(document.createElement(tag), attributes, children);
const svg = (tag, attributes = {}, ...children) => fill(document.createElementNS(SVG_SPACE, tag), attributes, children);
const button = (label, onclick, attributes = {}) => el("button", {type: "button", onclick, ...attributes}, label);

function choice(options, value, onchange, attributes = {}) {
  const node = el("select", {onchange: () => onchange(node.value), ...attributes},
                  options.map(([key, label, disabled]) => el("option", {value: key, disabled}, label)));
  node.value = value;
  return node;
}

function toggle(label, checked, onchange, attributes = {}) {
  const box = el("input", {type: "checkbox", onchange: () => onchange(box.checked), ...attributes});
  box.checked = checked;
  return el("label", {class: "toggle"}, box, label);
}

// ------------------------------------------------------------------ verdict marks: a shape and a sign each
const VERDICT_MARKS = {
  FAIL: ["M5 1h6l4 4v6l-4 4H5l-4-4V5z", "M5.3 5.3l5.4 5.4M10.7 5.3l-5.4 5.4"],
  WARN: ["M8 1.2L15.4 14.6H.6z", "M8 6v4.2M8 12.4v.1"],
  UNKNOWN: ["M8 .5L15.5 8 8 15.5 .5 8z", "M6.2 6.3a1.9 1.9 0 1 1 2.8 1.7c-.7.4-1 .8-1 1.6M8 11.8v.1"],
  UNSUPPORTED: ["M1.3 1.3h13.4v13.4H1.3z", "M4.4 11.6l7.2-7.2"],
  PASS: ["M8 1.4a6.6 6.6 0 1 0 0 13.2a6.6 6.6 0 1 0 0-13.2z", "M4.9 8.3l2.2 2.2 4-4.4"],
  NONE: ["M8 1.4a6.6 6.6 0 1 0 0 13.2a6.6 6.6 0 1 0 0-13.2z", "M5.4 8h5.2"],
};
const NOT_EXAMINED = "not examined";

/** The mark of a verdict; null gives the dashed ring that means "never examined". */
function verdictMark(verdict, title = verdict ?? NOT_EXAMINED) {
  const [outline, sign] = VERDICT_MARKS[verdict ?? "NONE"];
  return svg("svg", {class: `mark ${verdict ?? "NONE"}`, viewBox: "0 0 16 16", role: "img", "aria-label": title},
             svg("title", {}, title), svg("path", {class: "outline", d: outline}), svg("path", {class: "sign", d: sign}));
}

const verdictLabel = (verdict) => el("span", {class: "verdict"}, verdictMark(verdict), verdict ?? NOT_EXAMINED);

/** The same mark on a canvas, centred at x, y. */
function drawVerdictMark(context, verdict, x, y, size, theme) {
  const [outline, sign] = drawVerdictMark.paths[verdict];
  context.save();
  context.translate(x - size / 2, y - size / 2);
  context.scale(size / 16, size / 16);
  context.lineWidth = 3;
  context.strokeStyle = theme.css.surface;
  context.stroke(outline);
  context.fillStyle = theme.css[verdict];
  context.fill(outline);
  context.lineWidth = 2;
  context.lineCap = "round";
  context.strokeStyle = verdict === "WARN" ? "#191919" : "#ffffff";
  context.stroke(sign);
  context.restore();
}

drawVerdictMark.paths = Object.fromEntries(Object.entries(VERDICT_MARKS).map(([v, parts]) => [v, parts.map((d) => new Path2D(d))]));

// ------------------------------------------------------------------ colours of the current theme
const SLOTS = 8;                                                         // distinguishable colours for selected parts

/** Reads the colours of the style sheet, as text for the canvas API and as numbers for the raster. */
function readTheme() {
  const style = getComputedStyle(document.documentElement), css = {}, rgb = {}, read = (name) => style.getPropertyValue(name).trim();
  const names = {surface: "--surface", ink: "--ink", soft: "--ink-soft", grid: "--grid", axis: "--axis", earlier: "--earlier",
                 FAIL: "--fail", WARN: "--warn", UNKNOWN: "--unknown", UNSUPPORTED: "--unsupported", PASS: "--pass",
                 x: "--axis-x", y: "--axis-y", z: "--axis-z", other: "--slot-other"};
  for (let i = 0; i < SLOTS; i++) names[i] = `--slot-${i + 1}`;
  for (const [key, name] of Object.entries(names)) { css[key] = read(name); rgb[key] = numbersOf(css[key]); }
  rgb.WARN = numbersOf(read("--warn-line"));                             // thin yellow lines would hardly be visible on white
  return {css, rgb, ramp: ["--ramp-1", "--ramp-2", "--ramp-3"].map((name) => numbersOf(read(name)))};
}

/** "#rrggbb" as three numbers. */
const numbersOf = (color) => [1, 3, 5].map((at) => parseInt(color.slice(at, at + 2), 16));

const slotKey = (slot) => (slot < SLOTS ? slot : "other");

// ------------------------------------------------------------------ tooltip
const tip = {
  /** Shows rows of [strong text, normal text] next to a point of the window. */
  show(x, y, ...rows) {
    const box = $("tip");
    put(box, rows.map(([strong, text = ""]) => el("div", {}, el("strong", {}, strong), " ", text)));
    box.hidden = false;
    const {width, height} = box.getBoundingClientRect();
    box.style.left = `${Math.max(4, Math.min(x + 14, innerWidth - width - 6))}px`;
    box.style.top = `${y + 18 + height > innerHeight ? Math.max(4, y - height - 10) : y + 18}px`;
  },
  hide() { $("tip").hidden = true; },
};

/** Text for screen readers when something changed that is only visible elsewhere. */
function announce(text) { $("live").textContent = text; }

/** A table. Cells are texts, numbers or elements. Long tables are cut, and say so. */
function table(columns, rows, limit = 400) {
  const cell = (c) => el("td", {class: typeof c === "number" ? "number" : null}, typeof c === "number" ? formatNumber(c) : c);
  const body = el("tbody", {}, rows.slice(0, limit).map((r) => (r instanceof Node ? r : el("tr", {}, r.map(cell)))));
  const node = el("table", {}, el("thead", {}, el("tr", {}, columns.map((c) => el("th", {scope: "col"}, c)))), body);
  if (rows.length <= limit) return node;
  const more = button(`Show all ${rows.length} rows (${limit} are shown)`, () => {
    body.append(...rows.slice(limit).map((r) => (r instanceof Node ? r : el("tr", {}, r.map(cell)))));
    more.remove();
  });
  return el("div", {}, node, more);
}
