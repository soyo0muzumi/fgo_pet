import { mountNavigation, mountShortcuts } from "./react/settings.js";
import { sections, sectionFor, searchLinks, localizedPageName, shortcutDescription, materialItem, thoughtItem, nicknameItem } from "./settings-navigation.js";

(() => {
  "use strict";
  if (location.hostname === "journal.fgopet.invalid") document.body.classList.add("journal-prop");

  const t = window.MarginSettingsI18n.t;
  const bridge = window.chrome && window.chrome.webview;
  const navigation = document.getElementById("settings-navigation");
  const shortcutsHeading = document.getElementById("shortcuts-heading");
  const shortcuts = document.getElementById("settings-shortcuts");
  const inlinePanel = document.getElementById("settings-inline");
  const scrollRegion = document.getElementById("settings-scroll");
  const back = document.getElementById("settings-back");
  const parent = document.getElementById("settings-parent");
  const title = document.getElementById("page-title");
  const description = document.getElementById("page-description");
  const status = document.getElementById("root-status");
  const pageContent = document.getElementById("page-content");
  const relationshipTabs = document.getElementById("relationship-tabs");
  const isRelationship = id => id === "ConversationMemory" || id === "Understanding";
  const pending = new Map();
  const pageStates = new Map();
  const pageDirtyStates = new Map();
  const themeChangedListeners = new Set();
  const modulePathPattern = /^pages\/[A-Za-z0-9_-]+(?:\/[A-Za-z0-9_-]+)*\.js$/;
  let serial = 0;
  let pages = [];
  let requestedHostPageId = null;
  let requestedHostItemId;
  let activePage = null;
  let activeItemId;
  let activeCleanup = null;
  let activeMountController = null;
  let activeInlineCleanup = null;
  let activeInlineController = null;
  let routeGeneration = 0;
  let closed = false;
  let overview = null;
  const renderNav = mountNavigation(navigation, (pageId, itemId) => {
    const section = sections.find(section => section.key === pageId);
    if (section) openSection(section);
    else void navigateTo(availablePage(pageId), itemId);
  });
  const renderShortcuts = mountShortcuts(shortcuts, (pageId, itemId) => void navigateTo(availablePage(pageId), itemId));
  const colorMode = () => document.documentElement.dataset.theme === "dark" ? "dark" : "light";

  function setStatus(text, isError = false) {
    status.textContent = text;
    status.classList.toggle("is-error", isError);
  }

  function request(type, payload = {}, ownerPageId = null) {
    if (!bridge || closed) return Promise.reject(new Error("SETTINGS_UNAVAILABLE"));
    const requestId = `settings_${++serial}`;
    return new Promise((resolve, reject) => {
      const timeout = window.setTimeout(() => {
        pending.delete(requestId);
        reject(new Error("SETTINGS_TIMEOUT"));
      }, 10000);
      pending.set(requestId, { resolve, reject, timeout, ownerPageId });
      try {
        bridge.postMessage({ type, requestId, payload });
      } catch {
        window.clearTimeout(timeout);
        pending.delete(requestId);
        reject(new Error("SETTINGS_UNAVAILABLE"));
      }
    });
  }

  function discardPageRequests(pageId) {
    for (const [requestId, waiter] of pending) {
      if (waiter.ownerPageId !== pageId) continue;
      window.clearTimeout(waiter.timeout);
      pending.delete(requestId);
      waiter.reject(new Error("SETTINGS_PAGE_CHANGED"));
    }
  }

  function disposeCleanup(cleanup) {
    if (typeof cleanup === "function") {
      try { cleanup(); } catch { /* Page cleanup must not block navigation. */ }
    } else if (cleanup && typeof cleanup.dispose === "function") {
      try { cleanup.dispose(); } catch { /* Page cleanup must not block navigation. */ }
    }
  }

  function cleanupInlineSettings() {
    if (activeInlineCleanup && typeof activeInlineCleanup.getState === "function") {
      try {
        const inlineState = activeInlineCleanup.getState();
        if (inlineState !== undefined) pageStates.set("UserProfile", inlineState);
      } catch { /* Inline state snapshot is optional and opaque to the root. */ }
    }
    discardPageRequests("UserProfile");
    if (activeInlineController) activeInlineController.abort();
    activeInlineController = null;
    const inlineCleanup = activeInlineCleanup;
    activeInlineCleanup = null;
    disposeCleanup(inlineCleanup);
    if (inlinePanel) {
      inlinePanel.replaceChildren();
      inlinePanel.hidden = true;
    }
  }

  function cleanupActivePage() {
    cleanupInlineSettings();
    if (activePage && activeCleanup && typeof activeCleanup.getState === "function") {
      try {
        const state = activeCleanup.getState();
        if (state !== undefined) pageStates.set(activePage.id, state);
      } catch { /* A page state snapshot is optional and opaque to the root. */ }
    }
    if (activePage) discardPageRequests(activePage.id);
    if (activeMountController) activeMountController.abort();
    activeMountController = null;
    const cleanup = activeCleanup;
    activeCleanup = null;
    activePage = null;
    disposeCleanup(cleanup);
    pageContent.replaceChildren(); pageContent.style.minHeight = "";
  }

  function pageTitle(page) {
    if (isRelationship(page.id)) return "关系与成长";
    const key = `settings.page.${page.id}`;
    return t(key) !== key ? t(key) : (page.title || t("settings.untitled"));
  }

  function pageDescription(page) {
    const key = `settings.description.${page.id}`;
    return t(key) !== key ? t(key) : (page.description || "");
  }

  function sectionPages(section) {
    const known = section.pages.map(id => availablePage(id)).filter(Boolean);
    return section.key === "app" ? known.concat(pages.filter(page =>
      availablePage(page.id) && !sections.some(group => group.pages.includes(page.id)))) : known;
  }

  function renderNavigation() {
    const selected = overview || sectionFor(document.body.dataset.pageId);
    const groups = sections.filter(section => sectionPages(section).length).map(section => ({
      id: section.key, key: section.key, label: section.label, selected: section === selected,
      dirty: sectionPages(section).some(page => (pageDirtyStates.get(page.id) ?? pageStates.get(page.id)?.dirty) === true),
    }));
    renderNav({groups, searchable: searchLinks(pages.filter(page => availablePage(page.id))), mode: colorMode()});
    const hasInlineProfile = !overview && document.body.dataset.pageId === "ModelConnection" && availablePage("UserProfile") !== null;
    const links = (selected.key === "knowledge" ? [] : sectionPages(selected))
      .filter(page => overview || page.id !== document.body.dataset.pageId)
      .filter(page => !(hasInlineProfile && page.id === "UserProfile"))
      .map(page => {
        const itemId = page.id === "UserProfile" ? nicknameItem : undefined;
        return {
          id: page.id,
          label: localizedPageName(page.id, pageTitle(page)),
          description: shortcutDescription(page.id, itemId),
          itemId,
          dirty: (pageDirtyStates.get(page.id) ?? pageStates.get(page.id)?.dirty) === true,
        };
      });
    if (!overview && selected.key === "dialogue" && availablePage("Understanding")) {
      links.push({
        id: "Understanding",
        itemId: materialItem,
        label: "话题与素材",
        description: shortcutDescription("Understanding", materialItem),
        dirty: (pageDirtyStates.get("Understanding") ?? pageStates.get("Understanding")?.dirty) === true,
      });
    }
    const showInlinePanel = hasInlineProfile && Boolean(inlinePanel && !inlinePanel.hidden);
    const showShortcutsSection = links.length > 0 || showInlinePanel;
    shortcutsHeading.hidden = !showShortcutsSection;
    if (showShortcutsSection) {
      shortcutsHeading.textContent = overview
        ? "可用连接"
        : selected.key === "dialogue"
          ? "相关对话设置"
          : "同类设置";
    }
    shortcuts.hidden = !links.length;
    renderShortcuts({links, mode: colorMode()});
  }

  function openSection(section) {
    const first = sectionPages(section)[0];
    if (!first) return;
    if (!section.overview) {
      void navigateTo(first);
      return;
    }
    overview = section;
    routeGeneration++;
    cleanupActivePage();
    relationshipTabs.hidden = true;
    back.hidden = true;
    pageContent.hidden = true;
    title.textContent = section.label;
    parent.textContent = section.label;
    description.textContent = "";
    setStatus("");
    scrollRegion.scrollTop = 0;
    renderNavigation();
    title.focus({preventScroll: true});
  }

  function availablePage(pageId) {
    return pages.find(page => page.id === pageId && page.available === true
      && typeof page.module === "string" && modulePathPattern.test(page.module)) || null;
  }

  function resolveDestination(page, itemId) {
    if (!page) return { page, itemId };
    if (page.id === "UserProfile" || itemId === nicknameItem) {
      const modelPage = availablePage("ModelConnection");
      if (modelPage) return { page: modelPage, itemId: nicknameItem };
    }
    return { page, itemId };
  }

  async function mountInlineSettings(hostPage, itemId, generation) {
    if (closed || generation !== routeGeneration || !inlinePanel || !hostPage || hostPage.id !== "ModelConnection") return;
    const profilePage = availablePage("UserProfile");
    if (!profilePage) return;
    const inlineModuleUrl = new URL(profilePage.module, import.meta.url);
    const profileModule = await import(inlineModuleUrl.href);
    if (closed || generation !== routeGeneration || typeof profileModule.mountInline !== "function") return;
    const controller = new AbortController();
    activeInlineController = controller;
    const stagingInline = document.createElement("div");
    const cleanup = await profileModule.mountInline(stagingInline, {
      pageId: profilePage.id,
      hostPageId: hostPage.id,
      openExpanded: itemId === nicknameItem,
      itemId,
      state: pageStates.get(profilePage.id),
      signal: controller.signal,
      request: (type, payload = {}) => request(type, {
        ...payload,
        pageId: hostPage.id,
        companionPageId: profilePage.id,
      }, profilePage.id),
      navigate: async targetPageId => {
        const destination = availablePage(targetPageId);
        if (!destination) return false;
        await navigateTo(destination);
        return activePage?.id === targetPageId
          || (targetPageId === profilePage.id && activePage?.id === hostPage.id);
      },
      canNavigate: targetPageId => availablePage(targetPageId) !== null,
      onDirtyChanged: dirty => {
        if (!closed && generation === routeGeneration && !controller.signal.aborted) {
          pageDirtyStates.set(profilePage.id, dirty === true);
          renderNavigation();
        }
      },
    });
    if (closed || generation !== routeGeneration) {
      disposeCleanup(cleanup);
      return;
    }
    activeInlineCleanup = cleanup;
    inlinePanel.replaceChildren(...stagingInline.childNodes);
    inlinePanel.hidden = false;
  }

  async function navigateTo(targetPage, targetItemId) {
    const resolved = resolveDestination(targetPage, targetItemId);
    const page = resolved.page;
    let itemId = resolved.itemId;
    if (!page || page.available !== true || typeof page.module !== "string" || !modulePathPattern.test(page.module)) return;
    if (itemId === null && page.id !== "RolePackages") itemId = undefined;
    if (page.id === "Understanding" && itemId !== materialItem) itemId = thoughtItem;
    if (!overview && activePage?.id === page.id && (page.id !== "Understanding" || itemId === activeItemId)) {
      if (requestedHostPageId && requestedHostPageId !== page.id) {
        requestedHostPageId = page.id;
        await request("settings.navigate", { pageId: page.id }).catch(() => {});
        if (closed || activePage?.id !== page.id) return;
      }
      if (itemId !== undefined && typeof activeCleanup?.openItem === "function") {
        const owner = activeCleanup;
        const generation = routeGeneration;
        try {
          await owner.openItem(itemId);
          if (!closed && generation === routeGeneration && owner === activeCleanup) setStatus("");
        } catch {
          if (!closed && generation === routeGeneration && owner === activeCleanup)
            setStatus(t("settings.itemUnavailable"), true);
        }
      }
      if (itemId === nicknameItem) {
        if (activeInlineCleanup && typeof activeInlineCleanup.openAndFocus === "function") {
          activeInlineCleanup.openAndFocus({ scroll: true, focus: true });
        } else {
          pageContent.querySelector("#profile-display-name")?.focus({preventScroll: true});
        }
      }
      return;
    }

    const turnPage = Boolean(activePage || overview)
      && !window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    overview = null;
    pageContent.hidden = false;
    const navigationHadFocus = navigation.contains(document.activeElement) || shortcuts.contains(document.activeElement);
    const generation = ++routeGeneration;
    const previousHeight = pageContent.offsetHeight; cleanupActivePage(); if (previousHeight > 0) pageContent.style.minHeight = `${previousHeight}px`;
    const selectedSection = sectionFor(page.id);
    document.body.dataset.settingsSection = selectedSection.key;
    document.body.dataset.pageId = page.id;
    document.body.dataset.relationship = String(isRelationship(page.id));
    relationshipTabs.hidden = !isRelationship(page.id);
    for (const tab of relationshipTabs.querySelectorAll("button")) {
      const tabItem = tab.dataset.relationshipItem || (tab.dataset.relationshipPage === "Understanding" ? thoughtItem : undefined);
      const selected = tab.dataset.relationshipPage === page.id && tabItem === itemId;
      tab.setAttribute("aria-selected", String(selected));
      tab.id = "relationship-tab-" + (tabItem || tab.dataset.relationshipPage);
      tab.setAttribute("aria-controls", "page-content");
      tab.disabled = !availablePage(tab.dataset.relationshipPage);
      tab.tabIndex = selected ? 0 : -1;
    }
    if (isRelationship(page.id)) {
      pageContent.setAttribute("role", "tabpanel");
      pageContent.setAttribute("aria-labelledby", "relationship-tab-" + (itemId || page.id));
    } else {
      pageContent.removeAttribute("role");
      pageContent.removeAttribute("aria-labelledby");
    }
    back.hidden = !selectedSection.overview;
    parent.textContent = selectedSection.label;
    title.textContent = page.id === "UserProfile" ? "对话" : pageTitle(page);
    description.textContent = page.id === "UserProfile" || page.id === "Qq" || isRelationship(page.id) ? "" : pageDescription(page);
    scrollRegion.scrollTop = 0;
    setStatus(t("settings.opening"));
    renderNavigation();

    try {
      requestedHostPageId = page.id;
      const route = await request("settings.navigate", { pageId: page.id });
      if (closed || generation !== routeGeneration) return;
      if (!route || route.pageId !== page.id || typeof route.module !== "string" || !modulePathPattern.test(route.module))
        throw new Error("SETTINGS_PAGE_UNAVAILABLE");

      const moduleUrl = new URL(route.module, import.meta.url);
      const pageModule = await import(moduleUrl.href);
      if (closed || generation !== routeGeneration) return;
      if (typeof pageModule.mount !== "function") throw new Error("SETTINGS_MODULE_INVALID");

      activePage = page;
      activeItemId = itemId;
      const controller = new AbortController();
      activeMountController = controller;
      const stagingContent = document.createElement("div");
      const cleanup = await pageModule.mount(stagingContent, {
        pageId: page.id,
        overview: false,
        itemId,
        state: pageStates.get(page.id),
        signal: controller.signal,
        request: (type, payload = {}) => request(type, { ...payload, pageId: page.id }, page.id),
        navigate: async targetPageId => {
          const destination = availablePage(targetPageId);
          if (!destination) return false;
          await navigateTo(destination);
          return activePage?.id === targetPageId
            || (targetPageId === "UserProfile" && activePage?.id === "ModelConnection");
        },
        canNavigate: pageId => availablePage(pageId) !== null,
        onDirtyChanged: dirty => {
          if (!closed && generation === routeGeneration && !controller.signal.aborted) {
            pageDirtyStates.set(page.id, dirty === true);
            renderNavigation();
          }
        },
        onRouteChanged: route => {
          if (!closed && generation === routeGeneration && !controller.signal.aborted) {
            scrollRegion.scrollTop = 0;
            if (route && typeof route.canGoBack === "boolean") back.hidden = !route.canGoBack && !selectedSection.overview;
          }
        },
        onThemeChanged: callback => {
          if (typeof callback !== "function" || closed || controller.signal.aborted) return () => {};
          themeChangedListeners.add(callback);
          const unsubscribe = () => {
            themeChangedListeners.delete(callback);
            controller.signal.removeEventListener("abort", unsubscribe);
          };
          controller.signal.addEventListener("abort", unsubscribe, { once: true });
          return unsubscribe;
        },
      });
      if (closed || generation !== routeGeneration) {
        if (typeof cleanup === "function") cleanup();
        else if (cleanup && typeof cleanup.dispose === "function") cleanup.dispose();
        return;
      }
      activeCleanup = cleanup;
      pageContent.replaceChildren(stagingContent); pageContent.style.minHeight = "";
      if (turnPage) {
        const stage = document.createElement("div");
        stage.className = "archival-settings-turn";
        stage.setAttribute("aria-hidden", "true");
        const leaf = document.createElement("div");
        leaf.className = "archival-settings-leaf";
        stage.append(leaf);
        pageContent.append(stage);
        const turn = leaf.animate([
          { transform: "perspective(1000px) rotateY(0)", opacity: 0.85 },
          { transform: "perspective(1000px) rotateY(-86deg)", opacity: 0 },
        ], { duration: 230, easing: "cubic-bezier(0.22, 1, 0.36, 1)" });
        void turn.finished.then(() => stage.remove(), () => stage.remove());
      }
      await mountInlineSettings(page, itemId, generation);
      if (closed || generation !== routeGeneration) return;
      setStatus("");
      renderNavigation();
      if (itemId === nicknameItem) {
        if (activeInlineCleanup && typeof activeInlineCleanup.openAndFocus === "function") {
          activeInlineCleanup.openAndFocus({ scroll: true, focus: true });
        } else {
          pageContent.querySelector("#profile-display-name")?.focus({preventScroll: true});
        }
      } else if (navigationHadFocus) title.focus({preventScroll: true});
    } catch (error) {
      if (closed || generation !== routeGeneration) return;
      cleanupActivePage();
      setStatus(error && error.message === "SETTINGS_PAGE_UNAVAILABLE"
        ? t("settings.pageUnavailable")
        : t("settings.openFailed"), true);
      renderNavigation();
      if (navigationHadFocus) title.focus({preventScroll: true});
    }
  }

  function applyTheme(variables, version) {
    if (variables && typeof variables === "object")
      for (const [key, value] of Object.entries(variables)) {
        if (key.startsWith("--") && typeof value === "string")
          document.documentElement.style.setProperty(key, value);
      }
    if (variables?.["--color-scheme"] === "light" || variables?.["--color-scheme"] === "dark")
      document.documentElement.dataset.theme = variables["--color-scheme"];
    renderNavigation();
    if (bridge && Number.isFinite(version)) bridge.postMessage({ type: "theme.ack", version });
  }

  if (!bridge) {
    setStatus(t("settings.hostUnavailable"), true);

    return;
  }

  bridge.addEventListener("message", event => {
    const response = event.data;
    if (!response || typeof response.type !== "string") return;
    if (response.type === "settings.openPage" && typeof response.pageId === "string") {
      requestedHostPageId = response.pageId;
      requestedHostItemId = typeof response.itemId === "string" && response.itemId.length <= 256
        ? response.itemId : null;
      const destination = availablePage(requestedHostPageId);
      if (destination) void navigateTo(destination, requestedHostItemId);
    } else if (response.type === "command.result") {
      const waiter = pending.get(response.requestId);
      if (!waiter) return;
      pending.delete(response.requestId);
      window.clearTimeout(waiter.timeout);
      if (response.success) waiter.resolve(response.payload);
      else {
        const error = new Error(response.errorCode || "SETTINGS_UNAVAILABLE");
        error.details = response.payload;
        waiter.reject(error);
      }
    } else if (response.type === "theme.changed") {
      applyTheme(response.variables, response.version);
      for (const listener of themeChangedListeners) {
        try { listener(response); } catch { /* Page listeners are isolated from the root message bridge. */ }
      }
    }
  });

  back.addEventListener("click", async () => {
    try {
      if (typeof activeCleanup?.goBack === "function" && await activeCleanup.goBack()) {
        if (!closed) title.focus({ preventScroll: true });
      }
    } catch { return; /* The module retains its route and presents the owner error. */ }
    const section = sectionFor(activePage?.id);
    if (section.overview) openSection(section);
  });
  for (const tab of relationshipTabs.querySelectorAll("button")) {
    tab.addEventListener("click", () => { void navigateTo(availablePage(tab.dataset.relationshipPage), tab.dataset.relationshipItem); });
    tab.addEventListener("keydown", event => {
      if (!["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
      event.preventDefault();
      const tabs = [...relationshipTabs.querySelectorAll("button:not(:disabled)")];
      const next = event.key === "Home" ? tabs[0] : event.key === "End" ? tabs.at(-1)
        : tabs[(tabs.indexOf(tab) + (event.key === "ArrowRight" ? 1 : tabs.length - 1)) % tabs.length];
      next?.focus(); next?.click();
    });
  }
  window.addEventListener("pagehide", () => {
    closed = true;
    routeGeneration++;
    const previousHeight = pageContent.offsetHeight; cleanupActivePage(); if (previousHeight > 0) pageContent.style.minHeight = `${previousHeight}px`;
    themeChangedListeners.clear();
    for (const waiter of pending.values()) {
      window.clearTimeout(waiter.timeout);
      waiter.reject(new Error("WEB_SURFACE_CLOSED"));
    }
    pending.clear();
  }, { once: true });

  bridge.postMessage({ type: "ready" });
  request("settings.getCatalog").then(catalog => {
    if (closed) return;
    pages = Array.isArray(catalog && catalog.pages) ? catalog.pages.filter(page => page && typeof page === "object") : [];
    renderNavigation();
    const initial = availablePage(requestedHostPageId)
      || pages.find(page => page.id === catalog.selectedPageId && page.available === true)
      || pages.filter(page => page.available === true && typeof page.module === "string" && modulePathPattern.test(page.module))
        .sort((left, right) => (Number(left.order) || 0) - (Number(right.order) || 0)
          || String(left.title || "").localeCompare(String(right.title || ""), "zh-CN"))[0];
    if (initial) void navigateTo(initial, requestedHostItemId);
    else setStatus(t("settings.noPages"), true);
  }).catch(() => {
    if (closed) return;
    setStatus(t("settings.catalogFailed"), true);
  });
})();
