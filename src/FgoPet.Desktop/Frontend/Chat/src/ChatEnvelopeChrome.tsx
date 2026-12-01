import { useEffect, useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode, type RefObject } from "react";
import { FileText, ImagePlus, Paperclip, Pencil, X } from "lucide-react";
import { shouldRevokeAttachmentByPeel } from "./chatEnvelopeGestures";
import { PaperPreview } from "./PaperPreview";
import type { ActionName, HistoryItem, ToolCall, UiState } from "./domain";
import "./chat-envelope-chrome.css";

type Act = (name: ActionName, payload?: Record<string, unknown>) => Promise<boolean>;

export function PullButton({ className, label, threshold, direction, onCommit, children, disabled }: {
  className: string;
  label: string;
  threshold: (distance: number) => boolean;
  direction: "up" | "any";
  onCommit: () => void;
  children: ReactNode;
  disabled?: boolean;
}) {
  const origin = useRef<{ x: number; y: number } | null>(null);
  const consumedClick = useRef(false);
  const [pull, setPull] = useState(0);
  const travel = Math.min(pull, 95);
  const distance = (x: number, y: number) => origin.current
    ? direction === "up" ? Math.max(0, origin.current.y - y) : Math.hypot(origin.current.x - x, origin.current.y - y)
    : 0;
  const reset = () => { origin.current = null; setPull(0); };
  return <button type="button" className={className} aria-label={label} title={label} disabled={disabled}
    style={{ "--pull": `${travel}px`, "--pull-angle": `${-travel * .24}deg` } as CSSProperties}
    onPointerDown={event => {
      if (!event.isPrimary || event.button !== 0) return;
      consumedClick.current = false;
      origin.current = { x: event.clientX, y: event.clientY };
      event.currentTarget.setPointerCapture(event.pointerId);
    }}
    onPointerMove={event => {
      if (!origin.current) return;
      if (Math.hypot(event.clientX - origin.current.x, event.clientY - origin.current.y) > 5) consumedClick.current = true;
      setPull(distance(event.clientX, event.clientY));
    }}
    onPointerUp={event => {
      const commit = origin.current && threshold(distance(event.clientX, event.clientY));
      reset();
      if (commit) { consumedClick.current = true; onCommit(); }
    }}
    onPointerCancel={reset} onLostPointerCapture={reset}
    onClick={event => {
      if (!consumedClick.current || event.detail === 0) onCommit();
      consumedClick.current = false;
    }}>{children}</button>;
}

function shortDate(item: HistoryItem) {
  return item.updated.match(/^\d{4}-(\d{2})-(\d{2})/)?.slice(1).join(".") || item.updated.split(" ")[0];
}

