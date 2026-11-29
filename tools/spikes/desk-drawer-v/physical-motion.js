const clampMotion = value => Math.min(1, Math.max(0, value));
const mixMotion = (from, to, fraction) => from + (to - from) * fraction;

function bookMotion(id, progress) {
  const settings = id === "settings";
  const spine = settings ? 472 : 580;
  const right = settings ? 1060 : 1072;
  const left = settings ? 64 : 88;
  const unlocked = settings ? .18 : 0;
  const angle = Math.PI * clampMotion((progress - unlocked) / (1 - unlocked));
  const projection = Math.cos(angle);
  return {
    spine, right,
    edge: spine + projection * (projection >= 0 ? right - spine : spine - left),
    projection,
    clasp: settings ? clampMotion(progress / unlocked) : 0,
  };
}

function letterMotion(progress) {
  const lifted = clampMotion((progress - .35) / .23);
  const unfolded = clampMotion((progress - .58) / .17);
  return {
    top: unfolded ? mixMotion(112, 274, unfolded) : mixMotion(303, 112, lifted),
    heightScale: mixMotion(.29, 1, unfolded),
    inPocket: progress < .58,
  };
}

function physicalMotion(id, svg, part, readProgress, preview, settle, move) {
  if (id === "todo") return () => {};
  const ns = svg.namespaceURI;
  const make = (tag, attrs) => {
    const node = document.createElementNS(ns, tag);
    for (const [key, value] of Object.entries(attrs)) node.setAttribute(key, value);
    return node;
  };
  const wrap = node => {
    const group = make("g", {});
    node.before(group);
    group.append(node);
    return group;
  };
  const clip = (name, shape) => {
    const node = make("clipPath", {id: name});
    node.append(shape);
    svg.querySelector("defs").append(node);
    return "url(#" + name + ")";
  };
  function grab(node, label, distance, start, stop, threshold) {
    let drag;
    node.dataset.physicalGrip = "";
    node.style.touchAction = "none";
    node.setAttribute("role", "button");
    node.setAttribute("tabindex", "0");
    node.setAttribute("aria-label", label);
    node.addEventListener("pointerdown", event => {
      if (!event.isPrimary || event.button !== 0 || drag) return;
      event.preventDefault();
      const point = svgPoint(event);
      drag = {id:event.pointerId, initial:readProgress(), point, moved:false};
      node.setPointerCapture(event.pointerId);
    });
    window.addEventListener("pointermove", event => {
      if (drag?.id !== event.pointerId) return;
      const point = svgPoint(event);
      if (Math.hypot(point.x - drag.point.x, point.y - drag.point.y) < 6 && !drag.moved) return;
      drag.moved = true;
      preview(distance(point, drag));
    });
    const finish = (event, cancelled) => {
      if (drag?.id !== event.pointerId) return;
      const state = drag;
      drag = null;
      if (cancelled) settle(state.initial);
      else if (!state.moved) settle(stop);
      else {
        const progress = readProgress();
        settle(progress >= threshold ? 1 : typeof start === "function" ? start(progress) : start);
      }
    };
    window.addEventListener("pointerup", event => finish(event, false));
    window.addEventListener("pointercancel", event => finish(event, true));
    node.addEventListener("lostpointercapture", event => finish(event, true));
    node.addEventListener("keydown", event => {
      if (event.key !== "Enter" && event.key !== " ") return;
      event.preventDefault();
      settle(stop);
    });
    node.addEventListener("click", event => {
      if (event.detail === 0) settle(stop);
    });
  }
  function svgPoint(event) {
    return new DOMPoint(event.clientX, event.clientY).matrixTransform(svg.getScreenCTM().inverse());
  }
  const showGrip = (node, enabled) => {
    node.style.pointerEvents = enabled ? "auto" : "none";
    node.setAttribute("tabindex", enabled ? "0" : "-1");
    node.setAttribute("aria-hidden", String(!enabled));
  };
  if (id === "chat") {
    const sheet = part("04-reading-sheet");
    const folds = part("04b-sheet-crease-folds");
    const sleeve = clip("physical-letter-mouth", make("path", {
      d:"M 180 40 H 680 V 292 H 654 L 508 362 Q 430 398 352 362 L 206 292 H 180 Z"
    }));
    const leaf = make("rect", {x:215,y:270,width:430});
    const leafClip = clip("physical-letter-fold", leaf);
    const sheetLayer = wrap(sheet);
    const foldLayer = wrap(folds);
    const grip = make("rect", {x:220, width:420, height:42, fill:"transparent"});
    const gripLayer = wrap(grip);
    svg.append(gripLayer);
    gripLayer.setAttribute("clip-path", sleeve);
    grab(grip, "抽出当前信笺", (point, drag) =>
      Math.max(.35, Math.min(.58, drag.initial + (drag.point.y - point.y) * .23 / 191)),
    .35, 1, .46);
    return progress => {
      const {top, heightScale, inPocket} = letterMotion(progress);
      const flapOpen = progress >= .28;
      const transform = `translate(0 ${top-274})`;
      leaf.setAttribute("height", 4 + 570 * heightScale);
      for (const [object, layer] of [[sheet,sheetLayer],[folds,foldLayer]]) {
        object.setAttribute("clip-path", leafClip);
        object.setAttribute("transform", transform);
        object.style.display = flapOpen ? "inline" : "none";
        object.style.opacity = "1";
        if (inPocket) layer.setAttribute("clip-path", sleeve);
        else layer.removeAttribute("clip-path");
      }
      part("01b-envelope-front").style.opacity = "1";
      grip.setAttribute("y", top);
      gripLayer.style.display = progress >= .35 && progress <= .58 ? "inline" : "none";
      showGrip(grip, progress >= .35 && progress <= .58);
      const tear = folds.querySelector('[data-hit="tear"]');
      if (tear) tear.style.visibility = progress >= .75 ? "visible" : "hidden";
    };
  }

  const settings = id === "settings";
  const closed = settings ? part("settings-folio-shell") : part("journal-closed-shell");
  const coverFace = make("g", {});
  const face = closed.cloneNode(true);
  for (const attr of ["id","data-stage","data-export-layer","role","tabindex","aria-label","class"]) face.removeAttribute(attr);
  coverFace.append(face);
  svg.append(coverFace);
  const {spine, right} = bookMotion(id, 0);
  if (settings) {
    face.setAttribute("clip-path", clip("physical-folio-face", make("rect", {
      x:spine, y:50, width:right-spine+7, height:670
    })));
  } else {
    face.setAttribute("transform", "translate(580 92) scale(1.23 .994) translate(-372 -76)");
  }
  const sceneClip = make("rect", {y:0,height:900});
  const sceneMask = clip("physical-book-spread", sceneClip);
  const stageNodes = [...svg.querySelectorAll(`[data-stage="${id}"]`)]
    .filter(node => !node.parentElement.closest("[data-stage]"));
  const clasp = settings ? part("settings-clasp") : null;
  const tabs = settings
    ? Array.from({length:5}, (_, index) => part("settings-tab-" + (index + 1)))
    : [];
  for (const node of stageNodes) {
    if (node !== closed || settings) wrap(node).setAttribute("clip-path",sceneMask);
  }
  // Tabs project beyond the cover's fore-edge while the board is closed.
  for (const tab of tabs) tab.parentElement.removeAttribute("clip-path");
  const claspGrip = clasp?.cloneNode(true);
  if (claspGrip) {
    claspGrip.removeAttribute("data-stage");
    claspGrip.removeAttribute("data-export-layer");
    claspGrip.removeAttribute("id");
    svg.append(claspGrip);
    grab(claspGrip, "解开档案夹搭扣", (point, drag) => {
      const dx = point.x - drag.point.x;
      const travel = Math.abs(dx);
      if (dx >= 0 || travel <= 42) return .18 * clampMotion(travel / 42);
      return Math.min(.92, .18 + (travel - 42) / 700);
    }, progress => progress >= .125 ? .18 : 0, .18, .46);
  }
  const grip = make("rect", {y:settings?58:92, height:settings?649:585, fill:"transparent"});
  svg.append(grip);
  grab(grip, settings ? "掀开设置档案夹" : "翻开手记封面", (point, drag) => {
    const initial = bookMotion(id,drag.initial);
    const x = initial.edge + point.x - drag.point.x;
    const projection = x >= spine ? (x-spine)/(right-spine) : (x-spine)/(spine-(settings?64:88));
    const angle = Math.acos(Math.max(-1,Math.min(1,projection))) / Math.PI;
    return (settings ? .18 : 0) + angle * (settings ? .82 : 1);
  }, settings ? .18 : 0, 1, .44);
  const moveGrip = make("rect", {x:spine,y:settings?58:92,width:34,height:settings?649:585,fill:"transparent"});
  moveGrip.style.cursor = "move";
  moveGrip.style.touchAction = "none";
  moveGrip.addEventListener("pointerdown", event => {
    if (event.button === 0) move();
  });
  svg.append(moveGrip);
  return progress => {
    const {edge, projection, clasp: release} = bookMotion(id, progress);
    const visible = closed.style.display !== "none";
    const preOpen = progress < 1 && visible;
    sceneClip.setAttribute("x", Math.min(spine,edge));
    sceneClip.setAttribute("width", 1200 - Math.min(spine,edge));
    coverFace.style.display = preOpen && projection > 0 ? "inline" : "none";
    coverFace.setAttribute("transform", `translate(${spine} 0) scale(${Math.max(.001,projection)} 1) translate(${-spine} 0)`);
    if (!settings) {
      closed.style.pointerEvents = "none";
      closed.setAttribute("opacity","0");
    }
    for (const tab of tabs) {
      const selected = tab.getAttribute("transform")?.includes("14") ?? false;
      tab.setAttribute("transform", `translate(${selected ? 47 : 33} 0)`);
    }
    if (claspGrip) {
      const transform = `translate(1104 407) scale(${1-.7*release} 1) rotate(${-35*release}) translate(-1104 -407)`;
      claspGrip.style.visibility = preOpen ? "visible" : "hidden";
      claspGrip.setAttribute("transform", transform);
      clasp.setAttribute("transform", transform);
      clasp.style.visibility = preOpen ? "hidden" : "visible";
      showGrip(claspGrip, preOpen && release < 1);
    }
    // Keep the capture node in the tree even when the cover passes the spine.
    grip.setAttribute("x", Math.max(spine+35, edge-145));
    grip.setAttribute("width", Math.max(0,edge-Math.max(spine+35,edge-145)));
    showGrip(grip, preOpen && (!settings || release === 1));
    moveGrip.style.display = preOpen ? "inline" : "none";
  };
}
