"use strict";
const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const esc = value => String(value ?? "").replace(/[&<>"']/g, ch => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[ch]));
const copy = value => structuredClone(value);
// Volatile diagnostics record fixed stage names and result codes only.
const audit = [];
let eventNumber = 0;
function boundary(stage,result="ok",code="OK"){
  audit.push({event:++eventNumber,time:new Date().toISOString(),stage,result,code});
  if(audit.length>128)audit.shift();
}
const button = (action, label, cls = "", extra = "") =>
  `<button type="button" data-act="${esc(action)}" class="${cls}" ${extra}>${esc(label)}</button>`;
const stampTime = () => new Intl.DateTimeFormat("zh-CN",{hour:"2-digit",minute:"2-digit",second:"2-digit",hour12:false}).format(new Date());
const Desk = (() => {
  let config, box, theme = "system", timer;
  const systemTheme = matchMedia("(prefers-color-scheme: dark)");
  // Only the appearance preference is exchanged between open offline prototypes.
  const channel = typeof BroadcastChannel==="function" ? new BroadcastChannel("fgopet-r4-paper-theme") : null;
  let explicitTheme = false;
  channel?.addEventListener("message",({data})=>{
    if(data==="read"){if(explicitTheme)channel.postMessage(theme);return}
    if(["system","light","dark"].includes(data)){explicitTheme=true;setTheme(data,false)}
  });
  function setTheme(mode, share=true) {
    theme = mode;
    if(share){explicitTheme=true;channel?.postMessage(mode)}
    document.documentElement.dataset.theme = (mode === "system" ? systemTheme.matches : mode === "dark") ? "dark" : "light";
    config?.onTheme?.(mode);
  }
  systemTheme.addEventListener("change", () => {if (theme === "system") setTheme(theme,false)});
  const clamp = (v,lo,hi) => Math.min(Math.max(v, Math.min(lo,hi)),hi);
  function place(next) {
    const maxW = Math.max(160,innerWidth-config.tail-18), maxH = Math.max(170, innerHeight-config.top-16);
    const w = clamp(next.w,Math.min(480,maxW),maxW), h = clamp(next.h,Math.min(350,maxH),maxH);
    box = {w,h,x:clamp(next.x,8,innerWidth-config.tail-w-5),y:clamp(next.y,config.top,innerHeight-h-6)};
    Object.assign($("#frame").style,{left:box.x+"px",top:box.y+"px",width:w+"px",height:h+"px"});
    requestAnimationFrame(folds);
  }
  function initial() {
    const w = Math.min(config.w, innerWidth-config.tail-48), h = Math.min(config.h,innerHeight-config.top-42);
    place({w,h,x:(innerWidth-w-config.tail)/2,y:(innerHeight-h+config.top)/2-3});
  }
  function resize(dx,dy) {place({...box,w:box.w+dx,h:box.h+dy})}
  function drag(el, sizing) {
    if (!el) return;
    let start, moveRaf = 0, pendingDx = 0, pendingDy = 0;
    const native = !sizing && !!window.chrome?.webview && typeof StageHost !== "undefined";
    el.addEventListener("pointerdown", e => {
      if (e.button !== 0 || (el.id === "frame" && e.target !== el) || (!sizing && e.target.closest("button,a,input,select,textarea,[data-act]"))) return;
      e.preventDefault();
      el.setPointerCapture(e.pointerId);
      start = { x: e.clientX, y: e.clientY, sx: e.screenX, sy: e.screenY, box: { ...box } };
    });
    el.addEventListener("pointermove", e => {
      if (!start) return;
      if (native) {
        if (e.screenX === start.sx && e.screenY === start.sy) return;
        start.moved = true;
        pendingDx += e.screenX - start.sx;
        pendingDy += e.screenY - start.sy;
        start.sx = e.screenX;
        start.sy = e.screenY;
        if (moveRaf) return;
        moveRaf = requestAnimationFrame(() => {
          moveRaf = 0;
          const dx = pendingDx, dy = pendingDy;
          pendingDx = pendingDy = 0;
          if (dx || dy) StageHost.call("window.move", { dx, dy }).catch(() => {});
        });
        return;
      }
      const dx = e.clientX - start.x, dy = e.clientY - start.y, o = start.box;
      place(sizing ? { ...o, w: o.w + dx, h: o.h + dy } : { ...o, x: o.x + dx, y: o.y + dy });
    });
    const finish = event => {
      if (!start) return;
      const moved = start.moved;
      start = null;
      if (native && moved) {
        if (pendingDx || pendingDy) {
          const dx = pendingDx, dy = pendingDy;
          pendingDx = pendingDy = 0;
          StageHost.call("window.move", { dx, dy }).catch(() => {});
        }
        StageHost.call("window.drop", { cancelled: event.type !== "pointerup" }).catch(() => {});
      }
    };
    el.addEventListener("pointerup", finish);
    el.addEventListener("pointercancel", finish);
    el.addEventListener("lostpointercapture", finish);
  }
  function folds() {
    const roll=$(".roll"),v=$(".viewport");
    v.classList.toggle("folded",roll.scrollTop>2);
    v.classList.toggle("more",roll.scrollHeight-roll.clientHeight-roll.scrollTop>2);
  }
  function clearNotice(){clearTimeout(timer);$("#notice").hidden=true}
  function turn() {
    clearNotice();
    const roll=$(".roll");
    roll.scrollTo({top:0,behavior:"instant"});roll.classList.remove("pull-in");void roll.offsetWidth;roll.classList.add("pull-in");
    requestAnimationFrame(folds);
  }
  function notice(msg) {
    clearTimeout(timer);$("#notice").textContent=msg;$("#notice").hidden=false;
    timer=setTimeout(()=>{$("#notice").hidden=true},3800);
  }
  function alignDialog(){
    const p=$(".paper").getBoundingClientRect(),root=document.documentElement.style;
    const dims={"dialog-x":p.left+p.width/2,"dialog-y":p.top+p.height/2,"dialog-width":Math.max(120,p.width-28),
      "dialog-height":Math.max(100,p.height-24),"shade-top":p.top,"shade-right":innerWidth-p.right,"shade-bottom":innerHeight-p.bottom,"shade-left":p.left};
    for(const [name,value] of Object.entries(dims))root.setProperty("--"+name,value+"px");
  }
  function dialog(title, body, options, safe = 0) {
    const d=$("dialog"); if(d.open)d.close();
    boundary("confirmation.open");
    $("#dialog-title").textContent=title;$("#dialog-body").innerHTML=body;
    $("#dialog-actions").replaceChildren();
    const origin=document.activeElement;
    options.forEach(([label,action,cls],index)=>{
      const b=document.createElement("button");b.textContent=label;b.className=cls||"";b.autofocus=index===safe;
      b.onclick=()=>{d.close();if(origin?.isConnected) origin.focus({preventScroll:true});action?.()};
      $("#dialog-actions").append(b);
    });
    alignDialog();d.showModal();$("#dialog-actions").children[safe]?.focus();
  }
  function mount(c) {
    config=c;
    document.body.innerHTML=`<main id="desk" data-state="folded">${c.closed}
      <article id="frame" aria-label="${esc(c.name)}" inert>${c.hardware}
      <nav class="tabrail" aria-label="分类色签"></nav><section class="paper">
      <header class="paper-head"><div id="heading"></div><div id="nav"></div></header>
      <div class="viewport"><div class="roll" tabindex="0" aria-label="可卷动纸页"><div id="content"></div></div></div>
      <footer class="paper-foot"></footer><button class="resize" title="调节尺寸（方向键）" aria-label="调节尺寸"></button>
      </section></article><div id="notice" role="status" hidden></div></main>
      <dialog role="alertdialog" aria-labelledby="dialog-title" aria-describedby="dialog-body"><h2 id="dialog-title"></h2>
      <div id="dialog-body"></div><div id="dialog-actions" class="actions dialog-actions"></div></dialog>`;
    initial();boundary("desktop.ready");
    const requestedTheme=new URLSearchParams(location.search).get("theme");
    if(["light","dark"].includes(requestedTheme))setTheme(requestedTheme,false);
    else{setTheme("system",false);channel?.postMessage("read")}
    addEventListener("resize",()=>{initial();if($("dialog").open)alignDialog()});
    $$(".grip").forEach(el=>drag(el,false));drag($(".paper-head"),false);drag($("#frame"),false);drag($(".resize"),true);
    $(".resize").addEventListener("keydown",e=>{
      const delta={ArrowLeft:[-16,0],ArrowRight:[16,0],ArrowUp:[0,-16],ArrowDown:[0,16]}[e.key];
      if(delta){e.preventDefault();resize(...delta)}
    });
    const roll=$(".roll");roll.addEventListener("scroll",folds,{passive:true});
    new ResizeObserver(folds).observe($("#content"));
    roll.addEventListener("focusin",e=>{
      if(e.target===roll)return;
      const a=e.target.getBoundingClientRect(),b=roll.getBoundingClientRect();
      if(a.top<b.top+6||a.bottom>b.bottom-6)e.target.scrollIntoView({block:"nearest",behavior:matchMedia("(prefers-reduced-motion:reduce)").matches?"instant":"smooth"});
    });
    document.addEventListener("click",e=>{
      const control=e.target.closest("[data-act]");
      if(!control || control.disabled)return;
      boundary("interaction.dispatch");
      c.action(control.dataset.act,control);
    });
  }
  return {mount,dialog,notice,turn,folds,setTheme,get theme(){return theme}};
})();
