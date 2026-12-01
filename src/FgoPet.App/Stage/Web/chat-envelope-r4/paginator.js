'use strict';
// Measure the very nodes that will be displayed, at the live sheet's typography and width.
class PaperPages {
 constructor(){
  this.view=$('#page');this.measure=$('#measure');this.nodes=[];this.pages=[[]];this.index=0;this.unread=false;
  this.observer=new ResizeObserver(()=>this.layout());this.observer.observe(this.view);
  this.wireEdges();
 }
 anchor(){return this.readKey??this.pages[this.index]?.[0]?.dataset.key}
 pageFor(key){return this.pages.findIndex(page=>page.some(n=>n.dataset.key===key))}
 goKey(key){const i=this.pageFor(key);if(i>=0)this.show(i,false,key);return i>=0}
 set(nodes,options={}){this.nodes=nodes;this.layout(options)}
 // Only a paragraph taller than an entire leaf is split. Measure each candidate prefix
 // with the browser, favouring sentence boundaries; never assume a character capacity.
 splitProse(node,height){
  const source=node.textContent;const words=Array.from(source);let from=0;const pieces=[];
  while(from<words.length){
   const part=node.cloneNode(false);this.measure.append(part);
   let lo=1,hi=words.length-from;
   while(lo<hi){const mid=Math.ceil((lo+hi)/2);part.textContent=words.slice(from,from+mid).join('');
    if(part.offsetHeight<=height)lo=mid;else hi=mid-1}
   let end=from+lo;
   if(end<words.length){const boundary=words.slice(from,end).join('').match(/[。！？.!?\n][^。！？.!?\n]*$/u);
    if(boundary&&boundary.index>0)end=from+Array.from(words.slice(from,end).join('').slice(0,boundary.index+1)).length}
   part.textContent=words.slice(from,end).join('');part.dataset.key=pieces.length?node.dataset.key+'~'+from:node.dataset.key;
   pieces.push(part);from=end;
  }
  return pieces;
 }
 layout(options={}){
  const height=this.view.clientHeight;if(height<1)return;
  const old=this.index,tail=old===this.pages.length-1,anchor=options.anchor??this.anchor();
  const active=document.activeElement,inSheet=this.view.contains(active);
  const range=window.getSelection();
  const mark=(node,offset)=>node?.nodeType===Node.TEXT_NODE&&this.view.contains(node)&&node.parentElement.dataset.prose?
   {key:node.parentElement.dataset.key,offset}:null;
  const start=mark(range.anchorNode,range.anchorOffset),end=mark(range.focusNode,range.focusOffset);
  const focusKey=inSheet?active.dataset.focus:null;
  const selection=inSheet&&active.tagName==='INPUT'&&active.type==='text'?[active.selectionStart,active.selectionEnd]:null;
  this.measure.replaceChildren(...this.nodes);
  const gap=parseFloat(getComputedStyle(this.measure).rowGap)||0;
  for(const n of this.nodes){if(n.dataset.local){n.style.maxHeight=height+'px';n.classList.add('local-scroll')}}
  const heights=this.nodes.map(n=>n.offsetHeight);
  const groups=[[]];let used=0;
  const add=(n,h)=>{if(used&&used+gap+h>height){groups.push([]);used=0}
   groups.at(-1).push(n);used+=(used?gap:0)+h};
  this.nodes.forEach((n,i)=>{if(heights[i]>height&&n.dataset.prose){
    for(const part of this.splitProse(n,height))add(part,part.offsetHeight)
   }else add(n,heights[i])});
  this.pages=groups;
  let target=this.pageFor(anchor);
  if(target<0&&anchor?.includes('~'))target=this.pageFor(anchor.split('~')[0]);
  if(target<0)target=Math.min(old,groups.length-1);
  if(options.reset){target=0;this.unread=false}
  if(options.stream){if(tail)target=groups.length-1;else this.unread=true}
  this.show(target,!!options.stream&&tail&&target!==old,options.reset?null:anchor);
  this.measure.replaceChildren();
  if(start&&end&&!options.reset){
   const leaf=key=>this.pages[this.index].find(n=>n.dataset.key===key)?.firstChild;
   const a=leaf(start.key),b=leaf(end.key);
   if(a&&b)range.setBaseAndExtent(a,Math.min(start.offset,a.length),b,Math.min(end.offset,b.length))
  }
  if(focusKey){const next=$$('[data-focus]',this.view).find(e=>e.dataset.focus===focusKey);next?.focus({preventScroll:true});if(next&&selection)next.setSelectionRange(...selection)}
 }
 show(index,animate=false,anchor=null){
  const next=Math.min(this.pages.length-1,Math.max(0,index));const direction=next>=this.index?1:-1;
  this.index=next;this.readKey=this.pages[next].some(n=>n.dataset.key===anchor)?anchor:this.pages[next][0]?.dataset.key;
  this.view.replaceChildren(...this.pages[next]);if(next===this.pages.length-1)this.unread=false;
  if(animate){this.view.classList.remove('fold');void this.view.offsetWidth;this.view.style.setProperty('--curl',(direction*7)+'deg');this.view.classList.add('fold')}
  $('#folioPrev').disabled=$('#prev').disabled=next===0;$('#folioNext').disabled=$('#next').disabled=next===this.pages.length-1;
  $('#pageNumber').textContent=(next+1)+' / '+this.pages.length;$('#latest').hidden=!this.unread;
 }
 move(delta){this.show(this.index+delta,true)}
 wireEdges(){
  $('#folioPrev').onclick=()=>this.move(-1);$('#folioNext').onclick=()=>this.move(1);
  for(const [id,d] of [['prev',-1],['next',1]]){
   const edge=$('#'+id);let start=null,dragged=false;
   edge.addEventListener('pointerdown',e=>{start=e.clientX;dragged=false;edge.setPointerCapture(e.pointerId)});
   edge.addEventListener('pointerup',e=>{if(start!==null&&(start-e.clientX)*d>28){dragged=true;this.move(d)}start=null});
   edge.addEventListener('pointercancel',()=>{start=null});
   edge.addEventListener('click',()=>{if(!dragged)this.move(d);dragged=false});
  }
  let last=0;$('#stack').addEventListener('wheel',e=>{
   if(e.target.closest('.local-scroll')||e.ctrlKey||Math.abs(e.deltaY)<3)return;
   e.preventDefault();if(performance.now()-last>220){last=performance.now();this.move(Math.sign(e.deltaY))}
  },{passive:false});
  document.addEventListener('keydown',e=>{
   if($('#stationery').hidden||e.target.closest('input,textarea,select,.local-scroll,#history'))return;
   const key=e.key;let d=key==='PageDown'?1:key==='PageUp'?-1:0;
   if(e.target.closest('#folio,.edge'))d=d||(key==='ArrowRight'?1:key==='ArrowLeft'?-1:0);
   if(d){e.preventDefault();this.move(d)}
  });
  $('#latest').onclick=()=>this.show(this.pages.length-1,true);
 }
}
