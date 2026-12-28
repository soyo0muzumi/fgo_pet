'use strict';
(function (root) {
  const DEFAULT_INTERACTION_CONFIG = {
    schema: 'chibi-interaction/1',
    default_drag_zone: 'collar',
    zones: [
      {
        id: 'cheek',
        priority: 30,
        drag_alias: 'head',
        hit: { anchor: 'head_anchor', offset_px: [0, 26], size_px: [96, 46] },
        tap: { clip: 'poke_cheek', emotion: 'shy', cooldown_ms: 1500 },
      },
      {
        id: 'hand',
        priority: 25,
        sided: true,
        hit: {
          left: { socket: 'hand_socket_l', radius_px: 44 },
          right: { socket: 'hand_socket_r', radius_px: 44 },
        },
        pivot_socket: { left: 'hand_socket_l', right: 'hand_socket_r' },
        drag: {
          clip: 'drag_hand',
          authored_side: 'right',
          mirror_opposite_side: true,
          fallback_clip: 'drag-land',
          anchor_lock_ms: 140,
          long_hold_ms: 3000,
          physics: { max_tilt_deg: 22, stiffness: 15, damping: 0.74 },
        },
        tap: { clip: 'react_hand', emotion: 'happy', cooldown_ms: 1500 },
      },
      {
        id: 'head',
        priority: 20,
        hit: { anchor: 'head_anchor', offset_px: [0, -8], radius_px: 88 },
        pivot_px: [256, 128],
        drag: {
          clip: 'drag_head',
          fallback_clip: 'drag-land',
          anchor_lock_ms: 140,
          long_hold_ms: 3000,
          physics: { max_tilt_deg: 14, stiffness: 18, damping: 0.78 },
        },
        tap: { clip: 'head_pat', emotion: 'happy', rub_loop: true, cooldown_ms: 1200 },
      },
      {
        id: 'collar',
        priority: 15,
        hit: { bbox_norm: [0.25, 0.42, 0.75, 0.56] },
        pivot_px: [256, 232],
        drag: {
          clip: 'drag_collar',
          fallback_clip: 'drag-land',
          anchor_lock_ms: 120,
          long_hold_ms: 3000,
          physics: { max_tilt_deg: 24, stiffness: 14, damping: 0.72 },
        },
        tap: { clip: 'react_touch', emotion: 'surprised', cooldown_ms: 1800 },
      },
      {
        id: 'leg',
        priority: 15,
        hit: { bbox_norm: [0.25, 0.78, 0.75, 1.0] },
        pivot_px: [256, 420],
        drag: {
          clip: 'drag_leg',
          fallback_clip: 'drag-land',
          anchor_lock_ms: 150,
          long_hold_ms: 3000,
          physics: { max_tilt_deg: 26, stiffness: 12, damping: 0.70 },
        },
        tap: { clip: 'react_leg', emotion: 'shy', cooldown_ms: 1800 },
      },
      {
        id: 'torso',
        priority: 10,
        hit: { bbox_norm: [0.22, 0.56, 0.78, 0.78] },
        pivot_px: [256, 290],
        drag: {
          clip: 'drag_torso',
          fallback_clip: 'drag-land',
          anchor_lock_ms: 130,
          long_hold_ms: 3000,
          physics: { max_tilt_deg: 10, stiffness: 22, damping: 0.84 },
        },
        tap: { clips: ['react_touch', 'react_touch_alt'], emotion: 'happy', cooldown_ms: 1800 },
      },
    ],
    idle_fidgets: [
      { clip: 'peek_side', weight: 3, min_gap_sec: 18 },
      { clip: 'stretch_yawn', weight: 2, min_gap_sec: 45 },
      { clip: 'idle_tidy', weight: 3, min_gap_sec: 24 },
      { clip: 'idle_shift', weight: 4, min_gap_sec: 14 },
    ],
  };

  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));

  function cloneJson(value) {
    return JSON.parse(JSON.stringify(value));
  }

  function normalizeInteractionConfig(raw) {
    if (raw && raw.schema === 'chibi-interaction/1' && Array.isArray(raw.zones) && raw.zones.length > 0) {
      return cloneJson(raw);
    }
    return cloneJson(DEFAULT_INTERACTION_CONFIG);
  }

  function normalizeBbox(alphaBbox) {
    if (Array.isArray(alphaBbox) && alphaBbox.length === 4 &&
        alphaBbox.every(Number.isFinite) && alphaBbox[2] > alphaBbox[0] && alphaBbox[3] > alphaBbox[1]) {
      return alphaBbox;
    }
    return [152, 64, 360, 464];
  }

  function testShape(shape, mx, my, frameMeta, bbox) {
    if (!shape || typeof shape !== 'object') return null;
    if (shape.anchor) {
      let center = shape.anchor === 'head_anchor' ? frameMeta?.head_anchor?.center_px : null;
      if (!center && shape.anchor === 'head_anchor') {
        center = [(bbox[0] + bbox[2]) / 2, bbox[1] + (bbox[3] - bbox[1]) * 0.28];
      }
      if (!Array.isArray(center) || center.length !== 2) return null;
      const [ox, oy] = shape.offset_px || [0, 0];
      const cx = center[0] + ox;
      const cy = center[1] + oy;
      if (typeof shape.radius_px === 'number') {
        const dist = Math.hypot(mx - cx, my - cy);
        return dist <= shape.radius_px ? { dist, center: [cx, cy] } : null;
      }
      if (Array.isArray(shape.size_px) && shape.size_px.length === 2) {
        const halfW = shape.size_px[0] / 2;
        const halfH = shape.size_px[1] / 2;
        if (Math.abs(mx - cx) <= halfW && Math.abs(my - cy) <= halfH) {
          return { dist: Math.hypot(mx - cx, my - cy), center: [cx, cy] };
        }
        return null;
      }
    }
    if (shape.socket) {
      const center = frameMeta?.prop_sockets?.[shape.socket]?.px;
      if (!Array.isArray(center) || center.length !== 2) return null;
      const [ox, oy] = shape.offset_px || [0, 0];
      const cx = center[0] + ox;
      const cy = center[1] + oy;
      const radius = typeof shape.radius_px === 'number' ? shape.radius_px : 38;
      const dist = Math.hypot(mx - cx, my - cy);
      return dist <= radius ? { dist, center: [cx, cy] } : null;
    }
    if (Array.isArray(shape.bbox_norm) && shape.bbox_norm.length === 4) {
      const [nx0, ny0, nx1, ny1] = shape.bbox_norm;
      const bw = bbox[2] - bbox[0];
      const bh = bbox[3] - bbox[1];
      const x0 = bbox[0] + nx0 * bw;
      const y0 = bbox[1] + ny0 * bh;
      const x1 = bbox[0] + nx1 * bw;
      const y1 = bbox[1] + ny1 * bh;
      if (mx >= x0 && mx <= x1 && my >= y0 && my <= y1) {
        const cx = (x0 + x1) / 2;
        const cy = (y0 + y1) / 2;
        return { dist: Math.hypot(mx - cx, my - cy), center: [cx, cy] };
      }
    }
    return null;
  }

  function resolvePivot(zone, side, frameMeta, bbox, fallbackCenter) {
    if (zone?.pivot_socket) {
      const sockName = typeof zone.pivot_socket === 'string'
        ? zone.pivot_socket
        : (side && zone.pivot_socket[side]) || zone.pivot_socket.right || zone.pivot_socket.left;
      const pt = sockName && frameMeta?.prop_sockets?.[sockName]?.px;
      if (Array.isArray(pt) && pt.length === 2) return [pt[0], pt[1]];
    }
    if (Array.isArray(zone?.pivot_px) && zone.pivot_px.length === 2) {
      return [zone.pivot_px[0], zone.pivot_px[1]];
    }
    if (zone?.id === 'head' && Array.isArray(frameMeta?.head_anchor?.center_px)) {
      return [frameMeta.head_anchor.center_px[0], Math.max(40, frameMeta.head_anchor.center_px[1] - 54)];
    }
    if (Array.isArray(fallbackCenter)) return fallbackCenter;
    return [(bbox[0] + bbox[2]) / 2, (bbox[1] + bbox[3]) / 2];
  }

  function resolveHitZone(config, canvasX, canvasY, frameMeta, alphaBbox, facing = 'right', mode = 'drag', authoredPat = false) {
    const cfg = config && Array.isArray(config.zones) ? config : DEFAULT_INTERACTION_CONFIG;
    const bbox = normalizeBbox(alphaBbox);
    const mx = facing === 'left' ? 512 - canvasX : canvasX;
    const my = canvasY;

    const sorted = [...cfg.zones].sort((a, b) => (b.priority ?? 0) - (a.priority ?? 0));
    let matched = null;
    let matchedSide = null;
    let matchedCenter = null;

    for (const zone of sorted) {
      const hit = zone.hit;
      if (!hit) continue;
      if (zone.sided && (hit.left || hit.right)) {
        const leftHit = hit.left ? testShape(hit.left, mx, my, frameMeta, bbox) : null;
        const rightHit = hit.right ? testShape(hit.right, mx, my, frameMeta, bbox) : null;
        if (leftHit || rightHit) {
          if (leftHit && (!rightHit || leftHit.dist <= rightHit.dist)) {
            matched = zone;
            matchedSide = 'left';
            matchedCenter = leftHit.center;
          } else {
            matched = zone;
            matchedSide = 'right';
            matchedCenter = rightHit.center;
          }
          break;
        }
      } else {
        const res = testShape(hit, mx, my, frameMeta, bbox);
        if (res) {
          matched = zone;
          matchedCenter = res.center;
          break;
        }
      }
    }

    // A projected face anchor follows the eyes. It sits too low for the round
    // head zone to reach the crown. Only extend taps on otherwise unassigned hair.
    const crown = (frameMeta?.face && frameMeta.alpha_bounds_px) || (authoredPat && alphaBbox);
    if (!matched && mode === 'tap' && crown &&
        testShape({bbox_norm:[0,0,1,.34]}, mx, my, frameMeta, crown)) {
      matched = cfg.zones.find(z => z.id === 'head') || null;
    }
    const tapZoneId = matched ? matched.id : (cfg.default_drag_zone || 'collar');
    let finalZone = matched;
    if (mode === 'drag' && finalZone?.drag_alias) {
      finalZone = cfg.zones.find(z => z.id === finalZone.drag_alias) || finalZone;
    }
    if (!finalZone) {
      const defId = cfg.default_drag_zone || 'collar';
      finalZone = cfg.zones.find(z => z.id === defId) || cfg.zones[0];
    }

    const pivotPx = resolvePivot(finalZone, matchedSide, frameMeta, bbox, matchedCenter);
    return {
      id: finalZone.id,
      side: matchedSide,
      zone: finalZone,
      pivotPx,
      tapZoneId,
    };
  }

  class DragMotionController {
    constructor(options = {}) {
      this.enterSpeedPxPerSec = options.enterSpeedPxPerSec ?? 240;
      this.exitSpeedPxPerSec = options.exitSpeedPxPerSec ?? 90;
      this.exitHoldMs = options.exitHoldMs ?? 220;
      this.grabHistory = [];
      this.reset();
    }

    reset() {
      this.active = false;
      this.settling = false;
      this.clipId = 'drag-land';
      this.clipMetaMap = {};
      this.mirrorX = false;
      this.dizzy = false;
      this.pivotPx = [256, 256];
      this.physics = { max_tilt_deg: 18, stiffness: 16, damping: 0.76 };
      this.longHoldMs = 3000;
      this.dragStartedAt = 0;
      this.holdStartedAt = 0;
      this.lastStepMs = 0;
      this.lastMoveMs = 0;
      this.lastPointer = null;
      this.vx = 0;
      this.vy = 0;
      this.angleDeg = 0;
      this.angularVel = 0;
      this.stretchY = 1;
      this.dirSegment = null;
      this.dirStartedAt = 0;
      this.lowSpeedSince = null;
      this.lastDirSign = 0;
      this.lastReversalMs = 0;
      this.reversalCount = 0;
    }

    start(nowMs, pointerX, pointerY, hitResult, availableClips, clipMetaMap = {}) {
      const clipSet = availableClips instanceof Set ? availableClips : new Set(availableClips || []);
      const zone = hitResult?.zone;
      const dragSpec = zone?.drag || {};
      let clipId = 'drag-land';
      if (dragSpec.clip && clipSet.has(dragSpec.clip)) {
        clipId = dragSpec.clip;
      } else if (dragSpec.fallback_clip && clipSet.has(dragSpec.fallback_clip)) {
        clipId = dragSpec.fallback_clip;
      }

      const usingDedicatedClip = Boolean(dragSpec.clip && clipId === dragSpec.clip);
      const mirrorX = Boolean(
        usingDedicatedClip &&
        dragSpec.mirror_opposite_side &&
        hitResult?.side &&
        dragSpec.authored_side &&
        hitResult.side !== dragSpec.authored_side
      );

      this.grabHistory = this.grabHistory.filter(t => nowMs - t <= 10000);
      this.grabHistory.push(nowMs);

      this.active = true;
      this.settling = false;
      this.clipId = clipId;
      this.clipMetaMap = clipMetaMap || {};
      this.mirrorX = mirrorX;
      this.dizzy = this.grabHistory.length >= 3;
      this.pivotPx = Array.isArray(hitResult?.pivotPx) ? [...hitResult.pivotPx] : [256, 256];
      this.physics = {
        max_tilt_deg: 18,
        stiffness: 16,
        damping: 0.76,
        ...(dragSpec.physics || {}),
      };
      this.longHoldMs = dragSpec.long_hold_ms ?? 3000;
      this.dragStartedAt = nowMs;
      this.holdStartedAt = nowMs;
      this.lastStepMs = nowMs;
      this.lastMoveMs = nowMs;
      this.lastPointer = [pointerX, pointerY];
      this.vx = 0;
      this.vy = 0;
      this.angleDeg = 0;
      this.angularVel = 0;
      this.stretchY = 1;
      this.dirSegment = null;
      this.dirStartedAt = 0;
      this.lowSpeedSince = null;
      this.lastDirSign = 0;
      this.lastReversalMs = 0;
      this.reversalCount = 0;
    }

    move(nowMs, pointerX, pointerY) {
      if (!this.active || !this.lastPointer) return;
      const dtSec = clamp((nowMs - this.lastMoveMs) / 1000, 0.008, 0.12);
      const dx = pointerX - this.lastPointer[0];
      const dy = pointerY - this.lastPointer[1];
      const dist = Math.hypot(dx, dy);
      if (dist < 0.5 && dtSec < 0.03) return;

      const instVx = dx / dtSec;
      const instVy = dy / dtSec;
      const alpha = 0.35;
      this.vx = this.vx * (1 - alpha) + instVx * alpha;
      this.vy = this.vy * (1 - alpha) + instVy * alpha;
      this.lastPointer = [pointerX, pointerY];
      this.lastMoveMs = nowMs;

      const shakeVx = Math.abs(this.vx) > 360
        ? this.vx
        : (dist >= 30 && Math.abs(instVx) > 700 ? instVx : 0);
      if (shakeVx !== 0) {
        const sign = shakeVx > 0 ? 1 : -1;
        if (this.lastDirSign !== 0 && sign !== this.lastDirSign && nowMs - this.lastReversalMs <= 450) {
          this.reversalCount++;
          if (this.reversalCount >= 4) this.dizzy = true;
        }
        this.lastDirSign = sign;
        this.lastReversalMs = nowMs;
      }

      const clipSegs = this.clipMetaMap?.[this.clipId]?.segments || {};
      const speed = Math.hypot(this.vx, this.vy);
      let candidate = Math.abs(this.vx) >= Math.abs(this.vy)
        ? (this.vx < 0 ? 'drag_left' : 'drag_right')
        : (this.vy < 0 ? 'drag_up' : 'drag_down');
      if (this.mirrorX) {
        if (candidate === 'drag_left') candidate = 'drag_right';
        else if (candidate === 'drag_right') candidate = 'drag_left';
      }

      if ((speed >= this.enterSpeedPxPerSec || dist >= 14) && clipSegs[candidate]) {
        if (this.dirSegment !== candidate) {
          this.dirSegment = candidate;
          this.dirStartedAt = nowMs;
        }
        this.lowSpeedSince = null;
        this.holdStartedAt = nowMs;
      } else if (this.dirSegment) {
        if (speed < this.exitSpeedPxPerSec) {
          if (this.lowSpeedSince === null) this.lowSpeedSince = nowMs;
          if (nowMs - this.lowSpeedSince >= this.exitHoldMs) {
            this.dirSegment = null;
            this.lowSpeedSince = null;
            this.holdStartedAt = nowMs;
          }
        } else {
          this.lowSpeedSince = null;
        }
      }
    }

    release(nowMs) {
      if (!this.active) return;
      this.active = false;
      this.settling = true;
      this.dirSegment = null;
      this.lowSpeedSince = null;
      this.vx = 0;
      this.vy = 0;
      this.lastStepMs = nowMs;
    }

    step(nowMs, reduceMotion = false) {
      const dt = clamp((nowMs - this.lastStepMs) / 1000, 0.001, 0.05);
      this.lastStepMs = nowMs;

      if (nowMs - this.lastMoveMs > 40) {
        const decay = Math.exp(-10 * dt);
        this.vx *= decay;
        this.vy *= decay;
      }

      if (this.dirSegment && nowMs - this.lastMoveMs >= this.exitHoldMs &&
          Math.hypot(this.vx, this.vy) < this.exitSpeedPxPerSec) {
        this.dirSegment = null;
        this.lowSpeedSince = null;
        this.holdStartedAt = nowMs;
      }

      const maxTilt = this.physics.max_tilt_deg ?? 18;
      const stiffness = this.physics.stiffness ?? 16;
      const damping = this.physics.damping ?? 0.76;
      const dampRate = (1 - damping) * 18 + 2.5;

      let targetAngle = this.active ? clamp(this.vx * 0.022, -maxTilt, maxTilt) : 0;
      if (this.active && !this.dirSegment && !reduceMotion && nowMs - this.holdStartedAt >= this.longHoldMs) {
        targetAngle += Math.sin((nowMs / 1000) * 2.2) * 0.8;
      }

      const accel = (targetAngle - this.angleDeg) * stiffness * 4.5 - this.angularVel * dampRate;
      this.angularVel += accel * dt;
      this.angleDeg = clamp(this.angleDeg + this.angularVel * dt, -maxTilt * 1.15, maxTilt * 1.15);

      const targetStretch = this.active ? clamp(1 + this.vy * 0.00018, 0.94, 1.07) : 1;
      this.stretchY += (targetStretch - this.stretchY) * Math.min(1, dt * 14);

      if (this.settling && Math.abs(this.angleDeg) < 0.15 && Math.abs(this.angularVel) < 0.5 &&
          Math.abs(this.stretchY - 1) < 0.002) {
        this.settling = false;
        this.angleDeg = 0;
        this.angularVel = 0;
        this.stretchY = 1;
      }

      const clipSegs = this.clipMetaMap?.[this.clipId]?.segments || {};
      const liftDef = clipSegs.lift;
      const liftMs = liftDef ? (liftDef.end_frame - liftDef.start_frame + 1) * (1000 / 12) : 0;

      let segment = 'hold';
      let segmentStartedAt = this.holdStartedAt;
      if (this.active) {
        if (this.dirSegment && clipSegs[this.dirSegment]) {
          segment = this.dirSegment;
          segmentStartedAt = this.dirStartedAt;
        } else if (liftDef && nowMs - this.dragStartedAt < liftMs) {
          segment = 'lift';
          segmentStartedAt = this.dragStartedAt;
        } else if (clipSegs.hold_long && nowMs - this.holdStartedAt >= this.longHoldMs) {
          segment = 'hold_long';
          segmentStartedAt = this.holdStartedAt + this.longHoldMs;
        }
      }

      return {
        clipId: this.clipId,
        segment,
        segmentStartedAt,
        mirrorX: this.mirrorX,
        dizzy: this.dizzy,
        settling: this.settling,
        transform: reduceMotion ? null : {
          pivotPx: this.pivotPx,
          tiltDeg: this.angleDeg,
          stretchY: this.stretchY,
        },
      };
    }
  }

  // P5B: authored frames are data, pointer travel owns lift progression, the
  // calibrated per-frame grip owns the window location. No detached sprite physics.
  class AuthoredGrabMotion {
    constructor(clipId, doc, side, start, canvasWidth, click) {
      this.clipId=clipId; this.doc=doc; this.spec=doc.authored_drag;
      this.side=side; this.origin=start; this.last=start; this.width=Math.max(1,canvasWidth);
      this.track=this.spec.kind==='wrist' && this.spec.tracks[side] ? side : this.spec.default_track;
      this.initialTrack=this.track; this.phase='lift'; this.index=this.spec.tracks[this.track].first;
      this.maxTravel=0; this.tickAt=null; this.moveAt=null; this.direction=this.track;
      this.hoverDir=1; this.tilt=0; this.targetTilt=0; this.shakes=0; this.sign=0; this.reversalAt=0;
      this.lastDirectionAt=-Infinity; this.releaseFrames=null; this.releasePos=0; this.click=click;
      let first=this.grip(this.index);
      this.clickOffset=[clamp(click[0]-first[0],-100,100),clamp(click[1]-first[1],-100,100)];
    }
    grip(index) {
      const f=this.doc.frames[index-1];
      return (this.spec.alternate_ankle && this.side==='left' ? f.grab_alt_px : f.grab_anchor_px) || [256,256];
    }
    anchor(index=this.index) {
      const g=this.grip(index), t=this.spec.tracks[this.initialTrack];
      const fade=this.phase==='lift' ? 1-clamp((index-t.first)/Math.max(1,Math.min(5,t.lift_end-t.first)),0,1) : 0;
      return [clamp(g[0]+this.clickOffset[0]*fade,0,512),clamp(g[1]+this.clickOffset[1]*fade,0,512)];
    }
    move(now,x,y) {
      const dx=x-this.last[0],dy=y-this.last[1],dt=Math.max(8,now-(this.moveAt??now-16));
      this.maxTravel=Math.max(this.maxTravel,Math.hypot(x-this.origin[0],y-this.origin[1])/this.width);
      const velocity=dx/dt*1000;
      this.targetTilt=clamp(velocity*.009,-7,7);
      if (Math.abs(velocity)>450 && Math.abs(dx)>8) {
        const sign=Math.sign(dx);
        if(this.sign && sign!==this.sign && now-this.reversalAt<500)this.shakes++;
        else if(now-this.reversalAt>=500)this.shakes=0;
        this.sign=sign;this.reversalAt=now;
      }
      if(this.spec.kind==='collar' && Math.hypot(dx,dy)>7 && now-this.lastDirectionAt>140) {
        const d=Math.abs(dx)>=Math.abs(dy)?(dx>0?'right':'left'):(dy>0?'down':'up');
        if(this.spec.tracks[d]){this.direction=d;this.lastDirectionAt=now;}
      }
      this.last=[x,y];this.moveAt=now;
    }
    matched(track,release=false) {
      const t=this.spec.tracks[track], m=this.spec.matches?.[String(this.index)]?.[track];
      const v=m?.[release?1:0];
      return Number.isInteger(v) && v>=t.hold_start && v<= (release?t.land_start-1:t.hold_end) ? v :
        release?t.land_start-1:t.hold_start;
    }
    step(now, ready, reduced=false) {
      const t=this.spec.tracks[this.track];
      if(this.tickAt===null)this.tickAt=now;
      if(this.moveAt!==null && now-this.moveAt>120)this.targetTilt=0;
      this.tilt=reduced?0:this.tilt+(this.targetTilt-this.tilt)*.19;
      if(this.phase==='lift' && ready) {
        const a=this.spec.tracks[this.initialTrack], threshold=this.spec.kind==='ankle'?.25:.18;
        const progress=clamp(this.maxTravel/threshold,0,1);
        const goal=a.first+Math.floor(progress*(a.lift_end-a.first));
        if(now-this.tickAt>=40 && this.index<goal){this.index++;this.tickAt=now;}
        if(this.index>=a.lift_end && progress>=1) {
          this.phase='hold';this.track=this.spec.kind==='collar'?this.direction:this.initialTrack;
          this.index=this.matched(this.track);this.hoverDir=1;this.tickAt=now;
        }
      } else if(this.phase==='hold' && ready && now-this.tickAt>=1000/12) {
        if(this.spec.kind==='collar' && this.direction!==this.track) {
          this.index=this.matched(this.direction);this.track=this.direction;this.hoverDir=1;
        } else {
          if(this.index>=t.hold_end)this.hoverDir=-1;
          else if(this.index<=t.hold_start)this.hoverDir=1;
          this.index=clamp(this.index+this.hoverDir,t.hold_start,t.hold_end);
        }
        this.tickAt=now;
      } else if(this.phase==='land' && ready && now-this.tickAt>=1000/12) {
        this.releasePos++;
        this.tickAt=now;
        if(this.releasePos>=this.releaseFrames.length){this.phase='done';return null;}
        const v=this.releaseFrames[this.releasePos];
        this.index=v.index;
      }
      if(this.phase==='done')return null;
      const row=this.phase==='land'?this.releaseFrames[this.releasePos]:null;
      const index=row?.index??this.index, clip=row?.clip??this.clipId;
      const grip=clip===this.clipId?this.anchor(index):null;
      // Keep tilt conservative and clip-safe (the sprite already contains articulated swing).
      let tilt=this.spec.kind==='collar'?this.tilt*.35:this.tilt;
      if(this.phase==='land')tilt*=Math.max(0,1-this.releasePos/6);
      if(grip && Math.abs(tilt)>.01) {
        const bb=this.doc.frames[index-1].alpha_bounds_px;
        for(let attempt=0;bb && attempt<6;attempt++){
          const rad=tilt*Math.PI/180,c=Math.cos(rad),s=Math.sin(rad);
          const corners=[[bb[0],bb[1]],[bb[2],bb[1]],[bb[0],bb[3]],[bb[2],bb[3]]].map(([x,y])=>{
            x-=grip[0];y-=grip[1];return [grip[0]+x*c-y*s,grip[1]+x*s+y*c];
          });
          if(corners.every(([x,y])=>x>=1&&x<=511&&y>=1&&y<=511))break;
          tilt*=.5;
        }
      }
      return {clip,index,segment:row?.segment??this.phase,track:this.track,anchor:grip,
        transform:grip?{pivotPx:grip,tiltDeg:tilt,stretchY:1}:null};
    }
    atContact(index) {
      const track=this.spec.tracks[this.track];
      if(index<track.land_start || index>track.last)return false;
      // The first matched release frames may still show the suspended pose.
      const bottom=i=>this.doc.frames[i-1]?.alpha_bounds_px?.[3];
      return bottom(index)>=bottom(track.last)-2;
    }
    release(now,dizzyDoc=null) {
      if(this.phase==='done'||this.phase==='land')return null;
      const lastAnchor=this.anchor(),partial=this.phase==='lift';
      const frames=[];let first;
      if(partial) {
        first=this.index;
        for(let j=this.index;j>=this.spec.tracks[this.initialTrack].first;j--)frames.push({clip:this.clipId,index:j,segment:'lower'});
      } else {
        first=this.matched(this.track,true);
        const track=this.spec.tracks[this.track];
        for(let j=first;j<=track.last;j++)frames.push({clip:this.clipId,index:j,segment:'land'});
        if(this.shakes>=4 && this.spec.kind!=='ankle' && dizzyDoc)
          for(let j=1;j<=dizzyDoc.frames.length;j++)frames.push({clip:'land_dizzy',index:j,segment:'dizzy'});
      }
      const next=this.grip(first);
      this.phase='land';this.index=first;this.releaseFrames=frames;this.releasePos=0;this.tickAt=now;
      this.targetTilt=0;
      return {partial, durationMs:Math.ceil(frames.length*1000/12)+180,
        shift:partial?[0,0]:[lastAnchor[0]-next[0],lastAnchor[1]-next[1]],frameCount:frames.length};
    }
  }

  // One-based frames in the accepted takes. For example the right glove grips
  // the letter at source t=49 and lets go after t=193 (exit starts at t=158).
  const contacts = new Map([
    ['head_pat', [10, 'brush']], ['idle_tidy', [57, 'sleeve']],
    ['letter_enter', [50, 'letter']], ['letter_exit', [37, 'offer']],
    ['focus_enter', [70, 'gear']], ['focus_exit', [37, 'sleeve']],
    ['rest_lower', [87, 'sleeve']], ['rest_recline', [65, 'sleeve']],
    ['rest_rise', [30, 'sleeve']], ['rest_stand', [19, 'sleeve']],
  ]);

  class ContactTrack {
    observe(clip,segment) {
      return !this.doneFor(clip,segment) && (contacts.has(clip) ||
        (clip.startsWith('drag_') && (segment==='hold' || segment==='land')));
    }
    doneFor(clip,segment) {
      return this.clip===clip && this.segment===segment && this.done;
    }
    step(clip,segment,index,enabled,painted,grounded=false) {
      if(clip!==this.clip || segment!==this.segment) {
        this.clip=clip;this.segment=segment;this.done=false;this.last=0;
      }
      if(this.done)return null;
      if(!enabled || index<this.last){this.done=true;return null;}
      this.last=index;
      if(painted?.sourceClip!==clip || painted.frameIndex!==index)return null;
      const mark=contacts.get(clip);
      let cue=null;
      if(mark) {
        if(index<mark[0])return null;
        this.done=true;
        if(index<=mark[0]+2)cue=mark[1];
      } else if(clip.startsWith('drag_')) {
        if(segment==='hold')cue='sleeve';
        if(segment==='land' && grounded)cue='land';
        if(cue)this.done=true;
      }
      return cue;
    }
  }

  // Fraction runs from the relaxed standing angle (0) to the front (1).
  // On interruption pick up the opposite take at the current orientation.
  class StanceTurn {
    constructor(stand) {
      this.ranges = stand.segments;
      this.ms = 1000 / stand.output.fps;
      this.front = false;
      this.end = -Infinity;
      this.duration = 1;
    }
    progress(now) {
      const left = clamp((this.end-now)/this.duration, 0, 1);
      return this.front ? 1-left : left;
    }
    step(now, front) {
      const segment = front ? 'turn_front' : 'turn_back';
      const range = this.ranges[segment];
      if (front !== this.front) {
        const from = this.progress(now);
        this.front = front;
        this.duration = (range.end_frame-range.start_frame+1)*this.ms;
        this.end = now + this.duration*(front ? 1-from : from);
      }
      if (now >= this.end) return null;
      const remaining = Math.ceil((this.end-now)/this.ms-1e-8);
      return {segment, index:clamp(range.end_frame-remaining+1,range.start_frame,range.end_frame)};
    }
  }

  const dailyFidgets = [
    {clip:'idle_shift', weight:40, min_gap_sec:60},
    {clip:'peek_side', weight:35, min_gap_sec:60},
    {clip:'idle_tidy', weight:15, min_gap_sec:150, after:60000},
    {clip:'stretch_yawn', weight:10, min_gap_sec:240, after:90000},
  ];

  class IdleFidgetScheduler {
    constructor(config, availableClips, randomFn = Math.random, daily = false) {
      const clipSet = availableClips instanceof Set ? availableClips : new Set(availableClips || []);
      this.daily = daily;
      const list = daily ? dailyFidgets : Array.isArray(config?.idle_fidgets) ? config.idle_fidgets : [];
      this.fidgets = list.filter(item => item?.clip && clipSet.has(item.clip));
      this.random = randomFn;
      this.lastPlayedAt = new Map();
      this.lastClip = null;
      this.active = null;
      this.nextCheckAt = 0;
    }

    reset(nowMs = 0) {
      this.active = null;
      this.since = nowMs;
      this.nextCheckAt = nowMs + (this.daily ? 20000 : 12000);
    }

    ready(id, nowMs) {
      if (!this.daily || this.active?.clipId !== id) return;
      this.active.untilMs += nowMs-this.active.startedAt;
      this.active.startedAt = nowMs;
      this.lastPlayedAt.set(id, nowMs);
    }

    tick(nowMs, canFidget, clipMetaMap = {}) {
      if (!canFidget || this.fidgets.length === 0) {
        this.active = null;
        if (this.daily) this.since = null;
        return null;
      }
      if (this.daily && this.since == null) this.reset(nowMs);
      if (this.active) {
        if (nowMs < this.active.untilMs) return this.active;
        this.active = null;
        this.nextCheckAt = nowMs + (this.daily ? 35000 + Math.round(this.random()*40000)
          : 10000 + Math.round(this.random() * 8000));
        return null;
      }
      if (nowMs < this.nextCheckAt) return null;

      const eligible = this.fidgets.filter(item => {
        if (this.daily && (this.lastClip===item.clip || nowMs-this.since<(item.after||0))) return false;
        const last = this.lastPlayedAt.get(item.clip);
        return last === undefined || nowMs - last >= item.min_gap_sec * 1000;
      });
      if (eligible.length === 0) {
        this.nextCheckAt = nowMs + 4000;
        return null;
      }

      const pool = eligible.length > 1 && this.lastClip
        ? eligible.filter(item => item.clip !== this.lastClip)
        : eligible;
      const totalWeight = pool.reduce((sum, item) => sum + (item.weight || 1), 0);
      let roll = this.random() * totalWeight;
      let picked = pool[0];
      for (const item of pool) {
        roll -= (item.weight || 1);
        if (roll <= 0) { picked = item; break; }
      }

      const segs = clipMetaMap?.[picked.clip]?.segments;
      const def = segs?.once || segs?.loop || { start_frame: 1, end_frame: 18 };
      const durationMs = Math.max(800, (def.end_frame - def.start_frame + 1) * (1000 / (clipMetaMap?.[picked.clip]?.output?.fps || 12)));
      this.lastClip = picked.clip;
      this.lastPlayedAt.set(picked.clip, nowMs);
      this.active = { clipId: picked.clip, startedAt: nowMs, untilMs: nowMs + durationMs };
      return this.active;
    }
  }

  const exported = {
    DEFAULT_INTERACTION_CONFIG,
    normalizeInteractionConfig,
    resolveHitZone,
    DragMotionController,
    AuthoredGrabMotion,
    ContactTrack,
    StanceTurn,
    IdleFidgetScheduler,
  };

  if (typeof module !== 'undefined' && module.exports) module.exports = exported;
  if (root) root.PetInteraction = exported;
})(typeof window !== 'undefined' ? window : globalThis);
