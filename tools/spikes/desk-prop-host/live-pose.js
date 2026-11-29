(() => {
  "use strict";
  const id = document.body.dataset.prop;
  const scene = createScene(document.querySelector("#surface"), "desk", false);
  const svg = scene.svg, ns = svg.namespaceURI, bridge = window.chrome.webview;
  const part = name => scene.part ? scene.part(name) : svg.querySelector('[data-layer-id="'+name+'"]');
  svg.setAttribute("viewBox", {chat:"22 54 790 820",todo:"82 2 606 872",journal:"64 63 1060 660",settings:"42 40 1084 691"}[id]);
  svg.setAttribute("role","group");
  const pose = {stage:id, setTab:0, toggles:[], journalTab:0, guideOpen:0, waxStamped:false,
    filter:"all", checked:[], slipCount:0, pencilHop:0, flyingSlip:null};
  const dock = document.querySelector("#dock");
  const pending = new Map();
  let seq = 0, progress = 0, animation = 0, shown = false;
  let repaint = () => {}, refresh = async () => {}, receive = () => {}, selectSection = () => {};
  const physical=physicalMotion(id,svg,part,()=>progress,preview,settle,()=>bridge.postMessage("move"));
  function request(type,payload={}) {
    const requestId = "paper-"+(++seq);
    return new Promise((resolve,reject) => {
      pending.set(requestId,{resolve,reject});
      bridge.postMessage({type,requestId,payload});
    });
  }
  const status = document.createElement("output");
  status.setAttribute("aria-live","polite");
  status.id="paper-status";
  dock.before(status);
  function notice(message="") { status.textContent=message; }
  function run(action) {
    return Promise.resolve().then(action).catch(error=>{
      notice(({TODO_CONFLICT:"待办已改变，请重新打开该行。",
        CHAT_IDENTITY_STALE:"会话已切换，请重新查看信笺。",
        UNDERSTANDING_SCOPE_UNAVAILABLE:"当前角色还没有可读取的手记。"}[error.message]) || "未能完成操作，请重试。");
    });
  }
  function button(text,fn) {
    const b=document.createElement("button"); b.type="button"; b.textContent=text;
    b.onclick=()=>run(fn); return b;
  }
  function bind(node,label,fn,whenClosed=false) {
    node.setAttribute("aria-label",label); node.setAttribute("role","button"); node.setAttribute("tabindex","0");
    node.addEventListener("click", e=>{e.stopPropagation(); if(shown||whenClosed)run(fn);});
    node.addEventListener("keydown",e=>{if((shown||whenClosed) && ["Enter"," "].includes(e.key)){
      e.preventDefault(); e.stopPropagation(); run(fn);
    }});
  }
  function ink(x,y,width,height,parent=svg) {
    const box=document.createElementNS(ns,"foreignObject");
    for(const [k,v] of Object.entries({x,y,width,height}))box.setAttribute(k,v);
    box.classList.add("live-ink");
    const div=document.createElement("div"); div.className="paper-ink";
    box.append(div); parent.append(box); return div;
  }
  function paint() {
    if(id==="chat")scene.setProgress(progress);
    else scene.applyPose({...pose,progress,journalOpen:1});
    physical(progress);
    repaint();
  }
  function preview(value) {
    cancelAnimationFrame(animation);
    shown=false;
    document.body.classList.remove("open");
    progress=value;
    paint();
  }
  function settle(value) {
    animate(value!==0, id==="chat"&&value===1?.75:value);
  }
  function animate(open, end=open?(id==="chat"?.75:1):0) {
    cancelAnimationFrame(animation);
    if(!open)bridge.postMessage("folding");
    shown=false; document.body.classList.remove("open");
    const start=progress,at=performance.now();
    function frame(now){
      const u=matchMedia("(prefers-reduced-motion: reduce)").matches?1:Math.min(1,(now-at)/360);
      progress=start+(end-start)*u*u*(3-2*u); paint();
      if(u<1)animation=requestAnimationFrame(frame);
      else {
        shown=end>=(id==="chat"?.75:1); document.body.classList.toggle("open",shown);
        if(!open || shown)bridge.postMessage(shown?"opened":"folded");
        if(shown)run(refresh);
      }
    }
    animation=requestAnimationFrame(frame);
  }
  @PAPER_CONTROLS@
  document.querySelector("#move").onpointerdown=e=>{if(e.button===0)bridge.postMessage("move");};
  document.querySelector("#fold").onclick=()=>animate(false);
  document.querySelector("#return").onclick=()=>bridge.postMessage("return");
  window.addEventListener("keydown",e=>{if(e.key==="Escape" && !e.defaultPrevented && !e.isComposing)animate(false);});
  bridge.addEventListener("message",({data})=>{
    if(data==="open" || data==="fold")return animate(data==="open");
    if(data==="peek")return settle(.35);
    if(data==="unclasp")return settle(.18);
    if(id==="settings" && typeof data==="string" && /^tab:[0-4]$/.test(data)){
      selectSection(Number(data[4]));
      return settle(1);
    }
    if(data?.type==="prop.pose")return preview(data.progress);
    if(data==="stored"){
      cancelAnimationFrame(animation); shown=false; progress=0;
      document.body.classList.remove("open"); paint(); return;
    }
    if(data?.type==="theme.changed")bridge.postMessage({type:"theme.ack",version:data.version});
    if(data?.type==="command.result"){
      const call=pending.get(data.requestId); if(!call)return;
      pending.delete(data.requestId);
      if(data.success)call.resolve(data.payload); else call.reject(new Error(data.errorCode)); return;
    }
    receive(data);
  });
  paint(); bridge.postMessage({type:"ready"});
})();
