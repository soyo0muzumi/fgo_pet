export type ChatEnvelopeMode =
  | "closed"
  | "halfOpen"
  | "readingSheet"
  | "agentWorkspace";

export type ChatEnvelopeCarrierKey = "image" | "file" | "code" | "tool";

export const CHAT_ENVELOPE_MODES: Record<ChatEnvelopeMode, number> = {
  closed: 0,
  halfOpen: 0.35,
  readingSheet: 0.75,
  agentWorkspace: 1.05,
};

export const PEEL_REVOKE_PX = 48;
export const TEAR_NEW_THREAD_PX = 75;

export interface ChatEnvelopePoseInput {
  progress: number;
  drawerOpen: boolean;
  windowCapture: boolean;
  peelDx: number;
  tearDy: number;
  activeCarrier: ChatEnvelopeCarrierKey | null;
}

export interface ChatEnvelopeLayerPose {
  visible: boolean;
  opacity: number;
  x: number;
  y: number;
  scaleY: number;
  clipThroat: boolean;
}

const CARRIER_IDS: ReadonlyArray<{ key: ChatEnvelopeCarrierKey; id: string; index: number }> = [
  { key: "image", id: "06a-carrier-image", index: 0 },
  { key: "file", id: "06b-carrier-file", index: 1 },
  { key: "code", id: "06c-carrier-code", index: 2 },
  { key: "tool", id: "06d-carrier-tool", index: 3 },
];

function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, value));
}

export function modeForProgress(progress: number): ChatEnvelopeMode {
  if (progress < 0.2) return "closed";
  if (progress < 0.6) return "halfOpen";
  if (progress < 0.9) return "readingSheet";
  return "agentWorkspace";
}

export function shouldRevokeWindowPeel(peelDx: number): boolean {
  return peelDx > PEEL_REVOKE_PX;
}

export function shouldTearNewThread(tearDyUp: number): boolean {
  return tearDyUp > TEAR_NEW_THREAD_PX;
}

export function resolveCarrierClick(
  currentCarrier: ChatEnvelopeCarrierKey | null,
  clicked: ChatEnvelopeCarrierKey,
  currentProgress: number,
  currentWindowCapture: boolean,
): {
  nextCarrier: ChatEnvelopeCarrierKey | null;
  nextProgress: number;
  nextWindowCapture: boolean;
} {
  const nextCarrier = currentCarrier === clicked ? null : clicked;
  const nextProgress = Math.max(currentProgress, CHAT_ENVELOPE_MODES.agentWorkspace);
  return { nextCarrier, nextProgress, nextWindowCapture: currentWindowCapture };
}

export function computeChatEnvelopeFoldAngle(layerId: string, progress: number): number {
  if (layerId === "02-flap-closed-leather") return -90 * clamp(progress / 0.18, 0, 1);
  if (layerId === "03-flap-open-damask") return 90 * (1 - clamp((progress - 0.12) / 0.22, 0, 1));
  if (layerId === "04-reading-sheet" || layerId === "04b-sheet-crease-folds")
    return 76 * (1 - clamp((progress - 0.48) / 0.27, 0, 1));
  return 0;
}

