// Owner picker: ticking or unticking an owner applies the filter straight away. The page reloads, so the
// menu is reopened afterwards with focus back on the same owner, letting the reader keep picking.
// Clicking elsewhere or pressing Escape closes it. Without JavaScript, the menu's Go button applies.
(() => {
  const picker = document.querySelector("[data-owner-picker]");
  if (!picker) return;
  const reopenKey = "owner-picker-reopen";

  picker.querySelectorAll("[data-owner-option]").forEach((box) =>
    box.addEventListener("change", () => {
      sessionStorage.setItem(reopenKey, box.value);
      box.form.submit();
    })
  );

  // Reopen after an owner was just toggled.
  const reopenFor = sessionStorage.getItem(reopenKey);
  if (reopenFor !== null) {
    sessionStorage.removeItem(reopenKey);
    picker.open = true;
    picker.querySelector(`[data-owner-option][value="${CSS.escape(reopenFor)}"]`)?.focus();
  }

  document.addEventListener("click", (e) => {
    if (picker.open && !picker.contains(e.target)) picker.open = false;
  });
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape" && picker.open) {
      picker.open = false;
      picker.querySelector("summary")?.focus();
    }
  });
})();
