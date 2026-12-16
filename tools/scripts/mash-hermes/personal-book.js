// Coordinates belong to the original 512 px seated frames, before mirroring and scaling.
function drawReadingBook(ctx, frame) {
  ctx.save();
  ctx.translate(251, 383);
  ctx.lineJoin = 'round';
  ctx.lineCap = 'round';
  ctx.lineWidth = 2;
  ctx.strokeStyle = '#493b55';
  ctx.fillStyle = '#744b73';
  ctx.beginPath();
  ctx.moveTo(-45, -15);
  ctx.lineTo(0, -6);
  ctx.lineTo(45, -15);
  ctx.lineTo(40, 10);
  ctx.lineTo(0, 19);
  ctx.lineTo(-40, 10);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();

  for (const side of [-1, 1]) {
    ctx.save();
    ctx.scale(side, 1);
    ctx.fillStyle = side === 1 ? '#fff4d6' : '#efdec2';
    ctx.beginPath();
    ctx.moveTo(0, -7);
    ctx.quadraticCurveTo(13, -18, 41, -17);
    ctx.lineTo(37, 6);
    ctx.quadraticCurveTo(13, 6, 0, 14);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
    ctx.strokeStyle = '#bc946d';
    ctx.lineWidth = 1.25;
    for (let y = -7; y <= 4; y += 5) {
      ctx.beginPath();
      ctx.moveTo(6, y + 3);
      ctx.quadraticCurveTo(18, y - 2, 32, y - 3);
      ctx.stroke();
    }
    ctx.restore();
  }
  ctx.fillStyle = '#ba4b58';
  ctx.fillRect(8, 11, 5, 12);

  // The hand lifts at the centre of the authored loop.
  if (frame >= 24 && frame <= 41) {
    const phase = (frame - 24) / 17 * Math.PI;
    const x = -39 * Math.cos(phase), lift = 19 * Math.sin(phase);
    ctx.fillStyle = '#fff8df';
    ctx.beginPath();
    ctx.moveTo(0, -7);
    ctx.quadraticCurveTo(x / 2, -18 - lift, x, -17 - lift);
    ctx.lineTo(x * .9, 6 - lift);
    ctx.quadraticCurveTo(x / 2, 5 - lift, 0, 14);
    ctx.closePath();
    ctx.fill();
    ctx.stroke();
  }
  ctx.restore();
}


// The seated loop is 512 square. The authored close/stand sequence has its
// own 300 x 340 camera. Register the soles and shoulder line on the same stage.
function drawSeatedMotion(ctx, assets, seat) {
  const t = seat.progress;
  const frames = assets.images.clips.write;
  const range = assets.clips.write.segments.rise;
  const smooth = value => {
    const u = Math.max(0, Math.min(1, value));
    return u * u * (3 - 2 * u);
  };
  // Finish on the identical image used at the start of the next lift.
  // The always-resident rest pose also covers a cold drag clip.
  const ankle = seat.kind === 'ankle';
  const next = ankle && assets.images.clips['ankle-drag']?.[1] ? 'ankle-drag' : 'sit';
  const [x, y] = assets.clips[next].frames[0].body_origin_px;
  if (ankle) {
    const turn = smooth(t);
    ctx.save();
    ctx.translate(227, 460);
    ctx.rotate(.16 * Math.sin(Math.PI * turn));
    if (t < .70) {
      ctx.drawImage(frames[1], -227, -460);
    } else {
      // Keep the moving toe fixed and unfold the legs into the ankle lift.
      const extend = smooth((t - .7) / .30);
      ctx.translate(0, 10 * (1 - extend));
      ctx.scale(1 + .10 * (1 - extend), .96 + .04 * extend);
      ctx.drawImage(assets.images.clips[next][1], x - 227, y - 460);
    }
    ctx.restore();
    ctx.save();
    ctx.globalAlpha = 1 - smooth((t - .72) / .28);
    ctx.translate(251 + 64 * t, 383 + 149 * t * t);
    ctx.rotate(t * 1.4);
    ctx.translate(-251, -383);
    drawReadingBook(ctx, 1);
    ctx.restore();
    return;
  }
  if (t >= .96) {
    ctx.drawImage(assets.images.clips[next][1], x, y);
    return;
  }
  if (t < .08) {
    ctx.drawImage(frames[1], 0, 0);
    drawReadingBook(ctx, 1);
    return;
  }
  const pull = seat.kind === 'wrist';
  const phase = (t - .08) / .92;
  const sample = phase + (pull ? .09 : 0) * Math.sin(Math.PI * phase);
  const index = range.start_frame + Math.round(sample * (range.end_frame - range.start_frame));
  const standing = smooth((sample - .54) / .36);
  const scale = 1.27 - .1 * standing;
  const feet = 487 + 12 * standing;
  ctx.save();
  ctx.translate(256, feet);
  if (pull) ctx.rotate(-.075 * Math.sin(Math.PI * sample));
  ctx.scale(scale, scale);
  ctx.drawImage(frames[index], -150, -329);
  ctx.restore();
  if (sample < .40) {
    const close = smooth((sample - .06) / .34);
    ctx.save();
    ctx.translate(251 + 11 * close, 383 - 5 * close);
    ctx.scale(1 - .21 * close, 1 - .66 * close);
    ctx.translate(-251, -383);
    ctx.globalAlpha = 1 - smooth((close - .58) / .42);
    drawReadingBook(ctx, 1);
    ctx.restore();
  }
}

// Retain the seated armor, hands and book while using the original authored
// cheek and head-pat expressions. The two cameras meet at the collar.
function drawSeatedTouch(ctx, assets, head, x, y) {
  ctx.save();
  ctx.beginPath();
  ctx.rect(0, 324, 512, 188);
  ctx.clip();
  ctx.drawImage(assets.images.clips.write[1], 0, 0);
  ctx.restore();
  drawReadingBook(ctx, 1);
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(0, 0);
  ctx.lineTo(512, 0);
  ctx.lineTo(512, 361);
  ctx.lineTo(315, 348);
  ctx.quadraticCurveTo(256, 325, 197, 348);
  ctx.lineTo(0, 361);
  ctx.closePath();
  ctx.clip();
  ctx.translate(256, 328);
  ctx.scale(1.09, 1.09);
  ctx.drawImage(head, x - 256, y - 305);
  ctx.restore();
}
