import { useLayoutEffect, useRef, useState, type ReactNode } from "react";
import { ArrowUpRight, Check, Copy, FileText, Paperclip, Pencil, Square, Volume2 } from "lucide-react";
import type { Answer, Approval, Message, PendingInput, Phase } from "./domain";
import { MarkdownContent } from "./MarkdownContent";
import { ReplyImage } from "./ReplyImage";
import { PaperPreview } from "./PaperPreview";

export function IconButton({ label, children, onClick, disabled = false, className = "" }: {
  label: string;
  children: ReactNode;
  onClick: () => void;
  disabled?: boolean;
  className?: string;
}) {
  return <button type="button" className={`icon-button ${className}`} aria-label={label} title={label}
    onClick={onClick} disabled={disabled}>{children}</button>;
}

export function MessageItem({ message, roleName, committing, onCopy, onRead, onSpeechSettings, onReceipts }: {
  message: Message;
  roleName: string;
  committing: boolean;
  onCopy: () => void;
  onRead: () => void;
  onSpeechSettings: () => void;
  onReceipts?: () => void;
}) {
  const [zoomed, setZoomed] = useState(false);
  const user = message.role === "user";
  const sticker = !user && !message.streaming && message.stickerId
    ? <ReplyImage assetId={message.stickerId} alt={message.stickerLabel} streaming={false} /> : null;
  const hasActions = !message.streaming && message.text &&
    (message.canCopy || message.canReadAloud || message.speechNeedsConfiguration || message.speechStatus);

  return <article className={`message message-${message.role}`} data-message-id={message.id} data-committing={committing}>
    <div className="message-label">{user ? "你" : message.role === "system" ? "附言" : roleName || "玛修"}</div>
    {onReceipts && <button type="button" className="tool-annotation" aria-label="查看工具回执" onClick={onReceipts}>
      <Pencil size={13} />批注
    </button>}
    {message.imageUrl ? <figure className="turn-photo">
      <button type="button" className="reply-image-thumbnail" aria-label={`放大图片：${message.imageLabel || "附加图片"}`} onClick={() => setZoomed(true)}>
        <img src={message.imageUrl} alt={message.imageLabel || "附加图片"} />
      </button>
      {zoomed && <PaperPreview label={message.imageLabel || "附加图片"} onClose={() => setZoomed(false)}>
        <img src={message.imageUrl} alt={message.imageLabel || "附加图片"} />
      </PaperPreview>}
    </figure> : message.imageLabel && <div className="attachment-label"><FileText size={13} />{message.imageLabel}</div>}
    {message.stickerPosition === "before" && sticker}
    {(user || message.text || message.streaming) && <div className="message-text">
      {user ? message.text : <MarkdownContent text={message.text} streaming={message.streaming} />}
    </div>}
    {message.stickerPosition === "after" && sticker}
    {message.stopped && <p className="stopped-note">已停笔 · 写好的内容保留在这里</p>}
    {hasActions && <div className="message-actions">
      {message.canCopy && <IconButton label="复制这条消息" className={user ? "user-copy" : ""} onClick={onCopy}><Copy size={13} /></IconButton>}
      {message.canReadAloud && <IconButton label={message.speechAction?.trim() || (message.speechBusy ? "停止朗读" : "朗读这条回复")} onClick={onRead}>
        {message.speechBusy ? <Square size={13} /> : <Volume2 size={13} />}
      </IconButton>}
      {message.speechNeedsConfiguration && <button type="button" onClick={onSpeechSettings}>设置语音</button>}
      {message.speechStatus && <span>{message.speechStatus}</span>}
    </div>}
  </article>;
}

export function RunStatus({ phase, status }: { phase: Phase; status: string }) {
  return <p className="run-status" role="status" data-phase={phase}><Pencil size={13} />{status || "正在写回信…"}</p>;
}

