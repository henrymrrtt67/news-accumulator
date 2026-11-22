// Filter transitions: keep the scroll position when a filter, tab or search reloads the front page,
// so the story cards animate in place (see "Filter transitions" in site.css) rather than the page
// jumping back to the top. Loaded in <head> with blocking="render" so the position is restored before
// the new page is first shown. Uses pageswap/pagereveal, which come with view-transition support;
// other browsers simply load the page at the top as before.
(() => {
  const key = "front-page-scroll";
  const isFrontPage = (url) => new URL(url, location.href).pathname === "/";

  addEventListener("pageswap", (e) => {
    const to = e.activation?.entry?.url;
    if (to && isFrontPage(location.href) && isFrontPage(to)) {
      sessionStorage.setItem(key, String(scrollY));
    }
  });

  addEventListener("pagereveal", () => {
    const y = sessionStorage.getItem(key);
    if (y === null) return;
    sessionStorage.removeItem(key);
    if (isFrontPage(location.href)) scrollTo(0, Number(y));
  });
})();
