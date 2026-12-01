import { useLayoutEffect, useRef, type ReactNode } from "react";
import { X } from "lucide-react";

export function PaperPreview({ label, children, onClose, className = "", closeLabel = "合上预览" }: {
  label: string;
  children: ReactNode;
  onClose: () => void;
  className?: string;
  closeLabel?: string;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  useLayoutEffect(() => {
    const element = dialog.current;
    if (!element) return;
    const previous = document.activeElement;
    element.showModal();
    return () => {
      element.close();
      if (previous instanceof HTMLElement && previous.isConnected) previous.focus({ preventScroll: true });
    };
  }, []);
  return <dialog className={`paper-preview ${className}`} aria-label={label} ref={dialog}
    onCancel={event => { event.preventDefault(); onClose(); }}
    onKeyDown={event => {
      if (event.key !== "Escape" || event.nativeEvent.isComposing) return;
      event.preventDefault(); event.stopPropagation(); onClose();
    }}
    onClick={event => { if (event.target === event.currentTarget) onClose(); }}>
    <div className="paper-preview-page">
      <header><strong>{label}</strong><button type="button" autoFocus aria-label={closeLabel} onClick={onClose}><X size={17} /></button></header>
      {children}
    </div>
  </dialog>;
}
