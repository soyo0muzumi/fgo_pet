export type ArchivalGuideTarget = "focus" | "todo" | "chat" | "journal";
export type JournalChapter = "memory" | "understanding" | "topics";

export interface ArchivalBlueprint {
  target: ArchivalGuideTarget;
  title: string;
  badge: string;
  cardFile: string;
  steps: readonly [string, string, string];
}

export const GUIDE_BLUEPRINTS: Record<ArchivalGuideTarget, ArchivalBlueprint> = {
  focus: {
    target: "focus",
    title: "FOCUS-V 机械计时说明书",
    badge: "樱花机芯",
    cardFile: "guide-card-focus.png",
    steps: [
      "① 下拉青铜护板解锁预设滑杆（10 / 25 / 50 分钟）与分钟双字轮",
      "② 轻按红宝石主钮开始或暂停专注，机械轮系随秒数驱动",
      "③ 左侧复位键可随时结束本轮并将字轮拨回预设",
    ],
  },
  todo: {
    target: "todo",
    title: "TODO-V 口袋便签说明书",
    badge: "鼠尾草夹本",
    cardFile: "guide-card-todo.png",
    steps: [
      "① 轻按顶部青铜夹，便签沿装订线翻开。右侧布签可切换清单。",
      "② 勾选圆圈触发黄铜铅笔轻跳打勾，完成项撕条落入亚麻前袋",
      "③ 向上拖过 -Y > 75px 自动抽离卡堆并在桌面放大展开",
    ],
  },
  chat: {
    target: "chat",
    title: "CHAT-ENVELOPE-V 私人信笺说明书",
    badge: "茶棕信笺",
    cardFile: "guide-card-chat.png",
    steps: [
      "① 点击绯红火漆解封，信纸沿折痕打开。侧袋可以查看载体。",
      "② 拉开左侧卡匣，点击条目翻读近期来信与回信。完整历史可在深聊窗查阅。",
      "③ 点击右下折角或拖开超过 48 像素可移除贴片。向上拉齿孔超过 75 像素，开启新对话。",
    ],
  },
  journal: {
    target: "journal",
    title: "MASH JOURNAL 手记本说明书",
    badge: "靛蓝硬壳",
    cardFile: "guide-card-journal.png",
    steps: [
      "① 雾夜靛蓝精装手记本独立沉淀长期记忆、理解与准备话题",
      "② 右缘玫瑰粉 / 香槟金 / 雾青三色签分章查阅候选内容",
      "③ 待确认条目可在对应设置页复核和批准。",
    ],
  },
};

export const JOURNAL_CHAPTERS: ReadonlyArray<{
  key: JournalChapter;
  label: string;
  layerFile: string;
  summary: string;
}> = [
  {
    key: "memory",
    label: "她记得的",
    layerFile: "journal-tab-memory.png",
    summary: "回看对话中的记忆片段，复核待确认的条目。",
  },
  {
    key: "understanding",
    label: "她的想法",
    layerFile: "journal-tab-understanding.png",
    summary: "玛修对相处方式与偏好的整理理解，支持在设置中查看或驳回。",
  },
  {
    key: "topics",
    label: "准备的话题",
    layerFile: "journal-tab-topics.png",
    summary: "随附公开素材与关注主题清单，离线时也可查看目录摘要。",
  },
];

const SEEN_STORAGE_KEY = "fgopet.archival.seenGuides.v1";

export function loadSeenGuides(
  storage: Pick<Storage, "getItem"> | null | undefined = typeof localStorage !== "undefined" ? localStorage : null,
): Record<ArchivalGuideTarget, boolean> {
  const base: Record<ArchivalGuideTarget, boolean> = {
    focus: false,
    todo: false,
    chat: false,
    journal: false,
  };
  if (!storage) return base;
  try {
    const raw = storage.getItem(SEEN_STORAGE_KEY);
    if (!raw) return base;
    const parsed = JSON.parse(raw) as Record<string, unknown>;
    return {
      focus: parsed.focus === true,
      todo: parsed.todo === true,
      chat: parsed.chat === true,
      journal: parsed.journal === true,
    };
  } catch {
    return base;
  }
}

export function markGuideSeen(
  target: ArchivalGuideTarget,
  storage: Pick<Storage, "getItem" | "setItem"> | null | undefined = typeof localStorage !== "undefined" ? localStorage : null,
): Record<ArchivalGuideTarget, boolean> {
  const next = { ...loadSeenGuides(storage), [target]: true };
  if (storage) {
    try {
      storage.setItem(SEEN_STORAGE_KEY, JSON.stringify(next));
    } catch {
      // Ignore storage quota or sandbox restrictions
    }
  }
  return next;
}

export function guideTargetForCardKind(kind: string): ArchivalGuideTarget | null {
  if (kind === "focus") return "focus";
  if (kind === "todo") return "todo";
  if (kind === "topic") return "chat";
  return null;
}
