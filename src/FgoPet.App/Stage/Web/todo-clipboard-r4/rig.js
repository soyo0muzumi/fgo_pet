"use strict";
const TodoRig = (() => {
  const {width,height,closedHeight,travel,layers,pivots,hotspots}=todoVAssets;
  const geometry=Object.fromEntries(layers.map(layer=>[layer.id,layer.rect]));
  const moving=new Set(["backboard-bottom","paper-stack-bottom","pocket-interior","linen-pocket-front",
    "pen-loop-back","pen-loop-front","brass-pencil","torn-slip-1","torn-slip-2","torn-slip-3"]);
  const reduceMotion=StageHost.motion;
  let frame, config, scale=1, gesture, suppressClick=false, ringTimer, moveFrame;
  let dxPending=0,dyPending=0,offsetX=0,offsetY=0;
  let regionsUntil=0, tracking=false;
  const px=value=>value+"px";
  const part=id=>$("#"+id);
  const box=({x,y,width,height})=>`left:${px(x)};top:${px(y)};width:${px(width)};height:${px(height)}`;
  const hit=(id,action,label,rect,extra="",cls="")=>button(action,"","hit "+cls,
    `id="${id}" aria-label="${label}" title="${label}" style="${box(rect)}" ${extra}`);
  const slipSeat=26;
  const tabIds=["tab-ddl","tab-amber","tab-sage"];
  const groups=["deadline","today","completed"];
  const tabLabels=["期限","今日","已完成"];
  const open=()=>frame.dataset.state==="open";

  function mount(options){
    config=options;
    const images=layers.map(({id,file,rect,zIndex})=>{
      const pivot=pivots[id];
      const origin=pivot?`transform-origin:${px(pivot[0]-rect.x)} ${px(pivot[1]-rect.y)};`:"";
      return `<img id="${id}" data-part="${id}" class="layer${moving.has(id)?" lower":""}" alt="" draggable="false"
        src="art/layers/${file}" style="${box(rect)};z-index:${zIndex};${origin}">`;
    }).join("");
    const tabHits=Object.values(hotspots.tabs).map((rect,i)=>hit(tabIds[i]+"-hit","group",tabLabels[i],
      {...rect,x:rect.x-590,y:rect.y-266},`data-group="${groups[i]}"`,"tab")).join("");
    const clip=hotspots.clipToggle;
    document.body.innerHTML=`<main id="desk"><article id="frame" aria-label="待办夹本" data-state="folded">
      ${images}
      <div class="board-grip" data-gesture="move" data-hit title="拖动夹本"></div>
      <section class="paper" inert>
        <header id="heading"></header>
        <form id="quick-todo" autocomplete="off">
          <input type="text" maxlength="200" placeholder="速记一项，回车写下" aria-label="待办速记" required>
          <button type="submit">写下</button>
        </form>
        <div class="viewport"><div class="roll" tabindex="0" aria-label="可卷动纸页"><div id="content"></div></div></div>
        <footer class="paper-foot" hidden></footer>
      </section>
      <nav class="tabrail" aria-label="分类色签" inert>${tabHits}</nav>
      ${hit("spring-hit","clip","张合青铜夹",{...clip,y:126,height:139},'data-gesture="clip" aria-controls="content"',"clip")}
      ${hit("clip-ring-hit","clip","张合夹环，双击收回",geometry["clip-ring"],'data-gesture="clip" aria-controls="content"',"ring")}
      ${hit("ribbon-hit","clip","展开夹本",{x:614,y:350,width:26,height:52},'aria-controls="content"',"ribbon")}
      ${hit("pencil-hit","new","抽出铅笔，新建待办",geometry["brass-pencil"],'data-gesture="pencil"',"pencil lower")}
      ${hit("clasp-hit","stow","双击底扣收回夹本",{x:553,y:606,width:56,height:57},'data-gesture="move"',"clasp lower")}
      ${hit("slip-hit","undo","抽出撕条，撤销完成",{x:254,y:356+slipSeat,width:176,height:61-slipSeat},'data-gesture="undo" hidden',"slip-hit lower")}
      <div id="notice" role="status" hidden></div></article></main>
      <dialog role="alertdialog" aria-labelledby="dialog-title" aria-describedby="dialog-body"><h2 id="dialog-title"></h2>
      <div id="dialog-body"></div><div id="dialog-actions" class="actions dialog-actions"></div></dialog>`;
    frame=$("#frame");
    frame.style.setProperty("--travel",px(travel));
    frame.style.setProperty("--slip-seat",px(slipSeat));
    frame.style.setProperty("--closed-height",px(closedHeight));
    Desk.setTheme("light",false);
    layout();
    addEventListener("resize",layout);
    $(".roll").addEventListener("scroll",Desk.folds,{passive:true});
    new ResizeObserver(Desk.folds).observe($("#content"));
    setOpen(false,false);
    boundary("desktop.ready");
    $(".roll").addEventListener("focusin",e=>{
      if(e.target!==e.currentTarget)e.target.scrollIntoView({block:"nearest",inline:"nearest",behavior:"instant"});
    });
    frame.addEventListener("pointerdown",beginGesture);
    frame.addEventListener("pointermove",moveGesture);
    frame.addEventListener("pointerup",event=>endGesture(event,true));
    frame.addEventListener("pointercancel",event=>endGesture(event,false));
    frame.addEventListener("lostpointercapture",event=>endGesture(event,false));
    frame.addEventListener("click",dispatch);
    frame.addEventListener("dblclick",event=>{
      if((event.target.closest(".ring,.clasp")||(!open()&&event.target.closest(".board-grip")))&&!suppressClick){
        clearTimeout(ringTimer);
        config.stow();
      }
    });
    document.addEventListener("keydown",event=>{
      if($("dialog").open||frame.hidden||frame.inert)return;
      if(event.isComposing||event.keyCode===229||event.defaultPrevented)return;
      if(event.key==="Escape"&&open()){event.preventDefault();config.escape()}
      if(event.ctrlKey&&event.altKey&&event.code==="KeyT"){event.preventDefault();config.action("new",part("pencil-hit"))}
    });
  }

  function layout(){
    // Fit the painted object with the top anchor fixed as the lower assembly extends.
    const left=geometry["backboard-top"].x;
    const artWidth=690-left;
    const center=388;
    const maxRight=950;
    const artTop=28;
    const artHeight=height-artTop;
    scale=Math.min(1.08,Math.max(1,innerWidth-20)/artWidth,Math.max(1,innerHeight-12)/artHeight,Math.max(1,innerWidth/2-8)/(maxRight-center));
    const x=innerWidth/2-center*scale;
    const y=(innerHeight-artHeight*scale)/2-artTop*scale;
    Object.assign(frame.style,{left:px(x+offsetX),top:px(y+offsetY),width:px(width),transform:`scale(${scale})`});
    StageHost.refreshRegions();
  }

  function setOpen(value,publish=true){
    if(!value&&$(".paper").contains(document.activeElement))part("spring-hit").focus({preventScroll:true});
    config.overview?.(value);
    frame.dataset.state=value?"open":"folded";
    $(".paper").inert=!value;
    $(".tabrail").inert=!value;
    part("ribbon-hit").inert=value;
    for(const control of $$(".clip,.ring,.ribbon"))control.setAttribute("aria-expanded",String(value));
    trackRegions(340);
    if(publish)StageHost.call("prop.state",{state:frame.dataset.state}).catch(()=>{});
  }

  function select(group){
    for(const [i,id] of tabIds.entries()){
      const selected=groups[i]===group;
      part(id).classList.toggle("selected",selected);
      part(id+"-hit").setAttribute("aria-pressed",String(selected));
    }
    trackRegions(260);
  }

  function bindGrip(handle){
    handle.addEventListener("pointerdown",beginGesture);
    handle.addEventListener("pointermove",moveGesture);
    handle.addEventListener("pointerup",e=>endGesture(e,true));
    handle.addEventListener("pointercancel",e=>endGesture(e,false));
    handle.addEventListener("lostpointercapture",e=>endGesture(e,false));
    handle.onclick=e=>{if(!suppressClick||!e.detail)config.toggle()};
  }

  function regions(){
    return $$("[data-hit],.clip,.ring,.ribbon,.pencil,.clasp,.tabrail .tab,.slip-hit,.paper,dialog[open]").flatMap(node=>{
      if(node.closest("[hidden],[inert]")||getComputedStyle(node).visibility==="hidden")return [];
      const {left,top,right,bottom}=node.getBoundingClientRect();
      const x=Math.max(0,left),y=Math.max(0,top),w=Math.min(innerWidth,right)-x,h=Math.min(innerHeight,bottom)-y;
      return w>0&&h>0?[[x,y,w,h]]:[];
    });
  }

  function trackRegions(ms){
    StageHost.refreshRegions();
    if(reduceMotion.matches)return;
    regionsUntil=Math.max(regionsUntil,performance.now()+ms);
    if(tracking)return;
    tracking=true;
    const tick=now=>{
      StageHost.refreshRegions();
      tracking=now<regionsUntil;
      if(tracking)requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
  }

  function dispatch(event){
    const control=event.target.closest("button[data-act]");
    if(!control||control.disabled)return;
    if(event.detail&&suppressClick){suppressClick=false;return}
    boundary("interaction.dispatch");
    switch(control.dataset.act){
      case "clip":
        if(control.matches(".ring")&&event.detail){
          clearTimeout(ringTimer);
          if(event.detail===1)ringTimer=setTimeout(config.toggle,300);
        }else config.toggle();
        break;
      case "stow": if(!event.detail)config.stow(); break;
      default: config.action(control.dataset.act,control);
    }
  }

  function beginGesture(event){
    if(gesture||event.button!==0)return;
    suppressClick=false;
    const handle=event.target.closest("[data-gesture]");
    if(!handle||handle.disabled)return;
    gesture={id:event.pointerId,node:handle,type:handle.dataset.gesture,x:event.clientX,y:event.clientY,
      sx:event.screenX,sy:event.screenY,dx:0,dy:0,moved:false};
    handle.setPointerCapture(event.pointerId);
  }

  function flushMove(){
    moveFrame=0;
    const dx=dxPending,dy=dyPending;
    dxPending=dyPending=0;
    if(dx||dy)StageHost.call("window.move",{dx,dy}).catch(()=>{});
  }

  function moveGesture(event){
    const drag=gesture;
    if(!drag||event.pointerId!==drag.id)return;
    drag.dx=event.clientX-drag.x;
    drag.dy=event.clientY-drag.y;
    drag.moved ||= Math.hypot(drag.dx,drag.dy)>5;
    if(!drag.moved)return;
    if(drag.type==="clip"&&Math.abs(drag.dx)>12&&Math.abs(drag.dx)>Math.abs(drag.dy))drag.type="move";
    if(drag.type==="move"){
      if(window.chrome?.webview){
        dxPending+=event.screenX-drag.sx;
        dyPending+=event.screenY-drag.sy;
        drag.sx=event.screenX;
        drag.sy=event.screenY;
        if(!moveFrame)moveFrame=requestAnimationFrame(flushMove);
      }else{
        offsetX+=event.clientX-drag.x;
        offsetY+=event.clientY-drag.y;
        drag.x=event.clientX;
        drag.y=event.clientY;
        layout();
      }
      return;
    }
    const pull=Math.min(62,Math.max(0,-drag.dy/scale));
    if(drag.type==="undo")frame.style.setProperty("--slip-tug",px(-pull));
    if(drag.type==="pencil"&&!reduceMotion.matches)frame.style.setProperty("--pen-tug",px(-pull*.55));
    if(drag.type==="clip"&&!reduceMotion.matches)frame.style.setProperty("--jaw-tug",px(Math.max(-12,Math.min(12,drag.dy/scale*.4))));
  }

  function endGesture(event,commit){
    const drag=gesture;
    if(!drag||event.pointerId!==drag.id)return;
    gesture=null;
    suppressClick=drag.moved;
    for(const prop of ["--jaw-tug","--pen-tug","--slip-tug"])frame.style.removeProperty(prop);
    if(!drag.moved)return;
    if(drag.type==="move"){
      if(moveFrame){cancelAnimationFrame(moveFrame);flushMove()}
      if(window.chrome?.webview)StageHost.call("window.drop",{cancelled:!commit}).catch(()=>{});
      return;
    }
    if(!commit)return;
    if(drag.type==="clip"&&(open()?drag.dy>15:drag.dy< -15))config.toggle();
    if(drag.type==="pencil"&&(drag.dy< -14||drag.dx>16))config.action("new",drag.node);
    if(drag.type==="undo"&&drag.dy< -18)config.action("undo",drag.node);
  }

  function hopPencil(){
    if(reduceMotion.matches)return;
    part("brass-pencil").animate([
      {transform:"none",easing:"ease-out"},{transform:"translateY(-12px) rotate(-7deg)",easing:"ease-in"},
      {transform:"none"}
    ],280);
  }

  function archive(count){
    frame.dataset.slips=String(Math.min(3,count));
  }

  function setSlip(ready){
    frame.classList.toggle("undo-live",ready);
    part("slip-hit").disabled=!ready;
    part("slip-hit").hidden=!ready;
    StageHost.refreshRegions();
  }

  async function dropSlip(row,signal){
    if(reduceMotion.matches||!row?.isConnected||signal.aborted)return;
    const rectangle=row.getBoundingClientRect();
    const frameRect=frame.getBoundingClientRect();
    const slip=part("torn-slip-3"), target=geometry[slip.id];
    const dropX=(rectangle.left+rectangle.width*.48-frameRect.left)/scale-target.x-target.width/2;
    const dropY=(rectangle.top-frameRect.top)/scale-target.y-slipSeat-(open()?travel:0);
    const keys=Array.from({length:11},(_,i)=>{
      const t=i/10;
      return {transform:`translate(${px(dropX*(1-t)+26*4*t*(1-t))},${px(slipSeat+dropY*(1-t*t)+30*t*(1-t))}) rotate(${-13*(1-t)}deg) scale(${.58+.42*t})`,opacity:1};
    });
    const flight=slip.animate(keys,420);
    signal.addEventListener("abort",()=>flight.cancel(),{once:true});
    await flight.finished.catch(()=>{});
  }

  return {mount,bindGrip,setOpen,open,select,regions,hopPencil,archive,setSlip,dropSlip};
})();
