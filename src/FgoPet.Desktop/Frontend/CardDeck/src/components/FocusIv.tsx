import { memo, useEffect, useEffectEvent, useMemo, useRef, useState, type PointerEvent } from "react";
import { animate, motion, useMotionValue, useReducedMotion, useTransform, type MotionStyle, type MotionValue } from "motion/react";
import assets from "../focusVAssets.json";
import { focusIvReading, stepFocusMinutes } from "../focusIvClock";
import { focusVSmooth, sampleFocusVReset } from "../focusVClock";
import type { CardFocusDetail } from "../types";
import type { FocusPresetControls } from "../useFocusPreset";
import type { PropCardTransition } from "./PropCard";
import { FocusVDrums, type FocusVClocks } from "./FocusVDrums";
import "../styles/focus-iv.css";

type Rect = { x: number; y: number; width: number; height: number };
type Layer = (typeof assets.layers)[number];

const { width, height, closedHeight, travel } = assets;
const minuteWheels = assets.windows.slice(0,2).map((slot) =>
  ({ x: slot.x - slot.width/2, y: 98, width: slot.width, height: 106 }));
const motionEase = [0.22, 1, 0.36, 1] as const;
const closedLayers = new Set([
  "chassis-shell", "bay-floor", "gear-g1-star", "g1-hub-static", "bezel", "ruby", "ruby-running",
  "ruby-paused", "shutter", "fixed-slot", "latch", "reset-key", "fixed-collars",
]);
let internalLayersReady: Promise<unknown> | undefined;
let mechanismPreloaded = false;
const gearRatios = new Map([
  ["gear-bg-barrel", .1], ["gear-g1-star", -1], ["gear-g1p", -1], ["gear-g2", 10/24],
  ["gear-g2p", 10/24], ["gear-g3", -10/28], ["gear-g4", -1], ["gear-g5", -10/12],
]);
const pivots: Record<string, [number, number]> = {
  "gear-bg-barrel": [282,314], "gear-g1-star": [442,405], "gear-g1p": [442,405],
  "gear-g2": [553,362], "gear-g2p": [553,362], "gear-g3": [629,301], "gear-g4": [657,420],
  "gear-g5": [440,306], "arm-fork": [452,332], "pawl-brake": [534,294],
};
const rubyRect = { x: 633, y: 98, width: 110, height: 110 };
const resetRect = { x: 2, y: 126, width: 43, height: 50 };
const gripTargets = [
  { rect: { x: 769, y: 265, width: 53, height: 69 }, throwPx: travel/6 },
  { rect: { x: 326, y: 491, width: 172, height: 32 }, throwPx: travel },
];
const presets = [10,25,50] as const;
const sliderRect = { x: 201, y: 278, width: 158, height: 56 };

function preloadMechanism() {
  return internalLayersReady ??= Promise.allSettled(
    assets.layers.filter((layer) => !closedLayers.has(layer.id)).map((layer) => {
      const image = new Image();
      image.src = `./focus-v/${layer.file}`;
      return image.decode();
    }),
  ).then(() => { mechanismPreloaded = true; });
}

function position(rect: Rect) {
  return {
    left: `${100 * rect.x / width}%`,
    top: `${100 * rect.y / height}%`,
    width: `${100 * rect.width / width}%`,
    height: `${100 * rect.height / height}%`,
  };
}

