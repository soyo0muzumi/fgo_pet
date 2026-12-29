'use strict';
const $ = selector => document.querySelector(selector);
const pet = $('#pet'), bubble = $('#proactiveBubble'), report = $('#report'), hardReminder = $('#hardReminder');
const portrait = $('#portrait'), defaultPortrait = portrait.src;
let model, player, loadVersion = 0, bubbleId, reminderId, action = 'sit', emotion = 'neutral', mouth = 'closed', held;
let bundleLoad, clipPending = null, onFirstDraw = null;
let actionAt = performance.now(), nextFrame = 0, facing = 'right';
let actionAssetMissing = false;
let blinkUntil = 0, emotionMotion, expressionEnd;
let prepareClip, warmGrabExtra, pauseRendering = false, timer;
let authoredGrab=null, authoredAnchorKey="";
let thinkingReturn = null;
let fidgetReturn = null;
let stance = null;
const frontClips = new Set(['head_pat','poke_cheek','greeting','thinking','drag_head','drag_hand']);
let allowFidgets = true;
let preview = null, invitationReceipt = null;
let pendingExpression = null, lastExpression = null;
let playback = null;

// Track only an explicitly admitted request. Ordinary idle, physical reactions,
// voice cues and older hosts continue to use their own paths.
function endPlayback(reason) {
  const p=playback;
  playback=null;
  if(!p)return;
  if(reason==='unavailable' || reason==='preempted'){
    if(pendingExpression===p.id)pendingExpression=null;
    // A cancelled tracked gesture must not enter the legacy keepNod path
    // when the host drops its ID and returns to idle.
    if(p.action===requestedAction && (p.action==='nod' || reason==='unavailable')){
      requestedAction=action='sit';
      thinkingReturn=null;
      actionAt=performance.now();
      pet.dataset.state=action;
    }
    if(reason==='unavailable'){emotion='neutral';reaction=null;}
  }
  if(!p.drawn)return;
  const settled=reason==='settled';
  call('character.expression',{id:p.id,phase:'ended',reason,
    body:settled && !!p.bodyEnd,face:settled && !!p.faceHeld});
}

function trackExpression(e) {
  const next=e.expression;
  if(playback && playback.id!==next?.id)endPlayback('preempted');
  if(!next)return;
  if(!playback && pendingExpression===next.id && !next.releasing)
    playback={id:next.id,action:next.actionId,face:emotions[next.emotion],clip:clips[next.actionId]?.[0]};
  if(playback?.id===next.id && next.releasing)playback.releasing=true;
}

function lastPose(clip,segment) {
  const p=playback;
  if(!p?.clip || p.clip!==clip)return;
  const segments=model.clips[clip]?.segments;
  if(p.action==='nod' && segment==='once')return segments.once.end_frame;
  if(p.action==='thinking' && action==='thinking_exit' && thinkingReturn?.reverse && segment==='entry')
    return segments.entry.start_frame;
  if(segment==='exit' && (action==='thinking_exit' || action==='greet_exit'))return segments.exit.end_frame;
  if(p.action==='greet_proactive' && !segments.entry)return segments[segment]?.end_frame;
  if(p.action==='present_prop')return segments[segment]?.end_frame;
}

function observePlayback(now,painted,clip,segment,index,turn) {
  const p=playback;
  if(!p?.drawn)return;
  // A late tick may skip intermediate samples. Never certify a jump across
  // a large part of the gesture, an unresolved frame or a fallback image.
  if(now-p.last>300 || now<p.last)p.gap=true;
  p.last=now;
  const exact=painted?.sourceClip===clip && painted.frameIndex===index;
  if(!exact)p.gap=true;
  if(p.bodyStarted && clip===p.clip && exact && index===lastPose(clip,segment))p.bodyEnd=true;
  const track=player.painter?.track;
  if(!p.releasing && p.face) {
    if(exact && painted.face===p.face && (!track || track.intensity(p.face)>=.85)) {
      p.faceAt??=now;
      if(now-p.faceAt>=180)p.faceHeld=true;
    } else p.faceAt=null;
  }
  if(!p.releasing || turn || !exact || (p.face && track && !track.neutral))return;
  const standing=clip==='sit' && segment==='loop';
  if(!standing && !(!p.action && action==='thinking' && clip==='thinking'))return;
  if(p.bodyStarted && !p.bodyEnd)p.gap=true;
  endPlayback(p.gap?'gap':'settled');
}
let speaking = false;
let working = false, reaction = null, consumed = null, fullLanding = false;
let focusTrack = null, prepareFocus = null;
const letterClips = ['letter_enter','holding_letter','letter_exit'];
let letterTrack = null, resumeLetter = false;
let restTrack = null, prepareRest = null, restGoal = 'Stand';
let hitBands = null, nextHitSample = 0, lastHitKey = null, alphaBbox = null;
let availableClipIds = new Set();
let interactionConfig = PetInteraction.normalizeInteractionConfig(null);
const dragController = new PetInteraction.DragMotionController();
const contactTrack = new PetInteraction.ContactTrack();
let fidgetScheduler = new PetInteraction.IdleFidgetScheduler(interactionConfig, availableClipIds);
let lastTapHit = null, cheekSegment = "right", renderedFacing = "right";
const hitCanvas = document.createElement?.('canvas');
if (hitCanvas) hitCanvas.width = hitCanvas.height = 24;
const hitContext = hitCanvas?.getContext?.('2d', { willReadFrequently: true }) || null;
const call = (type, payload) => StageHost.call(type, payload).catch(() => console.warn('STAGE_COMMAND_UNAVAILABLE'));

const clips = {
  idle: ['sit', 'loop'], sit: ['sit', 'loop'], sleep: ['sleep', 'loop'], run: ['run', 'loop'],
  'walk-drawer': ['walk-drawer', 'walk_loop'], write_journal: ['write', 'loop'],
  greet_proactive: ['greeting', 'loop'], greet_ack: ['greeting', 'ack'], greet_exit: ['greeting', 'exit'],
  nod: ['nod', 'once'], thinking: ['thinking', 'loop'], thinking_exit: ['thinking', 'exit'], present_prop: ['holding_letter', 'loop'],
  react_touch: ['react_touch', 'once'], react_touch_alt: ['react_touch_alt', 'once'],
  head_pat: ['head_pat', 'loop'], poke_cheek: ['poke_cheek', 'once'],
  react_hand: ['react_hand', 'once'], react_leg: ['react_leg', 'once'],
  peek_side: ['peek_side', 'once'], stretch_yawn: ['stretch_yawn', 'once'],
  idle_tidy: ['idle_tidy', 'once'], idle_shift: ['idle_shift', 'once'], land_dizzy: ['land_dizzy', 'once'],
  dragged: ['drag-land', 'hold'], land: ['drag-land', 'land'],
  drag_collar: ['drag_collar', 'hold'], drag_head: ['drag_head', 'hold'],
  drag_torso: ['drag_torso', 'hold'], drag_hand: ['drag_hand', 'hold'], drag_leg: ['drag_leg', 'hold'],
  holding_letter: ['holding_letter', 'loop'], letter_exit: ['holding_letter', 'exit'],
  pending_cue: ['pending_cue', 'loop'], catch: ['catch', 'hover_loop']
};
const oneShotActions = new Set([
  'nod', 'present_prop', 'thinking_exit', 'letter_exit', 'react_touch', 'react_touch_alt', 'poke_cheek', 'react_hand', 'react_leg',
  'greet_ack', 'greet_exit', 'peek_side', 'stretch_yawn', 'idle_tidy', 'idle_shift', 'land_dizzy',
]);
const clipFallbacks = {
  head_pat: 'react_touch',
  poke_cheek: 'react_touch',
  react_touch_alt: 'react_touch',
  react_hand: 'react_touch',
  react_leg: 'react_touch',
  drag_collar: 'drag-land',
  drag_head: 'drag-land',
  drag_torso: 'drag-land',
  drag_hand: 'drag-land',
  drag_leg: 'drag-land',
  land_dizzy: 'drag-land',
};
function normalizeBodyAction(id, clipDocs) {
  // A semantic presentation carries no invitation, pending question or file.
  if (id === 'present_prop' && clipDocs?.letter_enter) return 'sit';
  const known = Object.hasOwn(clips, id) ? id : 'idle';
  const clipId = clips[known]?.[0];
  return clipDocs?.[clipId]?.standby_alias === true ? 'sit' : known;
}
const proxyClips = new Set(['holding_letter', 'pending_cue', 'catch']);
const emotions = { neutral: 'ordinary', happy: 'happy', shy: 'shy', serious: 'thinking',
  troubled: 'thinking', thinking: 'thinking', sleepy: 'sleepy', surprised: 'surprised' };
const effects = { thinking: '…', sleepy: 'zZ', surprised: '!', happy: '✦', shy: '✧' };
const heldIcons = { letter: 'chat-preview.png', carrier: 'chat-preview.png', todo: 'todo-preview.png', focus: 'focus-preview.png', journal: 'journal-preview.png', settings: 'settings-preview.png' };

const diagnostic = id => StageHost.call('character.diagnostic',
  id === 'STAGE_CHIBI_READY' ? { id, thinkingClip: clips.thinking[0] === 'thinking' } : { id }).catch(() => {
  console.warn(id);
});

