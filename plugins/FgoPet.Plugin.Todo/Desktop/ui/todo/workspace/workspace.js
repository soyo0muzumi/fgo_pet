import { mountTodoWorkspace } from "../shared/react/todo-astryx.js";

function boot() {
  const root = document.getElementById("workspace-root");
  if (root) mountTodoWorkspace(root);
}

if (document.readyState === "loading") {
  document.addEventListener("DOMContentLoaded", boot, { once: true });
} else {
  boot();
}