const FocusLayer = memo(function FocusLayer({ layer, slide, presetOffset, locked, paused, clocks, reduced }: {
  layer: Layer;
  slide: MotionValue<number>;
  presetOffset: MotionValue<number>;
  locked: boolean;
  paused: boolean;
  clocks: FocusVClocks;
  reduced: boolean;
}) {
  const { id, rect } = layer;
  const pivot = pivots[id];
  const stroke = () => {
    if (reduced) return 0;
    const time = clocks.tick.get();
    return time < 0 ? 0 : focusVSmooth(time/84) * (1-focusVSmooth((time-280)/80));
  };
  const resetPose = () => {
    const time = clocks.reset.get();
    return time >= 0 ? sampleFocusVReset(time) : null;
  };
  const x = useTransform(() => {
    const shift = id === "preset-slider" ? presetOffset.get()
      : id === "coil-plunger" ? 6*stroke()
      : id === "reset-key" ? resetPose()?.key ?? 0 : 0;
    return `${100*shift/rect.width}%`;
  });
  const y = useTransform(() => {
    const shift = id === "shutter" || id === "guide-rods" ? travel*slide.get()
      : id === "latch" ? travel*slide.get()/6
      : id === "top-transfer-beam" ? resetPose()?.carrier ?? 0
      : id === "reset-comb" ? resetPose()?.comb ?? 0
      : id === "slider-interlock" ? resetPose()?.lock ?? (locked ? 7 : 0) : 0;
    return `${100*shift/rect.height}%`;
  });
  const angle = useTransform(() => {
    if (id === "gear-bg-barrel") return presetOffset.get() / 52 * 56.013 + clocks.barrel.get() * 3.6;
    if (id === "arm-fork") return -5.7*stroke();
    if (id === "pawl-brake") return paused ? 4.5 : 0;
    const ratio = gearRatios.get(id);
    return reduced || ratio === undefined ? 0 : ratio*clocks.drive.get()*36;
  });
  return (
    <motion.img
      alt=""
      aria-hidden="true"
      draggable={false}
      src={`./focus-v/${layer.file}`}
      data-focus-v-part={id}
      data-hit-decoration="true"
      className="focus-iv-layer"
      style={{
        ...position(layer.rect),
        zIndex: layer.zIndex,
        x,
        y,
        rotate: angle,
        transformOrigin: pivot
          ? `${100*(pivot[0]-rect.x)/rect.width}% ${100*(pivot[1]-rect.y)/rect.height}%`
          : undefined,
      }}
    />
  );
});

function MinuteWheelHotspot({ rect, step, minutes, locked, onPreview, onSet, onStep }: {
  rect: Rect;
  step: number;
  minutes: number;
  locked: boolean;
  onPreview: (minutes: number | null) => void;
  onSet: (minutes: number) => void;
  onStep: (delta: number, debounce: boolean) => void;
}) {
  const drag = useRef<{ pointerId: number; startY: number; minutes: number; pitch: number } | null>(null);
  const label = step === 10 ? "分钟十位字轮" : "分钟个位字轮";

  const adjust = (direction: number, debounce = false) => {
    if (!locked && !drag.current) onStep(direction * step, debounce);
  };
  const cancel = (event: PointerEvent<HTMLButtonElement>) => {
    if (event.pointerId !== drag.current?.pointerId) return;
    drag.current = null;
    onPreview(null);
  };

  return (
    <button
      type="button"
      className="focus-iv-hotspot focus-iv-set-wheel"
      data-no-drag="true"
      style={position(rect)}
      aria-label={`${label}，上下方向键每次调整 ${step} 分钟`}
      aria-disabled={locked || undefined}
      title={locked ? "计时中字轮已锁定" : `${label}可拖动，每格 ${step} 分钟`}
      onPointerDown={(event) => {
        if (!event.isPrimary || event.button !== 0) return;
        if (locked) return;
        drag.current = {
          pointerId: event.pointerId,
          startY: event.clientY,
          minutes,
          pitch: Math.max(8, event.currentTarget.getBoundingClientRect().height * 0.42),
        };
        event.currentTarget.setPointerCapture(event.pointerId);
      }}
      onPointerMove={(event) => {
        const start = drag.current;
        if (!start || start.pointerId !== event.pointerId || locked) return;
        const steps = Math.trunc((start.startY - event.clientY) / start.pitch);
        onPreview(stepFocusMinutes(start.minutes, steps * step));
      }}
      onPointerUp={(event) => {
        const start = drag.current;
        if (!start || start.pointerId !== event.pointerId) return;
        drag.current = null;
        onPreview(null);
        if (locked) return;
        const distance = start.startY - event.clientY;
        if (Math.abs(distance) < 4) {
          const bounds = event.currentTarget.getBoundingClientRect();
          adjust(event.clientY < bounds.top + bounds.height / 2 ? 1 : -1);
        } else {
          const next = stepFocusMinutes(start.minutes, Math.trunc(distance / start.pitch) * step);
          if (next !== minutes) onSet(next);
        }
      }}
      onPointerCancel={cancel}
      onLostPointerCapture={cancel}
      onClick={(event) => {
        if (event.detail === 0) adjust(1);
      }}
      onWheel={(event) => {
        event.stopPropagation();
        if (event.deltaY !== 0) adjust(event.deltaY < 0 ? 1 : -1, true);
      }}
      onKeyDown={(event) => {
        if (event.key !== "ArrowUp" && event.key !== "ArrowDown") return;
        event.preventDefault();
        adjust(event.key === "ArrowUp" ? 1 : -1);
      }}
    />
  );
}

