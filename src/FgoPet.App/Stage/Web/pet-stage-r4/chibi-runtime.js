'use strict';
// The native coordinator selects intent and priority for this renderer.
class ChibiCanvasPlayer {
  constructor(canvas, assets) {
    this.canvas = canvas;
    this.ctx = canvas.getContext("2d");
    this.assets = assets; // { clips, faceAtlas, images, props }
  }

  /**
   * Resolve a rendered frame object for any clip + requested frameIndex.
   * Supports both full 376-frame packs and 21-frame pilot subsets automatically,
   * and maps planned clips onto unified-camera body poses + socket-anchored R4 2D props.
   */
  resolveBodyFrame(clipId, frameIndex, segment) {
    let targetClip = clipId;
    let targetIndex = frameIndex;

    if (clipId === "holding_letter" || clipId === "pending_cue") {
      targetClip = "sit";
      targetIndex = 40;
    } else if (clipId === "catch") {
      if (segment === "hover_in" || segment === "hover_loop") {
        targetClip = "greeting";
        targetIndex = 23;
      } else {
        targetClip = "sit";
        targetIndex = 1;
      }
    }

    const clipDoc = this.assets.clips[targetClip];
    if (!clipDoc) return null;
    const clipImgs = this.assets.images.clips[targetClip] ?? {};
    const exact = clipDoc.frames[targetIndex - 1];
    if (exact && clipImgs[exact.index]) {
      return { clipDoc, frame: exact, img: clipImgs[exact.index], sourceClip: targetClip };
    }

    // Nearest rendered pilot frame in the same clip (automatic full-frame upgrade when rendered)
    let bestFrame = null;
    let bestDist = Infinity;
    const range = clipDoc.segments?.[segment];
    for (const f of clipDoc.frames) {
      if (!clipImgs[f.index]) continue;
      // Prefer samples within the selected segment. If there are none, use a fixed
      // nearest pose, so an unrendered loop cannot cycle through entry and exit.
      const inSegment = !range || (f.index >= range.start_frame && f.index <= range.end_frame);
      const reference = inSegment ? targetIndex : (range.start_frame + range.end_frame) / 2;
      const d = Math.abs(f.index - reference) + (inSegment ? 0 : clipDoc.frames.length);
      if (d < bestDist) {
        bestDist = d;
        bestFrame = f;
      }
    }
    if (!bestFrame) return null;
    return { clipDoc, frame: bestFrame, img: clipImgs[bestFrame.index], sourceClip: targetClip };
  }

  pickFaceVariant(variantId) {
    const imgs = this.assets.images.facePatches;
    if (imgs[variantId]) return { id: variantId, img: imgs[variantId] };
    const emotion = variantId.split("_")[0];
    if (variantId.endsWith("_closed") || variantId.includes("_blink_"))
      return { id: `${emotion}_closed`, img: imgs[`${emotion}_closed`] || imgs.ordinary_closed };
    if (imgs[`${emotion}_mouth_open`]) return { id: `${emotion}_mouth_open`, img: imgs[`${emotion}_mouth_open`] };
    if (imgs[`${emotion}_mouth_slight`]) return { id: `${emotion}_mouth_slight`, img: imgs[`${emotion}_mouth_slight`] };
    if (imgs[`${emotion}_closed`]) return { id: `${emotion}_closed`, img: imgs[`${emotion}_closed`] };
    return { id: "ordinary_closed", img: imgs.ordinary_closed };
  }

