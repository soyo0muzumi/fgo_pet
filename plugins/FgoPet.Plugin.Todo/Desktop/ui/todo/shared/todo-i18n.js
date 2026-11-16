(() => {
 "use strict";
 const dict = {
  "todo.today":"今日待办", "todo.todayTasks":"今日待办事项", "todo.remember":"记下一件事…", "todo.add":"添加",
  "todo.viewAll":"查看全部待办", "todo.empty":"今天还没有待办，按自己的节奏来就好。",
  "todo.reason.inProgress":"进行中", "todo.reason.dueToday":"今日到期", "todo.reason.overdue":"已逾期", "todo.reason.addedToday":"今日新增",
  "todo.complete":"完成 {title}", "todo.steps":"步骤 {completed}/{total}", "todo.confirm":"确认完成 {title}",
  "todo.incomplete":"还有未完成的步骤，仍要完成吗？", "todo.cancel":"取消", "todo.completeAnyway":"仍要完成",
  "todo.completeFailed":"无法完成，请刷新后重试。", "todo.changed":"该待办已变化，请刷新后核对。",
  "todo.readFailed":"读取待办失败，请关闭后重试。", "todo.updated":"待办已更新。",
  "todo.openInApp":"请在 FGO Pet 中打开此页面。", "todo.titleRequired":"请先输入待办标题。", "todo.addFailed":"添加失败，请检查标题后重试。",
  "todo.workspaceUnavailable":"无法打开待办工作区。"
 };
 const t = (key, values = {}) => (dict[key] || key).replace(/\{(\w+)\}/g, (_, name) => String(values[name] ?? ""));
 window.MarginTodoI18n = { t };
 document.querySelectorAll("[data-i18n]").forEach(node => node.textContent = t(node.dataset.i18n));
 for (const attribute of ["aria-label", "placeholder"])
  document.querySelectorAll(`[data-i18n-${attribute}]`).forEach(node => node.setAttribute(attribute, t(node.getAttribute(`data-i18n-${attribute}`))));
})();