export function HistoryEdge({ state, expanded, onToggle, act }: {
  state: UiState;
  expanded: boolean;
  onToggle: (open: boolean) => void;
  act: Act;
}) {
  const [hovered, setHovered] = useState(false);
  const [pinned, setPinned] = useState(false);
  const [filter, setFilter] = useState("");
  const [busy, setBusy] = useState(false);
  const box = useRef<HTMLDialogElement>(null);
  const boxPull = useRef<HTMLButtonElement>(null);
  const filterEditor = useRef<HTMLTextAreaElement>(null);
  const cardList = useRef<HTMLDivElement>(null);
  const keepButton = useRef<HTMLButtonElement>(null);
  const recent = state.history.filter(item => !item.current).slice(0, 5);
  const query = filter.trim().toLocaleLowerCase();
  const shown = state.history.filter(item => !query ||
    [item.title, item.updated, item.status].some(value => value?.toLocaleLowerCase().includes(query)));
  const pendingDelete = state.history.find(item => item.pendingDelete)?.id;

  useLayoutEffect(() => {
    const dialog = box.current;
    if (expanded && dialog && !dialog.open) {
      dialog.showModal();
      filterEditor.current?.focus({ preventScroll: true });
    }
  }, [expanded]);
  useLayoutEffect(() => {
    if (!expanded) return;
    if (pendingDelete) keepButton.current?.focus({ preventScroll: true });
    else if (!box.current?.contains(document.activeElement)) filterEditor.current?.focus({ preventScroll: true });
  }, [pendingDelete, expanded]);

  function closeBox() {
    if (busy) return;
    if (state.history.some(item => item.pendingDelete)) void act("historyCancelDelete");
    setFilter("");
    onToggle(false);
    restorePullFocus();
  }

  function restorePullFocus() {
    requestAnimationFrame(() => {
      if (document.activeElement === document.body) boxPull.current?.focus({ preventScroll: true });
    });
  }

  async function openLetter(item: HistoryItem) {
    if (busy) return;
    setBusy(true);
    if (await act("historyOpen", { id: item.id })) {
      setPinned(false);
      setHovered(false);
      setFilter("");
      if (expanded) {
        onToggle(false);
        restorePullFocus();
      }
    }
    setBusy(false);
  }

  const fanned = recent.length > 0 && (hovered || pinned) && !expanded;
  return <aside className="history-edge" aria-label="旧信">
    <div className="letter-stack" data-fanned={fanned}
      onPointerEnter={event => { if (event.pointerType === "mouse") setHovered(true); }}
      onPointerLeave={() => setHovered(false)}
      onBlur={event => {
        if (!(event.relatedTarget instanceof Node) || !event.currentTarget.contains(event.relatedTarget)) setPinned(false);
      }}
      onKeyDown={event => {
        if (event.key !== "Escape" || !fanned) return;
        event.preventDefault();
        setPinned(false);
        setHovered(false);
        event.currentTarget.querySelector<HTMLButtonElement>(".stack-edge-trigger")?.focus();
      }}>
      {recent.length > 0 && <button type="button" className="stack-edge-trigger" aria-label="展开近期信叠"
        aria-expanded={fanned} aria-controls="recent-letters" onClick={() => {
          if (pinned) {
            setPinned(false); setHovered(false);
          } else setPinned(true);
        }}>
        {recent.map(item => <span className="stack-spine" key={item.id} aria-hidden={fanned}>
          <i aria-hidden="true" /><time>{shortDate(item)}</time>
        </span>)}
      </button>}
      {fanned && <div id="recent-letters" className="recent-letters">
        {recent.map((item, index) => <button type="button" className="fanned-letter" key={item.id}
          style={{ "--fan": index } as CSSProperties} disabled={busy}
          onClick={() => void openLetter(item)}>
          <i aria-hidden="true" /><strong>{item.title}</strong><time>{shortDate(item)}</time>
        </button>)}
      </div>}
    </div>
    <button type="button" className="brass-pull" ref={boxPull} aria-label="打开信盒" aria-haspopup="dialog" onClick={() => {
      setHovered(false); setPinned(false); onToggle(true);
    }}>信盒</button>
    {expanded && <dialog ref={box} className="letter-box" aria-labelledby="box-title"
      onCancel={event => { event.preventDefault(); closeBox(); }}
      onKeyDown={event => {
        if (event.key === "Escape" && !event.nativeEvent.isComposing && event.keyCode !== 229) {
          event.preventDefault(); event.stopPropagation(); closeBox();
        }
        if (event.target === filterEditor.current && event.key === "ArrowDown") {
          const first = cardList.current?.querySelector<HTMLButtonElement>("button:not(:disabled)");
          if (first && !event.nativeEvent.isComposing) { event.preventDefault(); first.focus(); }
        }
        if (event.target !== filterEditor.current && !event.nativeEvent.isComposing &&
            !event.ctrlKey && !event.altKey && !event.metaKey && event.key.length === 1 && event.key !== " ") {
          event.preventDefault(); filterEditor.current?.focus(); setFilter(value => value + event.key);
        }
      }}>
      <header><h2 id="box-title">往日信笺</h2><button type="button" aria-label="合上信盒" onClick={closeBox}><X size={17} /></button></header>
      {/* A real text control accepts IME and paste. Its ink is shown on the
          catalogue divider, without drawing an input box on the wood. */}
      <textarea ref={filterEditor} className="box-typing visually-hidden" aria-label="打字筛选旧信"
        rows={1} maxLength={256} value={filter} onChange={event => setFilter(event.target.value.replace(/\r?\n/g, ""))}
        onKeyDown={event => { if (event.key === "Enter" && !event.nativeEvent.isComposing) event.preventDefault(); }} />
      <p className="box-divider" aria-live="polite">{query ? `索引 · ${filter} （${shown.length}）` : "直接打字查找旧信"}</p>
      <div className="box-cards" ref={cardList}>
        {shown.map(item => <article className="catalogue-card" key={item.id}>
          <button className="catalogue-open" type="button" onClick={() => void openLetter(item)}
            aria-current={item.current ? "true" : undefined} disabled={busy}>
            <strong>{item.title}</strong><time>{item.updated}</time>
          </button>
          {item.pendingDelete ? <div className="delete-slip">
            <span>删除这封信？</span>
            <button type="button" ref={keepButton} onClick={() => void act("historyCancelDelete")}>保留</button>
            <button type="button" disabled={!state.historyCanDelete} onClick={() => void act("historyConfirmDelete", { id: item.id })}>确认删除</button>
          </div> : state.historyCanDelete && <button type="button" className="catalogue-delete"
            aria-label={`删除 ${item.title}`} onClick={() => void act("historyRequestDelete", { id: item.id })}>删除</button>}
        </article>)}
        {!shown.length && <p className="box-empty">{state.historyLoading ? "正在翻找旧信…" : query ? "没有找到相符的信。" : state.historyStatus || "信盒里还没有旧信。"}</p>}
        {state.historyHasMore && <button type="button" className="catalogue-more" disabled={state.historyLoading}
          onClick={() => void act("historyLoad", { onlyCurrentProject: false, append: true })}>翻更多旧信</button>}
      </div>
    </dialog>}
  </aside>;
}

