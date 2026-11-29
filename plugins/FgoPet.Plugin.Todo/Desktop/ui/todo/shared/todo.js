import { mountTodoPeek } from "./react/todo-astryx.js";

function boot() {
  const root = document.getElementById("peek-root");
  if (root) mountTodoPeek(root);
}

if (document.readyState === "loading") {
  document.addEventListener("DOMContentLoaded", boot, { once: true });
} else {
  boot();
}
