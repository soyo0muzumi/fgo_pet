const chapterNames=["她记得的事","她的想法","准备的话题"];
  const tabs=["memory","understanding","topics"];
  const cards=part("journal-scrapbook-cards");
  const pinned=part("jcard-title").parentNode;
  for(const el of [...pinned.children].slice(2))el.style.display="none";
  const listing=ink(188,378,194,181,pinned);
  listing.id="journal-index";
  const botanical=cards.children[2];
  for(const el of [...botanical.children].slice(2))el.style.display="none";
  const excerpt=ink(698,184,214,115,botanical);excerpt.id="journal-excerpt";
  const leaf=ink(619,147,380,440);
  leaf.classList.add("reading-leaf");leaf.id="journal-leaf";
  let chapter=0, selected=0, entries=[], epoch=0, route=Promise.resolve(), full=false;
  function render(){
    listing.replaceChildren();excerpt.replaceChildren();leaf.replaceChildren();
    const heading=document.createElement("strong");heading.textContent=chapterNames[chapter]; listing.append(heading);
    const list=document.createElement("div");list.className="journal-entries"; listing.append(list);
    entries.forEach((entry,i)=>{
      const b=button(entry.name,()=>{selected=i;render();});b.title=entry.name;
      b.setAttribute("aria-pressed",String(selected===i));list.append(b);
      if(selected===i)b.scrollIntoView({block:"nearest"});
    });
    const entry=entries[selected];
    const body=document.createElement("p");body.textContent=entry?.body || "本章还没有记录。";
    excerpt.append(body);
    if(entry)excerpt.append(button("读全文",()=>{full=true;render();}));
    leaf.parentNode.style.display=full?"":"none";
    if(full && entry){
      const back=button("收好夹页",()=>{full=false;render();});
      const title=document.createElement("strong");title.textContent=entry.name;
      const copy=document.createElement("p");copy.textContent=entry.body;
      leaf.append(back,title,copy);
    }
    tabs.forEach((k,i)=>part("journal-tab-"+k).setAttribute("aria-pressed",String(i===chapter)));
  }
  function load(which){
    const ticket=++epoch;
    if(chapter!==which){selected=0;entries=[];full=false;}
    chapter=which;pose.journalTab=which;paint();render();
    const fetch=async()=>{
      if(ticket!==epoch)return;
      const pageId=which===0?"ConversationMemory":"Understanding";
      await request("settings.navigate",{pageId});
      if(ticket!==epoch)return;
      document.body.dataset.pageId=pageId;
      const d=await request(which===0?"memory.refresh":"understanding.get",{pageId});
      if(ticket!==epoch)return;
      if(which===0)entries=[
        ...d.storedMemories.map(t=>({name:t.text,body:t.text})),
        ...d.candidates.map(t=>({name:"待复核 · "+t.text,body:t.text}))];
      else if(which===1)entries=[...d.accumulated,...d.pending].map(t=>({name:t.subject||t.content,body:t.content}));
      else entries=(d.prepared?.materials||[]).filter(t=>!t.withdrawn).map(t=>({name:t.title,body:t.summary}));
      selected=Math.max(0,Math.min(selected,entries.length-1));notice();render();
    };
    route=route.catch(()=>{}).then(fetch);
    return route;
  }
  tabs.forEach((k,i)=>bind(part("journal-tab-"+k),chapterNames[i],()=>load(i)));
  part("journal-wax-seal").removeAttribute("aria-label");
  refresh=()=>load(chapter);
  render();
