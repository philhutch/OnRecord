// OnRecord resume page: shows the "Print / Save as PDF" button (hidden without JavaScript) and wires it up.
document.querySelectorAll("[data-print]").forEach((button) => {
  button.hidden = false;
  button.addEventListener("click", () => window.print());
});
