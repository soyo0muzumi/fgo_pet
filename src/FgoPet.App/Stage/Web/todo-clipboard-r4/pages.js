"use strict";
const localDay=(offset=0)=>{
  const d=new Date();d.setDate(d.getDate()+offset);
  return [d.getFullYear(),String(d.getMonth()+1).padStart(2,"0"),String(d.getDate()).padStart(2,"0")].join("-");
};
const todayKey=()=>localDay();
const groupNames={deadline:"期限",today:"今日",completed:"已完成"};
const priorities=["普通","重要","紧急"];
function blank(){return {title:"",due:"",priority:"普通",description:"",steps:[]}}
const items=[];
const byId=id=>items.find(x=>x.id===id);
const isToday=x=>{const t=todayKey();return x.status!=="Completed"&&(x.status==="Active"||(x.due?x.due<=t:x.created===t));};
const byDue=(a,b)=>a.due.localeCompare(b.due)||a.id.localeCompare(b.id);
function sections(group){
  const t=todayKey(),open=items.filter(x=>x.status!=="Completed");
  if(group==="completed")return [["已完成",items.filter(x=>x.status==="Completed").sort((a,b)=>b.completedAt-a.completedAt)]];
  if(group==="today")return [["今日聚焦",open.filter(isToday).sort((a,b)=>Number(b.status==="Active")-Number(a.status==="Active")||byDue(a,b))]];
  return [["已逾期",open.filter(x=>x.due&&x.due<t).sort(byDue)],["将到期",open.filter(x=>x.due&&x.due>=t).sort(byDue)],["无期限",open.filter(x=>!x.due)]];
}
function formatReminderShort(utc){
  const d=new Date(utc);
  if(!Number.isFinite(+d))return "";
  const pad=n=>String(n).padStart(2,"0");
  return `${pad(d.getMonth()+1)}/${pad(d.getDate())} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}
function taskRow(x){
  const t=todayKey(),done=x.status==="Completed",active=x.status==="Active",over=x.due&&x.due<t&&!done;
  const mark='<svg class="check-ink" viewBox="0 0 24 24" aria-hidden="true"><path pathLength="1" d="m5 12 5 5 9-11"/></svg>';
  const meta=[];
  if(x.steps.length)meta.push(`${x.steps.filter(v=>v.done).length}/${x.steps.length} 步`);
  if(x.steps.length||x.priority!=="普通")meta.push(`${x.priority}优先级`);
  if(x.remindAtUtc&&!done){const label=formatReminderShort(x.remindAtUtc);if(label)meta.push(`⏰ ${label}`);}
  return `<div class="task ${done?"complete":""}" data-item="${esc(x.id)}">${button("complete","","round "+(done?"done":""),`aria-label="${done?"重新打开":"完成"}：${esc(x.title)}" aria-pressed="${done}" data-id="${esc(x.id)}"`).replace("</button>",mark+"</button>")}
  <div class="task-body">${button("edit",x.title,"title",`data-id="${esc(x.id)}"`)}${active?'<span class="active-stamp">进行中</span>':""}
  ${meta.length?`<small>${esc(meta.join(" · "))}</small>`:""}</div>
  ${!done&&!active?button("focus-task","专注这项","focus-task",`data-id="${esc(x.id)}"`):""}
  <span class="due ${over?"overdue":""}">${done?"可重新打开":x.due?(over?"已逾期 · ":"")+x.due.slice(5).replace("-"," / "):"无期限"}</span></div>`;
}
function listHTML(group){
  const populated=sections(group).filter(([,rows])=>rows.length);
  if(!populated.length)return '<p class="empty">暂无待办</p>';
  return populated.map(([name,rows])=>`<section><h2 class="group-title ${name==="已逾期"?"overdue":""}">${name}　${rows.length}</h2>${rows.map(taskRow).join("")}</section>`).join("");
}
function snapshot(x){
  return `<dl>${[["标题",x.title],["期限 / 优先级",(x.due||"无期限")+" / "+x.priority],["备注",x.description||"无"],["子步骤",x.steps.map(s=>(s.done?"✓ ":"· ")+s.title).join("\n")||"无"],["状态",({Active:"进行中",Planned:"待办",Completed:"已完成"})[x.status]]].map(([k,v])=>`<dt>${k}</dt><dd>${esc(v)}</dd>`).join("")}</dl>`;
}
function conflictHTML(){
  const remote=byId(edit.id);
  if(!remote)return `<aside class="compare"><h3>待办已删除</h3><p>远端已无此任务，本地草稿仍可查阅。</p></aside>`;
  return `<aside class="compare"><h3>版本已变化 · 核对后保存</h3><div class="columns"><section><b>最新远端 · v${esc(remote.version)}</b>${snapshot(remote)}</section><section><b>本地草稿 · v${esc(edit.version)}</b>${snapshot(edit)}</section></div><div class="actions">${button("reload","载入最新版本")}${button("keep","核对后保留草稿保存","primary",remote.status!=="Planned"?"disabled":"")}</div></aside>`;
}
function editorHTML(){
  const lock=edit.status&&edit.status!=="Planned";
  return `<div class="editor">${conflict()?conflictHTML():""}${lock?`<p class="protected">${edit.status==="Active"?"进行中 · 此任务受保护，暂时无法改写、删除或完成。":"已完成 · 请先重新打开再编辑。"}</p>`:""}
  <fieldset ${lock?"disabled":""}><label>任务标题<input class="title-input" data-field="title" maxlength="500" value="${esc(edit.title)}" placeholder="写下想做的事"></label>
  <div class="pair"><div><label>截止日期 <input type="date" data-field="due" value="${esc(edit.due)}"></label><div class="choices">${["今天","明天","本周","清除"].map((n,i)=>button("due",n,"","data-i="+i)).join("")}</div></div>
  <div><span class="field-caption">优先级</span><div class="choices">${priorities.map(n=>button("priority",n,"",`data-value="${n}" aria-pressed="${edit.priority===n}"`)).join("")}</div></div></div>
  <label>备注<textarea data-field="description" rows="2" placeholder="补充细节或想法…">${esc(edit.description)}</textarea></label>
  ${!lock ? `<div class="todo-reminder">
    <label>本机提醒 <input type="datetime-local" id="todo-reminder-at" value="${esc(reminderDraft)}"></label>
    ${edit.id ? button("reminder-save", "设置提醒") + button("reminder-clear", "取消提醒") : "<small>写好后自动保存提醒</small>"}
  </div>` : ""}
  <div class="steps-title"><h3>子步骤</h3><small>${edit.steps.length} / 20</small></div>
  ${edit.steps.map((s,i)=>`<div class="step">${button("step-check","","round "+(s.done?"checked":""),`data-i="${i}" aria-label="勾选步骤 ${i+1}" aria-pressed="${s.done}"`)}
  <input data-step="${i}" aria-label="步骤 ${i+1}" value="${esc(s.title)}" placeholder="步骤名称" maxlength="200">
  ${[["up","↑","上移",i===0],["down","↓","下移",i===edit.steps.length-1],["drop","×","删除",false]].map(([a,l,t,d])=>button(a,l,"move",`data-i="${i}" aria-label="${t}步骤 ${i+1}" ${d?"disabled":""}`)).join("")}</div>`).join("")}
  ${button("add-step","＋ 添加步骤","quiet",edit.steps.length>=20?"disabled":"")}</fieldset></div>`;
}