export function ApprovalCard({ approval, onReview, onDeny, onCancel, busy, focus }: {
  approval: Approval;
  onReview: () => void;
  onDeny: () => void;
  onCancel: () => void;
  busy: boolean;
  focus: boolean;
}) {
  const deny = useRef<HTMLButtonElement>(null);
  const cancel = useRef<HTMLButtonElement>(null);
  const slip = useRef<HTMLElement>(null);
  const focused = useRef(false);
  useLayoutEffect(() => {
    if (!focus) { focused.current = false; return; }
    if (focused.current || busy) return;
    function focusSafetyAction() {
      if (focused.current || document.querySelector("dialog:modal")) return;
      const target = deny.current && !deny.current.disabled ? deny.current : cancel.current || slip.current;
      focused.current = true;
      target?.focus();
    }
    focusSafetyAction();
    if (!focused.current) {
      // A preview already in the top layer keeps its focus until it closes.
      document.addEventListener("focusin", focusSafetyAction);
      return () => document.removeEventListener("focusin", focusSafetyAction);
    }
  }, [focus, busy]);

  return <section className="action-card approval-card approval-slip" ref={slip} tabIndex={-1} aria-label="等待操作确认">
    <Paperclip className="approval-clip" size={26} aria-hidden="true" />
    <strong>{approval.title || "需要您确认一下"}</strong>
    <p>{approval.description}</p>
    {approval.detail && <details open={approval.detailExpanded}>
      <summary>审核详情 · 查看操作内容</summary>
      <pre>{approval.detail}</pre>
    </details>}
    {approval.error && <p className="inline-error" role="alert">{approval.error}</p>}
    <div className="card-actions">
      <button type="button" ref={deny} className="deny-action secondary-button" disabled={busy || approval.canDeny === false} onClick={onDeny}>这次不允许</button>
      {approval.canCancel && <button type="button" ref={cancel} className="text-button" disabled={busy} onClick={onCancel}>取消请求</button>}
      <button type="button" className="review-action primary-button" disabled={busy || approval.canReview === false} onClick={onReview}>
        查看并确认<ArrowUpRight size={13} />
      </button>
    </div>
  </section>;
}

export function QuestionCard({ input, busy, onAnswer, onCancel }: {
  input: PendingInput;
  busy: boolean;
  onAnswer: (answers: Answer[]) => void;
  onCancel: () => void;
}) {
  const [answers, setAnswers] = useState<Record<string, Answer>>({});
  const complete = input.questions.every(question => answers[question.id]?.selectedOptionIndices.length || answers[question.id]?.text?.trim());

  function choose(id: string, index: number, multiple: boolean) {
    setAnswers(previous => {
      const old = previous[id] || { questionId: id, selectedOptionIndices: [], text: null };
      const selected = old.selectedOptionIndices;
      return { ...previous, [id]: {
        questionId: id,
        selectedOptionIndices: multiple ? selected.includes(index) ? selected.filter(value => value !== index) : [...selected, index] : [index],
        text: multiple ? old.text : null,
      } };
    });
  }

  return <section className="action-card question-card" aria-label="等待您的选择">
    <strong>{input.title || "想先听听您的想法"}</strong>
    {input.questions.map(question => <fieldset key={question.id} disabled={busy}>
      <legend>{question.prompt}</legend>
      {question.options.map((option, index) => <label className="choice-option" key={index}>
        <input type={question.multiSelect ? "checkbox" : "radio"} name={`answer-${question.id}`}
          checked={answers[question.id]?.selectedOptionIndices.includes(index) || false}
          onChange={() => choose(question.id, index, Boolean(question.multiSelect))} />
        <span className="choice-indicator" aria-hidden="true"><Check size={13} /></span>
        <span>{option.label}{option.description && <small>{option.description}</small>}</span>
      </label>)}
      {question.allowText !== false && <input className="text-field" aria-label={`${question.label || question.prompt}：其他回答`}
        placeholder="另写一句…" maxLength={12000} value={answers[question.id]?.text || ""}
        onChange={event => {
          const text = event.target.value;
          setAnswers(previous => ({ ...previous, [question.id]: {
            questionId: question.id, text, selectedOptionIndices: question.multiSelect ? previous[question.id]?.selectedOptionIndices || [] : [],
          } }));
        }} />}
    </fieldset>)}
    {input.error && <p className="inline-error" role="alert">{input.error}</p>}
    <div className="card-actions">
      <button type="button" className="deny-action" disabled={!complete || busy || input.canSubmit === false}
        onClick={() => onAnswer(input.questions.map(question => answers[question.id]))}>就这样继续</button>
      {input.canCancel !== false && <button type="button" disabled={busy} onClick={onCancel}>先不选了</button>}
    </div>
  </section>;
}

export function ResolvedInputCard({ prompt, summary }: { prompt: string; summary: string }) {
  return <details className="resolved-slip"><summary>已确认 · {summary}</summary><p>{prompt}</p></details>;
}

export function ResolvedApprovalCard({ title, detail }: { title: string; detail?: string }) {
  return <details className="resolved-slip"><summary>已拒绝 · {title}</summary>{detail && <pre>{detail}</pre>}</details>;
}

export function Feedback({ message }: { message: string }) {
  return message ? <div className="toast" role="status">{message}</div> : null;
}
