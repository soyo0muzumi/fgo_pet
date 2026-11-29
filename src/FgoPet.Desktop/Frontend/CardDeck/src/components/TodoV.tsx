import {
  memo,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import {
  animate,
  motion,
  useMotionValue,
  useReducedMotion,
  useTransform,
  type MotionStyle,
  type MotionValue,
} from "motion/react";
import { ArrowUpRight, Check, ChevronDown, ChevronRight, Plus } from "lucide-react";
import assets from "../todoVAssets.json";
import { describeDeckError } from "../deckLogic";
import {
  computeTodoVLayerPose,
  filterTodoEntries,
  type TodoVFilter,
} from "../todoVLogic";
import type { CardTodoDetail, CardTodoEntry } from "../types";
import type { PropCardTransition } from "./PropCard";
import "../styles/todo-v.css";

type Rect = { x: number; y: number; width: number; height: number };
type Layer = (typeof assets.layers)[number];

const { width, height, closedHeight, hotspots, pivots } = assets;
const motionEase = [0.22, 1, 0.36, 1] as const;
const paperCover = assets.layers.find((layer) => layer.id === "paper-stack-top")!;

let layersReady: Promise<unknown> | undefined;
function preloadTodoV() {
  return (layersReady ??= Promise.allSettled(
    assets.layers.map((layer) => {
      const image = new Image();
      image.src = `./todo-v/${layer.file}`;
      return image.decode();
    }),
  ));
}

function position(rect: Rect): CSSProperties {
  return {
    left: `${(100 * rect.x) / width}%`,
    top: `${(100 * rect.y) / height}%`,
    width: `${(100 * rect.width) / width}%`,
    height: `${(100 * rect.height) / height}%`,
  };
}

const pivotMap: Record<string, [number, number]> = {
  "clip-ring": pivots["clip-ring"] as [number, number],
  "clip-jaw-grooved": pivots["clip-jaw-grooved"] as [number, number],
  "brass-pencil": pivots["brass-pencil"] as [number, number],
};

const TodoVLayer = memo(function TodoVLayer({
  layer,
  slide,
  pencilHop,
  filter,
  slipCount,
}: {
  layer: Layer;
  slide: MotionValue<number>;
  pencilHop: MotionValue<number>;
  filter: TodoVFilter;
  slipCount: number;
}) {
  const { id, rect } = layer;
  const pivot = pivotMap[id];

  const x = useTransform(() => {
    const pose = computeTodoVLayerPose(id, {
      progress: slide.get(),
      filter,
      slipCount,
      pencilHop: pencilHop.get(),
    });
    return `${(100 * pose.x) / rect.width}%`;
  });

  const y = useTransform(() => {
    const pose = computeTodoVLayerPose(id, {
      progress: slide.get(),
      filter,
      slipCount,
      pencilHop: pencilHop.get(),
    });
    return `${(100 * pose.y) / rect.height}%`;
  });

  const rotate = useTransform(
    () =>
      computeTodoVLayerPose(id, {
        progress: slide.get(),
        filter,
        slipCount,
        pencilHop: pencilHop.get(),
      }).rotate,
  );

  const opacity = useTransform(
    () =>
      computeTodoVLayerPose(id, {
        progress: slide.get(),
        filter,
        slipCount,
        pencilHop: pencilHop.get(),
      }).opacity,
  );

  return (
    <motion.img
      alt=""
      aria-hidden="true"
      draggable={false}
      src={`./todo-v/${layer.file}`}
      data-todo-v-part={id}
      data-hit-decoration="true"
      className="todo-v-layer"
      style={{
        ...position(rect),
        zIndex: layer.zIndex,
        x,
        y,
        rotate,
        opacity,
        transformOrigin: pivot
          ? `${(100 * (pivot[0] - rect.x)) / rect.width}% ${(100 * (pivot[1] - rect.y)) / rect.height}%`
          : undefined,
      }}
    />
  );
});

interface TodoVProps extends PropCardTransition {
  todo: CardTodoDetail;
  interactive?: boolean;
  busy?: boolean;
  errorText?: string | null;
  onToggleComplete?: (id: string) => Promise<boolean>;
  onToggleStep?: (todoId: string, stepId: string) => void;
  onQuickAdd?: (
    title: string,
    options?: { priority?: "high" | "normal"; dueToday?: boolean },
  ) => Promise<void>;
  onOpenHostTodoWorkspace?: () => void;
}

export function TodoV({
  todo,
  expanded = false,
  interactive = true,
  busy = false,
  errorText,
  initialProgress = 0,
  closeRequest,
  onOpen,
  onClose,
  onLayoutSettled,
  onToggleComplete,
  onToggleStep,
  onQuickAdd,
  onOpenHostTodoWorkspace,
}: TodoVProps) {
  const reduced = useReducedMotion() === true;
  const slide = useMotionValue(expanded ? Math.max(initialProgress, 0.05) : 0);
  const size = useMotionValue(expanded ? 1 : 0);
  const pencilHop = useMotionValue(0);
  const playingTransition = useRef(false);
  const lastCloseRequest = useRef(closeRequest);

  const [filter, setFilter] = useState<TodoVFilter>("all");
  const completedSlips = todo.completedToday ?? [];
  const slipCount = completedSlips.length;
  const completing = useRef(false);
  const [flyingSlip, setFlyingSlip] = useState<string | null>(null);
  const [sparkleId, setSparkleId] = useState<string | null>(null);
  const [expandedTodoId, setExpandedTodoId] = useState<string | null>(null);
  const [draft, setDraft] = useState("");
  const [highPriority, setHighPriority] = useState(false);
  const [dueToday, setDueToday] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [localError, setLocalError] = useState<string | null>(null);

  const stageHeight = useTransform(
    slide,
    (value) => `${(100 * (closedHeight + (height - closedHeight) * value)) / width}cqw`,
  );
  const coverAngle = useTransform(slide, [0, 1], [0, -168]);
  const coverOpacity = useTransform(slide, [0, 0.04, 0.12, 0.68, 1], [0, 0.7, 1, 0.82, 0]);

  const settleClip = (open: boolean, onComplete?: () => void) => {
    const duration = reduced ? 0 : 0.42;
    animate(size, open && expanded ? 1 : 0, { duration, ease: motionEase });
    animate(slide, open ? 1 : 0, {
      duration,
      ease: motionEase,
      onComplete: () => {
        onLayoutSettled();
        onComplete?.();
      },
    });
  };

  const toggleClip = (open: boolean) => {
    if (playingTransition.current) return;
    if (open === expanded) {
      settleClip(open);
      return;
    }
    playingTransition.current = true;
    if (open) {
      void preloadTodoV()
        .then(() => onOpen?.(0))
        .catch(() => settleClip(false))
        .finally(() => {
          playingTransition.current = false;
        });
    } else {
      settleClip(false, () => {
        void onClose?.()
          .catch(() => settleClip(true))
          .finally(() => {
            playingTransition.current = false;
          });
      });
    }
  };

  const openOnMount = useEffectEvent(() => {
    if (expanded && !playingTransition.current) settleClip(true);
  });
  const closeFromHost = useEffectEvent(() => toggleClip(false));

  useEffect(() => {
    if (!interactive) return;
    void preloadTodoV().then(() => openOnMount());
    return () => {
      slide.stop();
      size.stop();
      pencilHop.stop();
    };
  }, [interactive, pencilHop, size, slide]);

  useEffect(() => {
    if (!expanded || closeRequest === lastCloseRequest.current) return;
    lastCloseRequest.current = closeRequest;
    closeFromHost();
  }, [closeRequest, expanded]);

  const playPencilAndTear = async (item: CardTodoEntry) => {
    if (item.hasIncompleteSteps) {
      setExpandedTodoId((prev) => (prev === item.id ? null : item.id));
      return;
    }
    if (!onToggleComplete || completing.current) return;
    completing.current = true;
    try {
      if (!await onToggleComplete(item.id)) return;
    } finally {
      completing.current = false;
    }
    setSparkleId(item.id);
    if (!reduced) {
      animate(pencilHop, [0, 1, 0], { duration: 0.28, ease: motionEase });
    }
    setFlyingSlip(item.title);
    setTimeout(() => {
      setFlyingSlip(null);
      setSparkleId(null);
    }, reduced ? 40 : 420);
  };

  const submitQuickAdd = async () => {
    const trimmed = draft.trim();
    if (!trimmed || submitting || !onQuickAdd) return;
    setSubmitting(true);
    setLocalError(null);
    try {
      await onQuickAdd(trimmed, {
        priority: highPriority ? "high" : "normal",
        dueToday,
      });
      setDraft("");
      setHighPriority(false);
      setDueToday(false);
      if (!reduced) animate(pencilHop, [0, 0.85, 0], { duration: 0.24, ease: motionEase });
    } catch (error) {
      const code = error instanceof Error ? error.message : "TODO_TITLE_INVALID";
      setLocalError(describeDeckError(code).message);
    } finally {
      setSubmitting(false);
    }
  };

  const visibleRows = filterTodoEntries(todo.topItems, filter, completedSlips).slice(0, 4);
  const paperRect = { x: 158, y: 276, width: 410, height: 294 };
  const pocketOverlayRect = { x: 132, y: 616, width: 460, height: 220 };
  const statusBadge = errorText ?? localError;

  return (
    <motion.section
      className="todo-v deck-prop"
      data-todo-v="true"
      data-expanded={expanded ? "true" : "false"}
      aria-label={`今日待办，共 ${todo.activeCount} 项`}
      style={
        {
          "--prop-enlargement": size,
        } as MotionStyle & { "--prop-enlargement": MotionValue<number> }
      }
    >
      <motion.div
        className="todo-v-frame"
        style={{ height: stageHeight }}
        data-hit-region={interactive}
      >
        <div className="todo-v-stage">
          {assets.layers.map((layer) => (
            <TodoVLayer
              key={layer.file}
              layer={layer}
              slide={slide}
              pencilHop={pencilHop}
              filter={filter}
              slipCount={slipCount}
            />
          ))}

          {/* Dynamic paper todo rows (strictly z=10, below linen-pocket-front z=14) */}
          <div className="todo-v-paper-overlay" style={{ ...position(paperRect), zIndex: 10 }}>
            <div className="todo-v-paper-header">
              <span className="todo-v-paper-kicker">
                {filter === "done"
                  ? "今日完成"
                  : filter === "ddl"
                    ? "DDL 急件"
                    : filter === "today"
                      ? "今日清单"
                      : "今日待办"}
              </span>
              <span className="todo-v-paper-count">{filter === "done" ? completedSlips.length : todo.activeCount} 项</span>
            </div>

            <motion.div
              key={filter}
              className="todo-v-rows"
              initial={reduced || !expanded ? false : { rotateX: -72, opacity: 0.5 }}
              animate={{ rotateX: 0, opacity: 1 }}
              transition={{ duration: 0.32, ease: motionEase }}
              style={{ transformPerspective: 420 }}
            >
              {visibleRows.length === 0 ? (
                <div className="todo-v-empty">
                  {filter === "done"
                    ? todo.completedToday ? "今天还没有完成的待办。" : "暂时无法读取完成记录。"
                    : "这页没有待办。"}
                </div>
              ) : (
                visibleRows.map((item) => {
                  const steps = item.steps ?? [];
                  const hasSteps = steps.length > 0;
                  const isStepOpen = expanded && expandedTodoId === item.id;
                  const isDoneRow = filter === "done" || sparkleId === item.id;

                  return (
                    <div key={item.id} className="todo-v-row-wrap">
                      <button
                        type="button"
                        data-no-drag="true"
                        disabled={!interactive || busy || filter === "done"}
                        className={`todo-v-row ${isDoneRow ? "is-checked" : ""}`}
                        aria-label={
                          filter === "done" ? `已完成：${item.title}`
                            : hasSteps && item.hasIncompleteSteps
                            ? `展开 ${item.title} 的子步骤`
                            : `完成待办：${item.title}`
                        }
                        onClick={(e) => {
                          e.stopPropagation();
                          if (!interactive) return;
                          if (!expanded) {
                            if (!hasSteps || !item.hasIncompleteSteps) {
                              void playPencilAndTear(item);
                            } else {
                              toggleClip(true);
                            }
                            return;
                          }
                          void playPencilAndTear(item);
                        }}
                      >
                        <span className={`todo-v-check ${isDoneRow ? "is-checked" : ""}`} aria-hidden="true">
                          <svg viewBox="0 0 16 16" className="todo-v-check-svg">
                            <path
                              d="M3.5 8.5 6.8 11.8 12.8 4.6"
                              pathLength={1}
                              className="todo-v-check-path"
                            />
                          </svg>
                        </span>
                        <span className="todo-v-row-title">{item.title}</span>
                        {item.priority === "high" && <span className="todo-v-ddl-tag">急</span>}
                        {hasSteps && (
                          <span className="todo-v-step-pill" aria-hidden="true">
                            {isStepOpen ? <ChevronDown size={10} /> : <ChevronRight size={10} />}
                            {steps.filter((s) => s.isCompleted).length}/{steps.length}
                          </span>
                        )}
                      </button>

                      {hasSteps && isStepOpen && (
                        <div className="todo-v-steps">
                          {steps.map((step) => (
                            <button
                              key={step.id}
                              type="button"
                              data-no-drag="true"
                              className={`todo-v-step-btn ${step.isCompleted ? "is-done" : ""}`}
                              onClick={(e) => {
                                e.stopPropagation();
                                onToggleStep?.(item.id, step.id);
                              }}
                            >
                              <Check size={10} />
                              <span>{step.title}</span>
                            </button>
                          ))}
                        </div>
                      )}
                    </div>
                  );
                })
              )}
            </motion.div>
          </div>

          {expanded && !reduced && (
            <motion.img
              className="todo-v-layer todo-v-cover-leaf"
              src={`./todo-v/${paperCover.file}`}
              alt=""
              aria-hidden="true"
              data-hit-decoration="true"
              style={{
                ...position(paperCover.rect),
                zIndex: 13,
                rotateX: coverAngle,
                opacity: coverOpacity,
                transformPerspective: 480,
              }}
            />
          )}

          {/* Anim 3: Flying torn slip falling into pocket behind z=14 */}
          {flyingSlip && (
            <motion.div
              aria-hidden="true"
              className="todo-v-flying-slip"
              initial={{ x: 0, y: 0, rotate: 0, scale: 1, opacity: 1 }}
              animate={{ x: 26, y: 210, rotate: -10, scale: 0.82, opacity: 0 }}
              transition={{ duration: 0.42, ease: motionEase }}
            >
              <span>{flyingSlip}</span>
            </motion.div>
          )}

          {/* Expanded pocket footer: quick-add + full workspace link */}
          {interactive && expanded && (
            <div className="todo-v-pocket-controls" style={{ ...position(pocketOverlayRect), zIndex: 30 }}>
              <div className="todo-v-quick-add">
                <input
                  type="text"
                  className="todo-v-input"
                  data-no-drag="true"
                  aria-label="快记一条新待办"
                  placeholder="快记一条新待办…"
                  value={draft}
                  onChange={(e) => setDraft(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter") void submitQuickAdd();
                  }}
                />
                <button
                  type="button"
                  data-no-drag="true"
                  className={`todo-v-mini-btn ${highPriority ? "is-active" : ""}`}
                  aria-pressed={highPriority}
                  onClick={() => setHighPriority((v) => !v)}
                >
                  高优
                </button>
                <button
                  type="button"
                  data-no-drag="true"
                  className={`todo-v-mini-btn ${dueToday ? "is-active" : ""}`}
                  aria-pressed={dueToday}
                  onClick={() => setDueToday((v) => !v)}
                >
                  今日
                </button>
                <button
                  type="button"
                  data-no-drag="true"
                  className="todo-v-add-btn"
                  disabled={submitting || !draft.trim()}
                  aria-label="添加待办"
                  onClick={() => void submitQuickAdd()}
                >
                  <Plus size={12} />
                </button>
              </div>

              {onOpenHostTodoWorkspace && (
                <button
                  type="button"
                  data-no-drag="true"
                  className="todo-v-workspace-btn"
                  onClick={onOpenHostTodoWorkspace}
                >
                  <span>打开完整待办本</span>
                  <ArrowUpRight size={12} />
                </button>
              )}
            </div>
          )}

          {/* Hotspots */}
          {interactive && (
            <>
              <button
                type="button"
                data-no-drag="true"
                className="todo-v-hotspot todo-v-clip-toggle"
                style={position(hotspots.clipToggle)}
                aria-label={expanded ? "闭合青铜弹簧夹并收起待办本" : "张开青铜弹簧夹展开待办本"}
                aria-expanded={expanded}
                title={expanded ? "闭合弹簧夹" : "张开弹簧夹"}
                onClick={(e) => {
                  e.stopPropagation();
                  toggleClip(!expanded);
                }}
              />

              {expanded && (
                <>
                  <button
                    type="button"
                    data-no-drag="true"
                    className="todo-v-hotspot todo-v-tab-hotspot"
                    style={position(hotspots.tabs.ddl)}
                    aria-label="筛选 DDL 急件"
                    aria-pressed={filter === "ddl"}
                    onClick={() => setFilter((prev) => (prev === "ddl" ? "all" : "ddl"))}
                  />
                  <button
                    type="button"
                    data-no-drag="true"
                    className="todo-v-hotspot todo-v-tab-hotspot"
                    style={position(hotspots.tabs.today)}
                    aria-label="筛选今日清单"
                    aria-pressed={filter === "today"}
                    onClick={() => setFilter((prev) => (prev === "today" ? "all" : "today"))}
                  />
                  <button
                    type="button"
                    data-no-drag="true"
                    className="todo-v-hotspot todo-v-tab-hotspot"
                    style={position(hotspots.tabs.done)}
                    aria-label="查看已归档纸条"
                    aria-pressed={filter === "done"}
                    onClick={() => setFilter((prev) => (prev === "done" ? "all" : "done"))}
                  />
                </>
              )}
            </>
          )}
        </div>
      </motion.div>

      {statusBadge && (
        <div className="todo-v-error hit-active" role="alert" data-hit-region="true">
          {statusBadge}
        </div>
      )}
    </motion.section>
  );
}
