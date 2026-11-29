const titles=["主题","窗口","大小","收拢","手记"];
  const groups=["界面主题","桌面窗口","立绘大小","面板收拢","玛修的手记"];
  const leads=["选择后立即应用到 FGO Pet。","点击纸上的设置项修改窗口行为。","选择桌面立绘的显示比例。","选择展开面板离开焦点时的行为。","在蓝色手记中阅读当前角色的记录。"];
  let selected=0, state=null, busy=false, guide=null;
  const rows=[1,2,3,4].map(i=>part("set-row-"+i));
  const badges=[document.createElementNS(ns,"text"),part("set-r2-badge"),part("set-r3-btn-txt")];
  for(const [k,v] of Object.entries({x:932,y:291,"text-anchor":"middle","font-size":14,fill:"#4e2640"}))badges[0].setAttribute(k,v);
  rows[0].append(badges[0]);
  const base=part("settings-live-overlay");
  base.querySelector(":scope > text:last-child").textContent="从左边的纸袋取出道具使用指南。";
  const search=ink(603,113,343,38);
  const field=document.createElement("input"); field.type="search";field.placeholder="查找纸上的设置";field.setAttribute("aria-label","查找设置");search.append(field);
  const printedSearch=[...svg.querySelectorAll("text")].find(t=>t.textContent.startsWith("搜索设置项"));
  if(printedSearch)printedSearch.style.display="none";
  function choices(){
    if(selected===0)return [["跟随系统","随 Windows 外观切换","System"],["浅色","使用浅色主题","FgoLight"],["深色","使用深色主题","FgoDark"]]
      .map(([name,sub,v])=>({name,sub,active:state?.selected===v,apply:()=>write("theme.select",{theme:v})}));
    if(selected===2)return [.5,.6,.75].map(v=>({name:Math.round(v*100)+"%","sub":"桌面立绘缩放比例",
      active:state?.scale===v,apply:()=>write("personalization.set",{field:"scale",value:v})}));
    if(selected===4)return [{name:"记忆、理解与话题",sub:"翻开三枚分类书签",label:"阅读",apply:()=>bridge.postMessage("journal")}];
    const field=selected===1?"topmost":"autoCollapseExpandedPanel";
    return [true,false].map((v,i)=>({name:(selected===1?["保持置顶","普通窗口"]:["自动收拢","保持展开"])[i],
      sub:(selected===1?["让立绘显示在其他窗口上方","使用通常的窗口层级"]:["离开面板时自动收拢","离开后保留展开状态"])[i],
      active:state?.[field]===v,apply:()=>write("personalization.set",{field,value:v})}));
  }
  function owner(){return selected===0?"Theme":"Personalization";}
  async function load(index){
    if(busy)return;
    notice();busy=true; selected=index;state=null; pose.setTab=index;paint();
    try{
      if(index!==4){
        const pageId=owner();await request("settings.navigate",{pageId});
        state=await request(index===0?"theme.get":"personalization.get",{pageId});
      }
    }finally{busy=false;paint();}
  }
  async function write(type,payload){
    if(busy || !state)return;
    busy=true;
    try{state=await request(type,{...payload,pageId:owner()});notice();}
    finally{busy=false;paint();}
  }
  function guidePage(key){guide=key;pose.stage=key?"guiding":"settings";pose.guideTarget=key;pose.guideOpen=key?1:0;paint();}
  for(const k of ["focus","todo","chat","journal"])bind(part("guide-card-"+k),"查看道具折页",()=>guidePage(k));
  bind(part("guide-unfolded-sheet"),"将折页放回纸袋",()=>guidePage(null));
  for(let i=0;i<5;i++){
    const tab=part("settings-tab-"+(i+1));
    tab.querySelector("text").textContent=titles[i];
    bind(tab,groups[i],()=>{
      if(!shown){selectSection(i);settle(1);return;}
      return load(i);
    },true);
  }
  field.onkeydown=e=>{if(e.key==="Enter" && !e.isComposing){
    const q=field.value.trim();const index=groups.findIndex((label,i)=>(label+leads[i]+titles[i]).includes(q));
    if(q && index>=0){field.value="";run(()=>load(index));}
    else if(q)notice("这本档案夹里没有这个设置。");
  }};
  rows.slice(0,3).forEach((row,i)=>bind(row,"选择设置",()=>choices()[i]?.apply()));
  bind(rows[3],"翻开手记",()=>bridge.postMessage("journal"));
  bind(part("settings-clasp"),"扣上档案夹",()=>animate(false));
  repaint=()=>{
    search.parentNode.style.display=guide?"none":"";
    if(guide)return;
    part("set-sec-title").textContent=groups[selected];part("set-sec-lead").textContent=leads[selected];
    part("set-r4-title").textContent="玛修的手记";part("set-r4-sub").textContent="记忆 · 理解 · 话题素材";
    part("set-r1-pill").style.display=part("set-r1-knob").style.display="none";
    const options=choices();
    rows.slice(0,3).forEach((row,i)=>{
      const o=options[i];row.style.display=o?"":"none"; if(!o)return;
      row.setAttribute("aria-label",o.name);row.setAttribute("aria-pressed",String(!!o.active));
      part("set-r"+(i+1)+"-title").textContent=o.name;
      part("set-r"+(i+1)+"-sub").textContent=o.sub;
      badges[i].textContent=o.label || (busy?"…":!state?"待载入":o.active?"✓ 已选":"选择");
    });
    rows[3].style.display=selected===4?"none":"";
  };
  refresh=()=>load(selected);
  selectSection=index=>{selected=index;pose.setTab=index;};
