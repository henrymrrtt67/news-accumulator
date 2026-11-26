// First start: the front page has no stories until the first feed poll finishes. Ask the server every few
// seconds and reload once articles have arrived, so the reader doesn't have to refresh by hand.
(() => {
  const box = document.querySelector("[data-wait-for-stories]");
  if (!box) return;
  const url = box.dataset.statusUrl;
  const started = Date.now();
  const giveUpAfter = 10 * 60 * 1000; // a stuck poll shouldn't keep a background tab busy forever

  async function check() {
    try {
      const res = await fetch(url, { cache: "no-store", headers: { Accept: "application/json" } });
      if (res.ok && (await res.json()).articles > 0) {
        location.reload();
        return;
      }
    } catch { /* server restarting or offline: try again */ }
    if (Date.now() - started < giveUpAfter) setTimeout(check, 4000);
  }
  setTimeout(check, 4000);
})();
