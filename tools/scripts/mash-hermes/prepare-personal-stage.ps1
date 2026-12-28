# Build-only adaptations for the hash-checked 1.0.10 stage. Never load scripts from a character pack.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Update-StageSource([string]$Name, [System.Collections.IDictionary]$Changes) {
    $path = Join-Path $Directory $Name
    $source = [IO.File]::ReadAllText($path)
    foreach ($key in $Changes.Keys) {
        if ($source.IndexOf($key, [StringComparison]::Ordinal) -lt 0 -or
            $source.IndexOf($key, [StringComparison]::Ordinal) -ne $source.LastIndexOf($key, [StringComparison]::Ordinal)) {
            throw "Incompatible personal stage input ($Name)."
        }
        $source = $source.Replace($key, $Changes[$key])
    }
    [IO.File]::WriteAllText($path, $source, [Text.UTF8Encoding]::new($false))
}

Update-StageSource 'stage.js' ([ordered]@{
    # Confirm the actual first draw, including when the pinned renderer substitutes a standing pose.
    "let requestedAction = action;" = "let requestedAction = action, pendingExpression = null, lastExpression = null;"
    "function fallback() {" = "function fallback() {
  pendingExpression = null;"
    "StageHost.call('character.diagnostic', { id })" = "StageHost.call('character.diagnostic',
  id === 'STAGE_CHIBI_READY' ? { id, thinkingClip: clips.thinking[0] === 'thinking' } : { id })"
    "StageHost.on('character.frame', e => {" = "StageHost.on('character.frame', e => {
  pendingExpression = e.expressionId && e.expressionId !== lastExpression ? e.expressionId : null;"
    "player.render({ clip, segment, frameIndex," = "const observe = pendingExpression !== null && !loading;
    const painted = player.render({ clip, segment, frameIndex, observe,"
    "const scaleValue = pet.style" = "if (observe && painted) {
      const id = pendingExpression;
      lastExpression = id;
      pendingExpression = null;
      const expected = requestedAction === 'thinking' ? 'thinking' : clips[requestedAction]?.[0];
      call('character.expression', { id, body: painted.sourceClip === expected,
        face: painted.face === emotions[emotion], symbol: painted.symbol && face === emotions[emotion] });
    }
    const scaleValue = pet.style"
    # The Paladin pack's historical 'sit' clip is its standing rest frame.
    # Keep the activity names for effects, but never request a seated image.
    "sleep: ['sleep', 'loop']" = "sleep: ['sit', 'loop']"
    "thinking: ['thinking', 'loop']" = "thinking: ['sit', 'loop']"
    "write_journal: ['write', 'loop']" = "reading: ['sit', 'loop'], write_journal: ['sit', 'loop']"
    "if (bubbleId || !report.hidden)" = "if (bubbleId || !report.hidden || action === 'pending_cue')"
    "(action==='idle'||action==='sit') && !!model" = "['idle','sit','sleep','reading','thinking','write_journal'].includes(action) && !!model"
    "['idle','sit','sleep','react_touch','poke_cheek']" = "['idle','sit','sleep','reading','thinking','write_journal','react_touch','poke_cheek']"
    "['idle','sit','sleep','react_touch'].includes(e.action);" = "['idle','sit','sleep','reading','thinking','write_journal','react_touch','greet_ack'].includes(e.action);
  if (keepLocal && e.action!=='greet_ack') requestedAction=e.action;"
    "pauseRendering = e.suspended === true;" = "pauseRendering = e.suspended === true;
  if (pauseRendering) {
    directInputUntil=0;
    if (pointer) release({ type:'pointercancel' });
    headPat=null; headPatHappyAt=null; crownStroke=null; localUntil=0;
    if (action==='poke_cheek') action=requestedAction;
    directInputUntil=0;
  }"
    "const keepLocal = action === 'poke_cheek'" = "if (e.action==='greet_ack' && (headPat || headPatHappyAt!=null || pointer)) return;
  const keepLocal = action === 'poke_cheek'"
})

Update-StageSource 'chibi-runtime.js' ([ordered]@{
    "if (this._lastRenderKey === renderKey) return;" = "if (!snapshot.observe && this._lastRenderKey === renderKey) return;
    let paintedFace = null;"
    "ctx.drawImage(patch.img, x0 + ox, y0 + oy);" = "ctx.drawImage(patch.img, x0 + ox, y0 + oy);
        if (snapshot.observe && this.assets.images.facePatches[patch.id] === patch.img)
          paintedFace = patch.id.split('_')[0];"
    "ctx.fillText(snapshot.effect, x, y);" = "ctx.fillText(snapshot.effect, x, y);
    }
    if (snapshot.observe) {
      return { sourceClip: resolved.sourceClip, face: paintedFace, symbol: Boolean(snapshot.effect && frame.head_anchor) };"
    'this.drawSocketProps(ctx, snapshot, frame, dy, nowMs);' = "this.drawSocketProps(ctx, snapshot, frame, dy, nowMs);
    if (snapshot.clip === 'pending_cue') drawInvitation(ctx, dy);"
})
$runtime = Join-Path $Directory 'chibi-runtime.js'
[IO.File]::AppendAllText($runtime, [Environment]::NewLine +
    [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'personal-invitation.js')), [Text.UTF8Encoding]::new($false))