export function computeChatEnvelopeLayerPose(
  layerId: string,
  input: ChatEnvelopePoseInput,
): ChatEnvelopeLayerPose {
  const p = clamp(input.progress, 0, 1.05);
  const upPull = -Math.max(0, input.tearDy);

  if (layerId === "02-flap-closed-leather") {
    if (p >= 0.18) {
      return { visible: false, opacity: 0, x: 0, y: 0, scaleY: 0.02, clipThroat: false };
    }
    const k = 1 - p / 0.18;
    return {
      visible: true,
      opacity: Math.max(0.05, k),
      x: 0,
      y: 0,
      scaleY: Math.max(0.02, k),
      clipThroat: false,
    };
  }

  if (layerId === "03-flap-open-damask") {
    if (p <= 0.12) {
      return { visible: false, opacity: 0, x: 0, y: 0, scaleY: 0.02, clipThroat: false };
    }
    const ok = Math.min(1, (p - 0.12) / 0.22);
    return {
      visible: true,
      opacity: ok,
      x: 0,
      y: 0,
      scaleY: Math.max(0.02, ok),
      clipThroat: false,
    };
  }

  if (layerId === "01b-envelope-front") {
    if (p < 0.48) {
      return { visible: true, opacity: 1, x: 0, y: 0, scaleY: 1, clipThroat: false };
    }
    const sk = Math.min(1, (p - 0.48) / 0.27);
    return {
      visible: true,
      opacity: Number((1 - 0.62 * sk).toFixed(3)),
      x: 0,
      y: 0,
      scaleY: 1,
      clipThroat: false,
    };
  }

  if (layerId === "04-reading-sheet") {
    if (p < 0.26) {
      return { visible: false, opacity: 0, x: 0, y: 0, scaleY: 1, clipThroat: false };
    }
    if (p < 0.48) {
      const pk = (p - 0.26) / 0.22;
      return { visible: true, opacity: 1, x: 0, y: -12 * pk, scaleY: 1, clipThroat: true };
    }
    const sk = Math.min(1, (p - 0.48) / 0.27);
    return {
      visible: true,
      opacity: 1,
      x: 0,
      y: upPull,
      scaleY: 0.44 + 0.56 * sk,
      clipThroat: false,
    };
  }

  if (layerId === "04b-sheet-crease-folds") {
    if (p < 0.48) {
      return { visible: false, opacity: 0, x: 0, y: 0, scaleY: 1, clipThroat: false };
    }
    const sk = Math.min(1, (p - 0.48) / 0.27);
    const visible = sk > 0.72;
    return {
      visible,
      opacity: visible ? Math.max(0, (sk - 0.72) / 0.28) : 0,
      x: 0,
      y: upPull,
      scaleY: 0.44 + 0.56 * sk,
      clipThroat: false,
    };
  }

  if (layerId === "05-window-plate" || layerId === "05b-washi-tape-top" || layerId === "05c-peel-corner") {
    const showWindow = input.windowCapture && p >= 0.7;
    if (!showWindow) {
      return { visible: false, opacity: 0, x: 0, y: 0, scaleY: 1, clipThroat: false };
    }
    const peelFrac = clamp(input.peelDx / 60, 0, 1);
    const winOp = Math.max(0, 1 - peelFrac * 0.75);
    if (layerId === "05c-peel-corner") {
      return {
        visible: true,
        opacity: 1,
        x: -input.peelDx * 0.65,
        y: upPull - input.peelDx * 0.45,
        scaleY: 1,
        clipThroat: false,
      };
    }
    return {
      visible: true,
      opacity: winOp,
      x: 0,
      y: upPull,
      scaleY: 1,
      clipThroat: false,
    };
  }

  if (layerId === "08-history-drawer") {
    if (input.drawerOpen && p >= 0.2) {
      return { visible: true, opacity: 1, x: 0, y: 0, scaleY: 1, clipThroat: false };
    }
    if (p >= 0.25 && !input.drawerOpen) {
      return { visible: true, opacity: 0.92, x: 148, y: 0, scaleY: 1, clipThroat: false };
    }
    return { visible: false, opacity: 0, x: 162, y: 0, scaleY: 1, clipThroat: false };
  }

  if (layerId === "07-side-pocket-sleeve") {
    if (p < 0.62) {
      const visible = p >= 0.3;
      return {
        visible,
        opacity: visible ? 0.88 : 0,
        x: 0,
        y: 0,
        scaleY: 1,
        clipThroat: false,
      };
    }
    return { visible: true, opacity: 1, x: 0, y: 0, scaleY: 1, clipThroat: false };
  }

  const carrier = CARRIER_IDS.find((c) => c.id === layerId);
  if (carrier) {
    if (p < 0.62) {
      return { visible: false, opacity: 0, x: -122, y: 0, scaleY: 1, clipThroat: false };
    }
    const outT = clamp((p - 0.75) / 0.3, 0, 1);
    const stagger = clamp(outT * 1.18 - carrier.index * 0.06, 0, 1);
    const baseDx = -104 + 104 * stagger;
    const activeBonus = input.activeCarrier === carrier.key ? 12 : 0;
    return {
      visible: true,
      opacity: p >= 0.72 ? 0.9 + 0.1 * stagger : 0.65,
      x: baseDx + activeBonus,
      y: 0,
      scaleY: 1,
      clipThroat: false,
    };
  }

  if (layerId === "00-contact-shadow") {
    return { visible: true, opacity: p >= 0.48 ? 1 : 0.75, x: 0, y: 0, scaleY: 1, clipThroat: false };
  }

  return { visible: true, opacity: 1, x: 0, y: 0, scaleY: 1, clipThroat: false };
}
