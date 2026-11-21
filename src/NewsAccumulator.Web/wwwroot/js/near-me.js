// Near me: on page load, ask the browser for the reader's location and, if it's found, promote the
// stories closest to them. The position is rounded to about 10 km and sent to /near, which keeps it in
// a cookie for this site only. If the location can't be found, the feed keeps its usual order; the
// reader can still pick an area. A picked area, or turning near-me off, is never overridden.
(() => {
  const bar = document.querySelector("[data-near]");
  if (!bar) return;

  const mode = bar.dataset.nearMode; // none | auto | manual | off
  const returnUrl = bar.dataset.return || "/";
  const msg = bar.querySelector("[data-near-msg]");

  // replace(): updating the location shouldn't add a history entry.
  const go = (params) =>
    location.replace(`/near?${new URLSearchParams({ ...params, returnUrl })}`);

  // Picking an area applies it straight away (the form also works without JavaScript).
  bar.querySelector("[data-near-pick]")?.addEventListener("change", (e) => {
    if (e.target.value) go({ at: e.target.value, mode: "manual" });
  });

  // Only detect when nothing is stored yet, or to refresh an earlier detection.
  if (mode !== "none" && mode !== "auto") return;

  const unavailable = (text) => {
    if (mode === "auto") {
      // The location we used before can't be found any more: stop promoting rather than use a stale one.
      go({});
    } else {
      msg.textContent = text;
    }
  };

  // Browsers only share location with secure pages (https, or localhost).
  if (!("geolocation" in navigator) || !window.isSecureContext) {
    if (mode === "none") msg.textContent = "Your location isn't available on this page, so stories are in the usual order.";
    return;
  }

  // Refresh a detected location at most once per browser session, so a page can't keep reloading.
  if (mode === "auto" && sessionStorage.getItem("near-checked")) return;
  sessionStorage.setItem("near-checked", "1");

  navigator.geolocation.getCurrentPosition(
    (pos) => {
      const lat = pos.coords.latitude, lon = pos.coords.longitude;
      if (mode === "auto") {
        // Only update if the reader has moved more than the ~10 km the stored point is rounded to.
        const [curLat, curLon] = (bar.dataset.nearPoint || "").split(":").map(Number);
        if (Math.abs(lat - curLat) < 0.15 && Math.abs(lon - curLon) < 0.15) return;
      }
      go({ at: `${lat.toFixed(1)}:${lon.toFixed(1)}`, mode: "auto" });
    },
    (err) =>
      err.code === err.PERMISSION_DENIED
        ? unavailable("Location access is blocked, so stories are in the usual order.")
        : mode === "none" && (msg.textContent = "We couldn't find your location, so stories are in the usual order."),
    { enableHighAccuracy: false, timeout: 10000, maximumAge: 10 * 60 * 1000 }
  );
})();
