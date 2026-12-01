import assert from "node:assert/strict";
import { createServer } from "node:http";
import { mkdir, readFile } from "node:fs/promises";
import { createRequire } from "node:module";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { fixture } from "./nativeHostFixture.ts";

// An offline DOM/bridge fixture. Viewport changes emulate host resize receipts;
// actual HWND placement, DPI and WebView2 lifecycle require the Windows suite.
const require = createRequire(import.meta.url);
const { chromium } = require(process.env.FGO_PLAYWRIGHT_MODULE || "playwright");
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../dist");
const server = createServer(async (request, response) => {
  try {
    const pathname = decodeURIComponent(new URL(request.url, "http://localhost").pathname);
    const relative = pathname === "/" ? "index.html" : pathname.slice(1);
    const file = path.resolve(root, relative);
    if (!file.startsWith(root + path.sep)) throw new Error("Invalid path");
    const bytes = await readFile(file);
    const type = { ".html": "text/html", ".js": "application/javascript", ".css": "text/css", ".woff2": "font/woff2", ".png": "image/png" }[path.extname(file)];
    response.writeHead(200, { "Content-Type": type || "application/octet-stream" });
    response.end(bytes);
  } catch { response.writeHead(404); response.end(); }
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
const browser = await chromium.launch({ headless: true,
  ...(process.env.FGO_CHROMIUM_EXECUTABLE ? { executablePath: process.env.FGO_CHROMIUM_EXECUTABLE } : {}),
  args: ["--no-sandbox"],
});
const page = await browser.newPage({ viewport: { width: 440, height: 160 }, reducedMotion: "reduce" });
const artifactDirectory = process.env.FGO_CHAT_ARTIFACT_DIR;
if (artifactDirectory) await mkdir(artifactDirectory, { recursive: true });
const stages = [];
async function capture(name) {
  // Let the host receipt and React's layout effects settle before recording
  // geometry; the screenshot should describe the same rendered frame.
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
  const stage = await page.evaluate(() => ({
    height: innerHeight,
    view: document.querySelector(".chat-anchor")?.dataset.view,
    messageHeight: document.querySelector(".message-scroll")?.clientHeight,
  }));
  stages.push({ name, ...stage });
  if (artifactDirectory) await page.screenshot({ path: path.join(artifactDirectory, `${name}.png`) });
  return stage;
}
async function assertWritingRule(row) {
  await page.waitForFunction(expectedRow => {
    const editor = document.querySelector("#composer");
    const style = getComputedStyle(editor);
    const lineHeight = parseFloat(style.lineHeight);
    const rulePixel = parseFloat(style.getPropertyValue("--rule-y"));
    const activePixel = parseFloat(style.backgroundPositionY);
    const compact = editor.closest(".app").dataset.view === "composer";
    const paper = compact ? editor : editor.closest(".messages");
    const ruleTile = getComputedStyle(paper).backgroundSize.split(", ").at(-1);
    const relativeTop = compact ? 0 : editor.getBoundingClientRect().top - paper.getBoundingClientRect().top;
    return style.backgroundImage.startsWith("linear-gradient") && ruleTile === `100% ${lineHeight}px` &&
      relativeTop % lineHeight === 0 && activePixel >= 0 && activePixel < editor.clientHeight &&
      Math.abs(activePixel + editor.scrollTop - (expectedRow * lineHeight + rulePixel)) < .1;
  }, row, { timeout: 5000 }).catch(async error => {
    const geometry = await page.locator("#composer").evaluate(editor => {
      const style = getComputedStyle(editor);
      return {
        selection: editor.selectionStart, focused: document.activeElement === editor,
        row: style.getPropertyValue("--writing-row"), scroll: editor.scrollTop, height: editor.clientHeight,
        position: style.backgroundPositionY,
      };
    });
    throw new Error(`Writing line ${row} did not align: ${JSON.stringify(geometry)}`, { cause: error });
  });
}
const errors = [];
page.on("pageerror", error => errors.push(error.message));
await page.exposeFunction("resizeFixture", async presentation => {
  await page.setViewportSize({
    width: presentation.view === "conversation" ? presentation.wide ? 760 : 560 : 440,
    height: presentation.view === "composer" ? presentation.composerHeight : presentation.wide ? 718 : 638,
  });
});
await page.addInitScript(snapshot => {
  const state = structuredClone(snapshot);
  const listeners = new Set();
  const posts = [];
  let holdResize = false;
  let held;
  const emit = data => listeners.forEach(listener => listener({ data: structuredClone(data) }));
  const publish = () => { state.version++; emit({ type: "chat.snapshot", payload: state }); };
  const reply = request => emit({ type: "command.result", requestId: request.requestId, success: true,
    payload: { snapshot: state } });
  const complete = async request => {
    const payload = request.payload || {};
    if (request.type === "chat.draft") {
      state.draft = { text: payload.text, revision: payload.revision };
      state.conversation.canSend = !state.conversation.isStreaming && !!payload.text.trim();
    } else if (request.type === "chat.send") {
      const template = state.conversation.turns[0];
      state.conversation.turns.push({ ...template, id: "user-current", role: "user", text: state.draft.text,
        canCopy: false, canReadAloud: false }, { ...template, id: "assistant-current", text: "", isStreaming: true });
      state.draft.text = "";
      state.conversation.isStreaming = true;
      state.conversation.isThinking = true;
      state.conversation.canSend = false;
      state.conversation.canStop = true;
    } else if (request.type === "chat.host" && payload.action === "setPresentation") {
      state.presentation.window = { view: payload.view, wide: payload.wide,
        composerHeight: payload.composerHeight ?? state.presentation.window.composerHeight };
      await window.resizeFixture(state.presentation.window);
    } else if (request.type === "chat.host" && payload.action === "hide") {
      emit({ type: "chat.visibility", visible: false });
    } else if (request.type === "chat.image" && payload.complete) {
      state.presentation.imageLabel = "窗边的随信照片.png";
      state.presentation.actions.canClearImage = true;
    } else if (request.type === "chat.host" && payload.action === "clearImage") {
      state.presentation.imageLabel = null;
      state.presentation.actions.canClearImage = false;
    } else if (request.type === "chat.host" && payload.action === "removeContextChip") {
      state.conversation.contextChips = state.conversation.contextChips.filter(chip => chip.id !== payload.targetId);
    } else if (request.type === "chat.history.requestDelete") {
      state.history.pendingDeleteConversationId = payload.targetConversationId;
    } else if (request.type === "chat.history.cancelDelete") {
      state.history.pendingDeleteConversationId = null;
    } else if (request.type === "chat.history.confirmDelete" && state.history.pendingDeleteConversationId === payload.targetConversationId) {
      state.history.items = state.history.items.filter(item => item.conversationId !== payload.targetConversationId);
      state.history.pendingDeleteConversationId = null;
    } else if (request.type === "chat.history.open") {
      state.identity.conversationId = payload.targetConversationId;
      state.conversation.turns = [{ ...state.conversation.turns[0], text: "旧信已打开。" }];
      state.draft = { text: "", revision: 0 };
    } else if (request.type === "chat.new") {
      state.identity.conversationId = "fresh-letter";
      state.conversation.turns = [];
      state.draft = { text: "", revision: 0 };
    } else if (request.type === "chat.approval.review" || request.type === "chat.approval.deny") {
      state.conversation.pendingApproval = null;
      state.conversation.hasPendingRun = false;
    } else if (request.type === "chat.input.answer") {
      state.conversation.pendingInput = null;
      state.conversation.hasPendingRun = false;
    }
    publish(); reply(request);
  };
  window.chrome = { ...window.chrome, webview: {
    addEventListener: (_, listener) => listeners.add(listener),
    removeEventListener: (_, listener) => listeners.delete(listener),
    postMessage(request) {
      posts.push({ ...structuredClone(request), at: Date.now() });
      if (request.type === "ready") { publish(); return; }
      if (request.type === "theme.ack") return;
      if (holdResize && request.type === "chat.host" && request.payload?.composerHeight !== undefined) {
        holdResize = false; held = request; return;
      }
      void complete(request);
    },
  } };
  window.chatFixture = {
    state, posts, publish,
    theme(dark, version) {
      emit({ type: "theme.changed", version, variables: { "--paper": dark ? "#201e20" : "#fbfaf8" } });
    },
    append(text) {
      const turn = state.conversation.turns.find(turn => turn.id === "assistant-current");
      turn.text += text;
      state.conversation.isThinking = false;
      publish();
    },
    finish() {
      state.conversation.isStreaming = false;
      state.conversation.canStop = false;
      state.conversation.turns.forEach(turn => { turn.isStreaming = false; });
      publish();
    },
    show() { emit({ type: "chat.visibility", visible: true }); },
    holdNextResize() { holdResize = true; },
    hasHeld() { return !!held; },
    async release(errorCode) {
      const request = held; held = undefined;
      if (errorCode) emit({ type: "command.result", requestId: request.requestId, success: false, errorCode });
      else await complete(request);
    },
  };
}, fixture());

try {
  await page.goto(`http://127.0.0.1:${server.address().port}/`);
  await page.locator("#composer").waitFor();
  await page.evaluate(() => document.fonts.ready);
  await page.waitForTimeout(150);
  const initial = await capture("chat-01-input");
  assert.equal(await page.locator("#composer").evaluate(el => getComputedStyle(el).lineHeight), "30px",
    "the compact textarea writes on the same 30px baseline as a letter");
  const before = await page.evaluate(() => chatFixture.posts.length);
  await page.locator("#composer").fill("你好");
  await page.locator("#composer").press("Enter");
  await page.waitForSelector(".compact-conversation");
  assert.equal(await page.locator(".chat-anchor").getAttribute("data-view"), "composer");
  assert.equal(await page.locator("#messages").textContent().then(text => text.includes("A reply")), false);
  await page.waitForTimeout(150);
  const waiting = await capture("chat-02-waiting");
  assert.equal(await page.locator('[data-message-id="assistant-current"]').count(), 0,
    "an empty assistant placeholder must not duplicate the waiting indicator");
  await page.evaluate(() => chatFixture.append("你好，我在。"));
  await page.waitForTimeout(150);
  const shortReply = await capture("chat-03-short-reply");
  assert.equal(shortReply.view, "composer");
  assert.ok(shortReply.height > initial.height && shortReply.height < 320,
    `a short reply should grow the compact window without immediately using its full cap: ${JSON.stringify({initial, shortReply})}`);
  assert.ok(waiting.height < 320, "waiting must leave room for the reply to grow");
  assert.ok(waiting.height <= shortReply.height, "the single waiting row must not pre-expand past a short reply");
  for (let i = 0; i < 20; i++) {
    await page.evaluate(i => chatFixture.append(`Line ${i}: a little more context.\n\n`), i);
    await page.waitForTimeout(25);
  }
  await page.waitForFunction(() => innerHeight === 360);
  const geometry = await page.evaluate(() => {
    const scroll = document.querySelector(".message-scroll");
    return { height: innerHeight, client: scroll.clientHeight, content: scroll.scrollHeight,
      composerBottom: document.querySelector(".composer").getBoundingClientRect().bottom,
      surfaceTop: document.querySelector(".chat-surface").getBoundingClientRect().top,
      horizontalOverflow: document.documentElement.scrollWidth > innerWidth };
  });
  assert.ok(geometry.content > geometry.client);
  assert.ok(geometry.client > 20 && geometry.composerBottom <= geometry.height + 1 && geometry.surfaceTop >= -1);
  assert.equal(geometry.horizontalOverflow, false);
  const streamSizes = await page.evaluate(before => chatFixture.posts.slice(before).filter(item => item.payload?.composerHeight !== undefined), before);
  assert.ok(streamSizes.length >= 2, "height must update during streaming");
  assert.equal(await page.evaluate(() => chatFixture.posts.some(item => item.payload?.view === "conversation")), false);
  await capture("chat-04-height-cap");

  await page.locator("#composer").fill("Unsent follow-up stays here.");
  await page.evaluate(() => {
    const scroll = document.querySelector(".message-scroll");
    scroll.dispatchEvent(new WheelEvent("wheel", { deltaY: -100, bubbles: true }));
    scroll.scrollTop = 0;
    scroll.dispatchEvent(new Event("scroll"));
  });
  await page.evaluate(() => chatFixture.append("A later streamed paragraph must not move this reading position.\n\n"));
  await page.waitForTimeout(100);
  assert.ok(await page.locator(".message-scroll").evaluate(el => el.scrollTop < 2));
  await page.evaluate(() => {
    const text = document.querySelector('[data-message-id="assistant-current"] p').firstChild;
    const range = document.createRange(); range.setStart(text, 0); range.setEnd(text, Math.min(6, text.length));
    window.getSelection().removeAllRanges(); window.getSelection().addRange(range);
  });
  const selected = await page.evaluate(() => window.getSelection().toString());
  await page.evaluate(() => chatFixture.append("Selection should remain readable.\n\n"));
  await page.waitForTimeout(100);
  assert.equal(await page.evaluate(() => window.getSelection().toString()), selected);
  assert.ok(await page.locator(".message-scroll").evaluate(el => el.scrollTop < 2));
  await page.evaluate(() => {
    chatFixture.state.conversation.turns.find(turn => turn.id === "user-current").canCopy = true;
    chatFixture.append("");
  });
  await page.getByRole("button", { name: "展开完整对话", exact: true }).click();
  await page.waitForFunction(() => document.querySelector(".chat-anchor").dataset.view === "conversation" && innerHeight > 360);
  assert.equal(await page.locator("#composer").inputValue(), "Unsent follow-up stays here.");
  await page.locator("#composer").focus();
  const writingGeometry = await page.locator("#composer").evaluate(el => ({
    inLetterFlow: el.closest(".message-scroll") !== null,
    outline: getComputedStyle(el).outlineStyle,
    border: getComputedStyle(el).borderTopWidth,
    line: getComputedStyle(el).lineHeight,
  }));
  assert.deepEqual(writingGeometry, { inLetterFlow: true, outline: "none", border: "0px", line: "30px" });
  const userCopyOutside = await page.locator('[data-message-id="user-current"]').evaluate(el => {
    const text=el.querySelector('.message-text').getBoundingClientRect();
    const actions=el.querySelector('.message-actions').getBoundingClientRect();
    return actions.top >= text.bottom && actions.right <= el.getBoundingClientRect().right + 1;
  });
  assert.equal(userCopyOutside, true, "user copy actions stay below the sent paragraph");
  await capture("chat-05-full-conversation");
  await page.locator(".chat-return").click();
  await page.waitForSelector(".compact-conversation");
  await page.waitForFunction(() => innerHeight === 360);
  await capture("chat-06-return-to-turn");
  await page.getByRole("button", { name: "隐藏聊天窗口", exact: true }).click();
  await page.evaluate(() => chatFixture.show());
  assert.equal(await page.locator("#composer").inputValue(), "Unsent follow-up stays here.");
  assert.equal(await page.locator(".chat-anchor").getAttribute("data-view"), "composer");

  await page.evaluate(() => chatFixture.holdNextResize());
  await page.getByRole("button", { name: "收成输入框", exact: true }).click();
  await page.waitForFunction(() => chatFixture.hasHeld());
  await page.getByRole("button", { name: "展开完整对话", exact: true }).click();
  await page.waitForFunction(() => document.querySelector(".chat-anchor").dataset.view === "conversation");
  await page.evaluate(() => chatFixture.release());
  await page.waitForFunction(() => chatFixture.state.presentation.window.view === "conversation");
  await page.waitForTimeout(150);
  assert.equal(await page.locator(".chat-anchor").getAttribute("data-view"), "conversation");
  assert.equal(await page.locator("#composer").inputValue(), "Unsent follow-up stays here.");
  await page.evaluate(() => chatFixture.holdNextResize());
  await page.locator(".chat-return").click();
  await page.waitForFunction(() => chatFixture.hasHeld());
  await page.evaluate(() => {
    chatFixture.state.identity.conversationId = "conversation-after-admission";
    chatFixture.append("");
  });
  await page.evaluate(() => chatFixture.release("CHAT_IDENTITY_STALE"));
  await page.waitForTimeout(150);
  assert.equal(await page.locator(".error-card").count(), 0, "an obsolete window resize must not show a failed-turn card during generation");
  assert.equal(await page.evaluate(() => chatFixture.state.conversation.isStreaming), true);
  await page.evaluate(() => chatFixture.finish());
  await page.waitForTimeout(150);
  await page.getByRole("button", { name: "展开完整对话", exact: true }).click();
  await page.waitForFunction(() => document.querySelector(".chat-anchor").dataset.view === "conversation");
  assert.equal(await page.locator(".error-card").count(), 0, "normal completion must remain free of stale window errors");
  assert.ok((await page.locator('[data-message-id="assistant-current"]').textContent()).includes("Line 19"),
    "the completed response remains readable after the obsolete resize is rejected");
  await capture("chat-07-completed-without-stale-error");

  // Review states use synthetic stationery text and a locally drawn fixture
  // image. The application still runs the production React bundle and bridge.
  await page.evaluate(() => {
    const { state, publish } = chatFixture;
    const template = state.conversation.turns[0];
    state.presentation.roleName = "玛修";
    state.history.items = [
      ["conversation-after-admission", "十一月三十日 · 晚间书信", "2026-11-30 20:42"],
      ["archive-window", "窗边的雨声", "2026-11-29 21:06"],
      ["archive-sunday", "周末 · 去看一眼银杏", "2026-11-28 09:14"],
      ["archive-tea", "午後的一杯茶", "2026-11-26 16:29"],
      ["archive-notebook", "书桌上的手记", "2026-11-23 20:55"],
      ["archive-lamp", "台灯下的几句话", "2026-11-20 22:08"],
    ].map(([conversationId, title, updatedText]) => ({ conversationId, title, updatedText, status: "" }));
    state.conversation.turns = [
      { ...template, id: "review-user", role: "user", text: "雨停了。窗沿上还留着一点水光。" },
      { ...template, id: "review-reply", role: "assistant", text: "前辈，那就让窗开一会儿吧。\n把今天想记下的小事，留在这里就好。" },
    ];
    publish();
  });
  await page.locator(".chat-return").click();
  await page.getByText("把今天想记下的小事，留在这里就好。", { exact: false }).waitFor();
  await page.locator("#composer").fill("我想再写一句。");
  await page.locator("#composer").focus();
  await page.waitForFunction(() => {
    const scroll = document.querySelector(".message-scroll");
    return innerHeight <= 260 && scroll.scrollHeight <= scroll.clientHeight + 1 &&
      document.querySelector(".composer").getBoundingClientRect().bottom <= innerHeight - 12;
  });
  assert.equal(await page.getByRole("button", { name: /^展开(完整对话|阅读)$/ }).count(), 1,
    "the compact note offers a single expand action");
  assert.equal(await page.getByRole("button", { name: "收成输入框", exact: true }).textContent(), "收起",
    "collapsing the current reply is a quiet text action");
  assert.equal(await page.getByRole("button", { name: "隐藏聊天窗口", exact: true }).count(), 1);
  await assertWritingRule(0);
  await capture("review-01-note");

  await page.getByRole("button", { name: "展开完整对话", exact: true }).click();
  await page.waitForFunction(() => innerWidth === 560 && innerHeight === 638);
  const composer = page.locator("#composer");
  await composer.fill("那就再等一会儿，\n等窗边的风把信晾干。");
  await composer.focus();
  await composer.press("End");
  await assertWritingRule(1);
  const flow = await page.evaluate(() => {
    const top = document.querySelector(".messages").getBoundingClientRect().top;
    const elements = document.querySelectorAll(".message-label,.message-text p,.message-user .message-text,#composer");
    return [...elements].every(element => Math.abs((element.getBoundingClientRect().top - top) % 30) < .1);
  });
  assert.equal(flow, true, "letter text and writing start on the same ruled rows");
  await capture("review-02-letter-writing");

  const draft = await composer.inputValue();
  await composer.fill("甲\n\n乙");
  await composer.evaluate(el => el.setSelectionRange(2, 2));
  await assertWritingRule(1);
  await composer.fill("窗".repeat(36));
  await composer.press("End");
  await assertWritingRule(1);
  await composer.fill("字\n".repeat(8));
  await composer.press("Control+End");
  assert.ok(await composer.evaluate(el => el.scrollTop > 0), "a long draft scrolls inside the textarea");
  await assertWritingRule(8);
  await composer.fill(draft);
  await composer.press("Control+End");
  const sendsBeforeIme = await page.evaluate(() => chatFixture.posts.filter(item => item.type === "chat.send").length);
  await composer.dispatchEvent("keydown", { key: "Enter", isComposing: true, bubbles: true });
  await composer.press("Shift+Enter");
  assert.ok((await composer.inputValue()).endsWith("\n"), "Shift+Enter inserts a newline");
  assert.equal(await page.evaluate(() => chatFixture.posts.filter(item => item.type === "chat.send").length), sendsBeforeIme);
  await assertWritingRule(2);
  await composer.blur();
  assert.equal(await composer.evaluate(el => getComputedStyle(el).backgroundImage), "none");
  await composer.focus();
  await assertWritingRule(2);
  await page.getByRole("button", { name: "展开近期信叠" }).hover();
  await page.locator(".fanned-letter").first().waitFor();
  assert.equal(await page.locator(".fanned-letter").count(), 5);
  assert.equal(await composer.evaluate(el => getComputedStyle(el).backgroundImage), "none",
    "the writing accent disappears while the fan overlays the page");
  const fanMarks = await page.locator(".letter-stack").evaluate(stack => ({
    visibleSpines: [...stack.querySelectorAll(".stack-spine")].filter(el => Number(getComputedStyle(el).opacity) > 0).length,
    stampStyles: new Set([...stack.querySelectorAll(".fanned-letter i")].map(el => {
      const style = getComputedStyle(el);
      return style.backgroundColor + style.borderRadius;
    })).size,
  }));
  assert.deepEqual(fanMarks, { visibleSpines: 0, stampStyles: 1 }, "fan dates replace the spines and all letters share one stamp");
  assert.equal(await page.locator(".message-text p").first().evaluate(el => el.closest(".messages").getBoundingClientRect().width),
    await page.locator(".message-scroll").evaluate(el => el.clientWidth), "the fan keeps the letter's writing width");
  await capture("review-03a-letter-fan");
  await page.getByRole("button", { name: "打开信盒" }).click();
  const box = page.locator(".letter-box");
  await box.waitFor();
  assert.equal(await box.locator('input:visible, textarea:not(.visually-hidden)').count(), 0);
  assert.ok(await box.locator(".catalogue-delete").evaluateAll(buttons => buttons.every(button => getComputedStyle(button).opacity === "0")));
  await capture("review-03b-letter-box");
  await page.keyboard.insertText("窗边");
  await page.waitForFunction(() => document.querySelectorAll(".catalogue-card").length === 1);
  assert.ok((await box.locator(".catalogue-card").textContent()).includes("窗边的雨声"));
  const removeLetter = box.getByRole("button", { name: "删除 窗边的雨声" });
  await box.locator(".catalogue-open").hover();
  assert.equal(await removeLetter.evaluate(button => getComputedStyle(button).opacity), "1", "hover reveals the delete action");
  await page.mouse.move(1, 1);
  await removeLetter.focus();
  assert.equal(await removeLetter.evaluate(button => getComputedStyle(button).opacity), "1", "keyboard focus reveals the delete action");
  await box.getByRole("button", { name: "删除 窗边的雨声" }).click();
  await box.getByText("删除这封信？").waitFor();
  assert.equal(await page.evaluate(() => chatFixture.posts.filter(item => item.type === "chat.history.confirmDelete").length), 0);
  await box.getByRole("button", { name: "保留", exact: true }).click();
  await box.getByRole("button", { name: "删除 窗边的雨声" }).click();
  await box.getByRole("button", { name: "确认删除", exact: true }).click();
  await box.getByText("没有找到相符的信。").waitFor();
  await page.keyboard.press("Escape");
  await box.waitFor({ state: "detached" });
  await page.waitForFunction(() => document.activeElement?.getAttribute("aria-label") === "打开信盒");

  await page.evaluate(async () => {
    const canvas = document.createElement("canvas");
    canvas.width = 240;
    canvas.height = 120;
    const ctx = canvas.getContext("2d");
    const sky = ctx.createLinearGradient(0, 0, 240, 120);
    sky.addColorStop(0, "#e5cfaa"); sky.addColorStop(1, "#849999");
    ctx.fillStyle = sky; ctx.fillRect(0, 0, 240, 120);
    ctx.fillStyle = "#6b7e75"; ctx.beginPath(); ctx.moveTo(0, 87); ctx.lineTo(75, 39);
    ctx.lineTo(153, 89); ctx.lineTo(195, 56); ctx.lineTo(240, 85); ctx.lineTo(240, 120);
    ctx.lineTo(0, 120); ctx.fill();
    ctx.fillStyle = "#eee0be"; ctx.beginPath(); ctx.arc(172, 33, 13, 0, Math.PI * 2); ctx.fill();
    ctx.fillStyle = "#5b4432"; ctx.fillRect(0, 108, 240, 12); ctx.fillRect(49, 0, 6, 120);
    const blob = await new Promise(resolve => canvas.toBlob(resolve, "image/png"));
    const transfer = new DataTransfer();
    transfer.items.add(new File([blob], "window-light.png", { type: "image/png" }));
    document.querySelector(".chat-surface").dispatchEvent(new DragEvent("drop", { dataTransfer: transfer, bubbles: true, cancelable: true }));
  });
  await page.locator(".pocket-photo-preview img").waitFor();
  await page.waitForFunction(() => document.querySelector(".pocket-photo-preview img").naturalWidth === 240);
  await page.getByRole("button", { name: "放大图片：窗边的随信照片.png" }).click();
  await page.locator(".paper-preview[open] img").waitFor();
  await page.keyboard.press("Escape");
  assert.equal(await page.locator(".paper-preview[open]").count(), 0);
  assert.equal(await page.locator(".pocket-sleeve").count(), 1, "closing the enlarged picture leaves its pocket open");
  await page.getByRole("button", { name: "合上插袋" }).click();
  await page.evaluate(() => {
    const { state, publish } = chatFixture;
    state.presentation.imageDisclosure = "随信发送时才共享";
    state.conversation.contextChips = [{ id: "trip", label: "散步记录.md" }];
    state.conversation.activeToolCalls = [
      { id: "read", name: "read_file", status: "complete", durationText: "28 ms", target: "PRIVATE_TARGET", errorMessage: "RAW_COMMAND_OUTPUT" },
    ];
    state.conversation.pendingApproval = {
      runId: "synthetic-run", requestId: "synthetic-approval", revision: 17, expiresAt: new Date(Date.now() + 600000).toISOString(),
      actionTitle: "签批 · 移除旧提醒", toolName: "reminder.cancel",
      plainTextSummary: "想先请您确认，再移除明天傍晚的提醒。",
      plainTextDetails: "提醒：窗边浇花\n时间：12 月 1 日 18:00\n冻结版本：17",
      isSubmitting: false, errorText: "",
    };
    state.conversation.hasPendingRun = true;
    publish();
  });
  const slip = page.locator(".approval-slip");
  await slip.waitFor();
  await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
  assert.equal(await page.evaluate(() => document.activeElement?.textContent), "这次不允许");
  await slip.locator("summary").click();
  assert.equal(await slip.locator("pre").textContent(), "提醒：窗边浇花\n时间：12 月 1 日 18:00\n冻结版本：17");
  await page.getByRole("button", { name: "随信附物", exact: true }).click();
  const pocket = page.locator(".pocket-sleeve");
  await pocket.waitFor();
  assert.equal(await pocket.locator(".pocket-photo").count(), 1);
  assert.equal(await pocket.locator(".pocket-file").count(), 1);
  assert.equal(await pocket.locator(".tool-receipt").count(), 1);
  assert.doesNotMatch(await page.locator("body").innerText(), /PRIVATE_TARGET|RAW_COMMAND_OUTPUT/);
  await page.evaluate(() => {
    const scroll = document.querySelector("#message-scroll");
    const slip = document.querySelector(".approval-slip");
    const sleeve = document.querySelector(".pocket-sleeve");
    const actions = slip.querySelector(".card-actions");
    const shift = Math.max(
      slip.getBoundingClientRect().top - sleeve.getBoundingClientRect().bottom - 10,
      actions.getBoundingClientRect().bottom - scroll.getBoundingClientRect().bottom + 10,
    );
    scroll.dispatchEvent(new WheelEvent("wheel", { deltaY: -100, bubbles: true }));
    scroll.scrollTo({ top: scroll.scrollTop + shift, behavior: "instant" });
  });
  await page.getByRole("button", { name: "回到末页", exact: true }).waitFor();
  assert.ok(await page.locator(".scroll-latest").evaluate(ribbon =>
    ribbon.getBoundingClientRect().top >= document.querySelector("#message-scroll").getBoundingClientRect().bottom),
    "the ribbon stays outside the approval actions' scroll viewport");
  assert.ok(await slip.getByRole("button", { name: "查看并确认" }).evaluate(button => {
    const bounds = button.getBoundingClientRect();
    const target = document.elementFromPoint(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2);
    return bounds.bottom < document.querySelector("#message-scroll").getBoundingClientRect().bottom && button.contains(target);
  }), "the review action is fully visible and receives pointer input while the ribbon is shown");
  await capture("review-04-pocket-and-approval");
  await page.evaluate(() => chatFixture.theme(true, 2));
  await page.waitForFunction(() => document.querySelector(".app").dataset.theme === "dark");
  assert.equal(await page.locator(".app").evaluate(el => getComputedStyle(el).filter), "none");
  await capture("review-05-walnut-paper");
  await page.setViewportSize({ width: 328, height: 638 });
  assert.ok(await page.locator(".scroll-latest").evaluate(ribbon =>
    ribbon.getBoundingClientRect().top >= document.querySelector("#message-scroll").getBoundingClientRect().bottom),
    "the narrow window also keeps the ribbon outside the paper viewport");
  await page.setViewportSize({ width: 560, height: 638 });
  await page.evaluate(() => chatFixture.theme(false, 3));
  await pocket.getByRole("button", { name: /read_file/ }).click();
  assert.ok((await pocket.locator(".tool-receipt p").textContent()).includes("28 ms"));
  await page.getByRole("button", { name: "合上插袋" }).click();
  await slip.getByRole("button", { name: "查看并确认" }).click();
  await slip.waitFor({ state: "detached" });
  const approvalCommands = await page.evaluate(() => chatFixture.posts.filter(item => item.type.startsWith("chat.approval.")));
  assert.deepEqual(approvalCommands.map(item => item.type), ["chat.approval.review"]);
  assert.equal(approvalCommands[0].payload.revision, 17);

  await page.evaluate(() => {
    const { state, publish } = chatFixture;
    state.conversation.activeToolCalls = [];
    state.conversation.pendingInput = {
      runId: "synthetic-run", requestId: "synthetic-question", revision: 2, expiresAt: new Date(Date.now() + 600000).toISOString(),
      isSubmitting: false, errorText: "", questions: [
        { id: "single", text: "要先去哪儿？", options: ["书桌", "窗边"], allowMultiple: false },
        { id: "multi", text: "带哪两样？", options: ["手记", "茶杯"], allowMultiple: true },
      ],
    };
    state.conversation.hasPendingRun = true;
    publish();
  });
  await page.getByRole("radio", { name: "书桌" }).check();
  await page.getByRole("radio", { name: "窗边" }).check();
  await page.getByRole("checkbox", { name: "手记" }).check();
  await page.getByRole("checkbox", { name: "茶杯" }).check();
  await page.getByRole("button", { name: "就这样继续" }).click();
  await page.locator(".question-card").waitFor({ state: "detached" });
  assert.deepEqual(await page.evaluate(() => chatFixture.posts.find(item => item.type === "chat.input.answer").payload.answers),
    [{ questionId: "single", selectedOptionIndices: [1], text: null }, { questionId: "multi", selectedOptionIndices: [0, 1], text: null }]);

  await page.evaluate(() => {
    const { state, publish } = chatFixture;
    state.conversation.turns[1].text = [
      "### 抄录", "", "正文的第一行。", "", "- 第一项", "- 第二项", "", "| 项目 | 原文 |", "| --- | --- |",
      "| 信纸 | 完整内容 |", "", "```text", "第一行", "第二行", "第三行", "第四行", "第五码", "```", "", "誊抄附页之后的正文。",
    ].join("\n");
    publish();
  });
  const appendices = page.getByRole("button", { name: /誊抄附页/ });
  await appendices.first().waitFor();
  assert.equal(await appendices.count(), 2);
  assert.deepEqual(await appendices.evaluateAll(buttons => buttons.map(button => button.parentElement.offsetHeight)), [30, 30]);
  assert.ok(await page.locator('[data-message-id="review-reply"]').evaluate(turn => {
    const origin = turn.closest(".messages").getBoundingClientRect().top;
    return [...turn.querySelectorAll("h3,p,li,.appendix")].every(row => {
      const units = (row.getBoundingClientRect().top - origin) / 30;
      return Math.abs(units - Math.round(units)) < .01;
    });
  }), "headings, lists, appendices and paragraphs share the ruled rows");
  await appendices.first().click();
  assert.ok((await page.locator(".paper-preview[open] table").textContent()).includes("完整内容"));
  await page.keyboard.press("Escape");
  await appendices.last().click();
  assert.ok((await page.locator(".paper-preview[open] pre").textContent()).includes("第五码"));
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "随信附物", exact: true }).click();
  await page.getByRole("button", { name: "移除上下文：散步记录.md" }).click();
  await pocket.locator(".pocket-file").waitFor({ state: "detached" });
  await page.getByRole("button", { name: "移除图片", exact: true }).click();
  await pocket.locator(".pocket-photo").waitFor({ state: "detached" });
  const picker = page.waitForEvent("filechooser");
  await page.getByRole("button", { name: "选图片", exact: true }).click();
  await (await picker).setFiles({
    name: "picked.png", mimeType: "image/png",
    buffer: Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aO0sAAAAASUVORK5CYII=", "base64"),
  });
  await page.waitForFunction(() => document.querySelector(".pocket-photo-preview img")?.naturalWidth === 1);
  await page.getByRole("button", { name: "合上插袋" }).click();
  await page.getByRole("button", { name: "打开信盒" }).click();
  await box.getByRole("button", { name: /^周末 · 去看一眼银杏/ }).click();
  await page.getByText("旧信已打开。").waitFor();
  await page.getByRole("button", { name: "撕新页", exact: true }).click();
  await page.getByText("先写一句吧。").waitFor();
  assert.equal(await page.locator(".chat-anchor").getAttribute("data-view"), "conversation");
  assert.deepEqual(errors, []);
  console.log(JSON.stringify({ passed: true, checks: ["stream grows without mode switch", "short reply stays compact", "bounded internal scroll", "user scroll and selection", "draft through expand/collapse/hide", "late resize cannot undo explicit expansion", "stale window error cannot mark generation or completion as failed", "30px letter grid and IME guards", "archive filter, cancellation, confirmation and navigation", "attachment drop, zoom, removal and single rendering", "deny focus, frozen detail and review-only bridge", "paper choice list", "code and table appendices", "dark paper", "new letter in the same window"], stages, geometry, streamHeightReports: streamSizes.map(item => item.payload.composerHeight) }));
} finally {
  await browser.close();
  await new Promise(resolve => server.close(resolve));
}