function ShutterButton({ rect, throwPx, slide, expanded, canTrack, isGrabbed, onGrab, onRelease }: {
  rect: Rect;
  throwPx: number;
  slide: MotionValue<number>;
  expanded: boolean;
  canTrack: boolean;
  isGrabbed: () => boolean;
  onGrab: () => boolean;
  onRelease: (open: boolean) => void;
}) {
  const y = useTransform(slide, (value) => `${100 * throwPx * value / rect.height}%`);
  const drag = useRef<{ id: number; startY: number; startSlide: number; rail: number } | null>(null);
  const label = expanded ? "收回护板" : "展开护板";

  function move(event: PointerEvent<HTMLButtonElement>) {
    const grip = drag.current;
    if (!grip || event.pointerId !== grip.id || !isGrabbed()) return;
    const delta = event.clientY - grip.startY;
    const progress = Math.max(0, Math.min(1, grip.startSlide + delta / grip.rail));
    if (canTrack) slide.set(progress);
    return { delta, progress };
  }

  function cancel(event: PointerEvent<HTMLButtonElement>) {
    if (drag.current?.id !== event.pointerId) return;
    drag.current = null;
    onRelease(expanded);
  }

  return (
    <motion.button
      className="focus-iv-hotspot focus-iv-hotspot-buffer focus-iv-latch"
      type="button"
      data-no-drag="true"
      style={{ ...position(rect), y }}
      title={label}
      aria-label={label}
      aria-expanded={expanded}
      onPointerDown={(event) => {
        if (!event.isPrimary || event.button !== 0 || !onGrab()) return;
        const stageWidth = event.currentTarget.closest(".focus-iv-stage")!.getBoundingClientRect().width;
        drag.current = {
          id: event.pointerId,
          startY: event.clientY,
          startSlide: slide.get(),
          rail: stageWidth * throwPx / width,
        };
        event.currentTarget.setPointerCapture(event.pointerId);
      }}
      onPointerMove={move}
      onPointerUp={(event) => {
        const result = move(event);
        if (!result) return;
        drag.current = null;
        onRelease(Math.abs(result.delta) < 4 ? !expanded : result.progress >= 0.5);
      }}
      onPointerCancel={cancel}
      onLostPointerCapture={cancel}
      onClick={(event) => {
        if (event.detail === 0) onRelease(!expanded);
      }}
    />
  );
}

function PresetSlider({ minutes, locked, slide, onPreview, onSet }: {
  minutes: number;
  locked: boolean;
  slide: MotionValue<number>;
  onPreview: (minutes: number | null) => void;
  onSet: (minutes: number) => void;
}) {
  const pointer = useRef<number | null>(null);
  const visibility = useTransform(slide, (value) => value >= .43 ? "visible" : "hidden");
  const index = presets.findIndex((value) => value === minutes);
  const fromPointer = (event: PointerEvent<HTMLButtonElement>) => {
    const { left, width } = event.currentTarget.getBoundingClientRect();
    const i = Math.max(0, Math.min(2, Math.floor(3 * (event.clientX-left) / width)));
    return presets[i];
  };
  const finish = (event: PointerEvent<HTMLButtonElement>, apply: boolean) => {
    if (pointer.current !== event.pointerId) return;
    pointer.current = null;
    onPreview(null);
    if (apply && !locked) onSet(fromPointer(event));
  };
  return (
    <motion.button
      type="button" role="slider" data-no-drag="true"
      className="focus-iv-hotspot focus-v-presets"
      style={{ ...position(sliderRect), visibility }}
      title={locked ? "计时中，预设滑杆已锁定" : "预设时长 10 / 25 / 50 分钟"}
      aria-label="预设时长" aria-valuemin={10} aria-valuemax={50} aria-valuenow={presets[index] ?? 25}
      aria-valuetext={index < 0 ? `自定义 ${minutes} 分钟` : `${minutes} 分钟`}
      aria-disabled={locked || undefined}
      onPointerDown={(event) => {
        if (locked || !event.isPrimary || event.button !== 0) return;
        pointer.current = event.pointerId;
        event.currentTarget.setPointerCapture(event.pointerId);
        onPreview(fromPointer(event));
      }}
      onPointerMove={(event) => {
        if (!locked && pointer.current === event.pointerId) onPreview(fromPointer(event));
      }}
      onPointerCancel={(event) => finish(event,false)}
      onLostPointerCapture={(event) => finish(event,false)}
      onPointerUp={(event) => finish(event,true)}
      onKeyDown={(event) => {
        const direction = ({ ArrowLeft:-1, ArrowDown:-1, ArrowRight:1, ArrowUp:1 } as Record<string, number>)[event.key];
        if (direction === undefined && event.key !== "Home" && event.key !== "End") return;
        event.preventDefault();
        if (locked) return;
        const next = event.key === "Home" ? 0 : event.key === "End" ? 2
          : Math.max(0,Math.min(2,(index < 0 ? 1 : index)+direction!));
        onSet(presets[next]);
      }}
    />
  );
}

