export const sections = [
  {key: "companion", label: "桌宠", pages: ["Personalization", "RolePackages"]},
  {key: "dialogue", label: "对话", pages: ["ModelConnection", "Speech", "UserProfile"]},
  {key: "connections", label: "连接", pages: ["Qq", "WebAccess", "AgentConnection"], overview: true},
  {key: "knowledge", label: "关系与成长", pages: ["ConversationMemory", "Understanding"]},
  {key: "app", label: "应用与数据", pages: ["Theme", "Privacy"]},
];

export const materialItem = "topic-materials";
export const thoughtItem = "thoughts";
export const nicknameItem = "daily-name";

const searchableNames = {
  Personalization: ["桌宠外观", "缩放", "置顶", "闲置"],
  RolePackages: ["角色包", "立绘", "导入", "专属称呼"],
  UserProfile: ["日常称呼", "你的称呼", "名字", "昵称", "name"],
  ModelConnection: ["对话模型", "服务商", "密钥", "API", "model"],
  Speech: ["语音", "声音", "音色", "试听"],
  Qq: ["QQ 私聊", "配对", "机器人", "App ID"],
  WebAccess: ["联网与搜索", "Chrome", "浏览器", "页面读取"],
  AgentConnection: ["Agent 连接", "项目授权"],
  ConversationMemory: ["记忆", "复核", "自动记录"],
  Understanding: ["她的想法", "理解"],
  Theme: ["界面主题", "浅色", "深色", "外观"],
  Privacy: ["本地数据与备份", "导出", "恢复", "隐私"],
};

export function sectionFor(pageId) {
  return sections.find(section => section.pages.includes(pageId)) || sections.at(-1);
}

export function localizedPageName(pageId, fallback) {
  return searchableNames[pageId]?.[0] || fallback;
}

export function searchLinks(pages) {
  return pages.flatMap(page => {
    if (!page.available) return [];
    const [label = page.title, ...keywords] = searchableNames[page.id] || [];
    const entry = {id: page.id, label, description: sectionFor(page.id).label,
      keywords: [...keywords, ...(Array.isArray(page.keywords) ? page.keywords : [])].filter(value => typeof value === "string"),
      itemId: page.id === "UserProfile" ? nicknameItem : undefined};
    return page.id === "Understanding" ? [
      {id: page.id, label: "话题与素材", description: sectionFor(page.id).label,
        keywords: ["主题", "话题管理", "素材来源", "随附公开素材", "topic", "material"], itemId: materialItem},
      entry,
    ] : [entry];
  });
}

const pageDescriptions = {
  ModelConnection: "配置对话服务商、API 密钥与默认模型",
  Speech: "设置语音合成服务、音色与朗读开关",
  UserProfile: "设置她在日常对话与界面中对你的称呼",
  Personalization: "调整角色形象、陪伴位置与视觉细节",
  RolePackages: "管理角色包切换及单个角色的专属称呼",
  Qq: "通过官方 QQ 机器人接入并配对绑定账号",
  WebAccess: "控制是否允许联网检索与公开网页读取",
  AgentConnection: "管理受控工具与工作区授权范围",
  ConversationMemory: "查看、筛选或清理已沉淀的历史对话记忆",
  Understanding: "查看她对你的理解与授权策略",
  Theme: "切换浅色或深色纸面主题与视觉对比度",
  Privacy: "管理本地数据存储、导出与彻底清理",
};

export function shortcutDescription(pageId, itemId) {
  if (pageId === "Understanding" && itemId === materialItem) {
    return "管理对话关注主题、来源分组与可用公开素材";
  }
  return pageDescriptions[pageId] || "";
}