  render(snapshot, nowMs) {
    const resolved = this.resolveBodyFrame(snapshot.clip, snapshot.frameIndex, snapshot.segment);
    if (!resolved) throw new Error("STAGE_FRAME_MISSING");

    const ctx = this.ctx;
    const { clipDoc, frame, img } = resolved;
    const atlas = this.assets.faceAtlas;
    const faceEnabled =
      clipDoc.face_overlay?.enabled &&
      (clipDoc.face_overlay.eligible_segments.includes(snapshot.segment) ||
        ["holding_letter", "pending_cue", "catch"].includes(snapshot.clip));

    // Gentle idle breathing bob for planned seated/catch proxies when pilot frame is static
    const isProxyHold = ["holding_letter", "pending_cue", "catch"].includes(snapshot.clip);
    const dy = isProxyHold ? Math.round(Math.sin((nowMs / 1000) * 2.6) * 2) : 0;

    ctx.clearRect(0, 0, 512, 512);
    ctx.save();
    if (snapshot.facing === "left") {
      ctx.translate(512, 0);
      ctx.scale(-1, 1);
    }

    // 1. Base body frame
    ctx.drawImage(img, 0, dy);

    // 2. Three-layer sandwich face + fg_mask on eligible seated/greeting/catch frames
    if (faceEnabled && atlas && frame.head_anchor) {
      const [rx, ry] = atlas.ref_head_anchor.center_px;
      const [hx, hy] = frame.head_anchor.center_px;
      const [x0, y0] = atlas.crop_origin_px;
      const ox = Math.round(hx - rx);
      const oy = Math.round(hy - ry) + dy;
      const patch = this.pickFaceVariant(snapshot.faceVariant);
      if (patch?.img) {
        ctx.drawImage(patch.img, x0 + ox, y0 + oy);
      }
      if (this.assets.images.fgMask) {
        ctx.drawImage(this.assets.images.fgMask, x0 + ox, y0 + oy);
      }
    }

    // 3. Socket-anchored R4 2D props (letter with crimson tag / archival journal / catch card)
    this.drawSocketProps(ctx, snapshot, frame, dy, nowMs);

    ctx.restore();
  }

  drawSocketProps(ctx, snapshot, frame, dy, nowMs) {
    const sockets = frame.prop_sockets;
    if (!sockets) return;
    const hl = sockets.hand_socket_l?.px;
    const hr = sockets.hand_socket_r?.px;
    const pr = sockets.palm_support_r?.px ?? hr;

    if (snapshot.clip === "holding_letter" && hl && hr && this.assets.images.props.letter) {
      const mx = (hl[0] + hr[0]) / 2;
      const my = (hl[1] + hr[1]) / 2 + dy - 10;
      const bob = Math.sin((nowMs / 1000) * 3.2) * 2.5;
      ctx.save();
      ctx.translate(mx, my + bob);
      ctx.rotate(-0.14);
      ctx.drawImage(this.assets.images.props.letter, -42, -28, 84, 56);
      // Crimson pending ribbon tag
      ctx.fillStyle = "#ae3e4b";
      ctx.beginPath();
      ctx.moveTo(22, -22);
      ctx.lineTo(35, -22);
      ctx.lineTo(35, 2);
      ctx.lineTo(28.5, -4);
      ctx.lineTo(22, 2);
      ctx.closePath();
      ctx.fill();
      ctx.strokeStyle = "#fff2db";
      ctx.lineWidth = 1.5;
      ctx.stroke();
      ctx.restore();
    } else if (snapshot.clip === "pending_cue" && pr && this.assets.images.props.journal) {
      const mx = pr[0] + 6;
      const my = pr[1] + dy - 8;
      ctx.save();
      ctx.translate(mx, my);
      ctx.rotate(0.08);
      ctx.drawImage(this.assets.images.props.journal, -32, -36, 64, 72);
      ctx.restore();
    } else if ((snapshot.held || snapshot.clip === "catch") && (hl || pr)) {
      const sprite = this.assets.images.props[snapshot.held] || this.assets.images.props.carrier;
      if (!sprite) return;
      const [mx, handY] = hl || pr;
      const my = handY + dy - 16;
      const scale = 72 / Math.max(sprite.naturalWidth, sprite.naturalHeight);
      const width = sprite.naturalWidth * scale, height = sprite.naturalHeight * scale;
      ctx.save();
      ctx.translate(mx, my);
      ctx.rotate(snapshot.segment === "drop_catch" ? 0.05 : -0.18);
      ctx.drawImage(sprite, -width / 2, -height / 2, width, height);
      ctx.restore();
    }
  }
}

window.ChibiCanvasPlayer = ChibiCanvasPlayer;
