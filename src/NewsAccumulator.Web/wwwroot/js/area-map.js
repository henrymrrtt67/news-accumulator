// Area map: click a state (on the map or in the list) to zoom in, then pick one of its areas to see news from
// there first. "← Australia" (or Escape) zooms back out. Picking an area goes through /near, like near-me.js.
(() => {
  const root = document.querySelector("[data-area-map]");
  if (!root) return;

  const svg = root.querySelector("[data-map-svg]");
  const tip = root.querySelector("[data-map-tip]");
  const states = [...svg.querySelectorAll("path.state")];
  const full = svg.viewBox.baseVal;
  const national = [full.x, full.y, full.width, full.height];
  const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)");
  const currentStates = (root.dataset.currentStates || "").split(" ").filter(Boolean);

  let view = national.slice();
  let active = null; // state code when zoomed in
  let frame = 0;

  // Which states have areas to pick (the list's buttons are disabled for the others).
  const pickable = new Set(
    [...root.querySelectorAll(".state-button[data-state-target]")].filter((b) => !b.disabled).map((b) => b.dataset.stateTarget)
  );

  for (const path of states) {
    const code = path.dataset.state;
    path.classList.toggle("current", currentStates.includes(code));
    path.classList.toggle("empty", !pickable.has(code));
    const title = document.createElementNS("http://www.w3.org/2000/svg", "title");
    title.textContent = pickable.has(code) ? path.dataset.name : `${path.dataset.name}: no local outlets yet`;
    path.append(title);
  }

  // The state's box, padded and at least a minimum size (the ACT alone would fill the map).
  const boxFor = (code) => {
    const path = states.find((p) => p.dataset.state === code);
    let [x1, y1, x2, y2] = path.dataset.bbox.split(" ").map(Number);
    const minSize = 150;
    const pad = 0.08;
    let w = x2 - x1, h = y2 - y1;
    const cx = x1 + w / 2, cy = y1 + h / 2;
    w = Math.max(w * (1 + 2 * pad), minSize);
    h = Math.max(h * (1 + 2 * pad), minSize);
    return [cx - w / 2, cy - h / 2, w, h];
  };

  const setView = (v) => {
    view = v;
    svg.setAttribute("viewBox", v.map((n) => n.toFixed(2)).join(" "));
    // Keep dots and outlines the same size on screen at every zoom.
    const unitsPerPx = Math.max(v[2] / svg.clientWidth, v[3] / svg.clientHeight) || 1;
    svg.style.setProperty("--u", unitsPerPx);
  };

  const animateTo = (target, done) => {
    cancelAnimationFrame(frame);
    if (reduceMotion.matches) {
      setView(target);
      done?.();
      return;
    }
    const from = view.slice();
    const start = performance.now();
    const duration = 450;
    const ease = (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);
    const step = (now) => {
      const t = Math.min(1, (now - start) / duration);
      const k = ease(t);
      setView(from.map((f, i) => f + (target[i] - f) * k));
      if (t < 1) frame = requestAnimationFrame(step);
      else done?.();
    };
    frame = requestAnimationFrame(step);
  };

  const showPanel = (code) => {
    for (const p of root.querySelectorAll("[data-panel]")) p.hidden = p.dataset.panel !== code;
  };

  const zoomTo = (code) => {
    if (!pickable.has(code)) return;
    // A state with only one area (the ACT: Canberra & region) has nothing to choose between: pick that area now.
    const single = root.querySelector(`.state-button[data-single][data-state-target="${code}"]`);
    if (single) {
      location.replace(single.getAttribute("href"));
      return;
    }
    active = code;
    root.classList.add("zoomed");
    for (const p of states) p.classList.toggle("active", p.dataset.state === code);
    for (const g of svg.querySelectorAll("[data-regions]")) g.toggleAttribute("hidden", g.dataset.regions !== code); // SVG elements have no .hidden property
    showPanel(code);
    hideTip();
    animateTo(boxFor(code));
    root.querySelector(`[data-panel="${code}"] [data-map-back]`)?.focus({ preventScroll: true });
  };

  const zoomOut = () => {
    if (!active) return;
    const was = active;
    active = null;
    root.classList.remove("zoomed");
    for (const p of states) p.classList.remove("active");
    for (const g of svg.querySelectorAll("[data-regions]")) g.setAttribute("hidden", "");
    showPanel("national");
    hideTip();
    animateTo(national);
    root.querySelector(`.state-button[data-state-target="${was}"]`)?.focus({ preventScroll: true });
  };

  // Clicking a state zooms to it; when zoomed in, clicking a neighbour moves across to that state.
  svg.addEventListener("click", (e) => {
    const target = e.target.closest("[data-state], [data-state-target]");
    if (!target || e.target.closest(".region-dot")) return;
    const code = target.dataset.state || target.dataset.stateTarget;
    if (code !== active) zoomTo(code);
  });
  // Single-area states' buttons are links to that area (handled with the other area links below).
  for (const b of root.querySelectorAll("button.state-button")) b.addEventListener("click", () => zoomTo(b.dataset.stateTarget));
  for (const b of root.querySelectorAll("[data-map-back]")) b.addEventListener("click", zoomOut);
  root.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && active) {
      e.preventDefault();
      zoomOut();
    }
  });

  // Picking an area: replace() so the pick doesn't add a history entry (as near-me.js does).
  root.addEventListener("click", (e) => {
    const link = e.target.closest("a[data-region]");
    if (!link || e.ctrlKey || e.metaKey || e.shiftKey || e.button !== 0) return;
    e.preventDefault();
    location.replace(link.getAttribute("href") || link.getAttribute("xlink:href"));
  });

  // Hovering a dot or a list item highlights both, with the area's name next to the dot.
  const linked = (name) => root.querySelectorAll(`[data-region="${CSS.escape(name)}"]`);
  function hideTip() {
    tip.hidden = true;
    for (const el of root.querySelectorAll("[data-region].hover")) el.classList.remove("hover");
  }
  const showTip = (name) => {
    hideTip();
    if (!active) return;
    for (const el of linked(name)) el.classList.add("hover");
    const dot = svg.querySelector(`[data-regions="${active}"] [data-region="${CSS.escape(name)}"] circle`);
    if (!dot) return;
    const r = dot.getBoundingClientRect(), box = root.querySelector(".area-map-canvas").getBoundingClientRect();
    tip.textContent = name;
    tip.style.left = `${r.left - box.left + r.width / 2}px`;
    tip.style.top = `${r.top - box.top}px`;
    tip.hidden = false;
  };
  for (const el of root.querySelectorAll("[data-region]")) {
    el.addEventListener("mouseenter", () => showTip(el.dataset.region));
    el.addEventListener("focus", () => showTip(el.dataset.region));
    el.addEventListener("mouseleave", hideTip);
    el.addEventListener("blur", hideTip);
  }

  // Dot sizes depend on the map's size on screen.
  new ResizeObserver(() => setView(view)).observe(svg);
  setView(view);
})();
