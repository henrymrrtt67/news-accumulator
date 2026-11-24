// Builds the state outlines for the front page's area map (Views/Shared/_AustraliaMapPaths.cshtml).
//
// Source: Natural Earth 1:50m admin-1 states and provinces (public domain, https://www.naturalearthdata.com).
// The output is committed, so building the app never needs the network. Re-run only to change the outlines:
//
//   node scripts/build-au-map.mjs                       (downloads the data)
//   node scripts/build-au-map.mjs path/to/file.geojson  (uses a local copy)
//
// The projection here must match Services/MapProjection.cs (a test checks the two agree).
import { readFile, writeFile } from "node:fs/promises";
import { fileURLToPath } from "node:url";
import path from "node:path";

const SOURCE = "https://raw.githubusercontent.com/nvkelso/natural-earth-vector/master/geojson/ne_50m_admin_1_states_provinces.geojson";
const OUT = path.join(path.dirname(fileURLToPath(import.meta.url)), "..", "src", "NewsAccumulator.Web", "Views", "Shared", "_AustraliaMapPaths.cshtml");

// --- Projection (keep in step with MapProjection.cs) ---
const MIN_LON = 112.5, MAX_LON = 154.5, MAX_LAT = -9.5, MIN_LAT = -44.0;
const WIDTH = 1000;
const LON_FACTOR = Math.cos((27 * Math.PI) / 180);
const SCALE = WIDTH / ((MAX_LON - MIN_LON) * LON_FACTOR);
const HEIGHT = Math.round((MAX_LAT - MIN_LAT) * SCALE);
const project = ([lon, lat]) => [(lon - MIN_LON) * LON_FACTOR * SCALE, (MAX_LAT - lat) * SCALE];

// Natural Earth postal codes → ours. Jervis Bay Territory is drawn as part of NSW, which surrounds it.
const STATES = {
  "AU-WA": ["WA", "Western Australia"],
  "AU-NT": ["NT", "Northern Territory"],
  "AU-SA": ["SA", "South Australia"],
  "AU-QLD": ["QLD", "Queensland"],
  "AU-NSW": ["NSW", "New South Wales"],
  "AU-ACT": ["ACT", "Australian Capital Territory"],
  "AU-VIC": ["VIC", "Victoria"],
  "AU-TAS": ["TAS", "Tasmania"],
  "AU-X02~": ["NSW", "New South Wales"],
};

const TOLERANCE = 0.5;   // simplification, in map units (the map is 1000 wide)
const MIN_AREA = 12;     // islands smaller than this (map units²) are left out; ACT and Jervis Bay are always kept

const ringArea = (ring) => Math.abs(ring.reduce((a, [x1, y1], i) => {
  const [x2, y2] = ring[(i + 1) % ring.length];
  return a + x1 * y2 - x2 * y1;
}, 0)) / 2;

function simplify(points, tol) {
  if (points.length < 4) return points;
  const keep = new Uint8Array(points.length);
  keep[0] = keep[points.length - 1] = 1;
  const stack = [[0, points.length - 1]];
  while (stack.length) {
    const [a, b] = stack.pop();
    const [ax, ay] = points[a], [bx, by] = points[b];
    const dx = bx - ax, dy = by - ay, len = Math.hypot(dx, dy);
    let max = 0, idx = -1;
    for (let i = a + 1; i < b; i++) {
      const [px, py] = points[i];
      // Distance from the line a–b (or from a, when a and b are the same point, as at the ends of a ring).
      const d = len === 0 ? Math.hypot(px - ax, py - ay) : Math.abs(dy * px - dx * py + bx * ay - by * ax) / len;
      if (d > max) { max = d; idx = i; }
    }
    if (max > tol) { keep[idx] = 1; stack.push([a, idx], [idx, b]); }
  }
  return points.filter((_, i) => keep[i]);
}

const fmt = (n) => (Math.round(n * 10) / 10).toString();

const raw = process.argv[2] ? await readFile(process.argv[2], "utf8") : await (await fetch(SOURCE)).text();
const features = JSON.parse(raw).features.filter((f) => f.properties.adm0_a3 === "AUS");

const byState = new Map();
for (const f of features) {
  const entry = STATES[f.properties.iso_3166_2];
  if (!entry) continue;
  const [code, name] = entry;
  const polys = f.geometry.type === "Polygon" ? [f.geometry.coordinates] : f.geometry.coordinates;
  const always = code === "ACT" || f.properties.iso_3166_2 === "AU-X02~";
  const state = byState.get(code) ?? { code, name, rings: [] };
  // Natural Earth's label point for the state (not Jervis Bay's, which is drawn as part of NSW).
  if (!always || code === "ACT") state.label = project([f.properties.longitude, f.properties.latitude]);
  for (const poly of polys) {
    const outer = poly[0].map(project);
    if (!always && ringArea(outer) < MIN_AREA) continue;
    const simple = simplify(outer, always ? 0.2 : TOLERANCE);
    if (simple.length >= 4) state.rings.push(simple);
  }
  byState.set(code, state);
}

const order = ["WA", "NT", "SA", "QLD", "NSW", "VIC", "TAS", "ACT"]; // ACT last so it's drawn over NSW
const lines = [], labels = [];
for (const code of order) {
  const s = byState.get(code);
  if (!s) throw new Error(`No outline for ${code}`);
  const xs = s.rings.flat().map((p) => p[0]), ys = s.rings.flat().map((p) => p[1]);
  const bbox = [Math.min(...xs), Math.min(...ys), Math.max(...xs), Math.max(...ys)].map(fmt).join(" ");
  const d = s.rings.map((r) => "M" + r.map(([x, y]) => `${fmt(x)} ${fmt(y)}`).join("L") + "Z").join("");
  lines.push(`<path class="state" data-state="${code}" data-name="${s.name}" data-bbox="${bbox}" d="${d}" />`);
  // ACT is too small for a label inside it; the map partial draws a callout for it instead.
  if (code !== "ACT") labels.push(`<text class="state-label" data-label-for="${code}" x="${fmt(s.label[0])}" y="${fmt(s.label[1])}">${code}</text>`);
}

const out = `@* Generated by scripts/build-au-map.mjs from Natural Earth (public domain). Don't edit by hand. *@
@* viewBox 0 0 ${WIDTH} ${HEIGHT} *@
<g class="states">
${lines.join("\n")}
</g>
<g class="state-labels" aria-hidden="true">
${labels.join("\n")}
</g>
`;
await writeFile(OUT, out);
console.log(`Wrote ${OUT} (${(out.length / 1024).toFixed(1)} KB, viewBox 0 0 ${WIDTH} ${HEIGHT}, scale ${SCALE.toFixed(4)})`);