function fallback() {
  endPlayback('unavailable');
  stance = null;
  fidgetReturn = null;
  pendingExpression = null;
  reaction = focusTrack = prepareFocus = null;
  letterTrack = null;
  restTrack = prepareRest = null;
  restGoal = 'Stand';
  resumeLetter = false;
  player = model = null;
  onFirstDraw = null;
  prepareClip = null; warmGrabExtra=null; authoredGrab=null; thinkingReturn=null;
  clipPending = null;
  hitBands = null;
  lastHitKey = null;
  actionAssetMissing = false;
  pet.classList.remove('chibi-live');
  StageHost.refreshRegions?.();
}

// Keep the last rendered pose at the canvas' exact desktop bounds while the
// replacement body and its handoff textures load. Never expose the small fallback.
let heldOutfit = null;
function holdOutfit(id) {
  if (!player || !pet.classList.contains('chibi-live') || heldOutfit) return;
  const layer = document.createElement('canvas');
  layer.width = player.canvas.width;
  layer.height = player.canvas.height;
  layer.className = 'wardrobe-pose';
  layer.getContext('2d').drawImage(player.canvas, 0, 0);
  pet.append(layer);
  pet.classList.add('wardrobe-held');
  heldOutfit = { id, layer };
}
function revealOutfit() {
  pet.classList.remove('wardrobe-changing');
  if (!heldOutfit) return;
  const { layer } = heldOutfit;
  heldOutfit = null;
  pet.classList.remove('wardrobe-held');
  if (StageHost.motion.matches || !player) { layer.remove(); return; }
  const timing = { duration: 180, easing: 'ease-in-out' };
  player.canvas.animate([{ opacity: 0 }, { opacity: 1 }], timing);
  layer.animate([{ opacity: 1 }, { opacity: 0 }], timing).finished.then(() => layer.remove(), () => layer.remove());
}
StageHost.on('wardrobe.committed', event => {
  if (!heldOutfit || heldOutfit.id === event.id) revealOutfit();
});

async function hydrate(event) {
  let wardrobeToken = event?.wardrobeToken;
  if (wardrobeToken) holdOutfit(wardrobeToken);
  const restoring = !wardrobeToken && !!heldOutfit;
  const wardrobeResult = ready => {
    if (!wardrobeToken) {
      if (restoring) revealOutfit();
      return;
    }
    const id = wardrobeToken;
    wardrobeToken = null;
    call('character.wardrobe.result', { id, ready });
  };
  pet.classList.toggle('wardrobe-changing', !!wardrobeToken || restoring);
  endPlayback('unavailable');
  pendingExpression = null;
  if(authoredGrab) {
    if(authoredGrab.phase==='land'||authoredGrab.phase==='done')call('character.release',{authored:true,finished:true});
    else call('character.release',{authored:true,cancelled:true});
    pointer=null;dragged=false;authoredGrab=null;authoredAnchorKey='';warmGrabExtra?.(null);
  }
  const version = ++loadVersion;
  fallback();
  bundleLoad?.abort();
  const controller = bundleLoad = new AbortController();
  const started = performance.now();
  let data;
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      const response = await fetch('character.bundle', { mode:'same-origin', cache:'no-store', signal:controller.signal });
      if (response.status === 404) { wardrobeResult(false); return; }
      if (!response.ok) throw new Error('STAGE_BUNDLE_UNAVAILABLE');
      data = await response.json();
      break;
    } catch {
      if (version !== loadVersion) return;
      diagnostic(attempt === 0 ? 'STAGE_BUNDLE_RETRY' : 'STAGE_BUNDLE_TRANSPORT_FAILED');
    }
  }
  if (version !== loadVersion || !data) { if(version === loadVersion) wardrobeResult(false); return; }
  performance.clearMeasures('character.bundle');
  performance.measure('character.bundle', { start: started, end: performance.now() });
  diagnostic('STAGE_BUNDLE_RECEIVED');
  try {
    const images = { clips: Object.create(null), facePatches: Object.create(null), props: Object.create(null) };
    async function load(uri) {
      if (typeof uri !== 'string' || !uri.startsWith('data:image/png;base64,') && !uri.startsWith('data:image/webp;base64,') &&
          !uri.startsWith('../shared-r4/art/minis/')) throw new Error('STAGE_INVALID_IMAGE');
      const img = new Image();
      img.src = uri;
      await img.decode();
      return img;
    }
    async function imagesFrom(target, sources) {
      await Promise.all(Object.entries(sources || {}).map(async ([id, uri]) => {
        target[id] = await load(uri);
      }));
    }
    const palette = data.faceAtlas?.uv_palette ? await StageFace.palette(data.faceAtlas) : null;
    if (version !== loadVersion) return;
    const loading = new Map();
    const warm = new Set(palette ? ['sit','head_pat','poke_cheek'] : ['sit']);
    const workClips = ['focus_enter','focus_work','focus_exit'];
    // A full work cycle has 240 frames. Avoid decoding a whole shard in
    // parallel or pinning its data URLs in the DOM image cache.
    async function projectedFrames(target, sources) {
      const keys=Object.keys(sources);
      for(let i=0;i<keys.length;i+=8){
        if(controller.signal.aborted)return;
        await Promise.all(keys.slice(i,i+8).map(async key=>{
          const uri=sources[key];
          const header=/^data:image\/(png|webp);base64,/.exec(uri);
          if(!header)throw Error('STAGE_INVALID_IMAGE');
          if(!Uint8Array.fromBase64 || typeof createImageBitmap!=='function'){
            target[key]=await load(uri);
            return;
          }
          const bytes=Uint8Array.fromBase64(uri.slice(header[0].length));
          target[key]=await createImageBitmap(new Blob([bytes],{type:'image/'+header[1]}));
        }));
      }
    }
    function disposeFrames(frames) {
      for(const frame of Object.values(frames || {}))frame.close?.();
    }
    const failed = new Set();
    const clipIds = new Set(data.clipIds);
    // Obsolete requests can reject after a replacement bundle is already live.
    // Only the current player's core and expression assets gate dialogue.
    let expressionsAvailable = true;
    function clipFailed(id) {
      if (version !== loadVersion) return;
      if (['sit','thinking','nod','greeting','holding_letter'].includes(id)) {
        expressionsAvailable = false;
        diagnostic('STAGE_CHIBI_DECODE_FAILED');
      } else diagnostic('STAGE_CHIBI_ACTION_ASSET_MISSING');
    }
    availableClipIds = clipIds;
    interactionConfig = PetInteraction.normalizeInteractionConfig(data.interaction);
    // Two authored takes: no mirroring of the asymmetric hair / expression.
    if (data.clips.poke_cheek?.segments?.left && data.clips.poke_cheek?.segments?.right) {
      const zone = interactionConfig.zones.find(z => z.id === 'cheek');
      if (zone) {
        zone.sided = true;
        zone.hit = {
          left: {bbox_norm:[.50,.35,.91,.49]},
          right:{bbox_norm:[.09,.35,.50,.49]}
        };
      }
    }
    dragController.reset(); authoredGrab=null; authoredAnchorKey='';
    if (data.clips.drag_leg?.authored_drag) {
      const leg=interactionConfig.zones.find(z=>z.id==='leg');
      if(leg) {
        leg.sided=true;
        leg.hit={left:{socket:'ankle_socket_l',radius_px:48},right:{socket:'ankle_socket_r',radius_px:48}};
      }
    }
    const daily = data.clips.nod?.schema==='chibi-clip/3' && data.clips.thinking?.schema==='chibi-clip/3';
    fidgetScheduler = new PetInteraction.IdleFidgetScheduler(interactionConfig, clipIds, Math.random, daily);
    fidgetScheduler.reset(performance.now());
    let wanted = 'sit', extraWanted=null;
    function activeFrameSet(id) {
      const segments = data.clips[id]?.segments;
      if (!segments) return null;
      // StanceTurn draws from the same shard as the idle loop. Without its
      // poses the player falls back to the nearest loaded standing frame.
      const list = id === 'sit' && segments.loop
        ? [segments.loop, segments.turn_front, segments.turn_back].filter(Boolean)
        : Object.values(segments);
      const allowed = new Set();
      for (const seg of list) {
        for (let idx = seg.start_frame; idx <= seg.end_frame; idx++) allowed.add(String(idx));
      }
      return allowed.size > 0 ? allowed : null;
    }
    async function clipImages(id) {
      if (images.clips[id]) return;
      if (!clipIds.has(id)) return;
      if (loading.has(id)) return loading.get(id);
      const loaded = Object.create(null);
      const next = (async () => {
        const response = await fetch('character.bundle?clip=' + encodeURIComponent(id),
          { mode: 'same-origin', cache: 'no-store', signal: controller.signal });
        if (!response.ok) throw new Error('STAGE_CLIP_UNAVAILABLE');
        const frames = await response.json();
        if (version !== loadVersion) return;
        const allowed = activeFrameSet(id);
        const filtered = allowed
          ? Object.fromEntries(Object.entries(frames).filter(([k]) => allowed.has(k)))
          : frames;
        const decode=data.clips[id].schema==='chibi-clip/3' ? projectedFrames : imagesFrom;
        await Promise.all([decode(loaded, Object.keys(filtered).length > 0 ? filtered : frames),
          palette ? StageFace.prepare(data.clips[id]) : null]);
        if (version===loadVersion && (warm.has(id) || id === wanted || id === extraWanted)) {
          images.clips[id] = loaded;
          fidgetScheduler.ready(id, performance.now());
          if (clipPending===id && clips[action]?.[0]===id) {
            clipPending=null;
            actionAt=performance.now();
          }
        } else disposeFrames(loaded);
      })().finally(() => loading.delete(id));
      loading.set(id, next);
      return next;
    }
    function discardClip(id) {
      disposeFrames(images.clips[id]);
      delete images.clips[id];
    }
    warmGrabExtra = id => {
      if(!id){
        // A normal return to idle does not call prepareClip. Release the
        // grab and its optional dizzy tail, including a late decode.
        if (wanted===extraWanted || data.clips[wanted]?.authored_drag) wanted='sit';
        for(const key of Object.keys(images.clips)){
          if(!warm.has(key) && (key===extraWanted || data.clips[key]?.authored_drag)) discardClip(key);
        }
        extraWanted=null;
        return;
      }
      if(!clipIds.has(id))return;
      extraWanted=id;clipImages(id).catch(()=>{});
    };
    prepareClip = id => {
      if (!clipIds.has(id)) {
        if (id === 'holding_letter' || id === 'pending_cue') id = 'sit';
        else if (id === 'catch') id = 'greeting';
        else if (clipFallbacks[id] && clipIds.has(clipFallbacks[id])) id = clipFallbacks[id];
      }
      wanted = id;
      for (const existing of Object.keys(images.clips)) {
        if (!warm.has(existing) && existing !== id && existing !== extraWanted && existing !== authoredGrab?.clipId)
          discardClip(existing);
      }
      if (failed.has(id) || !clipIds.has(id)) return false;
      if (images.clips[id]) return false;
      clipPending = id;
      if (!loading.has(id)) clipImages(id).then(() => {
        if (version === loadVersion && wanted === id) {
          paint(performance.now(), true);
          schedulePaint();
        }
      }).catch(() => {
        if (version !== loadVersion) return;
        if (clipPending === id) clipPending = null;
        failed.add(id);
        clipFailed(id);
      });
      return true;
    };
    await Promise.all([
      load(data.fgMaskUri).then(img => { images.fgMask = img; }),
      imagesFrom(images.facePatches, data.facePatchUris),
      imagesFrom(images.props, { ...data.propUris,
        letter: data.propUris?.letter || '../shared-r4/art/minis/chat-preview.png',
        journal: '../shared-r4/art/minis/journal-preview.png',
        focus: '../shared-r4/art/minis/focus-preview.png', todo: '../shared-r4/art/minis/todo-preview.png',
        settings: '../shared-r4/art/minis/settings-preview.png'
      }),
      clipImages('sit')
    ]);
    if (version !== loadVersion) return;
    model = { clips: data.clips, faceAtlas: data.faceAtlas, images, palette };
    if (palette && data.clips.rest_sleep && data.clips.tired_hold) {
      restTrack = new StageFace.RestTrack();
      let batch=null;
      // Decode the requested family, including the return path, on demand.
      prepareRest = goal => {
        if (!goal) {
          for (const id of batch?.ids || []) {
            warm.delete(id);
            disposeFrames(images.clips[id]);
            delete images.clips[id];
          }
          batch=null;
          return false;
        }
        const nap=goal==='Nap';
        if (batch && batch.nap!==nap) prepareRest(null);
        if (!batch) {
          const current=batch={ids:StageFace.RestTrack.group(goal),nap,ready:false};
          current.ids.forEach(id=>warm.add(id));
          (async()=>{
            for(const id of current.ids){
              if(version!==loadVersion || current!==batch)return;
              await clipImages(id);
            }
            current.ready=current.ids.every(id=>images.clips[id]);
          })().catch(()=>{
            if(current===batch)clipFailed('rest');
          });
        }
        return batch.ready;
      };
    }
    if (palette && letterClips.every(id=>clipIds.has(id) && data.clips[id]?.schema==='chibi-clip/3'))
      letterTrack = new StageFace.LetterTrack();
    if (palette && workClips.every(id=>clipIds.has(id))) {
      focusTrack = new StageFace.FocusTrack();
      let priming=null;
      prepareFocus = (active=true) => {
        if(!active){
          if(priming){
            priming=null;
            for(const id of workClips){
              warm.delete(id);
              disposeFrames(images.clips[id]);
              delete images.clips[id];
            }
          }
          return false;
        }
        if (!priming) {
          const current=priming={};
          workClips.forEach(id=>warm.add(id));
          (async()=>{
            for(const id of workClips){
              if(version!==loadVersion || priming!==current)return;
              await clipImages(id);
            }
          })().catch(()=>{ if(priming===current)clipFailed('focus'); });
        }
        return Boolean(images.clips.focus_enter);
      };
    }
    if (action === 'thinking_exit' || action === 'letter_exit' || normalizeBodyAction(action, data.clips) !== action) {
      action = normalizeBodyAction(requestedAction, data.clips);
      thinkingReturn = null;
      pet.dataset.state = action;
      actionAt = performance.now();
    }
    player = new ChibiCanvasPlayer($('#petCanvas'), model);
    onFirstDraw = () => {
      pet.classList.add('chibi-live');
      lastHitKey = null;
      StageHost.refreshRegions?.();
      if (expressionsAvailable) diagnostic('STAGE_CHIBI_READY');
      wardrobeResult(expressionsAvailable);
    };
    paint(performance.now(), true);
    if (palette) {
      const preload = ['head_pat','poke_cheek'];
      if (daily) preload.push('nod','thinking');
      if (letterTrack) preload.push(...letterClips,'greeting');
      for(const id of preload) {
        if(version !== loadVersion) return;
        warm.add(id);
        try { await clipImages(id); } catch { clipFailed(id); }
      }
    }
  } catch {
    if (version !== loadVersion) return;
    fallback();
    diagnostic('STAGE_CHIBI_DECODE_FAILED');
    wardrobeResult(false);
  }
}
function frameCadence(action) {
  if (stance && performance.now() < stance.end) return stance.ms;
  if (model?.palette && (speaking || model.clips[clips[action]?.[0]]?.schema === 'chibi-clip/3')) return 1000/30;
  if (action === 'run' || action === 'dragged' || (dragController.settling && !StageHost.motion.matches)) {
    return 1000 / 30;
  }
  const animatedIdle = model?.clips.sit?.authored_facing === 'front' && model.clips.sit.frames.length > 1;
  return 1000 / ((action === 'idle' || action === 'sit') && !animatedIdle || action === 'sleep' ? 6 : 12);
}

