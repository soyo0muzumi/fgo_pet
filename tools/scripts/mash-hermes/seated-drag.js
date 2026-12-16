// Gesture distances are in the 512-unit stage coordinate system.
let sittingBackAt = null;

function hasSeatedMotion() {
  const range = model?.clips?.write?.segments?.rise;
  const frames = model?.images?.clips?.write;
  return !StageHost.motion.matches && !!(range && frames?.[1] &&
    frames[range.start_frame] && frames[range.end_frame]);
}

function beginSeatedGrab(g) {
  sittingBackAt = null;
  if (!g || action !== 'reading' || !hasSeatedMotion()) return;
  g.seatRise = {collar:68, wrist:78, ankle:52}[g.kind];
}

function seatedPose(g, distance) {
  const progress = clamp01(distance / g.seatRise);
  return {seat:{kind:g.kind, progress}, idle:progress === 0, u:0};
}

function partialSeatedRelease(d, elapsed) {
  const g = d.gesture;
  const height = d.pose.seat ? d.pose.seat.progress * g.seatRise :
    g.seatRise + d.pose.u * g.profile.rise;
  const remaining = height * (1 - easeDrag(elapsed / 210));
  if (remaining <= g.seatRise) return seatedPose(g, remaining);
  const u = (remaining - g.seatRise) / g.profile.rise;
  const p = g.profile, frame = poseForLift(g, u), a = p.anchor(frame);
  return {clip:p.clip, segment:p.lift, frame, x:p.base[0]-a[0], y:p.base[1]-a[1], u};
}

function rememberSeatReturn(next) {
  if (next !== 'reading') sittingBackAt = null;
  else if (drop?.gesture.seatRise && drop.airborne && drop.at != null && !pauseRendering)
    sittingBackAt = performance.now();
}

function seatForPaint(now, pose, pat) {
  if (!hasSeatedMotion()) return null;
  if (pose?.seat) return pose.seat;
  const g = gesture || drop?.gesture;
  if (action === 'dragged' && g?.seatRise && !model.images.clips[g.profile.clip || 'drag-land'])
    return {kind:g.kind, progress:1};
  if (action !== 'reading' || pat || sittingBackAt == null) return null;
  const progress = 1 - easeDrag((now - sittingBackAt) / 650);
  if (progress > 0) return {kind:'collar', progress};
  sittingBackAt = null;
  return null;
}
