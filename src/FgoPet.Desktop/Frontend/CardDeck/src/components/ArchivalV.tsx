import { useState, type CSSProperties } from "react";
import { AnimatePresence, motion, useReducedMotion } from "motion/react";
import { ArrowUpRight, X } from "lucide-react";
import archivalAssets from "../archivalVAssets.json";
import {
  GUIDE_BLUEPRINTS,
  JOURNAL_CHAPTERS,
  type ArchivalGuideTarget,
  type JournalChapter,
} from "../archivalVLogic";
import "../styles/archival-v.css";

type Rect = { x: number; y: number; width: number; height: number };

const { width, height } = archivalAssets;

function pos(rect: Rect): CSSProperties {
  return {
    left: `${(100 * rect.x) / width}%`,
    top: `${(100 * rect.y) / height}%`,
    width: `${(100 * rect.width) / width}%`,
    height: `${(100 * rect.height) / height}%`,
  };
}

export function GuidingLeaflet({
  target,
  onTuckIntoPocket,
}: {
  target: ArchivalGuideTarget;
  onTuckIntoPocket: (target: ArchivalGuideTarget) => void;
}) {
  const reduced = useReducedMotion() === true;
  const [unfolded, setUnfolded] = useState(false);
  const blueprint = GUIDE_BLUEPRINTS[target];

  return (
    <aside
      className={`archival-guiding-host hit-active ${unfolded ? "is-unfolded" : "is-folded"}`}
      data-hit-region="true"
      aria-label={`${blueprint.title} 折叠引导`}
    >
      {!unfolded ? (
        <motion.button
          type="button"
          className="archival-folded-chip"
          initial={reduced ? false : { opacity: 0, x: -12, scale: 0.92 }}
          animate={{ opacity: 1, x: 0, scale: 1 }}
          onClick={() => setUnfolded(true)}
          aria-label={`展开 ${blueprint.title}`}
          title="点击沿折痕展平使用说明"
        >
          <img
            src="./archival-v/guide-folded-leaflet.png"
            alt=""
            aria-hidden="true"
            className="archival-folded-img"
          />
          <span className="archival-folded-badge">{blueprint.badge}</span>
        </motion.button>
      ) : (
        <motion.div
          className="archival-blueprint-sheet"
          role="dialog"
          aria-label={blueprint.title}
          initial={reduced ? false : { opacity: 0.5, rotateY: -76 }}
          animate={{ opacity: 1, rotateY: 0 }}
          style={{ transformPerspective: 550 }}
          transition={{ duration: 0.24, ease: [0.22, 1, 0.36, 1] }}
        >
          <div className="archival-bp-header">
            <img
              src={`./archival-v/${blueprint.cardFile}`}
              alt=""
              aria-hidden="true"
              className="archival-bp-card-thumb"
            />
            <div>
              <div className="archival-bp-title">{blueprint.title}</div>
              <div className="archival-bp-sub">Guiding · 可收进 Settings 左侧硫酸纸袋</div>
            </div>
            <button
              type="button"
              className="archival-icon-close"
              aria-label="收好指南"
              onClick={() => onTuckIntoPocket(target)}
            >
              <X size={13} />
            </button>
          </div>

          <ol className="archival-bp-steps">
            {blueprint.steps.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>

          <div className="archival-bp-footer">
            <img
              src="./archival-v/guide-chibi-mash.png"
              alt=""
              aria-hidden="true"
              className="archival-bp-chibi"
            />
            <button
              type="button"
              className="archival-tuck-btn"
              onClick={() => onTuckIntoPocket(target)}
            >
              收好进档案袋
            </button>
          </div>
        </motion.div>
      )}
    </aside>
  );
}

export function JournalVOverlay({
  isOfflineModel,
  onClose,
  onOpenSettingsJournal,
}: {
  isOfflineModel: boolean;
  onClose: () => void;
  onOpenSettingsJournal: (chapter: JournalChapter) => void;
}) {
  const reduced = useReducedMotion() === true;
  const [opened, setOpened] = useState(false);
  const [chapter, setChapter] = useState<JournalChapter>("memory");
  const [direction, setDirection] = useState(1);

  const activeChapter = JOURNAL_CHAPTERS.find((c) => c.key === chapter) ?? JOURNAL_CHAPTERS[0];
  const layerMap = new Map(archivalAssets.layers.map((l) => [l.id, l]));
  const cover = layerMap.get("journal-closed-shell")!;
  const openChapter = (next: JournalChapter) => {
    setDirection(Math.sign(JOURNAL_CHAPTERS.findIndex((c) => c.key === next) - JOURNAL_CHAPTERS.indexOf(activeChapter)));
    setChapter(next);
  };

  const renderLayer = (id: string, extraClass = "") => {
    const layer = layerMap.get(id);
    if (!layer) return null;
    return (
      <img
        key={id}
        src={`./archival-v/${layer.file}`}
        alt=""
        aria-hidden="true"
        draggable={false}
        className={`journal-v-layer ${extraClass}`}
        style={{ ...pos(layer.rect), zIndex: layer.zIndex }}
      />
    );
  };

  return (
    <motion.section
      className="journal-v-overlay hit-active"
      data-hit-region="true"
      aria-label="玛修手记本 Mash's Journal"
      initial={reduced ? false : { opacity: 0, scale: 0.96 }}
      animate={{ opacity: 1, scale: 1 }}
      transition={{ duration: 0.22, ease: [0.22, 1, 0.36, 1] }}
    >
      <div className="journal-v-stage">
        <AnimatePresence initial={false}>
          {!opened && (
            <motion.img
              key="cover"
              className="journal-v-layer journal-v-cover"
              src={`./archival-v/${cover.file}`}
              alt=""
              aria-hidden="true"
              style={{ ...pos(cover.rect), zIndex: 39, transformPerspective: 620 }}
              exit={reduced ? undefined : { rotateY: -105, opacity: 0 }}
              transition={{ duration: 0.33, ease: [0.22, 1, 0.36, 1] }}
            />
          )}
        </AnimatePresence>
        {!opened && (
          <button
            type="button"
            className="journal-v-cover-hit"
            aria-label="翻开玛修手记本"
            onClick={() => setOpened(true)}
          />
        )}
        {opened && (
          <>
            {renderLayer("journal-open-shell")}
            {renderLayer("journal-pages-base")}
            {renderLayer("journal-scrapbook-cards", "journal-v-collage")}
            {renderLayer(
              "journal-tab-memory",
              chapter === "memory" ? "is-tab-active" : "",
            )}
            {renderLayer(
              "journal-tab-understanding",
              chapter === "understanding" ? "is-tab-active" : "",
            )}
            {renderLayer(
              "journal-tab-topics",
              chapter === "topics" ? "is-tab-active" : "",
            )}
            {renderLayer("journal-wax-seal")}

            <button
              type="button"
              className="journal-v-close-btn"
              aria-label="合上并退出手记本"
              onClick={onClose}
            >
              <X size={12} />
            </button>
            <motion.div
              key={chapter}
              className="journal-v-content"
              initial={reduced ? false : { rotateY: direction * 78, opacity: 0.5 }}
              animate={{ rotateY: 0, opacity: 1 }}
              style={{ zIndex: 35, transformPerspective: 540 }}
              transition={{ duration: 0.32, ease: [0.22, 1, 0.36, 1] }}
            >
              <h2 className="journal-v-badge">{activeChapter.label}</h2>
              <p className="journal-v-desc">{activeChapter.summary}</p>
              <div className="journal-v-status">
                {isOfflineModel && "可离线查阅"}
              </div>
              <div className="journal-v-actions">
                <button
                  type="button"
                  className="journal-v-link-btn"
                  onClick={() => onOpenSettingsJournal(chapter)}
                >
                  <span>查阅本章</span>
                  <ArrowUpRight size={11} />
                </button>
              </div>
            </motion.div>

            <button
              type="button"
              className="journal-v-hotspot"
              style={pos(archivalAssets.hotspots.journalTabs.memory)}
              aria-label="切换到 她记得的"
              aria-pressed={chapter === "memory"}
              onClick={() => openChapter("memory")}
            />
            <button
              type="button"
              className="journal-v-hotspot"
              style={pos(archivalAssets.hotspots.journalTabs.understanding)}
              aria-label="切换到 她的想法"
              aria-pressed={chapter === "understanding"}
              onClick={() => openChapter("understanding")}
            />
            <button
              type="button"
              className="journal-v-hotspot"
              style={pos(archivalAssets.hotspots.journalTabs.topics)}
              aria-label="切换到 准备的话题"
              aria-pressed={chapter === "topics"}
              onClick={() => openChapter("topics")}
            />
            <button
              type="button"
              className="journal-v-hotspot"
              style={pos(archivalAssets.hotspots.journalWaxSeal)}
              aria-label={`查阅${activeChapter.label}`}
              onClick={() => onOpenSettingsJournal(chapter)}
            />
          </>
        )}
      </div>
    </motion.section>
  );
}