function resolveClipId(id) {
  if (model.clips[id] && availableClipIds.has(id)) return id;
  const fb = clipFallbacks[id];
  if (fb && model.clips[fb] && availableClipIds.has(fb)) return fb;
  return id;
}

function hasLetterSegment(name) {
  const range = model?.clips.holding_letter?.segments?.[name];
  const images = model?.images.clips.holding_letter;
  if (!range || !images) return false;
  return model.clips.holding_letter.frames.some(frame =>
    frame.index >= range.start_frame && frame.index <= range.end_frame && images[frame.index]);
}

function cancelRest() {
  if (!restTrack) return;
  restTrack=new StageFace.RestTrack();
  prepareRest(null);
  restGoal='Stand';
}

function restPose(now) {
  if (!restTrack) return null;
  if (StageHost.motion.matches || ['dragged','land','catch','walk-drawer','run'].includes(action)) {
    cancelRest();
    return null;
  }
  if (restGoal==='Stand' && !restTrack.active) {
    prepareRest(null);
    return null;
  }
  if (fidgetReturn || letterTrack?.last || focusTrack?.start!=null || stance?.progress(now)>0) return null;
  const group=restTrack.active ? (restTrack.nap?'Nap':'Sleep') : restGoal;
  if (!prepareRest(group)) return null;
  const pose=restTrack.step(now,restGoal);
  if (!pose) prepareRest(null);
  return pose;
}

// Let the displayed pose reach standing before sampling the live action.
// No queue: a later turn can replace the destination, and contact cuts in.
const dailyDestinations=new Set(['sit','idle','write_journal','holding_letter','nod','thinking','greet_proactive']);
function finishDailyPose(now) {
  if(StageHost.motion.matches || !dailyDestinations.has(action))return null;
  if(!working && focusTrack?.start!=null && prepareFocus()){
    const pose=focusTrack.step(now,false);
    if(pose)return pose;
    prepareFocus(false);
    actionAt=now;
  }
  if(letterTrack?.ending && action!=='holding_letter'){
    const pose=letterTrack.step(now,false);
    if(pose)return pose;
    actionAt=now;
  }
  return null;
}