interface FocusIvProps extends PropCardTransition {
  focus: CardFocusDetail;
  interactive?: boolean;
  busy?: boolean;
  errorText?: string | null;
  onToggle: () => void;
  onStop?: () => void;
  showFocusCompletion: boolean;
  preset: FocusPresetControls;
}

export function FocusIv({
  focus, expanded = false, interactive = true, busy, errorText, initialProgress = 0,
  closeRequest, onOpen, onClose, onLayoutSettled, onToggle, onStop, showFocusCompletion, preset,
}: FocusIvProps) {
  const reduced = useReducedMotion() === true;
  const slide = useMotionValue(initialProgress);
  const size = useMotionValue(0);
  const presetOffset = useMotionValue(0);
  const tick = useMotionValue(-1);
  const reset = useMotionValue(-1);
  const drive = useMotionValue(0);
  const barrel = useMotionValue(0);
  const playingTransition = useRef(false);
  const grabbingShutter = useRef(false);
  const [mechanismReady, setMechanismReady] = useState(() => mechanismPreloaded);
  const stageHeight = useTransform(slide, (value) => `${100 * (closedHeight + (height - closedHeight) * value) / width}cqw`);
  const [previewMinutes, setPreviewMinutes] = useState<number | null>(null);
  const minutes = preset.minutes ?? focus.focusMinutes;
  const projectedMinutes = previewMinutes ?? preset.minutes;
  const completed = focus.status === "刚完成";
  const reading = focusIvReading(!focus.canStop && !completed && projectedMinutes !== null
    ? projectedMinutes * 60 : focus.remainingSeconds);
  const rubyState = focus.isRunning ? "running" : focus.isPaused ? "paused" : "idle";
  const action = focus.isRunning ? "暂停" : focus.isPaused ? "继续" : "开始专注";
  const status = reading.digits === null ? `${focus.status} · 超出表盘范围` : focus.status;
  const elapsed = Math.max(0, (focus.totalSeconds ?? focus.remainingSeconds) - focus.remainingSeconds);
  const clocks = useMemo(() => ({ tick, reset, drive, barrel }), [tick, reset, drive, barrel]);
  const locked = Boolean(focus.canStop);
  const canToggle = focus.canStart || focus.canStop;
  const cue = focus.isPaused || focus.status === "休息中" || (completed && showFocusCompletion) ? focus.status : null;

  const settleShutter = (open: boolean, onComplete?: () => void) => {
    const duration = reduced ? 0 : 0.34;
    animate(size, open && expanded ? 1 : 0, { duration, ease: motionEase });
    animate(slide, open ? 1 : 0, { duration, ease: motionEase, onComplete: () => {
      onLayoutSettled();
      onComplete?.();
    } });
  };

  const releaseShutter = (open: boolean) => {
    grabbingShutter.current = false;
    if (playingTransition.current) return;
    if (open === expanded) {
      settleShutter(open);
      return;
    }
    playingTransition.current = true;
    if (open) {
      void preloadMechanism().then(() => onOpen?.(slide.get())).catch(() => settleShutter(false)).finally(() => {
        playingTransition.current = false;
      });
    } else {
      settleShutter(false, () => {
        void onClose?.().catch(() => settleShutter(true)).finally(() => {
          playingTransition.current = false;
        });
      });
    }
  };

  const openOnMount = useEffectEvent(() => {
    if (expanded && !grabbingShutter.current && !playingTransition.current) settleShutter(true);
  });
  const closeFromHost = useEffectEvent(() => releaseShutter(false));
  const lastCloseRequest = useRef(closeRequest);

  useEffect(() => {
    if (!interactive) return;
    let mounted = true;
    void preloadMechanism().then(() => {
      if (!mounted) return;
      setMechanismReady(true);
      openOnMount();
    });
    return () => {
      mounted = false;
      slide.stop();
      size.stop();
      presetOffset.stop();
    };
  }, [interactive, presetOffset, size, slide]);

  useEffect(() => {
    const value = previewMinutes ?? minutes;
    const offset = value === 10 ? -52 : value === 50 ? 52 : 0;
    const animation = animate(presetOffset,offset,{duration: reduced ? 0 : .19, ease: motionEase});
    return () => animation.stop();
  }, [minutes, presetOffset, previewMinutes, reduced]);

  useEffect(() => {
    if (!expanded || closeRequest === lastCloseRequest.current) return;
    lastCloseRequest.current = closeRequest;
    closeFromHost();
  }, [closeRequest, expanded]);

  useEffect(() => {
    if (!interactive || focus.canStop) setPreviewMinutes(null);
  }, [focus.canStop, interactive]);

  const grabShutter = () => {
    if (playingTransition.current || grabbingShutter.current) return false;
    grabbingShutter.current = true;
    slide.stop();
    size.stop();
    return true;
  };

  return (
    <motion.section
      className="focus-iv deck-prop"
      data-focus-v="true"
      aria-label="专注计时"
      style={{ "--prop-enlargement": size } as MotionStyle & { "--prop-enlargement": MotionValue<number> }}
    >
      <motion.div className="focus-iv-frame" style={{ height: stageHeight }} data-hit-region={interactive}>
        <div className="focus-iv-stage">
          {assets.layers.map((layer) => {
            if (!mechanismReady && !closedLayers.has(layer.id)) return null;
            if (layer.id.startsWith("ruby") &&
                layer.id !== (rubyState === "idle" ? "ruby" : "ruby-"+rubyState)) return null;
            return (
              <FocusLayer
                key={layer.file}
                layer={layer}
                slide={slide}
                clocks={clocks}
                presetOffset={presetOffset}
                locked={locked}
                paused={Boolean(focus.isPaused)}
                reduced={reduced}
              />
            );
          })}

          <div role="timer" aria-label={`${status}，${reading.clock}`}>
            <FocusVDrums
              reading={{ seconds: reading.seconds, active: locked, running: focus.isRunning,
                ready: focus.status === "就绪", completed, phase: focus.phaseLabel }}
              elapsed={elapsed} clocks={clocks} reduce={reduced || !interactive}
            />
          </div>
          {reading.digits === null && (
            <span className="focus-iv-overflow" title={`实际剩余 ${reading.clock}`}>超出表盘范围</span>
          )}
          {interactive && (
            <>
              <button
                className="focus-iv-hotspot focus-iv-ruby"
                type="button"
                data-no-drag="true"
                style={position(rubyRect)}
                aria-label={action}
                title={action}
                disabled={busy || !canToggle}
                onClick={onToggle}
              />
              {onStop && (
                <button
                  className="focus-iv-hotspot focus-iv-hotspot-buffer"
                  type="button"
                  data-no-drag="true"
                  style={position(resetRect)}
                  title="结束并复位"
                  aria-label="结束并复位"
                  disabled={busy || (!focus.canStop && !completed)}
                  onClick={onStop}
                />
              )}
              {gripTargets.map(({ rect, throwPx }) => (
                <ShutterButton
                  key={rect.x}
                  rect={rect}
                  throwPx={throwPx}
                  slide={slide}
                  expanded={expanded}
                  canTrack={mechanismReady}
                  isGrabbed={() => grabbingShutter.current}
                  onGrab={grabShutter}
                  onRelease={releaseShutter}
                />
              ))}
              {expanded && <PresetSlider minutes={previewMinutes ?? minutes} locked={locked || Boolean(busy)}
                slide={slide} onPreview={setPreviewMinutes} onSet={preset.set} />}
              {minuteWheels.map((rect, index) => (
                <MinuteWheelHotspot
                  key={rect.x}
                  rect={rect}
                  step={index === 0 ? 10 : 1}
                  minutes={minutes}
                  locked={focus.canStop === true || Boolean(busy)}
                  onPreview={setPreviewMinutes}
                  onSet={preset.set}
                  onStep={(delta, debounce) => preset.step(focus.focusMinutes, delta, debounce)}
                />
              ))}
            </>
          )}
        </div>
      </motion.div>
      {interactive && cue && <div className="focus-iv-cue" role="status">{cue}</div>}
      {errorText && <div className="focus-iv-error hit-active" role="alert" data-hit-region="true">{errorText}</div>}
    </motion.section>
  );
}
