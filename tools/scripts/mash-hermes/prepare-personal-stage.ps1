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
    'this.drawSocketProps(ctx, snapshot, frame, dy, nowMs);' = "this.drawSocketProps(ctx, snapshot, frame, dy, nowMs);
    if (snapshot.clip === 'pending_cue') drawInvitation(ctx, dy);"
})
$runtime = Join-Path $Directory 'chibi-runtime.js'
[IO.File]::AppendAllText($runtime, [Environment]::NewLine +
    [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'personal-invitation.js')), [Text.UTF8Encoding]::new($false))