function paint(now, force = false) {
  if (playback && (document.hidden || pauseRendering || StageHost.motion.matches))endPlayback('unavailable');
  if (pet.classList.contains("handoff-active")) {
    endPlayback('preempted');
    stance = fidgetReturn = null; cancelRest(); return true;
  }
  if (!player || pauseRendering || document.hidden || (!force && now < nextFrame)) return false;
  let returningIndex = null;
  if (fidgetReturn) {
    const f=fidgetReturn;
    const n=Math.floor((now-f.at)*24/1000);
    actionAt=now;
    if (n>=f.length || StageHost.motion.matches) fidgetReturn=null;
    else returningIndex=f.from+f.step*Math.max(0,n);
  }
  const stand = model.clips.sit;
  if (StageHost.motion.matches) stance = null;
  else if (!stance && stand?.segments?.turn_front && stand.segments.turn_back && stand.output?.fps === 24)
    stance = new PetInteraction.StanceTurn(stand);
  const frameInterval = 1000 / (model.clips[clips[action]?.[0]]?.output?.fps || 12);
  const interval = action === 'run' ? frameInterval / 2.5 : frameInterval;
  const cadence = frameCadence(action);
  nextFrame = force || now - nextFrame >= cadence ? now + cadence : nextFrame + cadence;
  let [rawClip, segment] = clips[action] || clips.idle;
  let clip = resolveClipId(rawClip);
  if (clip !== rawClip && clip === 'react_touch') {
    segment = 'once';
  }
  let clipSegments = model.clips[clip]?.segments;
  if (action === 'head_pat' && clipSegments?.once) segment = 'once';
  if (action === 'poke_cheek' && clipSegments?.[cheekSegment]) segment = cheekSegment;
  if (action === 'greet_ack' && !clipSegments?.ack) {
    segment = clipSegments?.exit ? 'exit' : 'loop';
  } else if (action === 'greet_exit' && !clipSegments?.exit) {
    segment = 'loop';
  }
  let definition = clipSegments?.[segment];
  if (action === 'thinking_exit' && thinkingReturn?.reverse) {
    segment = 'entry';
    definition = { start_frame: clipSegments.entry.start_frame,
      end_frame: thinkingReturn.from, playback: 'once' };
  }
  let atRest = action === 'idle' || action === 'sit';
  const activeDrag = !authoredGrab && (action === 'dragged' || action === 'land' || dragController.settling)
    ? dragController.step(now, StageHost.motion.matches)
    : null;
  const turningGrab = stance && action==='dragged' && frontClips.has(authoredGrab?.clipId) && stance.progress(now)<1;
  const authoredSample=authoredGrab && (action==='dragged'||action==='land')
    ? authoredGrab.step(now, !turningGrab && Boolean(model.images.clips[authoredGrab.phase==='land' ? authoredGrab.releaseFrames?.[authoredGrab.releasePos]?.clip : authoredGrab.clipId]),StageHost.motion.matches):null;
  if(authoredSample) {
    clip=authoredSample.clip;segment=authoredSample.segment;
    clipSegments=model.clips[clip]?.segments;
    definition={start_frame:authoredSample.index,end_frame:authoredSample.index,playback:'once'};
  } else if(authoredGrab?.phase==='done' && action==='land') {
    atRest=true;
    if(!authoredGrab.completionSent){authoredGrab.completionSent=true;call('character.release',{authored:true,finished:true});}

  } else if (action === 'dragged' && activeDrag) {
    clip = resolveClipId(activeDrag.clipId);
    clipSegments = model.clips[clip]?.segments;
    segment = clipSegments?.[activeDrag.segment] ? activeDrag.segment : (clipSegments?.hold ? 'hold' : segment);
    definition = clipSegments?.[segment];
  } else if (action === 'land' && !authoredGrab) {
    if (dragController.dizzy && model.clips.land_dizzy && availableClipIds.has('land_dizzy')) {
      clip = 'land_dizzy';
      clipSegments = model.clips.land_dizzy?.segments;
      segment = clipSegments?.once ? 'once' : Object.keys(clipSegments || {})[0] || 'once';
    } else if (activeDrag) {
      clip = resolveClipId(activeDrag.clipId);
      clipSegments = model.clips[clip]?.segments;
      segment = clipSegments?.land ? 'land' : (model.clips['drag-land']?.segments?.land ? 'land' : segment);
      if (!clipSegments?.[segment]) {
        clip = 'drag-land';
        clipSegments = model.clips['drag-land']?.segments;
      }
    }
    definition = clipSegments?.[segment];
  }

  const waking=restTrack?.active;
  const resting = restPose(now);
  const returning = resting ? null : finishDailyPose(now);
  const settling = resting || returning;
  if(settling || waking)actionAt=now;
  const loading = !settling && !atRest && !fidgetReturn && prepareClip?.(clip);
  const enteringFront = !atRest && frontClips.has(clip) &&
    !(clip==='thinking' && model.clips.thinking?.schema==='chibi-clip/3');
  let elapsed = loading ? 0 : (action === 'dragged' && activeDrag ? Math.max(0, now - activeDrag.segmentStartedAt) : Math.max(0, now - actionAt));
  // The first hold frame and the first exit frame share a pose. Follow
  // the shorter arc of the loop to that seam before lowering the hand.
  let seamIndex = null;
  if (action==='thinking_exit' && thinkingReturn?.distance) {
    const n = Math.floor(elapsed / interval);
    if (n < thinkingReturn.distance) {
      seamIndex = thinkingReturn.from + n * thinkingReturn.direction;
      segment = 'loop';
      definition = clipSegments.loop;
      elapsed = 0;
    } else elapsed -= thinkingReturn.distance * interval;
  }
  if (!atRest && !loading) {
    if ((action === 'greet_proactive' || action === 'thinking' ||
        (action === 'holding_letter' && hasLetterSegment('entry'))) && clipSegments?.entry) {
      const entryDef = clipSegments.entry;
      const entryMs = (entryDef.end_frame - entryDef.start_frame + 1) * interval;
      if (elapsed < entryMs) {
        segment = 'entry';
        definition = entryDef;
      } else {
        segment = 'loop';
        definition = clipSegments.loop;
        elapsed -= entryMs;
      }
    }
  }
  const effectiveOneShot = oneShotActions.has(action) || (action === 'head_pat' && segment === 'once') ||
    (clip !== rawClip && clip === 'react_touch') ||
    (action === 'greet_proactive' && !clipSegments?.entry);
  if (proxyClips.has(clip) && !model.images.clips[clip]) {
    if (clip === 'catch' && (elapsed >= 850 || !model.images.clips.greeting)) segment = 'drop_catch';
  } else if (!definition || !model.images.clips[clip] ||
      (action === 'holding_letter' && !hasLetterSegment(segment))) {
    if (!resting && !atRest && !actionAssetMissing && !loading) {
      actionAssetMissing = true;
      diagnostic('STAGE_CHIBI_ACTION_ASSET_MISSING');
    }
    atRest = true;
  } else if (effectiveOneShot && playback?.bodyStarted && !playback.bodyEnd &&
      lastPose(clip,segment)!=null && now-playback.last<=300 &&
      elapsed >= (definition.end_frame - definition.start_frame + 1) * interval && !playback.pinned) {
    // If a normal scheduling tick straddles the very last pose, paint it once
    // before changing clips. Never manufacture a receipt from elapsed time.
    playback.pinned=true;
    elapsed=(definition.end_frame-definition.start_frame)*interval;
  } else if (effectiveOneShot &&
      elapsed >= (definition.end_frame - definition.start_frame + 1) * interval) {
    atRest = true;
    elapsed -= (definition.end_frame - definition.start_frame + 1) * interval;
    if (action === 'thinking_exit' || action === 'letter_exit' || (action==='nod' && requestedAction!=='nod') ||
        (action==='greet_exit' && requestedAction!=='greet_exit')) {
      const follow = action==='thinking_exit' && thinkingReturn?.follow;
      action = follow || normalizeBodyAction(requestedAction, model.clips);
      thinkingReturn = null;
      actionAt = now;
      pet.dataset.state = action;
      if (follow) return paint(now,true);
      elapsed = 0;
    }
  }
  if (clip === 'catch' && model.images.clips.catch && elapsed >= 850) {
    segment = 'drop_catch';
    definition = model.clips.catch.segments[segment];
    elapsed -= 850;
  }
  if (atRest) {
    // A short head tap during a glance can span several frames. Keep this
    // specific gesture through its own reply. Strokes and lifts still preempt it.
    const peek=fidgetScheduler?.active?.clipId==='peek_side' ? fidgetScheduler.active : null;
    const canFidget = !settling && !letterTrack?.last && allowFidgets && !StageHost.motion.matches && !dragController.settling &&
      !working && (!speaking || peek?.caught) && (!pointer || (peek && headPress && !headPress.moved)) &&
      !loading && !fidgetReturn && focusTrack?.start==null &&
      (!fidgetScheduler?.daily || (action==='sit'||action==='idle') && emotion==='neutral') &&
      bubble.hidden && report.hidden && hardReminder.hidden;
    const fidget = fidgetScheduler?.tick(now, canFidget, model.clips);
    if (fidget && model.clips[fidget.clipId]) {
      clip = fidget.clipId;
      prepareClip?.(clip);
      if (model.images.clips[clip]) {
        const fSegs = model.clips[clip].segments || {};
        segment = fSegs.once ? 'once' : (fSegs.loop ? 'loop' : Object.keys(fSegs)[0] || 'once');
        definition = fSegs[segment];
        elapsed = Math.max(0, now - fidget.startedAt);
      } else {
        [clip, segment] = clips.idle;
        definition = model.clips[clip]?.segments?.[segment];
      }
    } else {
      [clip, segment] = clips.idle;
      definition = model.clips[clip]?.segments?.[segment];
    }
  }
  definition ??= { start_frame: 1, end_frame: 1, playback: 'once' };
  const span = Math.max(1, definition.end_frame - definition.start_frame + 1);
  const frameMs = action === 'run' ? interval : 1000 / (model.clips[clip]?.output?.fps || 12);
  const i = Math.max(0, Math.floor(elapsed / frameMs));
  const loop = definition.playback === 'loop' && (atRest || !effectiveOneShot);
  let frameIndex = action === 'thinking_exit' && thinkingReturn?.reverse && !atRest
    ? definition.end_frame - Math.min(i, span - 1)
    : definition.start_frame + (loop ? i % span : Math.min(i, span - 1));
  if (seamIndex!=null) frameIndex=seamIndex;
  if (fidgetReturn) {
    clip=fidgetReturn.clip;
    segment='once';
    frameIndex=returningIndex;
    atRest=false;
  }
  // Never consume a body frame, a face receipt or a sound cue while turning.
  // Direct manipulation and handoff still own the pointer and window position.
  const direct = authoredGrab && !frontClips.has(authoredGrab.clipId);
  if (direct) stance = null;
  const wantFront = !settling && !fidgetReturn && enteringFront && (!atRest || loading) &&
    !(action==='land' && stance && stance.progress(now)<1);
  const turn = stance?.step(now, !!wantFront);
  if (turn || (stance && wantFront && loading)) {
    clip = 'sit';
    segment = turn?.segment || 'turn_front';
    frameIndex = turn?.index ?? stand.segments.turn_front.end_frame;
    if (wantFront) actionAt = Math.max(now, stance.end);
    nextFrame = Math.min(nextFrame, now+stance.ms);
  }
  if(focusTrack && !turn && !settling && !fidgetReturn){
    const eligible=!StageHost.motion.matches && (atRest || action==='write_journal');
    if(!eligible) {
      if(focusTrack.start!=null)focusTrack=new StageFace.FocusTrack();
      prepareFocus(false);
    }
    else if((working || focusTrack.start!=null) && prepareFocus()){
      const sample=focusTrack.step(now,working);
      if(sample){
        if(!model.images.clips[sample.clip])return true;
        clip=sample.clip;
        frameIndex=sample.index;
        segment=clip==='focus_work'?'loop':'once';
        atRest=false;
      } else prepareFocus(false);
    } else if(!working)prepareFocus(false);
  }
  if(letterTrack && !settling && !turn && !fidgetReturn && !working && !StageHost.motion.matches &&
      (action==='holding_letter' || atRest && letterTrack.last)) {
    if (letterClips.every(id=>model.images.clips[id])) {
      const pose=letterTrack.step(now,action==='holding_letter',resumeLetter);
      if(pose){
        clip=pose.clip;
        frameIndex=pose.index;
        segment=clip==='holding_letter'?'loop':'once';
        atRest=false;
      }
    } else {
      // Never jump straight to a decoded waiting pose during cold start.
      clip='sit';segment='loop';frameIndex=1;
    }
  }
  if (settling) {
    clip=settling.clip;
    if(!model.images.clips[clip])return true;
    frameIndex=settling.index;
    segment=model.clips[clip].segments.loop?'loop':'once';
    atRest=false;
  }
  const hasFaceOverlay = Boolean(model.clips[clip]?.face_overlay?.enabled);
  const fallbackEmotion = (action === 'head_pat' && !availableClipIds.has('head_pat')) ? 'happy'
    : (action === 'poke_cheek' && clip !== 'poke_cheek') ? 'shy'
    : (action === 'land' && dragController.dizzy) ? 'shy'
    : null;
  const preparing=playback && !playback.drawn && (settling || turn || fidgetReturn || action==='thinking_exit');
  const face = settling || preparing ? 'ordinary' : emotion === 'neutral' && action === 'thinking' ? 'thinking' :
    emotion === 'neutral' && fallbackEmotion ? fallbackEmotion :
    emotion === 'neutral' && action === 'react_touch' && hasFaceOverlay ? 'surprised' : emotions[emotion] || 'ordinary';
  const quietPose=resting && clip!=='rest_wake' && clip!=='rest_stand';
  const variant = face + '_' + (quietPose ? 'closed' : mouth);
  let eyeVariant;
  if (!StageHost.motion.matches && now < blinkUntil) eyeVariant = face + '_blink_half';
  else if (atRest && face === 'ordinary' && now % 4200 > 4030) eyeVariant = 'ordinary_blink_half';
  else if (face === 'sleepy' && now % 3800 > 2850) eyeVariant = 'sleepy_blink_closed';
  const hasDirectionalDrag = Boolean(model.clips['drag-land']?.segments?.drag_left);
  let renderFacing = facing;
  if (action === 'dragged' || action === 'land') {
    if (activeDrag?.mirrorX) renderFacing = 'left';
    else if (clipSegments?.drag_left || (clip === 'drag-land' && hasDirectionalDrag)) renderFacing = 'right';
  }
  if (model.clips[clip]?.authored_facing === 'front') renderFacing = 'right';
  renderedFacing = renderFacing;
  const showEffect = now - expressionEnd < 1200 || action === 'thinking' ||
    (action === 'react_touch' && hasFaceOverlay) || (action === 'land' && dragController.dizzy) || face === 'sleepy';
  const transform = authoredSample && !atRest ? authoredSample.transform :
    (action === 'dragged' || action === 'land' || dragController.settling) ? activeDrag?.transform || null : null;
  try {
    const observe = pendingExpression !== null && !settling && !loading && !turn && !fidgetReturn &&
      !letterTrack?.ending && action!=='thinking_exit';
    // Both 12 fps baked head pats switch to their gentle closed smile at F10.
    const smileFrame=model.palette && model.clips.head_pat?.face_overlay?.mode==='baked' ? 10 : 5;
    const cue = reaction && !loading && !StageHost.motion.matches && (
      (reaction.phase==='rest_wake' && restGoal==='Peek' && clip==='rest_wake' && frameIndex>=12 && frameIndex<=17) ||
      (reaction.phase==='rest_stand' && clip==='rest_stand' && frameIndex>=58 && frameIndex<=63) ||
      (['invitation','question'].includes(reaction.phase) && clip==='holding_letter' &&
        !letterTrack?.ending && frameIndex>=3 && frameIndex<=9) ||
      (reaction.phase==='greet_proactive' && clip==='greeting' && segment==='entry' &&
        frameIndex>=5 && frameIndex<=8) ||
      (['happy','shy','surprised'].includes(reaction.phase) && clip==='sit' && segment==='loop' &&
        reaction.phase===emotion && player.painter?.track.weights[['happy','shy','surprised'].indexOf(emotion)]>=.6) ||
      (reaction.phase==='nod' && clip==='nod' && frameIndex>=30 && frameIndex<=32) ||
      (reaction.phase==='thinking' && action==='thinking' && clip==='thinking' && segment==='entry' &&
        frameIndex>=25 && frameIndex<=27) ||
      (reaction.phase==='head_pat' && clip==='head_pat' && frameIndex>=smileFrame && frameIndex<=smileFrame+2) ||
      (reaction.phase==='poke_cheek' && clip==='poke_cheek') ||
      (reaction.phase==='focus_enter' && working && clip==='focus_enter' && frameIndex>=8 && frameIndex<=14) ||
      (reaction.phase==='caught' && clip==='peek_side' && frameIndex<=25) ||
      (['lift_head','lift_limb'].includes(reaction.phase) && action==='dragged' && pointer &&
        authoredGrab?.phase==='hold' && segment==='hold' && clip===authoredGrab.clipId) ||
      (reaction.phase==='land_dizzy' && action==='land' && authoredGrab?.phase==='land' &&
        ((clip==='land_dizzy' && segment==='dizzy') || (clip==='drag_leg' && segment==='land')) &&
        model.clips[clip]?.frames[frameIndex-1]?.face?.pose.dizzy>.2) ||
      (['land','land_quick'].includes(reaction.phase) && action==='land' && fullLanding && segment==='land' && clip!=='land_dizzy' &&
        (!authoredGrab || authoredGrab.atContact(frameIndex))) ||
      (reaction.phase==='focus_exit' && clip==='focus_exit' && frameIndex>=20 && frameIndex<=24));
    const canSound=!!model.clips.drag_head?.authored_drag && !loading && !turn && !fidgetReturn &&
      !StageHost.motion.matches && !document.hidden && !(clip==='letter_enter' && letterTrack?.ending) &&
      !(clip==='focus_enter' && !working);
    const observeHold=preview?.visible && !preview.held && preview.id===invitationReceipt &&
      action==='holding_letter' && clip==='holding_letter' && segment==='loop' &&
      !turn && !loading && !letterTrack?.ending && previewVisible(preview);
    const painted = player.render({ clip, segment, frameIndex, facing: renderFacing, held, faceVariant: variant, eyeVariant,
      observe:observe || observeHold || !!playback?.drawn || cue || (canSound && contactTrack.observe(clip,segment)) || !!onFirstDraw,
      speaking:speaking && !quietPose, reduced: StageHost.motion.matches,
      socialMood: letterTrack ? (preparing || returning ? 'ordinary' : emotions[emotion]) : null,
      effect: !settling && showEffect ? effects[face] : null, transform }, now);
    // Two messages can arrive on the same clock tick. A nominal face label
    // at zero blend weight is still the previous expression.
    const waitingForFace=playback?.face && painted?.face===playback.face &&
      player.painter?.track.intensity(playback.face)===0;
    if (observe && painted && !waitingForFace) {
      const id = pendingExpression;
      lastExpression = id;
      pendingExpression = null;
      // Report the resolved body and actual drawing operations, never the requested clip alone.
      const wantedClip=playback?.clip ?? clips[requestedAction]?.[0];
      const wantedFace=playback?.face ?? emotions[emotion];
      const body=painted.sourceClip===wantedClip && painted.frameIndex===frameIndex;
      call('character.expression', { id, body,
        face: painted.face===wantedFace, symbol: painted.symbol && face===wantedFace });
      if(playback?.id===id){
        playback.drawn=true;
        playback.last=now;
        playback.bodyStarted=body && playback.clip===clip;
      }
    }
    if(observeHold && painted?.sourceClip===clip && painted.frameIndex===frameIndex){
      preview.held=true;
      call('proactive.presented',{id:preview.id,phase:'held'});
    }
    const invitationReady=reaction?.phase!=='invitation' || (!invitationReceipt && !preview) ||
      (preview?.held && preview.id===invitationReceipt && previewVisible(preview));
    if(cue && invitationReady && painted?.sourceClip===clip && painted.frameIndex===frameIndex &&
        (!['happy','shy','surprised'].includes(reaction.phase) || painted.face===face)){
      consumed=reaction.id;
      if (reaction.phase==='caught' && fidgetScheduler?.active?.clipId==='peek_side')
        fidgetScheduler.active.caught=true;
      call('character.reaction.frame',reaction);
      reaction=null;
    }
    const contact=contactTrack.step(clip,segment,frameIndex,canSound,painted,
      segment==='land' && clip===authoredGrab?.clipId && authoredGrab.atContact(frameIndex));
    if(contact)StageHost.propSound?.(contact);
    if(playback?.drawn)observePlayback(now,painted,clip,segment,frameIndex,turn);
    pet.dataset.renderClip = clip;
    pet.dataset.renderSegment = segment;
    pet.dataset.renderIndex = String(player.lastFrameMeta?.index ?? frameIndex);
    if(authoredSample && !atRest){
      pet.dataset.grabPhase=turn ? segment : authoredGrab.phase;pet.dataset.grabTrack=authoredSample.track;
      if(action==='dragged' && pointer && dragged && authoredSample.anchor) {
        const rect=$('#petCanvas').getBoundingClientRect();
        const [gx,gy]=authoredSample.anchor;
        const ax=(rect.x+gx/512*rect.width)/innerWidth,ay=(rect.y+gy/512*rect.height)/innerHeight;
        if(Number.isFinite(ax)&&Number.isFinite(ay)&&ax>=0&&ax<=1&&ay>=0&&ay<=1){
          pet.dataset.grabAnchor=JSON.stringify([ax,ay]);
          const k=ax.toFixed(5)+','+ay.toFixed(5);
          if(k!==authoredAnchorKey){authoredAnchorKey=k;call('character.move',{authored:true,x:ax,y:ay});}
        }
      }
    } else if (!authoredGrab) {
      delete pet.dataset.grabPhase;delete pet.dataset.grabTrack;delete pet.dataset.grabAnchor;
    }
    const scaleValue = pet.style?.getPropertyValue?.('--role-scale') || '1';
    const liveFlag = pet.classList?.contains?.('chibi-live') ? 1 : 0;
    const hitKey = `${clip}|${segment}|${renderFacing}|${scaleValue}|${liveFlag}`;
    if (force || !hitBands || hitKey !== lastHitKey || (!atRest && now >= nextHitSample)) {
      nextHitSample = now + 250;
      if (!hitBands || hitKey !== lastHitKey || !atRest) {
        lastHitKey = hitKey;
        const bands = measureAlpha(player.canvas);
        if (JSON.stringify(bands) !== JSON.stringify(hitBands)) {
          hitBands = bands;
          StageHost.refreshRegions?.();
        }
      }
    }
    // Hydration may finish while suspended or hidden. A later visible paint
    // must establish readiness just as an immediate first paint would.
    if (onFirstDraw && painted) {
      const announce = onFirstDraw;
      onFirstDraw = null;
      announce();
    }
    return true;
  } catch {
    fallback();
    diagnostic('STAGE_CHIBI_RENDER_FAILED');
    return false;
  }
}
function measureAlpha(source) {
  if (!hitContext) return [];
  const w = hitCanvas.width, h = hitCanvas.height;
  hitContext.clearRect(0, 0, w, h);
  hitContext.drawImage(source, 0, 0, w, h);
  const data = hitContext.getImageData(0, 0, w, h).data;
  const bands = [];
  let minX = w, minY = h, maxX = -1, maxY = -1;
  for (let y = 0; y < h; y++) {
    let start = -1;
    for (let x = 0; x <= w; x++) {
      const opaque = x < w && data[(y * w + x) * 4 + 3] >= 100;
      if (opaque) {
        if (x < minX) minX = x;
        if (x > maxX) maxX = x;
        if (y < minY) minY = y;
        if (y > maxY) maxY = y;
      }
      if (opaque && start < 0) start = x;
      if (!opaque && start >= 0) {
        bands.push([start / w, y / h, (x - start) / w, 1 / h]);
        start = -1;
      }
    }
  }
  alphaBbox = maxX >= minX
    ? [(minX / w) * 512, (minY / h) * 512, ((maxX + 1) / w) * 512, ((maxY + 1) / h) * 512]
    : null;
  return bands.slice(0, 124);
}

