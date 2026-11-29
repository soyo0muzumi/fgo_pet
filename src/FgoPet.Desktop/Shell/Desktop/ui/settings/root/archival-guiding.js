(() => {
  "use strict";

  const GUIDES = [
    {
      key: "focus",
      label: "Focus 指南",
      img: "archival-v/guide-card-focus.png",
      title: "FOCUS-V 机械计时说明书",
      steps: [
        "① 下拉青铜护板解锁预设滑杆（10 / 25 / 50 分钟）与分钟双字轮",
        "② 轻按红宝石主钮开始或暂停专注，机械轮系随秒数驱动",
        "③ 左侧复位键可随时结束本轮并将字轮拨回预设",
      ],
    },
    {
      key: "todo",
      label: "Todo 指南",
      img: "archival-v/guide-card-todo.png",
      title: "TODO-V 口袋便签说明书",
      steps: [
        "① 轻按顶部青铜夹，便签沿装订线翻开。右侧布签可切换清单。",
        "② 勾选圆圈触发黄铜铅笔轻跳打勾，完成项撕条落入亚麻前袋",
        "③ 向上拖过 -Y > 75px 自动抽离卡堆并在桌面放大展开",
      ],
    },
    {
      key: "chat",
      label: "Chat 指南",
      img: "archival-v/guide-card-chat.png",
      title: "CHAT-ENVELOPE-V 私人信笺说明书",
      steps: [
        "① 点击绯红火漆解封，信纸沿折痕打开。侧袋可以查看载体。",
        "② 拉开左侧卡匣，点击条目翻读近期来信与回信。完整历史可在深聊窗查阅。",
        "③ 点击右下折角或拖开超过 48 像素可移除贴片。向上拉齿孔超过 75 像素，开启新对话。",
      ],
    },
    {
      key: "journal",
      label: "Journal 指南",
      img: "archival-v/guide-card-journal.png",
      title: "MASH JOURNAL 手记本说明书",
      steps: [
        "① 雾夜靛蓝精装手记本独立沉淀长期记忆、理解与准备话题",
        "② 切换玫瑰粉 / 香槟金 / 雾青三色签分章查阅候选内容",
        "③ 待确认条目可在对应设置页复核和批准。",
      ],
    },
  ];

  const sidebar = document.querySelector(".settings-sidebar");
  const relationshipTabs = document.getElementById("relationship-tabs");
  if (!sidebar) return;

  // Build native <dialog> for Guiding Blueprint inspection
  const dialog = document.createElement("dialog");
  dialog.className = "archival-guide-dialog";
  dialog.setAttribute("aria-labelledby", "archival-dialog-title");

  const dialogHead = document.createElement("div");
  dialogHead.className = "archival-dialog-head";
  const dialogTitle = document.createElement("h2");
  dialogTitle.id = "archival-dialog-title";
  dialogHead.appendChild(dialogTitle);

  const dialogList = document.createElement("ol");
  dialogList.className = "archival-dialog-steps";

  const dialogFoot = document.createElement("div");
  dialogFoot.className = "archival-dialog-foot";
  const chibi = document.createElement("img");
  chibi.className = "archival-dialog-chibi";
  chibi.src = "archival-v/guide-chibi-mash.png";
  chibi.alt = "";
  chibi.setAttribute("aria-hidden", "true");

  const closeBtn = document.createElement("button");
  closeBtn.type = "button";
  closeBtn.className = "archival-dialog-close";
  closeBtn.textContent = "收好放回硫酸纸袋";
  closeBtn.addEventListener("click", () => dialog.close());

  dialogFoot.append(chibi, closeBtn);
  dialog.append(dialogHead, dialogList, dialogFoot);
  document.body.appendChild(dialog);

  function openGuide(guide) {
    dialogTitle.textContent = guide.title;
    dialogList.replaceChildren(
      ...guide.steps.map((text) => {
        const li = document.createElement("li");
        li.textContent = text;
        return li;
      }),
    );
    if (typeof dialog.showModal === "function" && !dialog.open) {
      dialog.showModal();
    }
  }

  // Mount Vellum Guiding Pocket at bottom of sidebar
  const pocket = document.createElement("details");
  pocket.className = "archival-vellum-pocket";
  pocket.setAttribute("aria-label", "Guiding 说明收纳袋");

  const compact = window.matchMedia("(max-width: 640px)");
  pocket.open = !compact.matches;
  compact.addEventListener("change", event => { pocket.open = !event.matches; });

  const pocketTitle = document.createElement("summary");
  pocketTitle.className = "archival-vellum-title";
  pocketTitle.textContent = "使用指南";

  const stage = document.createElement("div");
  stage.className = "archival-vellum-stage";

  const cardsRow = document.createElement("div");
  cardsRow.className = "archival-vellum-cards";

  for (const guide of GUIDES) {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "archival-pocket-card-btn";
    btn.setAttribute("aria-label", `查看 ${guide.title}`);
    btn.title = guide.title;

    const img = document.createElement("img");
    img.src = guide.img;
    img.alt = "";
    img.setAttribute("aria-hidden", "true");
    btn.appendChild(img);
    btn.addEventListener("click", () => openGuide(guide));
    cardsRow.appendChild(btn);
  }

  const sleeve = document.createElement("img");
  sleeve.className = "archival-vellum-sleeve";
  sleeve.src = "archival-v/settings-vellum-pocket.png";
  sleeve.alt = "";
  sleeve.setAttribute("aria-hidden", "true");

  stage.append(cardsRow, sleeve);
  pocket.append(pocketTitle, stage);
  sidebar.appendChild(pocket);

  // Mount Journal-V Indigo crest above #relationship-tabs
  if (relationshipTabs && relationshipTabs.parentNode) {
    const crest = document.createElement("div");
    crest.className = "archival-journal-crest";

    const crestText = document.createElement("div");
    crestText.className = "archival-journal-crest-text";
    const crestTitle = document.createElement("strong");
    crestTitle.textContent = "◇◇ Mash's Journal · 雾夜靛蓝手记";
    const crestSub = document.createElement("span");
    crestSub.textContent = "查阅记忆、理解与准备的话题，复核待确认条目。";
    crestText.append(crestTitle, crestSub);

    const seal = document.createElement("img");
    seal.className = "archival-journal-seal";
    seal.src = "archival-v/journal-wax-seal.png";
    seal.alt = "";
    seal.setAttribute("aria-hidden", "true");

    crest.append(crestText, seal);
    relationshipTabs.parentNode.insertBefore(crest, relationshipTabs);
  }
})();
