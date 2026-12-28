"use strict";
let overview, browsingGroups=false;
let group="deadline",edit=null,original=null,undo=null,undoTimer,pulseTimer;
let writing=false,completion=null,refreshNumber=0,lastAppliedRefresh=0;
let reminderDraft="", initialReminderDraft="", reminderChange=0;
const conflict=()=>!!edit?.id&&byId(edit.id)?.version!==edit.version;
const dirty=()=>edit&&(JSON.stringify(edit)!==JSON.stringify(original)||reminderDraft!==initialReminderDraft);
function formatReminderInput(utc){
  if(!utc)return "";
  const due=new Date(utc);
  if(!Number.isFinite(+due))return "";
  const local=new Date(due.getTime()-due.getTimezoneOffset()*60000);
  return local.toISOString().slice(0,16);
}
function render(turn=false){
  const alreadyVisible=overview?.visible();
  overview?.show(!edit&&!browsingGroups);
  if(alreadyVisible)overview.refresh();
  if(overview?.visible()){
    $("#content").replaceChildren();
    return;
  }
  const scroll=$(".roll").scrollTop;
  const count=sections(group).reduce((sum,s)=>sum+s[1].length,0);
  const title=edit?(edit.id?"待办详情":"新建待办"):"待办夹本";
  const date=new Date(),month=String(date.getMonth()+1).padStart(2,"0"),day=String(date.getDate()).padStart(2,"0");
  $("#frame").dataset.mode=edit?"editor":"list";
  $("#quick-todo").hidden=!!edit;
  TodoRig.select(group);
  renderArchive();
  $("#heading").innerHTML=`<h1>${edit?title:groupNames[group]}</h1><span class="date">${month} / ${day}${edit?"":" · "+count+" 项"}</span>`;
  $("#content").innerHTML=edit?editorHTML():listHTML(group);
  foot();if(turn)Desk.turn();else{$(".roll").scrollTo({top:scroll,behavior:"instant"});Desk.folds()}
}
function foot(){
  const f=$(".paper-foot");if(!f)return;
  f.hidden=!edit;
  if(edit){
    const locked=edit.status&&edit.status!=="Planned";
    f.innerHTML=(edit.id?button("delete","删除","danger",edit.status==="Active"||conflict()?"disabled":""):"")+
      '<span class="push"></span>'+button("cancel","取消")+button("write","写好","primary",locked||conflict()?"disabled":"");return;
  }
  f.replaceChildren();
}
function openEditor(item){
  TodoRig.setOpen(true);
  StageTips.setHelpVisible(true);
  edit=item?copy(item):{...blank(),status:"Planned"};original=copy(edit);
  reminderDraft=initialReminderDraft=formatReminderInput(item?.remindAtUtc);
  const generation=++reminderChange;
  render(true);
  if(item?.id) StageHost.call("todo.reminder.read",{id:item.id}).then(result=>{
    if(generation!==reminderChange||edit?.id!==item.id)return;
    reminderDraft=initialReminderDraft=formatReminderInput(result.remindAtUtc);
    const control=$("#todo-reminder-at");
    if(control)control.value=reminderDraft;
  }).catch(()=>{});
  const title=$(".title-input");if(!title.disabled)title.focus({preventScroll:true});
}
function exitEditor(){edit=null;original=null;reminderDraft="";initialReminderDraft="";render(true)}
function leave(next){
  if(!dirty()){next();return}
  Desk.dialog("保留这张草稿？","<p>这张待办纸页尚有修改。写好后再离开，或将修改放弃。</p>",
    [["写好",()=>{saveEdit().then(ok=>{if(ok)next()})},"primary"],["放弃修改",()=>{exitEditor();next()},"danger"],["留在此页"]],2);
}
async function saveEdit(reviewedVersion){
  if(!edit||writing)return false;
  const remote=edit.id?byId(edit.id):null;
  if(edit.id&&(!remote||remote.status!=="Planned"||remote.version!==(reviewedVersion??edit.version))){
    boundary("todo.write","rejected","TODO_CONFLICT");
    render(true);Desk.notice("版本或状态已变化，请核对最新版本");return false;
  }
  if(!edit.title.trim()||edit.steps.some(s=>!s.title.trim())){Desk.notice("请填写任务标题和每条子步骤名称");return false}
  if(edit.steps.length>20||!priorities.includes(edit.priority)||!validDate(edit.due)){Desk.notice("请检查日期、优先级与子步骤");return false}
  const reminderChanged=reminderDraft!==initialReminderDraft;
  let reminderIso=null;
  if(reminderChanged&&reminderDraft){
    const due=new Date(reminderDraft);
    if(!Number.isFinite(+due)||due<=new Date()){Desk.notice("请选择未来的提醒时间");return false}
    reminderIso=due.toISOString();
  }
  const v=copy(edit);v.title=v.title.trim();v.steps.forEach(s=>s.title=s.title.trim());
  const payload={title:v.title,description:v.description,priority:["low","normal","high"][priorities.indexOf(v.priority)],
    dueAtUtc:v.due?new Date(v.due+"T23:59:00").toISOString():null,
    steps:v.steps.map((step,position)=>({id:step.id||"step-"+crypto.randomUUID(),title:step.title,order:position,isCompleted:step.done}))};
  if(remote)Object.assign(payload,{id:remote.id,expectedEtag:reviewedVersion??edit.version});
  writing=true;
  boundary("todo.write","pending");
  try {
    const saved=await StageHost.call(remote?"todo.update":"todo.create",payload);
    if(reminderChanged){
      await StageHost.call("todo.reminder.set",{id:saved.id,remindAtUtc:reminderIso});
      saved.remindAtUtc=reminderIso;
      initialReminderDraft=reminderDraft;
    }
    upsertItem(saved);
    boundary("todo.write");
    StageHost.propSound(remote ? undefined : "clip");
    void StageTips.complete("todo.quick");
    exitEditor();$("#pencil-hit").focus({preventScroll:true});return true;
  } catch {
    boundary("todo.write","rejected","TODO_WRITE_FAILED");
    await refreshItems();render();Desk.notice("保存失败，请核对最新待办");return false;
  } finally {writing=false}
}
function validDate(v){
  if(v==="")return true;
  if(typeof v!=="string"||!/^\d{4}-\d{2}-\d{2}$/.test(v))return false;
  const d=new Date(v+"T12:00:00Z");return Number.isFinite(+d)&&d.toISOString().slice(0,10)===v;
}
function remaining(){return undo?Math.max(0,Math.ceil((undo.until-Date.now())/1000)):0}
function clearUndo(expired=false){
  clearTimeout(undoTimer);
  undo=null;
  TodoRig.setSlip(false);
  if(expired)StageTips.hideLocal();
}
function startUndo(item){
  undo={id:item.id,version:item.etag,until:Date.now()+8000};
  TodoRig.setSlip(true);
  void StageTips.trigger("todo.undo",{anchor:"#slip-hit",placement:"top-center"});
  undoTimer=setTimeout(()=>{clearUndo(true);renderArchive()},8000);
}
function renderArchive(){
  TodoRig.archive(items.filter(item=>item.status==="Completed"&&item.id!==undo?.id&&item.id!==completion?.archivingId).length);
}
async function changeStatus(id,version,confirmed=false){
  if(completion)return;
  const x=byId(id);
  if(!x||x.version!==version||x.status==="Active"){Desk.notice("任务已变化或正在进行，请重新核对");return}
  const completed=x.status!=="Completed";
  const control=$(`[data-act=complete][data-id="${CSS.escape(id)}"]`);
  const motion=new AbortController();
  completion={archivingId:completed?id:null,motion};
  boundary("todo.completion","pending");
  try {
    const result=await StageHost.call("todo.completion",{id,expectedEtag:version,completed,confirmIncompleteSteps:confirmed});
    boundary("todo.completion");
    upsertItem(result);
    StageHost.propSound(completed ? undefined : "erase");
    if(overview.visible()){
      clearUndo();
      await overview.receive(id,completed,motion.signal).catch(()=>boundary("todo.motion","rejected","TODO_MOTION_FAILED"));
      return;
    }
    if(completed){
      clearUndo();
      renderArchive();
      if(TodoRig.open()&&control?.isConnected){
        control.classList.add("inking");
        await new Promise(resolve=>setTimeout(resolve,StageHost.motion.matches?0:210));
        await TodoRig.dropSlip(control.closest(".task"),motion.signal);
      }
      if(!motion.signal.aborted&&byId(id)?.version===result.etag)startUndo(result);
    }else if(undo?.id===id){clearUndo();void StageTips.complete("todo.undo");}
  } catch {
    boundary("todo.completion","rejected","TODO_COMPLETION_FAILED");
    await refreshItems();
    Desk.notice("待办已变化，请重新核对");
  } finally {
    completion=null;
    renderArchive();
    if(!edit)render();
  }
}
function complete(id){
  const x=byId(id);if(!x)return;
  if(x.status==="Active"){Desk.notice("进行中任务受保护，结束执行后再操作");return}
  const version=x.version,n=x.steps.filter(s=>!s.done).length;
  if(n&&x.status!=="Completed"){
    Desk.dialog("还有 "+n+" 个未完成步骤","<p>确认后将整项收入完成记录，并保留子步骤原有进度。</p>",
      [["确认完成",()=>changeStatus(id,version,true),"primary"],["取消"]],1);return;
  }
  changeStatus(id,version);
}
function undoCompletion(){
  if(!undo||completion)return;
  const x=byId(undo.id);
  if(!remaining()||!x||x.version!==undo.version||x.status!=="Completed"){clearUndo();renderArchive();Desk.notice("撤销已失效，任务已变化或超时");return}
  changeStatus(x.id,x.version);
}
function locate(id){
  if(overview.paper.active()){void overview.paper.leave(()=>locate(id));return}
  if(overview.hasDraft()||writing||completion)return;
  leave(()=>{
    const x=byId(id);if(!x){Desk.notice("待办已不存在");return}
    edit=original=null;
    browsingGroups=x.status!=="Planned";
    TodoRig.setOpen(true);
    if(!browsingGroups){
      render();
      overview.openDetail(x);
      return;
    }
    group=x.status==="Completed"?"completed":isToday(x)?"today":"deadline";render(true);
    requestAnimationFrame(()=>{const r=$(`[data-item="${CSS.escape(id)}"]`);if(!r)return;
      r.scrollIntoView({block:"center",behavior:StageHost.motion.matches?"instant":"smooth"});
      r.classList.add("pulse");$("button.title",r).focus({preventScroll:true});clearTimeout(pulseTimer);pulseTimer=setTimeout(()=>r.classList.remove("pulse"),2100);
    });
  });
}
function localDate(value){
  if(!value)return "";
  const d=new Date(value);
  const pad=n=>String(n).padStart(2,"0");
  return d.getFullYear()+"-"+pad(d.getMonth()+1)+"-"+pad(d.getDate());
}
function toItem(t){
  return {
    id:t.id,title:t.title,description:t.description||"",due:localDate(t.dueAtUtc),version:t.etag,
    priority:({low:"普通",normal:"重要",high:"紧急"})[t.priority]||"普通",
    status:({planned:"Planned",active:"Active",completed:"Completed"})[t.status]||"Planned",
    created:localDate(t.createdAt),completedAt:t.completedAt?Date.parse(t.completedAt):null,
    remindAtUtc:t.remindAtUtc||null,
    steps:t.steps.map(step=>({id:step.id,title:step.title,done:step.isCompleted}))
  };
}
function upsertItem(result){
  lastAppliedRefresh=refreshNumber;
  const index=items.findIndex(item=>item.id===result.id);
  if(index<0)items.push(toItem(result));
  else items[index]=toItem(result);
}
async function refreshItems(){
  const number=++refreshNumber;
  const list=await StageHost.call("todo.list").catch(()=>null);
  if(!Array.isArray(list)||number<=lastAppliedRefresh)return false;
  lastAppliedRefresh=number;
  const next=list.map(toItem);
  if(JSON.stringify(next)===JSON.stringify(items))return false;
  items.splice(0,items.length,...next);
  return true;
}
function actions(a,b){
  const i=Number(b.dataset.i);
  if(writing)return;
  if(a==="group"){leave(()=>{group=b.dataset.group;exitEditor()});return}
  if(a==="new"){ leave(()=>{ TodoRig.hopPencil(); browsingGroups=false; edit=original=null; TodoRig.setOpen(true); StageTips.setHelpVisible(true); render(); overview.beginDraft(); }); return; }
  if(a==="edit"){
    leave(()=>{
      const item=a==="edit"?byId(b.dataset.id):null;
      if(a==="edit"&&!item){Desk.notice("待办已不存在");return}
      TodoRig.hopPencil();
      if(item?.status==="Planned" && browsingGroups){
        if(completion)return;
        edit=original=null;
        browsingGroups=false;
        render();
        overview.openDetail(item,()=>{
          browsingGroups=true;
          render();
          $(`[data-item="${CSS.escape(item.id)}"] button.title`)?.focus();
        });
        return;
      }
      openEditor(item);
    });return;
  }
  if(a==="cancel"){leave(exitEditor);return}
  if(a==="write"){saveEdit();return}
  if(a==="reminder-save"||a==="reminder-clear"){
    if(!edit?.id)return;
    const id=edit.id, clear=a==="reminder-clear";
    const due=new Date(reminderDraft);
    if(!clear&&(!reminderDraft||!Number.isFinite(+due)||due<=new Date())){
      Desk.notice("请选择未来的提醒时间");return;
    }
    const generation=++reminderChange;
    writing=true;
    StageHost.call("todo.reminder.set",{id,remindAtUtc:clear?null:due.toISOString()}).then(()=>{
      if(edit?.id===id&&generation===reminderChange){
        if(clear){
          reminderDraft=initialReminderDraft="";
          const control=$("#todo-reminder-at");
          if(control)control.value="";
        }else initialReminderDraft=reminderDraft;
      }
      void refreshItems();
      Desk.notice(clear?"已取消提醒":"届时会在本机提醒你");
    }).catch(()=>Desk.notice("提醒未能保存")).finally(()=>{writing=false});
    return;
  }
  if(a==="complete"){complete(b.dataset.id);return}
  if(a==="focus-task"){
    StageHost.call("drawer.open",{kind:"focus",id:b.dataset.id}).catch(()=>Desk.notice("请先结束当前专注"));
    return;
  }
  if(a==="undo"){undoCompletion();return}
  if(a==="reload"){const item=byId(edit.id);if(item)openEditor(item);else exitEditor();return}
  if(a==="keep"){
    const version=byId(edit.id)?.version;if(!version)return;
    Desk.dialog("保留本地草稿？","<p>将使用本地字段替换刚核对的版本。若版本再次变化，需要重新核对。</p>",
      [["保留草稿保存",()=>saveEdit(version),"primary"],["取消"]],1);return;
  }
  if(a==="delete"){
    const {id,version}=edit;
    Desk.dialog("删除这项待办？","<p>任务及其子步骤将被删除。</p>",[["删除",async()=>{
      const x=byId(id);if(!x||x.version!==version||x.status==="Active"){Desk.notice("版本已变化，请重新核对");return}
      try {await StageHost.call("todo.delete",{id,expectedEtag:version});await refreshItems();if(undo?.id===id)clearUndo();exitEditor()}
      catch {await refreshItems();render();Desk.notice("删除失败，请重新核对")}
    },"danger"],["取消"]],1);return;
  }
  if(!edit||edit.status!=="Planned")return;
  if(a==="due")edit.due=i===3?"":localDay([0,1,(7-new Date().getDay())%7][i]);
  if(a==="priority")edit.priority=b.dataset.value;
  if(a==="add-step"&&edit.steps.length<20)edit.steps.push({title:"",done:false});
  if(a==="step-check")edit.steps[i].done=!edit.steps[i].done;
  if(a==="drop")edit.steps.splice(i,1);
  if(a==="up"||a==="down"){
    const to=i+(a==="up"?-1:1);if(to>=0&&to<edit.steps.length)[edit.steps[i],edit.steps[to]]=[edit.steps[to],edit.steps[i]];
  }
  render();if(a==="add-step")$("[data-step='"+(edit.steps.length-1)+"']")?.focus();
}
function toggleClipboard(){
  if(overview?.paper.active()){void overview.paper.leave(toggleClipboard);return}
  if(writing||completion||overview?.hasDraft())return;
  if(!TodoRig.open()){
    TodoRig.setOpen(true);
    StageTips.setHelpVisible(true);
    void StageTips.trigger("todo.quick");
    return;
  }
  leave(()=>{
    clearUndo();
    exitEditor();
    TodoRig.setOpen(false);
    StageTips.setHelpVisible(false);
    StageTips.hideLocal();
  });
}
function stowClipboard(){
  if(writing||overview?.hasDraft())return;
  leave(async()=>{
    try {
      clearUndo();
      StageTips.setHelpVisible(false);
      StageTips.hideLocal();
      await StageHost.call("prop.stow");
      completion?.motion.abort();
      TodoRig.setOpen(false,false);
      exitEditor();
    } catch {Desk.notice("夹本未能收回")}
  });
}
TodoRig.mount({action:actions,escape(){
  if(edit){leave(exitEditor);return}
  if(browsingGroups){browsingGroups=false;render();return}
  toggleClipboard();
},toggle:toggleClipboard,stow:stowClipboard,overview(open){
  if(!open)browsingGroups=false;
  overview?.show(!edit&&!browsingGroups);
  overview?.setFolded(!open);
}});
overview=mountTodoOverview({
  items:()=>items, lookup:byId,
  async reload(){await refreshItems();render()},
  async setReminder(id,remindAtUtc,expectedRemindAtUtc){
    boundary("todo.reminder","pending");
    try{
      const result=await StageHost.call("todo.reminder.set",{id,remindAtUtc,expectedRemindAtUtc});
      lastAppliedRefresh=refreshNumber;
      const item=byId(id);
      if(!item)throw new Error("TODO_NOT_FOUND");
      item.remindAtUtc=result.remindAtUtc;
      boundary("todo.reminder");
      return result.remindAtUtc;
    }catch(error){
      boundary("todo.reminder","rejected",error.message==="TODO_CONFLICT"?"TODO_CONFLICT":"TODO_REMINDER_FAILED");
      throw error;
    }
  },
  async save(payload){
    boundary("todo.write","pending");
    try{
      const saved=await StageHost.call("todo.update",payload);
      upsertItem(saved);
      boundary("todo.write");
      return byId(saved.id);
    }catch(error){
      boundary("todo.write","rejected",error.message==="TODO_CONFLICT"?"TODO_CONFLICT":"TODO_WRITE_FAILED");
      throw error;
    }
  },
  busy:()=>writing||!!completion, bindGrip:TodoRig.bindGrip,
  requestDraft(){actions("new",document.querySelector("#pencil-hit"));},
  edit:id=>{const task=byId(id);if(task)openEditor(task)},
  complete(id,version){
    if(byId(id)?.version!==version){overview.refresh();Desk.notice("任务已变化，请重新核对");return}
    if(!writing&&!completion)complete(id);
  },
  fold:toggleClipboard,
  list(){browsingGroups=true;group="deadline";render(true)},
  async create(title,date){
    if(writing||completion||!title||!validDate(date))return null;
    writing=true;
    boundary("todo.write","pending");
    try{
      const saved=await StageHost.call("todo.create",{title,priority:"low",steps:[],
        dueAtUtc:date?new Date(date+"T23:59:00").toISOString():null});
      upsertItem(saved);
      boundary("todo.write");
      StageHost.propSound("clip");
      void StageTips.complete("todo.quick");
      return saved;
    }catch{
      boundary("todo.write","rejected","TODO_WRITE_FAILED");
      Desk.notice("保存失败，草稿已保留");
      return null;
    }finally{writing=false}
  }
});
StageTips.init({
  helpTips:["todo.quick","todo.undo"],
  helpAnchor:overview.pocket,
  helpCorner:"top-right",
  helpOffset:[86,74],
  tipAnchor:overview.anchor,
  tipPlacement:"bottom-inside-right"
});
async function syncTodoTipState(){
  try{
    const s=await StageHost.call("stage.state");
    if(s?.preferences?.theme)StageTips.applyTheme(s.preferences.theme);
    if(Array.isArray(s?.preferences?.seenTips))StageTips.syncSeen(s.preferences.seenTips);
  }catch{}
}
const quickTodo = $("#quick-todo");
const quickTitle = $("input", quickTodo);
quickTitle.addEventListener("keydown", event => {
  if (event.key === "Enter" && (event.isComposing || event.keyCode === 229)) event.preventDefault();
});
quickTodo.addEventListener("submit", async event => {
  event.preventDefault();
  const title = quickTitle.value.trim();
  if (writing || !title) return;
  const submit = $("button", quickTodo);
  writing = submit.disabled = quickTitle.readOnly = true;
  boundary("todo.write", "pending");
  try {
    upsertItem(await StageHost.call("todo.create", { title, priority:"low", steps:[] }));
    boundary("todo.write");
    StageHost.propSound("clip");
    void StageTips.complete("todo.quick");
    quickTitle.value = "";
    if (group === "completed") group = "today";
    render();
  } catch {
    boundary("todo.write", "rejected", "TODO_WRITE_FAILED");
    Desk.notice("速记未保存，请再试一次");
  } finally {
    writing = submit.disabled = quickTitle.readOnly = false;
  }
});
document.addEventListener("input",e=>{
  if(e.target.id==="todo-reminder-at"){reminderDraft=e.target.value;++reminderChange;return}
  if(!edit||edit.status!=="Planned")return;
  if(e.target.hasAttribute("data-field"))edit[e.target.dataset.field]=e.target.value;
  if(e.target.hasAttribute("data-step"))edit.steps[Number(e.target.dataset.step)].title=e.target.value;
  if(conflict()&&$(".compare"))$(".compare").outerHTML=conflictHTML();
});
render(true);
StageHost.on("todo.open",async e=>{await refreshItems();locate(e.id);StageTips.setHelpVisible(TodoRig.open());});
StageHost.on("prop.open",event=>{
  const isOpen=event.initialState==="open"||overview.hasDraft();
  if(isOpen&&!TodoRig.open())void $("#frame").offsetWidth;
  TodoRig.setOpen(isOpen,false);
  StageTips.setHelpVisible(isOpen);
  if(!isOpen)StageTips.hideLocal();
  void syncTodoTipState().then(()=>{if(isOpen)void StageTips.trigger("todo.quick")});
  refreshItems().then(changed=>{if(changed&&!edit&&!completion)render()});
});
StageHost.on("prop.fold",()=>{
  if(overview.paper.active()){if(!$("dialog").open)void overview.paper.leave(toggleClipboard);return}
  if(TodoRig.open()&&!overview.hasDraft()&&!$("dialog").open&&!dirty()&&!writing&&!completion){
    clearUndo();
    exitEditor();
    TodoRig.setOpen(false,true);
    StageTips.setHelpVisible(false);
    StageTips.hideLocal();
  }
});
StageHost.on("prop.visibility",async event=>{
  if(event?.visible===false||completion||writing)return;
  if(await refreshItems()){
    if(!edit)render();
    else if(conflict()||$(".compare"))render();
  }
});
StageHost.on("stage.changed",()=>void syncTodoTipState());
StageHost.ready(()=>{
  if(!overview.visible())return TodoRig.regions();
  const regions=[...TodoRig.regions(),...overview.regions()];
  const dialog=$("dialog[open]");
  if(dialog){const {x,y,width,height}=dialog.getBoundingClientRect();regions.push([x,y,width,height])}
  return regions;
});
void syncTodoTipState();
refreshItems().then(changed=>{if(changed&&!edit&&!completion)render()});
setInterval(async()=>{
  if(!StageHost.visible||document.hidden||completion||writing||!await refreshItems()||completion||writing)return;
  if(!edit)render();
  else if(conflict()||$(".compare"))render();
},2000);
