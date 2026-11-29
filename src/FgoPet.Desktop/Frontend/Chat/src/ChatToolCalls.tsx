import React, { useState } from "react";
import {
  AlertCircle,
  Check,
  ChevronDown,
  LoaderCircle,
  Wrench,
} from "lucide-react";
import type { ToolCall, ToolCallStatus } from "./domain";
import "./chat-tool-calls.css";

export type ChatToolCallsProps = {
  calls: readonly ToolCall[];
  label?: string;
  defaultExpanded?: boolean;
};

function StatusIcon({ status }: { status: ToolCallStatus }) {
  if (status === "pending" || status === "running") {
    return (
      <span
        className="tool-call-icon"
        data-status={status}
        aria-label={status === "pending" ? "等待执行" : "执行中"}
      >
        <LoaderCircle size={13} className="tool-call-spin" aria-hidden="true" />
      </span>
    );
  }
  if (status === "error") {
    return (
      <span className="tool-call-icon" data-status="error" aria-label="执行失败">
        <AlertCircle size={13} aria-hidden="true" />
      </span>
    );
  }
  return (
    <span className="tool-call-icon" data-status="complete" aria-label="已完成">
      <Check size={13} aria-hidden="true" />
    </span>
  );
}

function ToolCallRow({
  call,
  standalone = false,
}: {
  call: ToolCall;
  standalone?: boolean;
}) {
  const hasTarget = Boolean(call.target && call.target.trim());
  return (
    <div
      className={standalone ? "tool-call-entry is-standalone" : "tool-call-entry"}
      data-status={call.status}
    >
      <div className="tool-call-main">
        <StatusIcon status={call.status} />
        <code className="tool-call-name" data-has-target={hasTarget ? "true" : "false"}>
          {call.name}
        </code>
        {hasTarget && (
          <span className="tool-call-target" title={call.target}>
            {call.target}
          </span>
        )}
        {call.durationText && (
          <span className="tool-call-duration">{call.durationText}</span>
        )}
      </div>
      {call.errorMessage && (
        <div className="tool-call-error" role="note">
          {call.errorMessage}
        </div>
      )}
    </div>
  );
}

function pickPreviewCall(calls: readonly ToolCall[]): ToolCall {
  for (let i = calls.length - 1; i >= 0; i--) {
    if (calls[i].status === "running" || calls[i].status === "pending") {
      return calls[i];
    }
  }
  return calls[calls.length - 1];
}

export function ChatToolCalls({
  calls,
  label,
  defaultExpanded = false,
}: ChatToolCallsProps) {
  const [expanded, setExpanded] = useState(defaultExpanded);

  if (!calls.length) return null;

  if (calls.length === 1) {
    const call = calls[0];
    return (
      <div className="tool-calls tool-calls-single" data-status={call.status}>
        <ToolCallRow call={call} standalone />
      </div>
    );
  }

  let runningCount = 0;
  let errorCount = 0;
  for (const call of calls) {
    if (call.status === "pending" || call.status === "running") runningCount++;
    else if (call.status === "error") errorCount++;
  }

  const preview = pickPreviewCall(calls);
  const previewHasTarget = Boolean(preview.target && preview.target.trim());
  const summaryLabel =
    label ||
    (runningCount > 0
      ? `正在调用 ${calls.length} 个工具`
      : errorCount > 0
        ? `已调用 ${calls.length} 个工具 · ${errorCount} 失败`
        : `已调用 ${calls.length} 次工具`);

  return (
    <div
      className="tool-calls tool-calls-group"
      data-expanded={expanded ? "true" : "false"}
      data-has-running={runningCount > 0 ? "true" : "false"}
      data-has-error={errorCount > 0 ? "true" : "false"}
      data-stack={calls.length >= 3 ? "2" : "1"}
    >
      <div className="tool-calls-card">
        <button
          type="button"
          className="tool-calls-trigger"
          aria-expanded={expanded}
          onClick={() => setExpanded((open) => !open)}
        >
          <span className="tool-calls-badge" aria-hidden="true">
            <Wrench size={11} />
            <span>{calls.length}</span>
          </span>
          <span className="tool-calls-summary">
            {expanded ? (
              <span className="tool-calls-group-label">{summaryLabel}</span>
            ) : (
              <>
                <StatusIcon status={preview.status} />
                <code
                  className="tool-call-name"
                  data-has-target={previewHasTarget ? "true" : "false"}
                >
                  {preview.name}
                </code>
                {previewHasTarget && (
                  <span className="tool-call-target" title={preview.target}>
                    {preview.target}
                  </span>
                )}
                {runningCount === 0 && errorCount > 0 ? (
                  <span className="tool-calls-error-pill">{errorCount} 失败</span>
                ) : (
                  preview.durationText && (
                    <span className="tool-call-duration">
                      {preview.durationText}
                    </span>
                  )
                )}
              </>
            )}
          </span>
          <ChevronDown
            size={13}
            className="tool-calls-chevron"
            aria-hidden="true"
          />
        </button>
        <div
          className="tool-calls-collapse"
          aria-hidden={!expanded}
          inert={!expanded}
        >
          <div className="tool-calls-list">
            <div className="tool-calls-items">
              {calls.map((call, index) => (
                <ToolCallRow key={`${call.id}:${index}`} call={call} />
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
