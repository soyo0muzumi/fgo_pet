// The pack has no dedicated waiting clip. Use a silent, tappable cue.
function drawInvitation(ctx, dy) {
  ctx.save();
  ctx.translate(348, 133 + dy);
  ctx.fillStyle = '#fff4db';
  ctx.strokeStyle = '#815f59';
  ctx.lineWidth = 2.5;
  ctx.beginPath();
  ctx.roundRect(-35, -21, 70, 42, 20);
  ctx.fill();
  ctx.stroke();
  ctx.fillStyle = '#986c51';
  for (const x of [-15, 0, 15]) {
    ctx.beginPath();
    ctx.arc(x, 0, 4, 0, Math.PI * 2);
    ctx.fill();
  }
  ctx.restore();
}
