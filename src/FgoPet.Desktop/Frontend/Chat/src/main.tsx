import React, {
  useCallback, useEffect, useLayoutEffect, useRef, useState, useSyncExternalStore,
} from "react";
import { createRoot } from "react-dom/client";
import { ArrowDown, ChevronDown, ChevronUp, Paperclip, Pencil, X } from "lucide-react";
import { createNativeBridge } from "./nativeBridge";
import { createNativeDriver } from "./nativeDriver";
import { isRunning, type ActionName, type Answer, type ChatDriver, type Message, type View } from "./domain";
import {
  ApprovalCard, Feedback, IconButton, MessageItem, QuestionCard, ResolvedApprovalCard, ResolvedInputCard, RunStatus,
} from "./components";
import { AttachmentPocket, HistoryEdge, PullButton } from "./ChatEnvelopeChrome";
import { collectToolReceipts, shouldStartNewThreadByTear } from "./chatEnvelopeGestures";
import { SpeechNotice } from "./SpeechNotice";
import { startCompactTurn, recentCompactTurn, reconcileCompactTurn, compactTurnMessages, type CompactTurnAnchor } from "./compactTurn";
import { useConversationScroll } from "./useConversationScroll";
import { createCompactHeightReporter, measureCompactContent } from "./compactHeight";
import "./styles.css";

type Overlay = "box" | "pocket" | null;
type AnswerRecord = { id: string; prompt: string; summary: string };
type DenialRecord = { id: string; title: string; detail?: string };

function hasLetterContent(message: Message) {
  return message.role !== "assistant" || Boolean(message.text || message.stickerId || message.imageUrl ||
    message.imageLabel || message.stopped || message.speechBusy || message.toolCalls?.length);
}

function markWritingLine(textarea: HTMLTextAreaElement, mirror: HTMLSpanElement) {
  const offset = textarea.selectionDirection === "backward" ? textarea.selectionStart : textarea.selectionEnd;
  mirror.style.width = `${textarea.clientWidth}px`;
  // A forward range gives a real line box on both sides of a hard break,
  // including the empty line after a final newline.
  mirror.textContent = textarea.value + "\u200b";
  const text = mirror.firstChild!;
  const marker = document.createRange();
  marker.setStart(text, offset);
  marker.setEnd(text, offset + 1);
  const position = marker.getClientRects()[0];
  const style = getComputedStyle(textarea);
  const lineHeight = Number.parseFloat(style.lineHeight);
  const row = position ? Math.max(0, Math.floor((position.top - mirror.getBoundingClientRect().top) / lineHeight)) : 0;
  const ruleY = row * lineHeight + Number.parseFloat(style.getPropertyValue("--rule-y"));
  // Chromium may reveal only the caret glyph at the tail of a scrolled
  // textarea. Leave enough of the last row visible to paint its rule too.
  if (document.activeElement === textarea && ruleY >= textarea.scrollTop + textarea.clientHeight)
    textarea.scrollTop = ruleY - textarea.clientHeight + 1;
  textarea.style.setProperty("--writing-row", String(row));
  textarea.style.setProperty("--writing-scroll", `${textarea.scrollTop}px`);
}

