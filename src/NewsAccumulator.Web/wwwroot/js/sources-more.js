// Who owns what: owners with many outlets list the first ten; "Show N more outlets" reveals the rest.
// The extra rows are hidden by CSS only when JavaScript runs (html.js), so without it every outlet shows.
for (const button of document.querySelectorAll("[data-show-more]")) {
  const table = document.getElementById(button.dataset.showMore);
  if (!table) continue;
  button.hidden = false;
  button.addEventListener("click", () => {
    const open = table.classList.toggle("expanded");
    button.setAttribute("aria-expanded", String(open));
    button.textContent = open ? button.dataset.less : button.dataset.more;
    // Folding the list back up: keep the button in view rather than leaving the reader far down the page.
    if (!open) button.scrollIntoView({ block: "nearest" });
  });
}