const toolStatus: Record<ToolCall["status"], string> = {
  pending: "待处理", running: "处理中", complete: "已完成", error: "未完成",
};

function receiptName(name: string) {
  // Display the tool identifier only. Target and error strings may contain
  // commands, paths or tool output and are not part of a Chat receipt.
  return /^[\p{L}\p{N}_. -]{1,64}$/u.test(name) ? name : "工具回执";
}

export function AttachmentPocket({ state, receipts, expanded, trigger, photoUrl, selectedReceipt, dropNotice, onOpen, onClose, act, onImportImage }: {
  state: UiState;
  receipts: readonly ToolCall[];
  expanded: boolean;
  trigger: RefObject<HTMLButtonElement | null>;
  photoUrl?: string;
  selectedReceipt?: string;
  dropNotice: string;
  onOpen: () => void;
  onClose: () => void;
  act: Act;
  onImportImage: (file: File) => void;
}) {
  const [preview, setPreview] = useState(false);
  const [openReceipt, setOpenReceipt] = useState<string>();
  const close = useRef<HTMLButtonElement>(null);
  const picker = useRef<HTMLInputElement>(null);
  const receiptButtons = useRef(new Map<string, HTMLButtonElement>());
  const image = state.image;
  const layerOpen = expanded && preview && Boolean(image && photoUrl);
  const hasContents = Boolean(image || state.contextChips.length || receipts.length || state.contextLabel);
  useLayoutEffect(() => {
    if (!expanded) {
      setOpenReceipt(undefined);
      setPreview(false);
      return;
    }
    setOpenReceipt(selectedReceipt);
    const target = selectedReceipt ? receiptButtons.current.get(selectedReceipt) : close.current;
    target?.focus({ preventScroll: true });
    if (selectedReceipt) target?.scrollIntoView({ block: "nearest" });
  }, [expanded, selectedReceipt]);
  useEffect(() => { setPreview(false); }, [photoUrl]);

  return <aside className="pocket-edge" aria-label="附件插袋" data-contents={hasContents}>
    <button type="button" ref={trigger} className="pocket-mouth" aria-expanded={expanded}
      aria-controls="attachment-pocket" aria-label="随信附物" onClick={onOpen}>
      {hasContents && <span className="pocket-paper-tip" aria-hidden="true" />}<Paperclip size={13} />
    </button>
    {expanded && <section className="pocket-sleeve" id="attachment-pocket" aria-label="随信附物">
      <header><strong>随信附物</strong><button type="button" ref={close} aria-label="合上插袋" onClick={onClose}><X size={15} /></button></header>
      <div className="pocket-items">
        {image && <figure className="pocket-photo">
          {photoUrl ? <button type="button" className="pocket-photo-preview" aria-label={`放大图片：${image.label}`}
            onClick={() => setPreview(true)}><img src={photoUrl} alt={image.label} /></button>
            : <span className="pocket-photo-placeholder"><ImagePlus size={20} />{image.status || "已附图片"}</span>}
          <figcaption>{image.label}</figcaption>
          {state.imageDisclosure && <small>{state.imageDisclosure}</small>}
          <PullButton className="peel-attachment" label={image.pending ? "取消图片传输" : "移除图片"}
            threshold={shouldRevokeAttachmentByPeel} direction="any"
            disabled={!image.pending && state.availableActions?.clearImage !== true}
            onCommit={() => void act(image.pending ? "cancelImage" : "clearImage")}><X size={13} /></PullButton>
        </figure>}
        {state.contextChips.map(chip => <article className="pocket-file" key={chip.id}>
          <FileText size={15} /><span>{chip.label}</span>
          {chip.removable !== false && <PullButton className="peel-attachment" label={`移除上下文：${chip.label}`}
            threshold={shouldRevokeAttachmentByPeel} direction="any"
            onCommit={() => void act("removeContextChip", { id: chip.id })}><X size={13} /></PullButton>}
        </article>)}
        {!!state.contextLabel && !state.contextChips.some(chip => chip.label === state.contextLabel) &&
          <article className="pocket-file"><FileText size={15} /><span>{state.contextLabel}</span>
            <button type="button" className="peel-attachment" aria-label="清除工作区上下文"
              disabled={!state.availableActions?.clearWorkspace} onClick={() => void act("clearWorkspace")}><X size={13} /></button>
          </article>}
        {receipts.map(receipt => <article key={receipt.id} className="tool-receipt">
          <button type="button" ref={node => { if (node) receiptButtons.current.set(receipt.id, node); else receiptButtons.current.delete(receipt.id); }}
            aria-expanded={openReceipt === receipt.id} onClick={() => setOpenReceipt(openReceipt === receipt.id ? undefined : receipt.id)}>
            <Pencil size={12} /><strong>{receiptName(receipt.name)}</strong><small>{toolStatus[receipt.status]}</small>
          </button>
          {openReceipt === receipt.id && <p>{toolStatus[receipt.status]}
            {receipt.durationText && /^[\d.,]+\s*(?:ms|s|毫秒|秒|分钟)$/.test(receipt.durationText) && ` · ${receipt.durationText}`}</p>}
        </article>)}
        {!hasContents && !dropNotice && <p className="empty-pocket">插袋是空的。可拖入图片。</p>}
        {dropNotice && <p className="drop-notice" role="status">{dropNotice}</p>}
      </div>
      <div className="pocket-actions">
        {state.availableActions?.chooseImage && <>
          <input type="file" accept="image/png,image/jpeg" hidden ref={picker} onChange={event => {
            const file = event.currentTarget.files?.[0];
            event.currentTarget.value = "";
            if (file) onImportImage(file);
          }} />
          <button type="button" onClick={() => picker.current?.click()}><ImagePlus size={14} />选图片</button>
        </>}
        {state.availableActions?.chooseWorkspace && <button type="button" onClick={() => void act("chooseWorkspace")}><FileText size={14} />选文件上下文</button>}
      </div>
      {layerOpen && <PaperPreview label={image!.label} onClose={() => setPreview(false)}><img src={photoUrl} alt={image!.label} /></PaperPreview>}
    </section>}
  </aside>;
}
