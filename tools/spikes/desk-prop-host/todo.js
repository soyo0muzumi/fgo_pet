let data={all:[],today:[],upcoming:[],completed:[]}, filter="all", page=0;
  let editing=false, original=null, busy=false, confirmation=null;
  const rows=[], labels=[], ys=[316,372,454,510];
  const tools=ink(157,654,400,114); tools.classList.add("pocket-tools");
  const pager=document.createElement("span");
  const previous=button("上一页",()=>{page--;draw();}),next=button("下一页",()=>{page++;draw();});
  const add=button("写待办",()=>edit(null));
  tools.append(add,previous,pager,next);
  const editor=ink(172,293,370,244); editor.id="todo-editor";
  const form=document.createElement("form"), caption=document.createElement("label");
  const title=document.createElement("input"),description=document.createElement("textarea");
  title.id="task-title"; title.maxLength=500; title.required=true;
  caption.htmlFor=title.id;
  description.maxLength=4000;description.setAttribute("aria-label","备注");description.placeholder="备注";
  const save=document.createElement("button"); save.type="submit"; save.textContent="写好";
  const cancel=button("取消",leave); form.append(caption,title,description,save,cancel); editor.append(form);
  function items(){return filter==="due"?data.all.filter(t=>!!t.dueAt):data[filter];}
  function leave(){editing=false;original=null;confirmation=null;notice();draw();}
  function edit(task){
    if(busy)return;
    notice(); editing=true; original=task; confirmation=null;
    caption.textContent=task?"编辑待办":"写一条待办"; title.value=task?.title||"";
    description.value=task?.description||""; draw(); title.focus();
  }
  form.onsubmit=e=>{e.preventDefault();run(async()=>{
    if(busy || !title.value.trim())return;
    busy=true; save.disabled=true;
    try{
      const payload={title:title.value.trim(),description:description.value};
      if(original)Object.assign(payload,{id:original.id,etag:original.etag});
      const saved=await request(original?"updateTask":"createTask",payload);
      await reload();
      if(!items().some(t=>t.id===saved.id))filter="all";
      page=Math.max(0,Math.floor(items().findIndex(t=>t.id===saved.id)/4));leave();
    }finally{busy=false;save.disabled=false;}
  });};
  async function check(task,confirmed=false){
    if(!task || busy)return;
    busy=true;
    try{
      await request("setCompletion",{id:task.id,etag:task.etag,completed:filter!=="completed",confirmIncompleteSteps:confirmed});
      confirmation=null;notice();await reload();
    }catch(error){
      if(error.message!=="TODO_CONFIRM_INCOMPLETE_STEPS"){await reload();throw error;}
      confirmation=task;notice("还有未完成的步骤。");
      draw();
    }finally{busy=false;}
  }
  const confirm=button("仍然完成",()=>check(confirmation,true)),discard=button("保留待办",leave);
  tools.append(confirm,discard);
  for(let i=0;i<4;i++){
    const row=part("todo-row-"+i); rows.push(row);
    part("row-ink-"+i).style.display=part("row-ink2-"+i).style.display="none";
    const cell=ink(222,ys[i]-22,319,44,row);
    const label=button("",()=>edit(items()[page*4+i]));label.className="task-name";cell.append(label);labels.push(label);
    cell.onclick=e=>e.stopPropagation();
    bind(row,"完成待办",()=>check(items()[page*4+i]));
  }
  function setFilter(value){
    if(editing)return;
    filter=filter===value?"all":value;page=0;confirmation=null;notice();draw();paint();
  }
  for(const [name,value,label] of [["tab-ddl","due","有期限"],["tab-amber","today","今日"],["tab-sage","completed","已完成"]])
    bind(part(name),label,()=>setFilter(value));
  bind(part("brass-pencil"),"写待办",()=>edit(null));
  bind(part("clip-jaw-grooved"),"合上夹本",()=>animate(false));
  bind(part("linen-pocket-front"),"合上夹本",()=>animate(false));
  function draw(){
    const list=items(),pages=Math.max(1,Math.ceil(list.length/4));
    page=Math.max(0,Math.min(page,pages-1));
    pose.filter=({due:"ddl",completed:"done",today:"today"})[filter]||"all";
    pose.slipCount=Math.min(data.completed.length,3);
    pager.textContent=({all:"全部",due:"期限",completed:"完成",today:"今日"})[filter]+" "+(page+1)+"/"+pages;
    previous.disabled=page===0;next.disabled=page===pages-1;
    [add,previous,next,pager].forEach(el=>el.hidden=!!confirmation || editing);
    confirm.hidden=discard.hidden=!confirmation;
    editor.parentNode.style.display=editing?"":"none";
    rows.forEach((row,i)=>{
      const t=list[page*4+i];
      row.style.display=editing||!t?"none":"";
      row.style.opacity="1"; labels[i].textContent=t?.title||""; labels[i].title=t?.title||"";
      row.setAttribute("aria-label",(filter==="completed"?"重新打开":"完成")+" "+(t?.title||""));
      pose.checked[i]=!!t && filter==="completed";
      part("row-check-"+i).setAttribute("stroke-dashoffset",pose.checked[i]?"0":"1");
    });
    empty.textContent=list.length||editing?"":"这一页还没有待办";
  }
  const empty=ink(225,342,300,55);
  // Let the underlying title / checkbox receive input where the empty label has no text.
  empty.parentNode.style.pointerEvents="none";
  repaint=draw;
  async function reload(){
    const result=await request("queryTasks");
    if(data.revision!=null && result.revision<data.revision)return;
    data=result;draw();paint();
  }
  refresh=reload;
  receive=d=>{if(d?.type==="todo.changed")run(reload);};
