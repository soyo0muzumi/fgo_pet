  const transcript=ink(251,349,347,100);
  transcript.id="letter-turns"; transcript.setAttribute("aria-label","往来信件");
  const plate=part("05-window-plate");
  plate.querySelector("g").remove();
  const tabCaption=[...svg.querySelectorAll("text")].find(t=>t.textContent.includes("上拉撕离"));
  if(tabCaption)tabCaption.textContent="往来信笺";
  const reply=ink(278,482,278,133,plate);
  reply.id="letter-reply";
  const writing=ink(251,659,346,152);
  const input=document.createElement("textarea");
  input.id="letter-draft"; input.disabled=true; input.placeholder="给玛修写信…"; input.setAttribute("aria-label","写信");
  const controls=document.createElement("div"); controls.className="pen-actions";
  const send=button("寄出",submit); send.id="letter-send"; send.disabled=true;
  const history=button("往日信笺",()=>toggleHistory());
  controls.append(history,send); writing.append(input,controls);
  const cards=[...svg.querySelectorAll(".drawer-thread")].sort((a,b)=>a.dataset.thread-b.dataset.thread);
  let snap, identity="", dirty=false, saving=null, sending=false, readingHistory=false, revision=0;
  const key=s=>JSON.stringify(s.identity);
  function line(target,text,bold=false){
    const el=document.createElement(bold?"strong":"p"); el.textContent=text; target.append(el);
  }
  function renderChat(){
    if(!snap)return;
    const c=snap.conversation;
    const nearBottom=transcript.scrollHeight-transcript.scrollTop-transcript.clientHeight<15;
    const beforeScroll=transcript.scrollTop;
    transcript.replaceChildren(); reply.replaceChildren();
    const latest=[...c.turns].reverse().find(t=>t.role==="assistant");
    if(readingHistory){
      line(transcript,"往日信笺",true);
      transcript.append(button("写一封新信",()=>switchLetter("chat.new")));
      for(const t of snap.history.items)transcript.append(button(t.title||"未题名的信",()=>openThread(t)));
      if(!snap.history.items.length)line(transcript,"还没有旧信");
      if(snap.history.hasMore)transcript.append(button("再翻一页",()=>command("chat.history",{onlyCurrentProject:false,append:true})));
      transcript.scrollTop=beforeScroll;
    }else{
      for(const t of c.turns){if(t===latest && t===c.turns.at(-1))continue;line(transcript,t.role==="user"?"我":"玛修",true);line(transcript,t.text);}
      if(!c.turns.length)line(transcript,"从这张信纸开始今天的对话。");
      transcript.scrollTop=nearBottom?transcript.scrollHeight:beforeScroll;
    }
    line(reply,"玛修的回信",true);
    line(reply,c.errorText || (c.pendingApproval?"这次操作需要你在完整聊天中审核。":
      c.pendingInput?"这次操作需要补充信息，可在完整聊天中继续。":
      latest?.text || (c.isStreaming?"正在写回信…":c.configurationRequired?c.providerStatusText:"等你的来信。")));
    send.textContent=c.canStop?"停笔":"寄出";
    send.disabled=sending || (!c.canStop && (!input.value.trim() || (!c.canSend && !dirty)));
    history.textContent=readingHistory?"回到信纸":"往日信笺";
    cards.forEach((card,i)=>{
      const item=snap.history.items[i],texts=card.querySelectorAll("text");
      texts[0].textContent=item?.updatedText?.slice(0,10)||"";
      texts[1].textContent=item?.title?.slice(0,9)||"";
      texts[2].textContent="";
      card.setAttribute("aria-label",item?.title||"空信位");
    });
  }
  function accept(s){
    if(!s || (snap && s.version<=snap.version))return;
    if(identity!==key(s)){dirty=false; revision=0; readingHistory=false;}
    identity=key(s); snap=s; revision=Math.max(revision,s.draft.revision);
    input.disabled=false;
    if(!dirty && input.value!==s.draft.text)input.value=s.draft.text;
    renderChat();
  }
  async function command(type,extra={}){
    const result=await request(type,{...snap.identity,...extra});
    accept(result.snapshot);
  }
  function flush(){
    if(saving)return saving;
    if(!dirty || !snap)return Promise.resolve();
    saving=(async()=>{
      while(dirty){
        const draft=input.value, bound=identity, rev=++revision;
        const result=await request("chat.draft",{...snap.identity,text:draft,revision:rev});
        if(bound===identity && input.value===draft)dirty=false;
        accept(result.snapshot);
      }
    })().finally(()=>{saving=null;});
    return saving;
  }
  input.oninput=()=>{dirty=true; renderChat(); run(flush);};
  input.onkeydown=e=>{if(e.key==="Enter" && !e.shiftKey && !e.isComposing && e.keyCode!==229){
    e.preventDefault(); if(!send.disabled)run(submit);
  }};
  async function submit(){
    if(sending || !snap)return;
    const bound=identity, stop=snap.conversation.canStop;
    sending=true; renderChat();
    try{
      await flush();
      if(bound===identity && (stop || (input.value.trim() && snap.conversation.canSend)))
        await command(stop?"chat.stop":"chat.send");
    }finally{sending=false; renderChat();}
  }
  async function switchLetter(type,extra={}){
    const bound=identity; await flush(); if(identity!==bound)return;
    await command(type,extra); readingHistory=false; scene.toggleDrawer(false); renderChat();
  }
  const openThread=t=>switchLetter("chat.history.open",{targetConversationId:t.conversationId});
  async function toggleHistory(){
    if(!snap)return;
    readingHistory=!readingHistory; scene.toggleDrawer(readingHistory); renderChat();
    if(readingHistory)await command("chat.history",{onlyCurrentProject:false,append:false});
  }
  bind(part("08-history-drawer"),"往日信笺",toggleHistory);
  cards.forEach((card,i)=>bind(card,"旧信",()=>snap?.history.items[i] && openThread(snap.history.items[i])));
  bind(part("03-flap-open-damask"),"合上信封",()=>animate(false));
  refresh=async()=>accept((await request("chat.get")).snapshot);
  receive=data=>{if(data?.type==="chat.snapshot")accept(data.payload);};
