import type { CardDeckSnapshot } from "./types";

type WebViewPort = {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (event: MessageEvent) => void): void;
  removeEventListener(type: "message", listener: (event: MessageEvent) => void): void;
};

type PendingRequest = {
  resolve: (value: unknown) => void;
  reject: (reason?: unknown) => void;
  timer: ReturnType<typeof setTimeout>;
};

export interface CardDeckBridge {
  ready(): void;
  invoke<T = unknown>(type: string, payload?: Record<string, unknown>): Promise<T>;
  requestLocalImage(assetId: string): Promise<string | null>;
  onSnapshot(listener: (snapshot: CardDeckSnapshot) => void): () => void;
  onDragEnd(listener: () => void): () => void;
  onCollapseRequested(listener: () => void): () => void;
  dispose(): void;
}

function isObject(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

export function createCardDeckBridge(): CardDeckBridge | null {
  if (typeof window === "undefined") return null;
  const port = (window as Window & { chrome?: { webview?: WebViewPort } }).chrome?.webview;
  if (!port) return null;

  const pending = new Map<string, PendingRequest>();
  const pendingImages = new Map<string, (dataUrl: string | null) => void>();
  const listeners = new Set<(snapshot: CardDeckSnapshot) => void>();
  const dragEndListeners = new Set<() => void>();
  const collapseListeners = new Set<() => void>();
  const prefix = `cd_${Date.now().toString(36)}_${Math.random().toString(36).slice(2, 7)}`;
  let seq = 0;
  let themeVersion = -1;
  let announced = false;
  let disposed = false;

  function applyTheme(variables: Record<string, unknown>) {
    for (const [name, value] of Object.entries(variables)) {
      if (/^--[a-zA-Z0-9-]+$/.test(name) && typeof value === "string") {
        document.documentElement.style.setProperty(name, value);
      }
    }
    const scheme = variables["--color-scheme"];
    if (scheme === "dark" || scheme === "light") {
      document.documentElement.dataset.theme = scheme;
    }
  }

  function onMessage(event: MessageEvent) {
    if (disposed || !isObject(event.data) || typeof event.data.type !== "string") return;
    const msg = event.data;

    if (msg.type === "command.result" && typeof msg.requestId === "string") {
      const req = pending.get(msg.requestId);
      if (!req) return;
      pending.delete(msg.requestId);
      clearTimeout(req.timer);
      if (msg.success === true) {
        req.resolve(msg.payload ?? {});
      } else {
        const code = typeof msg.errorCode === "string" ? msg.errorCode : "DECK_COMMAND_FAILED";
        req.reject(new Error(code));
      }
    } else if (msg.type === "deck.snapshot" && isObject(msg.payload)) {
      const snapshot = msg.payload as unknown as CardDeckSnapshot;
      for (const listener of listeners) {
        try {
          listener(snapshot);
        } catch {
          // Listener failure must not halt future snapshots
        }
      }
    } else if (msg.type === "deck.dragEnd") {
      for (const listener of dragEndListeners) {
        try {
          listener();
        } catch {
          // Listener failure must not halt bridge
        }
      }
    } else if (msg.type === "deck.collapseRequested") {
      for (const listener of collapseListeners) listener();
    } else if (msg.type === "web.localImage.result" && typeof msg.imageId === "string") {
      const cb = pendingImages.get(msg.imageId);
      if (!cb) return;
      pendingImages.delete(msg.imageId);
      cb(typeof msg.dataUrl === "string" ? msg.dataUrl : null);
    } else if (msg.type === "theme.changed") {
      const version =
        typeof msg.version === "number" && Number.isFinite(msg.version) ? msg.version : undefined;
      if (version !== undefined && version >= themeVersion && isObject(msg.variables)) {
        themeVersion = version;
        applyTheme(msg.variables);
      }
      if (version !== undefined) {
        port?.postMessage({ type: "theme.ack", version });
      }
    }
  }

  port.addEventListener("message", onMessage);

  function ready() {
    if (disposed || announced) return;
    announced = true;
    port?.postMessage({ type: "ready" });
  }

  function invoke<T = unknown>(type: string, payload: Record<string, unknown> = {}): Promise<T> {
    if (disposed) return Promise.reject(new Error("DECK_BRIDGE_DISPOSED"));
    ready();
    const requestId = `${prefix}_${++seq}`;
    return new Promise<T>((resolve, reject) => {
      const timer = setTimeout(() => {
        pending.delete(requestId);
        reject(new Error("DECK_COMMAND_TIMEOUT"));
      }, 15_000);
      pending.set(requestId, {
        resolve: resolve as (v: unknown) => void,
        reject,
        timer,
      });
      try {
        port?.postMessage({ type, requestId, payload });
      } catch (error) {
        clearTimeout(timer);
        pending.delete(requestId);
        reject(error);
      }
    });
  }

  function requestLocalImage(assetId: string): Promise<string | null> {
    if (disposed || !/^[a-zA-Z0-9.-]{1,64}$/.test(assetId)) return Promise.resolve(null);
    ready();
    const imageId = `img-${++seq}`;
    return new Promise<string | null>((resolve) => {
      const timer = setTimeout(() => {
        pendingImages.delete(imageId);
        resolve(null);
      }, 8_000);
      pendingImages.set(imageId, (dataUrl) => {
        clearTimeout(timer);
        resolve(dataUrl);
      });
      try {
        port?.postMessage({
          type: "web.localImage",
          requestId: imageId,
          payload: { assetId, imageId },
        });
      } catch {
        clearTimeout(timer);
        pendingImages.delete(imageId);
        resolve(null);
      }
    });
  }

  return {
    ready,
    invoke,
    requestLocalImage,
    onSnapshot(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    onDragEnd(listener) {
      dragEndListeners.add(listener);
      return () => dragEndListeners.delete(listener);
    },
    onCollapseRequested(listener) {
      collapseListeners.add(listener);
      return () => collapseListeners.delete(listener);
    },
    dispose() {
      if (disposed) return;
      disposed = true;
      port.removeEventListener("message", onMessage);
      for (const req of pending.values()) {
        clearTimeout(req.timer);
        req.reject(new Error("DECK_BRIDGE_DISPOSED"));
      }
      pending.clear();
      pendingImages.clear();
      listeners.clear();
      dragEndListeners.clear();
      collapseListeners.clear();
    },
  };
}
