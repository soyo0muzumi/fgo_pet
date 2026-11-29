// Each prop keeps its local page state for the lifetime of the preview.
(() => {
  "use strict";
  const id=document.body.dataset.prop, surface=document.getElementById("surface");
  const $=key=>document.getElementById(key), ns="http://www.w3.org/2000/svg";
  const host=command=>window.chrome?.webview?.postMessage(command);
  const scene=createScene(surface,"desk",false);
  const svg=scene.svg;
  const book=id==="journal"||id==="settings";
  const bounds={chat:"22 54 790 820",todo:"82 2 606 872",journal:"64 63 1060 660",settings:"42 40 1084 691"};
  svg.setAttribute("viewBox",bounds[id]);
  svg.setAttribute("role","group");
  const part=name=>scene.part?scene.part(name):svg.querySelector('[data-layer-id="'+name+'"]');
  const view={progress:0,opened:false,filter:"all",checked:[true,false,false,false],names:[],
    chapter:0,stamps:[false,false,false],setTab:0,toggles:[true,true,true,false,true],guide:null,
    guideOpen:0,carrier:null,history:false,thread:0,travel:0,slipCount:1};
  let frame=0,guideFrame=0,effectFrame=0,motionTarget=0,closing=false;
  const physical=physicalMotion(id,svg,part,()=>view.progress,preview,settle,()=>host("move"));
  const reduced=matchMedia("(prefers-reduced-motion: reduce)");
  function link(node,key,label,click){
    if(!node)throw Error("Missing interaction "+key);
    node.dataset.control=key;node.setAttribute("aria-label",label);
    node.setAttribute("role","button");node.setAttribute("tabindex","0");
    node.style.cursor="pointer";
    node.addEventListener("click",e=>{if(closing)return;e.stopPropagation();click(e);});
    node.addEventListener("keydown",e=>{
      if(!closing && (e.key===" "||e.key==="Enter")){e.preventDefault();e.stopPropagation();click(e);}
    });
  }
  function extra(key,label,click){
    const b=document.createElement("button");b.textContent=label;b.id=key;
    $("dock").insertBefore(b,$("fold"));b.onclick=()=>{if(!closing)click();};return b;
  }
  function note(x,y,w,h){
    const box=document.createElementNS(ns,"foreignObject");
    for(const [k,v] of Object.entries({x,y,width:w,height:h}))box.setAttribute(k,v);
    const div=document.createElement("div");div.className="letter-text";box.append(div);svg.append(box);
    return {box,div};
  }
  let writeChat=()=>{};
  function detail(title,copy,search=false){
    $("detail-title").textContent=title;$("detail-copy").textContent=copy;$("search").hidden=!search;
    $("matches").replaceChildren();$("detail").showModal();
    if(search){$("search").value="";$("search").oninput();$("search").focus();}
  }
  $("detail-close").onclick=()=>$("detail").close();
  if(id==="chat"){
    const top=note(251,330,345,112),bottom=note(251,663,350,138);
    const stories=[
      ["11/24 · 桌边的信","前辈，今天把信纸推开，就能看到我留下的便笺。","右边的小袋里装着夹页。我们可以先翻翻左边的旧信。"],
      ["11/22 · 夹本里的清单","昨天夹在本子里的那张纸条，我已经找到了。","我把那一页折好了，下次打开就能看到。"],
      ["11/19 · 雨后散步","走廊尽头的窗台上还留着几滴雨。","等天晴的时候，再一起去看看吧。"]
    ];
    const title=document.createElement("strong"),body=document.createElement("p"),reply=document.createElement("p");
    top.div.append(title,body);bottom.div.append(reply);
    const labels={image:"图像夹页",file:"文件夹页",code:"代码夹页",tool:"工具夹页"};
    writeChat=()=>{
      const row=stories[view.thread];
      title.textContent=row[0];body.textContent=row[1];
      reply.textContent=view.carrier?labels[view.carrier]+" · 本地示例":row[2];
      for(const box of [top.box,bottom.box])box.style.display=view.progress>=.75?"inline":"none";
    };
    function history(){view.history=!view.history;scene.toggleDrawer(view.history);writeChat();}
    function workspace(){view.carrier=null;scene.selectCarrier(null);animate(motionTarget>.9?.75:1.05);}
    link(part("08-history-drawer"),"history","翻开往日信笺",history);
    for(const card of svg.querySelectorAll(".drawer-thread")){
      const index=Number(card.dataset.thread);
      link(card,"thread-"+index,"阅读第 "+(index+1)+" 封信",()=>{view.thread=index;scene.selectThread(index);writeChat();});
    }
    link(part("03-flap-open-damask"),"flap","合上信封",fold);
    link(part("07-side-pocket-sleeve"),"pocket","展开或合拢载体夹页",workspace);
    for(const card of svg.querySelectorAll(".carrier-card")){
      const key=card.dataset.carrier;
      link(card,"carrier-"+key,labels[key],()=>{view.carrier=key;scene.selectCarrier(key);animate(1.05);writeChat();});
    }
    link(part("05c-peel-corner"),"peel","揭下示例窗图",()=>scene.setWindowCapture(false));
    extra("letters","往日信笺",history);extra("carriers","侧袋",workspace);
  }
  if(id==="todo"){
    const names=["整理今天的便笺","带上外出的雨伞","给窗台的植物浇水","读完夹着书签的章节"];
    for(let i=0;i<names.length;i++){
      const row=part("todo-row-"+i);
      for(const key of ["row-ink-","row-ink2-"])part(key+i)?.setAttribute("visibility","hidden");
      const text=document.createElementNS(ns,"text");
      for(const [k,v] of Object.entries({x:230,y:[324,380,462,518][i],"font-size":22,fill:"#4e3842"}))text.setAttribute(k,v);
      text.textContent=names[i];view.names.push(names[i]);text.id="task-"+i;row.append(text);
      link(row,"row-"+i,names[i],()=>{
        view.checked[i]=!view.checked[i];view.slipCount=view.checked.filter(Boolean).length;
        effect(i,view.checked[i]);paint();
      });
    }
    for(const [key,k] of [["ddl","tab-ddl"],["today","tab-amber"],["done","tab-sage"]]){
      link(part(k),key,{ddl:"期限",today:"今日",done:"已完成"}[key],()=>{view.filter=view.filter===key?"all":key;paint();});
    }
    function quick(){if(closing)return;$("quick").hidden=false;$("quick").querySelector("input").focus();}
    link(part("brass-pencil"),"pencil","写速记便签",quick);
    $("quick").onsubmit=e=>{
      e.preventDefault();const input=$("quick").querySelector("input"),text=input.value.trim();if(!text)return;
      view.names[3]=text;view.checked[3]=false;view.filter="all";view.slipCount=view.checked.filter(Boolean).length;
      $("task-3").textContent=text.length>13?text.slice(0,12)+"…":text;
      part("todo-row-3").setAttribute("aria-label",text);input.value="";$("quick").hidden=true;paint();
    };
    $("dismiss").onclick=()=>{$("quick").hidden=true;};
    link(part("clip-jaw-grooved"),"clip","合上夹本",fold);
    link(part("linen-pocket-front"),"linen","合上亚麻口袋",fold);
  }
  if(book){
    if(id==="settings"){
      const searchArea=document.createElementNS(ns,"rect");
      Object.entries({x:554,y:108,width:424,height:46,fill:"transparent"}).forEach(([k,v])=>searchArea.setAttribute(k,v));
      part("settings-live-overlay").append(searchArea);
      link(searchArea,"search","搜索五组设置",()=>detail("搜索设置页","按分类、设置名称或关键词查找。",true));
      $("search").oninput=()=>{
        const q=$("search").value.trim().toLowerCase();const results=$("matches");results.replaceChildren();
        SETTINGS_PAGES.forEach((pg,i)=>{
          if(![pg.title,pg.lead,...pg.r1,...pg.r2,...pg.r3].join(" ").toLowerCase().includes(q))return;
          const b=document.createElement("button");b.textContent=pg.title;b.dataset.index=i;
          b.onclick=()=>{view.setTab=i;paint();$("detail").close();};results.append(b);
        });
        if(!results.children.length)results.textContent="没有匹配的设置页";
      };
      for(const r of [2,3])link(part("set-row-"+r),"row-"+r,"查看本地设置示例",()=>{
        const row=SETTINGS_PAGES[view.setTab]["r"+r];detail(row[0],row[1]+"。样例值："+row[2]);
      });
      for(let i=0;i<5;i++)link(part("settings-tab-"+(i+1)),"tab-"+i,SETTINGS_PAGES[i].title,()=>{view.setTab=i;paint();if(!view.opened)open();});
      link(part("set-row-1"),"toggle","切换本页示例开关",()=>{view.toggles[view.setTab]=!view.toggles[view.setTab];paint();});
      link(part("set-row-4"),"journal","打开独立手记",()=>host("journal"));
      link(part("settings-clasp"),"clasp","扣上档案夹",fold);
      for(const k of ["focus","todo","chat","journal"])link(part("guide-card-"+k),"guide-"+k,"打开 "+k+" 折纸指南",()=>guide(k));
      link(part("guide-unfolded-sheet"),"tuck","将指南放回纸袋",()=>guide(null));
      $("back").onclick=()=>guide(null);
    }else{
      for(const [i,k] of ["memory","understanding","topics"].entries()){
        link(part("journal-tab-"+k),"tab-"+i,JOURNAL_CHAPTERS[i][0],()=>{view.chapter=i;paint();});
      }
      link(part("journal-wax-seal"),"stamp","为本页示例盖章",()=>{view.stamps[view.chapter]=true;effect(view.chapter,false);});
    }
  }
  function guide(key){
    cancelAnimationFrame(guideFrame);
    if(key)view.guide=key;
    const start=view.guideOpen,end=key?1:0,at=performance.now();
    function tick(now){
      const u=reduced.matches?1:Math.min(1,(now-at)/280);
      view.guideOpen=start+(end-start)*(1-(1-u)**3);
      if(u===1&&!key)view.guide=null;
      paint();if(u<1)guideFrame=requestAnimationFrame(tick);
    }
    guideFrame=requestAnimationFrame(tick);
  }
  let hop=0,fly=null;
  function effect(i,torn){
    cancelAnimationFrame(effectFrame);const at=performance.now();
    function tick(now){
      const u=reduced.matches?1:Math.min(1,(now-at)/360);hop=Math.sin(u*Math.PI);
      fly=torn&&u<1?{x:26*hop,y:([316,372,454,510][i]-314)*(1-u)+224*u,rot:-9*hop,opacity:1-u*u,scale:1-.18*u}:null;
      paint();if(u<1)effectFrame=requestAnimationFrame(tick);
    }
    tick(at);
  }
  function paint(){
    const p=view.progress;
    if(id==="chat"){scene.setProgress(p);writeChat();}
    else if(id==="todo"){
      scene.applyPose({progress:p,filter:view.filter,checked:view.checked,slipCount:view.slipCount,pencilHop:hop,flyingSlip:fly});
      const group=["ddl","today","ddl","today"];
      view.checked.forEach((checked,i)=>{
        const row=part("todo-row-"+i),match=view.filter==="all"||(view.filter==="done"?checked:group[i]===view.filter);
        row.style.opacity=match?"1":".24";row.setAttribute("aria-pressed",String(checked));
      });
    }else{
      scene.applyPose({stage:view.guide?"guiding":id,setTab:view.setTab,toggles:view.toggles,guideTarget:view.guide,
        guideOpen:view.guideOpen,journalOpen:1,journalTab:view.chapter,waxStamped:view.stamps[view.chapter],waxPulse:hop});
      $("back").hidden=!view.guide;
    }
    physical(p);
  }
  function preview(progress){
    cancelAnimationFrame(frame);
    closing=false;
    view.opened=false;
    view.progress=progress;
    paint();
  }
  function settle(progress){
    if(progress===0)return fold();
    closing=false;
    animate(id==="chat"&&progress===1?.75:progress);
  }
  function animate(target){
    cancelAnimationFrame(frame);motionTarget=target;
    const start=view.progress,at=performance.now();view.opened=false;
    function tick(now){
      const u=reduced.matches?1:Math.min(1,(now-at)/360);
      view.progress=start+(target-start)*(u*u*(3-2*u));paint();
      if(u<1){frame=requestAnimationFrame(tick);return;}
      view.opened=target>=(id==="chat"?.75:1);
      if(!target)host("folded");
      else if(view.opened)host("opened");
    }
    frame=requestAnimationFrame(tick);
  }
  function fold(){
    if(closing)return;closing=true;host("folding");$("quick").hidden=true;if($("detail").open)$("detail").close();
    cancelAnimationFrame(guideFrame);view.guide=null;view.guideOpen=0;animate(0);
  }
  function open(){closing=false;animate(id==="chat"?(view.carrier?1.05:.75):1);}
  $("fold").onclick=fold;$("return").onclick=()=>host("return");
  $("move").onpointerdown=e=>{if(e.button===0)host("move");};
  window.addEventListener("keydown",e=>{
    if(e.key!=="Escape")return;e.preventDefault();
    if($("detail").open)$("detail").close();else if(!$("quick").hidden)$("quick").hidden=true;else if(view.guide)guide(null);else fold();
  });
  window.propPage={open,fold,snapshot:()=>({...view})};
  window.chrome?.webview?.addEventListener("message",e=>{
    if(e.data==="open")open();
    if(e.data==="fold")fold();
    if(e.data==="peek")settle(.35);
    if(e.data==="unclasp")settle(.18);
    if(id==="settings" && typeof e.data==="string" && /^tab:[0-4]$/.test(e.data)){
      view.setTab=Number(e.data[4]);
      open();
    }
    if(e.data?.type==="prop.pose")preview(e.data.progress);
    if(e.data==="stored"){
      cancelAnimationFrame(frame);cancelAnimationFrame(guideFrame);cancelAnimationFrame(effectFrame);
      closing=true;motionTarget=0;view.opened=false;view.progress=0;view.guide=null;view.guideOpen=0;hop=0;fly=null;
      $("quick").hidden=true;if($("detail").open)$("detail").close();paint();
    }
  });
  paint();host("ready");
})();