function schedulePaint() {
  clearTimeout(timer);
  if (pauseRendering || document.hidden) return;
  const cadence=frameCadence(action);
  // Authored grabs advance one frame per full 12 fps interval. Compensating
  // their timer for paint time can turn an 84 ms tick into an early 83 ms one.
  const delay=model?.palette && !authoredGrab && !pet.classList.contains('handoff-active')
    ? Math.max(1, Math.min(cadence,nextFrame-performance.now())) : cadence;
  timer = setTimeout(() => {
    paint(performance.now());
    schedulePaint();
  }, Math.ceil(delay));
}


let pointer = null, dragged = false, moveRaf = 0, pointerId = null;
let headPress = null, headTap = false;
pet.addEventListener('contextmenu', event => {
  if (!event.isTrusted) return;
  event.preventDefault();
  if (!pet.classList.contains('wardrobe-changing')) call('character.wardrobe.menu');
});
pet.onpointerdown = event => {
  if (pet.classList.contains('wardrobe-changing')) return;
  if (pointer || event.button !== 0 || pet.classList.contains("handoff-active")) return;
  pointer = [event.screenX, event.screenY];
  pointerId = event.pointerId;
  headTap = false;
  dragged = false;
  pet.setPointerCapture(event.pointerId);
  const canvasEl = $('#petCanvas');
  const rect = (player && canvasEl ? canvasEl : pet).getBoundingClientRect();
  const nx = rect.width > 0 ? Math.min(1, Math.max(0, (event.clientX - rect.left) / rect.width)) : 0.5;
  const ny = rect.height > 0 ? Math.min(1, Math.max(0, (event.clientY - rect.top) / rect.height)) : 0.5;
  const cx = nx * 512, cy = ny * 512;
  const dragHit = PetInteraction.resolveHitZone(interactionConfig, cx, cy, player?.lastFrameMeta, alphaBbox, renderedFacing, 'drag');
  const authoredPat = model?.palette && model.clips.head_pat?.segments?.once;
  lastTapHit = PetInteraction.resolveHitZone(interactionConfig, cx, cy, player?.lastFrameMeta, alphaBbox, renderedFacing, 'tap', !!authoredPat);
  if (restTrack?.active || (authoredPat && lastTapHit.tapZoneId === 'head')) {
    // Defer the native grab until direction is known. A stroke must never
    // move the window, enter the shake history or generate a landing.
    headPress = { event, rect, cx, cy, moved:false, stroked:false, restHit:restTrack?.active ? dragHit : null };
    return;
  }
  beginGrab(event, rect, cx, cy, dragHit);
};
function beginGrab(event, rect, cx, cy, dragHit) {
  const scaleDip = rect.width > 0 ? rect.width / 512 : 1;
  const screenPivotX = renderedFacing === 'left' ? 512 - dragHit.pivotPx[0] : dragHit.pivotPx[0];
  const targetOffsetDipX = (256 - screenPivotX) * scaleDip;
  const targetOffsetDipY = (256 - dragHit.pivotPx[1]) * scaleDip;
  const lockMs = dragHit.zone?.drag?.anchor_lock_ms ?? 140;
  dragController.start(performance.now(), event.screenX ?? 0, event.screenY ?? 0, dragHit, availableClipIds, model?.clips);
  const dragId=dragHit.id==='torso' && model?.clips.drag_collar?.authored_drag?'drag_collar':dragController.clipId;
  const doc=model?.clips[dragId];
  authoredGrab=doc?.authored_drag?.schema==='stage-grab/1' && !StageHost.motion.matches
    ? new PetInteraction.AuthoredGrabMotion(dragId,doc,dragHit.side,pointer,rect.width,[cx,cy]) : null;
  authoredAnchorKey='';
  if(authoredGrab) {
    dragController.reset();
    call('character.grab',{authored:true,zone:dragHit.id,side:dragHit.side,x:event.clientX/innerWidth,y:event.clientY/innerHeight});
  } else {
    if (dragController.clipId && prepareClip) prepareClip(dragController.clipId);
    call('character.grab', { zone: dragHit.id, side: dragHit.side, targetOffsetDipX, targetOffsetDipY, anchorLockMs: lockMs });
  }
}
pet.onpointermove = event => {
  if (!pointer || (event.pointerId != null && event.pointerId !== pointerId)) return;
  const dx = Math.abs(event.screenX - pointer[0]), up = pointer[1] - event.screenY;
  if (!dragged && Math.hypot(dx, up) < 7) return;
  if (headPress) {
    if (headPress.stroked || event.buttons === 0) return;
    headPress.moved = true;
    const threshold = Math.min(18, Math.max(8, headPress.rect.width * .04));
    if (up >= threshold && up >= dx) {
      const start = headPress;
      headPress = null;
      beginGrab(start.event, start.rect, start.cx, start.cy, start.restHit || lastTapHit);
    } else {
      if (dx >= threshold && dx >= 1.5 * Math.abs(up) && Math.abs(up) <= threshold * 1.5) {
        headPress.stroked = true;
        if (action !== 'head_pat' && !pet.classList.contains('handoff-active'))
          call('proactive.click', {zone:'head',gesture:'stroke'});
      }
      return;
    }
  }
  if(!dragged && authoredGrab){
    emotionMotion?.cancel();prepareClip?.(authoredGrab.clipId);warmGrabExtra?.('land_dizzy');
  }
  dragged = true;
  if(authoredGrab)authoredGrab.move(performance.now(),event.screenX??0,event.screenY??0);
  else dragController.move(performance.now(), event.screenX ?? 0, event.screenY ?? 0);
  if (!moveRaf) moveRaf = requestAnimationFrame(() => {
    moveRaf = 0;
    if(pointer && authoredGrab && authoredAnchorKey) {
      const [x,y]=authoredAnchorKey.split(',').map(Number);
      call('character.move',{authored:true,x,y});
    } else if(pointer)call('character.move');
  });
};
function release(event) {
  if (!pointer || (event.pointerId != null && event.pointerId !== pointerId)) return;
  pointerId = null;
  if (headPress) {
    headTap = event.type === 'pointerup' && !headPress.moved;
    dragged = !headTap; // suppress the browser click after a stroke or cancellation
    headPress = null;
    pointer = null;
    return;
  }
  if (moveRaf) { cancelAnimationFrame(moveRaf); moveRaf = 0; }
  if(authoredGrab) {
    if(dragged && event.type==='pointerup' && authoredAnchorKey) {
      const [x,y]=authoredAnchorKey.split(',').map(Number);call('character.move',{authored:true,x,y});
    }
    pointer=null;
    if(dragged && event.type==='pointerup') {
      const ready=model?.images.clips[authoredGrab.clipId];
      const result=ready?authoredGrab.release(performance.now(),model?.images.clips.land_dizzy?model.clips.land_dizzy:null):null;
      if(result) {
        const rect=$('#petCanvas').getBoundingClientRect();
        fullLanding=!result.partial && authoredGrab.spec.kind!=='ankle' && authoredGrab.shakes<4 &&
          authoredGrab.releaseFrames.every(row=>row.segment==='land');
        call('character.release',{authored:true,durationMs:result.durationMs,partial:result.partial,
          completeLanding:fullLanding,dizzy:authoredGrab.shakes>=4,
          settleX:result.shift[0]/512*rect.width/innerWidth,settleY:result.shift[1]/512*rect.height/innerHeight});
      } else {authoredGrab=null;warmGrabExtra?.(null);call('character.release',{authored:true,cancelled:true});}
    } else {authoredGrab=null;warmGrabExtra?.(null);call('character.release',{authored:true,cancelled:true});}
    authoredAnchorKey='';return;
  }
  if (dragged && event.type === 'pointerup') call('character.move');
  pointer = null;
  const dragDoc=model?.clips[dragController.clipId];
  const lift=dragDoc?.segments?.lift;
  fullLanding=Boolean(dragged && event.type==='pointerup' && !dragController.dizzy && dragDoc?.segments?.land &&
    dragDoc?.segments?.hold && lift && performance.now()-dragController.dragStartedAt >=
    (lift.end_frame-lift.start_frame+1)*1000/(dragDoc.output?.fps||12));
  dragController.release(performance.now());
  call('character.release',{completeLanding:fullLanding,dizzy:dragController.dizzy,cancelled:event.type!=='pointerup'});
}
pet.onpointerup = pet.onpointercancel = pet.onlostpointercapture = release;
pet.onclick = event => {
  if (!dragged || event.detail === 0) {
    call('proactive.click', headTap && event.detail !== 0 ? {zone:'head',gesture:'tap',
      caught:pet.dataset.renderClip==='peek_side' && Number(pet.dataset.renderIndex)<=25} :
      { zone: lastTapHit?.tapZoneId || null, side: lastTapHit?.side || null });
  }
  headTap = false;
  dragged = false;
};
function choosePreview(event,command) {
  // A real selection on a visible button can beat the second animation frame.
  // Post in order so an immediate open cannot retire a valid presentation.
  if(event?.isTrusted && previewVisible(preview))reportPreview(preview);
  call(command,{id:bubbleId});
}
$('#bubbleOpen').onclick = event => choosePreview(event,'proactive.open');
$('#bubbleDismiss').onclick = event => choosePreview(event,'proactive.dismiss');
$('#reportOpen').onclick = () => call('proactive.click');
$('#reportDismiss').onclick = () => call('report.dismiss');
$('#reminderOpen').onclick = () => call('reminder.open', { id: reminderId });
$('#reminderDismiss').onclick = () => call('reminder.dismiss');