export function App({ driver }: { driver: ChatDriver }) {
  const state = useSyncExternalStore(driver.subscribe, driver.getSnapshot, driver.getSnapshot);
  const [view, setView] = useState<View>("composer");
  const [wide, setWide] = useState(false);
  const [presentationEpoch, setPresentationEpoch] = useState(0);
  const [overlay, setOverlay] = useState<Overlay>(null);
  const [compactTurn, setCompactTurn] = useState<CompactTurnAnchor | null>(null);
  const [resolvedInputs, setResolvedInputs] = useState<AnswerRecord[]>([]);
  const [resolvedDenials, setResolvedDenials] = useState<DenialRecord[]>([]);
  const [toast, setToast] = useState("");
  const [busyAction, setBusyAction] = useState("");
  const [stamp, setStamp] = useState(0);
  const [committing, setCommitting] = useState<{ text: string; previousId?: string }>();
  const [photo, setPhoto] = useState<{ url: string; label: string; owner?: string; letter: string }>();
  const [dropNotice, setDropNotice] = useState("");
  const [receiptId, setReceiptId] = useState<string>();
  const [dragFiles, setDragFiles] = useState(false);
  const textarea = useRef<HTMLTextAreaElement>(null);
  const caretMirror = useRef<HTMLSpanElement>(null);
  const composing = useRef(false);
  const surface = useRef<HTMLElement>(null);
  const pocketToggle = useRef<HTMLButtonElement>(null);
  const heightReporter = useRef<ReturnType<typeof createCompactHeightReporter> | null>(null);
  const presentationIntent = useRef<{ view: View; wide: boolean } | null>(null);
  const presentationSequence = useRef(0);
  const currentView = useRef(view);
  currentView.current = view;
  const toastTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const loadedHistoryOwner = useRef<string | undefined>(undefined);
  const importingPhoto = useRef(false);
  const creatingPage = useRef(false);
  const visible = state.visibility !== false;
  const full = view === "conversation";
  const currentCompactTurn = reconcileCompactTurn(compactTurn, state);
  const compactMessages = compactTurnMessages(currentCompactTurn, state);
  const compactReading = !full && Boolean(currentCompactTurn || state.approval || state.input || state.toolCalls?.length || state.error || resolvedInputs.length || resolvedDenials.length);
  const readingOpen = full || compactReading;
  const messages = (full ? state.messages : compactMessages).filter(hasLetterContent);
  const receipts = collectToolReceipts(messages, state.toolCalls);
  const running = isRunning(state.phase);
  const newestFirst = state.messages.slice().reverse();
  const speechMessage = newestFirst.find(message => message.speechBusy);
  const latestUser = newestFirst.find(message => message.role === "user");
  const currentLetter = state.history.find(item => item.current);
  const paperDate = currentLetter?.updated.match(/^\d{4}-\d{2}-\d{2}/)?.[0].replaceAll("-", ".") ??
    new Intl.DateTimeFormat("sv-SE").format(new Date()).replaceAll("-", ".");
  const currentPhoto = photo && photo.owner === state.ownerKey && photo.letter === state.conversationId && photo.label === state.image?.label;
  const photoUrl = state.image?.previewUrl || (currentPhoto ? photo.url : undefined);
  const { scroller, content: messageContent, showLatest, capturePosition, resetFollow, latest } =
    useConversationScroll({ conversationId: state.conversationId, active: readingOpen && visible });

  const notify = useCallback((message: string) => {
    setToast(message);
    if (toastTimer.current) clearTimeout(toastTimer.current);
    toastTimer.current = setTimeout(() => setToast(""), 3400);
  }, []);
  const report = useCallback((error: unknown) => {
    notify(error instanceof Error ? error.message : "这次操作没有完成，请再试一次。");
  }, [notify]);
  const act = useCallback(async (name: ActionName, payload: Record<string, unknown> = {}) => {
    setBusyAction(name);
    try {
      await driver.action(name, payload);
      if (name === "copy") notify("已复制");
      return true;
    } catch (error) {
      report(error);
      return false;
    } finally {
      setBusyAction(current => current === name ? "" : current);
    }
  }, [driver, notify, report]);

  useEffect(() => {
    void driver.connect().catch(report);
    return () => {
      driver.dispose();
      if (toastTimer.current) clearTimeout(toastTimer.current);
    };
  }, [driver, report]);
  useEffect(() => {
    if (currentCompactTurn !== compactTurn) setCompactTurn(currentCompactTurn);
  }, [currentCompactTurn, compactTurn]);
  useEffect(() => {
    setResolvedInputs([]);
    setResolvedDenials([]);
  }, [state.conversationId]);
  useEffect(() => {
    if (!photo) return;
    return () => URL.revokeObjectURL(photo.url);
  }, [photo]);
  useEffect(() => {
    if (photo && !currentPhoto) setPhoto(undefined);
  }, [photo, currentPhoto]);
  useEffect(() => {
    const presentation = state.hostPresentation;
    if (!presentation) return;
    const desired = presentationIntent.current;
    if (desired && (desired.view !== presentation.view || desired.wide !== presentation.wide)) return;
    presentationIntent.current = null;
    capturePosition();
    currentView.current = presentation.view;
    setView(presentation.view);
    setWide(presentation.wide);
    if (presentation.view === "composer") setOverlay(null);
  }, [state.hostPresentation?.view, state.hostPresentation?.wide, capturePosition]);
  useEffect(() => {
    // Old hosts still need enough room for their native request controls.
    if (state.ready && !state.hostPresentation && (state.approval || state.input)) {
      currentView.current = "conversation";
      setView("conversation");
    }
  }, [state.ready, state.hostPresentation, state.approval?.requestId, state.input?.requestId]);
  useEffect(() => {
    if (!visible) {
      capturePosition();
      setOverlay(null);
    }
  }, [visible, capturePosition]);
  useEffect(() => {
    if (!full || !state.ready || state.historyLoading || !state.ownerKey || loadedHistoryOwner.current === state.ownerKey) return;
    loadedHistoryOwner.current = state.ownerKey;
    void act("historyLoad", { onlyCurrentProject: false, append: false }).then(ok => {
      if (!ok && loadedHistoryOwner.current === state.ownerKey) loadedHistoryOwner.current = undefined;
    });
  }, [full, state.ready, state.ownerKey, state.historyLoading, act]);

  useLayoutEffect(() => {
    const el = textarea.current;
    if (!el) return;
    if (!CSS.supports("field-sizing", "content")) {
      el.style.height = "auto";
      el.style.height = `${el.scrollHeight}px`;
    }
    if (caretMirror.current) markWritingLine(el, caretMirror.current);
  }, [state.draft, view, visible, full]);
  useLayoutEffect(() => {
    const el = textarea.current;
    const mirror = caretMirror.current;
    if (!el || !mirror) return;
    const refreshWritingLine = () => {
      if (document.activeElement === el) markWritingLine(el, mirror);
    };
    // Native selection changes also cover caret moves between empty rows.
    el.addEventListener("selectionchange", refreshWritingLine);
    const observer = new ResizeObserver(refreshWritingLine);
    observer.observe(el);
    return () => {
      el.removeEventListener("selectionchange", refreshWritingLine);
      observer.disconnect();
    };
  }, [view]);
  useLayoutEffect(() => {
    if (!state.ready || full || !surface.current) return;
    const element = surface.current;
    const reporter = createCompactHeightReporter(height => {
      if (currentView.current !== "composer") return Promise.resolve();
      return driver.presentation("composer", wide, height);
    }, report);
    heightReporter.current = reporter;
    const measure = () => reporter.measure(measureCompactContent(element));
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    for (const child of element.querySelectorAll<HTMLElement>(".peek-header,.chat-footer,.messages,.reading-end"))
      observer.observe(child);
    measure();
    return () => {
      observer.disconnect();
      reporter.dispose();
      if (heightReporter.current === reporter) heightReporter.current = null;
    };
  }, [state.ready, full, wide, compactReading, presentationEpoch, driver, report]);

  function present(next: View) {
    heightReporter.current?.dispose();
    heightReporter.current = null;
    currentView.current = next;
    presentationIntent.current = { view: next, wide: false };
    const sequence = ++presentationSequence.current;
    setPresentationEpoch(sequence);
    capturePosition();
    setView(next);
    setWide(false);
    if (next === "composer") setOverlay(null);
    void driver.presentation(next, false).then(() => {
      const actual = driver.getSnapshot().hostPresentation;
      if (sequence === presentationSequence.current && actual?.view === next && !actual.wide) presentationIntent.current = null;
    }).catch(error => {
      if (sequence === presentationSequence.current) presentationIntent.current = null;
      report(error);
    });
  }

  function hide() {
    capturePosition();
    setOverlay(null);
    void driver.hide().catch(report);
  }

  function returnToTurn() {
    const snapshot = driver.getSnapshot();
    const pending = reconcileCompactTurn(compactTurn, snapshot);
    setCompactTurn(pending?.userId === null ? pending : recentCompactTurn(snapshot));
    present("composer");
  }

  function openPocket(id?: string) {
    if (!full) present("conversation");
    setReceiptId(id);
    setOverlay("pocket");
  }

  function closePocket() {
    setOverlay(null);
    requestAnimationFrame(() => {
      if (document.activeElement === document.body) pocketToggle.current?.focus({ preventScroll: true });
    });
  }

  async function importAttachment(file: File) {
    openPocket();
    if (!["image/png", "image/jpeg"].includes(file.type) && (file.type || !/\.(?:png|jpe?g)$/i.test(file.name))) {
      setDropNotice("拖入支持 PNG 或 JPEG。文件上下文可通过下方入口选择。");
      return;
    }
    if (importingPhoto.current || !state.availableActions?.chooseImage) {
      setDropNotice("这封信暂时不能添加图片。");
      return;
    }
    importingPhoto.current = true;
    const owner = state.ownerKey;
    setDropNotice("");
    try {
      await driver.importImage(file);
      const snapshot = driver.getSnapshot();
      if (snapshot.ownerKey === owner && snapshot.conversationId === state.conversationId && snapshot.image && !snapshot.image.pending)
        setPhoto({ owner, letter: snapshot.conversationId, label: snapshot.image.label, url: URL.createObjectURL(file) });
    } catch (error) {
      report(error);
    } finally {
      importingPhoto.current = false;
    }
  }

  async function send() {
    if (!state.draft.trim() || !state.canSend || composing.current) return;
    resetFollow();
    setCompactTurn(startCompactTurn(state));
    setCommitting({ text: state.draft, previousId: latestUser?.id });
    setStamp(value => value + 1);
    try {
      await driver.send(state.draft);
    } catch (error) {
      setCommitting(undefined);
      setCompactTurn(current => compactTurnMessages(current, driver.getSnapshot()).length ? current : null);
      report(error);
    }
    if (!driver.getSnapshot().approval && !driver.getSnapshot().input)
      textarea.current?.focus({ preventScroll: true });
  }

  async function newConversation() {
    if (!state.actions.newConversation || state.approval || state.input || running || creatingPage.current) return;
    creatingPage.current = true;
    try {
      await driver.newConversation();
      setCompactTurn(null);
      setOverlay(null);
      setCommitting(undefined);
      resetFollow();
      requestAnimationFrame(() => textarea.current?.focus({ preventScroll: true }));
      void act("historyLoad", { onlyCurrentProject: false, append: false });
    } catch (error) {
      report(error);
    } finally {
      creatingPage.current = false;
    }
  }

  async function answer(answers: Answer[]) {
    const input = state.input;
    if (!input) return;
    const { runId, requestId, revision } = input;
    if (!await act("inputAnswer", { runId, requestId, revision, answers }) ||
        driver.getSnapshot().conversationId !== state.conversationId) return;
    const labels = answers.flatMap(answer => {
      const question = input.questions.find(item => item.id === answer.questionId);
      return [...answer.selectedOptionIndices.map(index => question?.options[index]?.label), answer.text?.trim()].filter(Boolean);
    });
    setResolvedInputs(previous => [...previous, {
      id: `${requestId}-${revision}`, prompt: input.questions.map(question => question.prompt).join(" · "),
      summary: labels.join("、") || "已确认",
    }]);
  }

  async function approve(action: "approvalReview" | "approvalDeny" | "approvalCancel") {
    const approval = state.approval;
    if (!approval) return;
    const ok = await act(action, { ...approval });
    const snapshot = driver.getSnapshot();
    // Review opens the native confirmation window. Only a successful denial
    // can be recorded here without inferring a decision from opening it.
    if (ok && action === "approvalDeny" && snapshot.conversationId === state.conversationId && !snapshot.approval)
      setResolvedDenials(previous => [...previous, { id: approval.requestId, title: approval.title, detail: approval.detail }]);
  }

  useEffect(() => {
    function key(event: KeyboardEvent) {
      if (event.defaultPrevented || event.isComposing || event.keyCode === 229 || composing.current) return;
      if (event.key === "Escape") {
        event.preventDefault();
        if (overlay === "pocket") closePocket();
        else if (!overlay && visible) hide();
      }
      if (full && !overlay && event.ctrlKey && !event.shiftKey && !event.altKey && !event.metaKey && event.key.toLowerCase() === "n") {
        event.preventDefault();
        void newConversation();
      }
    }
    window.addEventListener("keydown", key);
    return () => window.removeEventListener("keydown", key);
  });

  const stop = (className: string) => <button type="button" className={className} aria-label="停止回复"
    disabled={!state.canStop || state.phase === "stopping"} onClick={() => void driver.stop().catch(report)}><Pencil size={14} />停笔</button>;
  const writing = (
    <form className="composer" onSubmit={event => { event.preventDefault(); void send(); }}>
      <textarea
        id="composer" ref={textarea} aria-label="消息内容"
        data-trailing-break={state.draft.endsWith("\n")}
        placeholder={running ? "也可以先写好下一句…" : full ? "在这一行续写…" : "写一句给玛修…"}
        value={state.draft} maxLength={12000} rows={1}
        onChange={event => driver.setDraft(event.target.value)}
        onFocus={event => { if (caretMirror.current) markWritingLine(event.currentTarget, caretMirror.current); }}
        onSelect={event => { if (caretMirror.current) markWritingLine(event.currentTarget, caretMirror.current); }}
        onScroll={event => event.currentTarget.style.setProperty("--writing-scroll", `${event.currentTarget.scrollTop}px`)}
        onCompositionStart={() => { composing.current = true; }}
        onCompositionEnd={() => { composing.current = false; }}
        onBlur={() => { composing.current = false; }}
        onKeyDown={event => {
          if (event.key === "Enter" && !event.shiftKey && !event.nativeEvent.isComposing && event.keyCode !== 229 && !composing.current) {
            event.preventDefault();
            if (!event.repeat) void send();
          }
        }}
        onPaste={event => {
          const image = Array.from(event.clipboardData.items).find(item => ["image/png", "image/jpeg"].includes(item.type))?.getAsFile();
          if (!image) return;
          event.preventDefault();
          void importAttachment(image);
        }}
      />
      <span ref={caretMirror} className="caret-mirror" aria-hidden="true" />
      {state.canStop || running ? (!full && stop("stop-pencil")) : (
        <button type="submit" className="wax-send" aria-label="发送消息" disabled={!state.draft.trim() || !state.canSend}>印</button>
      )}
      {stamp > 0 && <span key={stamp} className="seal-impression" aria-hidden="true" onAnimationEnd={() => setStamp(0)}>印</span>}
    </form>
  );

  return (
    <div className="app" data-theme={state.nativeTheme || "light"} data-view={view}>
      <main className="desktop-stage" aria-label="私人信笺">
        <div className="chat-anchor" data-view={view} data-compact={compactReading}>
          <section ref={surface} className="chat-surface" aria-label={`与 ${state.roleName || "Mash"} 对话`}
            data-drag-files={dragFiles}
            onDragOver={event => {
              if (!event.dataTransfer.types.includes("Files")) return;
              event.preventDefault();
              setDragFiles(true);
            }}
            onDragLeave={event => {
              if (!(event.relatedTarget instanceof Node) || !event.currentTarget.contains(event.relatedTarget)) setDragFiles(false);
            }}
            onDrop={event => {
              if (!event.dataTransfer.files.length) return;
              event.preventDefault();
              setDragFiles(false);
              void importAttachment(event.dataTransfer.files[0]);
            }}>
            {full ? (
              <header className="chat-header">
                <span className="letterhead-title">{currentLetter?.title || "私人信笺"}</span>
                <time className="letter-date" dateTime={paperDate.replaceAll(".", "-")}>{paperDate}</time>
                <button type="button" className="chat-return" aria-label="收回便笺" onClick={returnToTurn}><ChevronDown size={15} /></button>
                <IconButton label="隐藏聊天窗口" onClick={hide}><X size={15} /></IconButton>
              </header>
            ) : (
              <header className="peek-header">
                <span className="note-title">{state.roleName || "玛修"}的便笺</span>
                {currentCompactTurn && !state.approval && !state.input &&
                  <button type="button" className="compact-dismiss" aria-label="收成输入框"
                    onClick={() => { setCompactTurn(null); present("composer"); }}>收起</button>}
                <button type="button" className="note-expand" aria-label="展开完整对话" onClick={() => present("conversation")}>
                  展开信笺<ChevronUp size={14} />
                </button>
                <IconButton label="隐藏聊天窗口" onClick={hide}><X size={15} /></IconButton>
              </header>
            )}
            <section className={`conversation-body${compactReading ? " compact-conversation" : ""}`} hidden={!readingOpen}>
              <div id="message-scroll" className="message-scroll" ref={scroller} tabIndex={0} aria-label={full ? "对话阅读区" : "本轮对话"}>
                <div id="messages" className="messages" ref={messageContent} role="log" aria-label="对话消息" aria-live="off">
                  {full && !messages.length && state.phase === "idle" && <p className="empty-letter">先写一句吧。</p>}
                  {messages.map(message => (
                    <MessageItem key={message.id} message={message} roleName={state.roleName}
                      committing={message.id === latestUser?.id && message.id !== committing?.previousId && message.text === committing?.text}
                      onCopy={() => void act("copy", { id: message.id })}
                      onRead={() => void act("readAloud", { id: message.id })}
                      onSpeechSettings={() => void act("openSpeechSettings")}
                      onReceipts={message.toolCalls?.length ? () => openPocket(message.toolCalls?.[0].id) : undefined} />
                  ))}
                  {state.toolCalls?.length ? <div className="active-annotation">
                    <button type="button" className="tool-annotation" onClick={() => openPocket(state.toolCalls?.[0].id)}>
                      <Pencil size={13} />{full ? "批注" : "查看工具回执"}
                    </button>
                  </div> : null}
                  {(["submitting", "waiting", "stopping"].includes(state.phase) || compactReading && !state.error && !running && !compactMessages.length && currentCompactTurn?.userId === null) &&
                    <RunStatus phase={state.phase} status={running ? state.status : "正在发送这句话"} />}
                  {resolvedDenials.map(record => <ResolvedApprovalCard key={record.id} {...record} />)}
                  {resolvedInputs.map(record => <ResolvedInputCard key={record.id} {...record} />)}
                  {state.approval && <ApprovalCard key={`${state.approval.requestId}-${state.approval.revision}`}
                    approval={state.approval} busy={Boolean(state.approval.busy) || busyAction.startsWith("approval")} focus={visible && overlay !== "box"}
                    onReview={() => void approve("approvalReview")} onDeny={() => void approve("approvalDeny")} onCancel={() => void approve("approvalCancel")} />}
                  {state.input && <QuestionCard key={`${state.input.requestId}-${state.input.revision}`} input={state.input}
                    busy={Boolean(state.input.busy) || busyAction.startsWith("input")}
                    onAnswer={answers => void answer(answers)} onCancel={() => void act("inputCancel", { ...state.input })} />}
                  {state.error && <section className="error-card" role="alert">
                    <strong>这次回复没有完成</strong><p>{state.error}</p>
                    <button type="button" onClick={() => {
                      if (latestUser && !state.draft) driver.setDraft(latestUser.text);
                      resetFollow();
                      textarea.current?.focus();
                    }}>继续写信</button>
                    {state.canRetryCapability && <button type="button" onClick={() => void act("retryCapability")}>重试模型能力</button>}
                  </section>}
                  {full && state.connectionError && <div className="connection-notice" role="alert">
                    <p>{state.connectionError}</p><button type="button" onClick={() => void driver.connect().catch(report)}>重新连接</button>
                  </div>}
                  {state.capabilityNotice && <p className="capability-note">
                    {state.capabilityNotice.text} {state.configurationRequired && <button type="button" onClick={() => void act("openModelSettings")}>打开模型设置</button>}
                  </p>}
                  {full && !!state.recalledSources?.length && <details className="source-list">
                    <summary>参考了 {state.recalledSources.length} 条资料</summary>
                    {state.recalledSources.map(source => <button type="button" key={source.id} onClick={() => void act("openSource", { id: source.id })}>
                      {source.title}<small>{source.detail}</small>
                    </button>)}
                  </details>}
                  {full && writing}
                </div>
              </div>
              {full && (state.canStop || running) && stop("stop-pencil margin-stop")}
              <div className="reading-end">
                {showLatest && <button type="button" className="scroll-latest" onClick={latest}><ArrowDown size={13} />回到末页</button>}
              </div>
            </section>
            {!full && <footer className="chat-footer">
              {!readingOpen && state.connectionError && <div className="connection-notice" role="alert">
                <p>{state.connectionError}</p><button type="button" onClick={() => void driver.connect().catch(report)}>重新连接</button>
              </div>}
              {!readingOpen && state.configurationRequired && <button type="button" className="capability-note" onClick={() => void act("openModelSettings")}>打开模型设置</button>}
              {speechMessage && <SpeechNotice message={speechMessage} disabled={busyAction === "readAloud"}
                onStop={() => void act("readAloud", { id: speechMessage.id })} />}
              {writing}
              <IconButton className="note-attach" label="添加图片与上下文" disabled={!state.ready} onClick={() => openPocket()}><Paperclip size={15} /></IconButton>
            </footer>}
            {full && <>
              <HistoryEdge state={state} expanded={overlay === "box"} onToggle={open => {
                if (open && state.availableActions?.historyLoad) void act("historyLoad", { onlyCurrentProject: false, append: false });
                setOverlay(open ? "box" : null);
              }} act={act} />
              <AttachmentPocket state={state} receipts={receipts} expanded={overlay === "pocket"} trigger={pocketToggle}
                photoUrl={photoUrl} selectedReceipt={receiptId} dropNotice={dropNotice}
                onOpen={() => overlay === "pocket" ? closePocket() : openPocket()} onClose={closePocket}
                act={act} onImportImage={file => void importAttachment(file)} />
              <PullButton className="new-page" label="撕新页" threshold={shouldStartNewThreadByTear} direction="up"
                onCommit={() => void newConversation()} disabled={!state.actions.newConversation || Boolean(state.approval || state.input) || running}>
                <span>撕新页</span>
              </PullButton>
            </>}
          </section>
        </div>
      </main>
      <Feedback message={toast} />
      <span className="visually-hidden" role="status" aria-live="polite">{state.phase === "streaming" ? "正在生成回复" : state.status}</span>
    </div>
  );
}

class ErrorBoundary extends React.Component<
  { children: React.ReactNode },
  { error: boolean }
> {
  state = { error: false };
  static getDerivedStateFromError() {
    return { error: true };
  }
  render() {
    return this.state.error ? (
      <main className="startup-error">
        <h1>界面暂时没有加载完成。</h1>
        <p>会话仍由桌面宿主管理。可以重新打开聊天窗口。</p>
        <button onClick={() => location.reload()}>重新加载界面</button>
      </main>
    ) : (
      this.props.children
    );
  }
}
const root = createRoot(document.getElementById("root")!);
try {
  const bridge = createNativeBridge();
  if (!bridge) throw new Error("CHAT_BRIDGE_UNAVAILABLE");
  const driver = createNativeDriver(bridge);
  root.render(
    <ErrorBoundary>
      <App driver={driver} />
    </ErrorBoundary>,
  );
  if (import.meta.hot) import.meta.hot.dispose(() => driver.dispose());
} catch {
  root.render(
    <main className="startup-error" role="alert">
      <h1>桌面通信接口尚未就绪。</h1>
      <p>请在桌面应用内重新打开聊天窗口。</p>
      <button onClick={() => location.reload()}>重新加载界面</button>
    </main>,
  );
}