StageHost.on('character.preferences', e => {
  pet.style?.setProperty?.('--role-scale', (e.preferences?.scale || 100) / 100);
  lastHitKey = null;
  if (player) paint(performance.now(), true);
  else StageHost.refreshRegions?.();
});
StageHost.on('character.preview', e => {
  portrait.src = e.image?.startsWith('data:image/png;base64,') ? e.image : defaultPortrait;
  if (!player) { hitBands = null; lastHitKey = null; }
});
portrait.addEventListener?.('load', () => StageHost.refreshRegions?.());
StageHost.on('character.suspend', e => {
  pauseRendering = e.suspended === true;
  if(pauseRendering)invalidatePreviewSamples();
  else observePreview();
  if (pauseRendering) {
    endPlayback('unavailable');
    cancelRest();
    fidgetReturn=null;
    fidgetScheduler?.reset(performance.now());
    pendingExpression = null;
    reaction=null;
    if(focusTrack){focusTrack=new StageFace.FocusTrack();prepareFocus(false);}
    if(letterTrack)letterTrack=new StageFace.LetterTrack();
    if (action === 'letter_exit' || action === 'thinking_exit') {
      action = normalizeBodyAction(requestedAction, model?.clips);
      thinkingReturn = null;
      actionAt = performance.now();
      pet.dataset.state = action;
    }
  }
  if (!pauseRendering && player) {
    pet.classList.toggle('chibi-live', paint(performance.now(), true));
  }
  schedulePaint();
});
// The private receipt is local to one presentation. A delivery decision alone
// cannot establish that a preview ever had a visible rendering opportunity.
function previewVisible(p) {
  if(!p || p!==preview || pauseRendering || document.hidden || bubble.hidden)return false;
  const button=$('#bubbleOpen');
  if(!button.textContent?.trim() || button.hidden ||
     button.checkVisibility?.({opacityProperty:true,visibilityProperty:true})===false)return false;
  const box=button.getBoundingClientRect();
  return box.width>0 && box.height>0 && box.right>0 && box.bottom>0 &&
    box.left<window.innerWidth && box.top<window.innerHeight;
}

function invalidatePreviewSamples() {
  if(preview && !preview.visible)preview={...preview,checking:false,retries:0};
}

function reportPreview(p) {
  if(p!==preview || p.visible)return;
  p.checking=false;
  p.visible=true;
  call('proactive.presented',{id:p.id,phase:'visible'});
}

function observePreview() {
  const p=preview;
  if(!p || p.visible || p.checking || pauseRendering || document.hidden)return;
  p.checking=true;
  const sample=(second)=>{
    if(p!==preview || p.visible)return;
    if(!previewVisible(p)){
      p.checking=false;
      if(!pauseRendering && !document.hidden && ++p.retries<=6)setTimeout(observePreview,120);
    } else if(!second)requestAnimationFrame(()=>sample(true));
    else reportPreview(p);
  };
  requestAnimationFrame(()=>sample(false));
}

StageHost.on('proactive.bubble', e => {
  if(!e.id || !/^[a-f0-9]{32}$/.test(e.receipt))preview=null;
  else if(preview?.id!==e.receipt || e.id!==bubbleId)
    preview={id:e.receipt,visible:false,held:false,checking:false,retries:0};
  bubbleId = e.id;
  bubble.hidden = !bubbleId;
  $('#bubbleOpen').textContent = e.text || '';
  StageHost.refreshRegions?.();
  observePreview();
});
StageHost.on('character.report', e => { report.hidden = !e.visible; StageHost.refreshRegions?.(); });
StageHost.on('character.reminder', e => {
  reminderId = e.id || null;
  hardReminder.hidden = !e.title;
  $('#reminderOpen').textContent = e.title ? '到点提醒：' + e.title : '';
  StageHost.refreshRegions?.();
});
StageHost.on('character.drop-target', e => { pet.dataset.dropTarget = String(e.active); });
let dropErrorTimer;
StageHost.on('character.drop-error', () => {
  const notice = $('#dropError');
  notice.hidden = false;
  clearTimeout(dropErrorTimer);
  dropErrorTimer = setTimeout(() => { notice.hidden = true; }, 2800);
});
StageHost.on('character.changed', hydrate);
let requestedAction = action;
StageHost.on('character.frame', e => {
  invitationReceipt=e.invitationReceipt??null;
  restGoal=['Nap','Seat','Sleep','Peek'].includes(e.restGoal) ? e.restGoal : 'Stand';
  speaking = e.speaking === true;
  working = e.working === true;
  reaction=e.reactionId && e.reactionId!==consumed ? {id:e.reactionId,phase:e.reactionAction}:null;
  pendingExpression = e.expressionId && e.expressionId !== lastExpression ? e.expressionId : null;
  trackExpression(e);
  // The approved daily gestures share the idle stance at both ends.
  // Settle through the nearer end on a turn start. Physical input always cuts in.
  const nextAction = normalizeBodyAction(e.action, model?.clips);
  if (letterTrack) {
    if (StageHost.motion.matches || !dailyDestinations.has(nextAction)) {
      letterTrack=new StageFace.LetterTrack();
    } else if (action==='holding_letter' && nextAction!=='holding_letter') {
      letterTrack.finish(e.releaseLetter===true);
    }
    if (nextAction==='holding_letter' && action!=='holding_letter') resumeLetter=e.resumeLetter===true;
  }
  const conversation = nextAction==='thinking' || nextAction==='nod' ||
    nextAction==='greet_proactive' || (letterTrack && nextAction==='holding_letter');
  if (StageHost.motion.matches || !dailyDestinations.has(nextAction)) {
    fidgetReturn=null;
  } else if (!fidgetReturn && fidgetScheduler?.active &&
      (conversation || working || (allowFidgets && e.allowFidgets===false))) {
    const clip=fidgetScheduler.active.clipId;
    const doc=model?.clips[clip],from=Number(pet.dataset.renderIndex);
    if (doc?.schema==='chibi-clip/3' && pet.dataset.renderClip===clip && Number.isInteger(from)) {
      const left=doc.frames.length-from+1;
      fidgetReturn={clip,from,at:performance.now(),step:from<left?-1:1,length:Math.min(from,left)};
    }
  }
  if (allowFidgets !== (e.allowFidgets !== false)) {
    allowFidgets = e.allowFidgets !== false;
    fidgetScheduler?.reset(performance.now());
  }
  if (!model?.palette && !authoredGrab && !pet.classList.contains('handoff-active') && !StageHost.motion.matches && (e.emotion !== emotion || (e.facing !== facing && e.action !== 'dragged'))) {
    const changingFace = e.emotion !== emotion;
    emotionMotion?.cancel();
    emotionMotion = pet.animate(
      [{ scale: '1' }, { scale: changingFace ? '1.025 .96' : '.86 1' }, { scale: '1' }],
      { duration: changingFace ? 150 : 60 }
    );
    if (changingFace) {
      expressionEnd = performance.now();
      blinkUntil = expressionEnd + 80;
      setTimeout(() => paint(performance.now(), true), 82);
    }
  }
  const keepNod = requestedAction==='nod' && model?.clips.nod?.schema==='chibi-clip/3' &&
    (action==='nod' || thinkingReturn?.follow==='nod') && allowFidgets && !working && !StageHost.motion.matches &&
    ['sit','idle'].includes(nextAction);
  if (keepNod) {
    // The semantic intent expires at 3 s. Finish its 4 s gesture locally,
    // unless a higher priority action interrupts it.
    requestedAction=e.action;
  } else if (requestedAction !== e.action) {
    const thinking = model?.clips.thinking?.segments;
    const displayedIndex = Number(pet.dataset.renderIndex);
    const isReturningToRest = nextAction === 'sit' || nextAction === 'idle';
    thinkingReturn = null;
    const dailyThink = model?.clips.thinking?.schema==='chibi-clip/3';
    const follow = dailyThink && ((nextAction==='nod' && model.clips.nod?.schema==='chibi-clip/3') ||
      (playback && nextAction==='greet_proactive' && model.clips.greeting?.schema==='chibi-clip/3'));
    if ((follow || (allowFidgets && isReturningToRest)) && !StageHost.motion.matches && action === 'thinking' &&
        pet.dataset.renderClip === 'thinking' && thinking?.entry && thinking?.exit &&
        Number.isInteger(displayedIndex)) {
      if (pet.dataset.renderSegment === 'entry' && displayedIndex > thinking.entry.start_frame &&
          displayedIndex < thinking.entry.end_frame) thinkingReturn = { reverse: true, from: displayedIndex };
      else if (pet.dataset.renderSegment === 'loop' || displayedIndex === thinking.entry.end_frame)
        thinkingReturn = { reverse: false };
      if (thinkingReturn && dailyThink) {
        thinkingReturn.follow=follow ? nextAction : null;
        if (pet.dataset.renderSegment==='loop') {
          const before=displayedIndex-thinking.loop.start_frame;
          const after=thinking.loop.end_frame+1-displayedIndex;
          Object.assign(thinkingReturn,{from:displayedIndex,direction:before<after?-1:1,distance:Math.min(before,after)});
        }
      }
    }
    // Only an explicit open from the displayed waiting loop can hand over the letter.
    // Missing assets, an early click or a dismissal all return directly to the live activity.
    const release = !letterTrack && e.releaseLetter === true && !StageHost.motion.matches && !pauseRendering &&
      action === 'holding_letter' && isReturningToRest && pet.dataset.renderClip === 'holding_letter' &&
      pet.dataset.renderSegment === 'loop' && hasLetterSegment('loop') && hasLetterSegment('exit');
    requestedAction = e.action;
    const endWave = action==='greet_proactive' && isReturningToRest && !StageHost.motion.matches &&
      model?.clips.greeting?.schema==='chibi-clip/3' && pet.dataset.renderClip==='greeting';
    action = endWave ? 'greet_exit' : release ? 'letter_exit' : thinkingReturn ? 'thinking_exit' : nextAction;
    if(authoredGrab && action!=='dragged' && action!=='land' && !pointer) {
      authoredGrab=null;authoredAnchorKey='';warmGrabExtra?.(null);
    }
    if (action === 'poke_cheek') cheekSegment = e.tapSide === 'left' ? 'left' : 'right';
    if (!Object.hasOwn(clips, e.action)) diagnostic('STAGE_CHIBI_UNKNOWN_ACTION');
    actionAt = performance.now();
    clipPending = null;
    actionAssetMissing = false;
    pet.dataset.state = action;
    if (action !== 'sit' && action !== 'idle') fidgetScheduler?.reset(actionAt);
  }
  ({ emotion, mouth, facing, held } = e);
  pet.dataset.facing = e.facing || 'right';
  pet.dataset.held = e.held || '';
  const sealed = $('#sealed');
  if (e.held && heldIcons[e.held]) sealed.src = '../shared-r4/art/minis/' + heldIcons[e.held];
  else if (e.action === 'holding_letter') sealed.src = '../shared-r4/art/minis/chat-preview.png';
  if (pet.dataset.priority !== 'P' + e.priority) pet.dataset.priority = 'P' + e.priority;
  if (player) {
    paint(performance.now(), true);
    schedulePaint();
  }
});
StageHost.ready(() => {
  const rect = pet.getBoundingClientRect();
  if (!hitBands && !player && heldOutfit) hitBands = measureAlpha(heldOutfit.layer);
  if (!hitBands && !player && portrait.complete && portrait.naturalWidth > 0) hitBands = measureAlpha(portrait);
  const shape = player || heldOutfit ? rect : portrait.getBoundingClientRect();
  const regions = hitBands?.length
    ? hitBands.map(([x, y, w, h]) => [shape.x + x * shape.width, shape.y + y * shape.height, w * shape.width, h * shape.height])
    : [[rect.x + rect.width * 0.22, rect.y + rect.height * 0.06, rect.width * 0.56, rect.height * 0.88]];
  const petRegions = regions.slice();
  for (const panel of [bubble, report, hardReminder]) {
    if (!panel.hidden) {
      const { x, y, width, height } = panel.getBoundingClientRect();
      regions.push([x, y, width, height]);
    }
  }
  return {regions,petRegions};
});
hydrate();
let handoffModule;
function loadHandoff(){
  StageHost.call('character.handoff.capability').then(x=>{
    if(x?.enabled) {
      handoffModule ??= import('./handoff/runtime.js');
      handoffModule.then(m=>m.configure(x.key)).catch(()=>{handoffModule=null;});
    } else handoffModule?.then(m=>m.configure(null)).catch(()=>{handoffModule=null;});
  }).catch(()=>{});
}
loadHandoff();
StageHost.on('character.changed',loadHandoff);
StageHost.on('character.preferences',loadHandoff);
addEventListener('stage-handoff-end',()=>{lastHitKey=null;paint(performance.now(),true);schedulePaint();});
addEventListener?.('pageshow', schedulePaint);
document.addEventListener?.('visibilitychange', ()=>{
  if(document.hidden){
    invalidatePreviewSamples();
    endPlayback('unavailable');
  }
  else observePreview();
  schedulePaint();
});
schedulePaint();
