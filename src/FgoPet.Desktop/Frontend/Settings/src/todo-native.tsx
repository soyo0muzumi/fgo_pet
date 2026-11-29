import '@astryxdesign/core/reset.css';
import '@astryxdesign/core/astryx.css';
import '@astryxdesign/theme-neutral/theme.css';
import './todo-astryx.css';

import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type FormEvent,
} from 'react';
import {createRoot} from 'react-dom/client';
import {flushSync} from 'react-dom';
import {Theme} from '@astryxdesign/core/theme';
import {useMediaQuery} from '@astryxdesign/core/hooks';
import {
  Layout,
  LayoutHeader,
  LayoutContent,
  LayoutPanel,
  VStack,
  HStack,
  StackItem,
} from '@astryxdesign/core/Layout';
import {Card} from '@astryxdesign/core/Card';
import {Section} from '@astryxdesign/core/Section';
import {List, ListItem} from '@astryxdesign/core/List';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Button} from '@astryxdesign/core/Button';
import {IconButton} from '@astryxdesign/core/IconButton';
import {Icon} from '@astryxdesign/core/Icon';
import {Badge} from '@astryxdesign/core/Badge';
import {Banner} from '@astryxdesign/core/Banner';
import {Divider} from '@astryxdesign/core/Divider';
import {TabList, Tab} from '@astryxdesign/core/TabList';
import {TextInput} from '@astryxdesign/core/TextInput';
import {TextArea} from '@astryxdesign/core/TextArea';
import {CheckboxInput} from '@astryxdesign/core/CheckboxInput';
import {ProgressBar} from '@astryxdesign/core/ProgressBar';
import {StatusDot} from '@astryxdesign/core/StatusDot';
import {EmptyState} from '@astryxdesign/core/EmptyState';
import {
  PencilIcon,
  TrashIcon,
  PlusIcon,
  DocumentTextIcon,
  CheckIcon,
  ChevronRightIcon,
  ChevronDownIcon,
  ArrowUturnLeftIcon,
} from '@heroicons/react/24/outline';
import {fgopetTheme} from './fgopetTheme';

// Marked pre-built so <Theme> omits runtime <style> tag injection (WebView2 CSP enforces style-src 'self').
const fgopetBuiltTheme = {
  ...fgopetTheme,
  __built: true,
} as typeof fgopetTheme;

type ColorMode = 'light' | 'dark';

interface TodoBridgeClient {
  available: boolean;
  request: <T = any>(type: string, payload?: Record<string, unknown>) => Promise<T>;
  ready: () => void;
  close: () => void;
}

interface TodoPeekItem {
  id: string;
  etag: string;
  title: string;
  reason: 'inProgress' | 'dueToday' | 'overdue' | 'addedToday' | string;
  totalSteps: number;
  completedSteps: number;
}

interface PeekSnapshot {
  revision: number;
  tasks: TodoPeekItem[];
}

interface TodoStepItem {
  id: string;
  title: string;
  order: number;
  isCompleted: boolean;
}

interface TodoWorkspaceItem {
  id: string;
  etag: string;
  title: string;
  description?: string | null;
  status: string;
  isProtected?: boolean;
  steps: TodoStepItem[];
}

type TabKey = 'active' | 'completed';

interface WorkspaceSnapshot {
  revision?: number;
  active: TodoWorkspaceItem[];
  completed: TodoWorkspaceItem[];
}

interface TodoBridgeEvent {
  type: string;
  revision?: number;
  kind?: string;
  itemId?: string;
}

declare global {
  interface Window {
    FgoPetTodoBridge?: {
      create: (
        prefix: string,
        onEvent: (message: TodoBridgeEvent) => void,
      ) => TodoBridgeClient;
    };
    MarginTodoI18n?: {
      t: (key: string, values?: Record<string, unknown>) => string;
    };
  }
}

const VIEW_NAMES: Record<TabKey, string> = {
  active: '待处理',
  completed: '已完成',
};

const EMPTY_WORKSPACE_SNAPSHOT: WorkspaceSnapshot = {
  active: [],
  completed: [],
};

function detectDocumentMode(): ColorMode {
  const docEl = document.documentElement;
  const schemeProp = docEl.style.getPropertyValue('--color-scheme').trim();
  const styleScheme = docEl.style.colorScheme.trim();
  // Do not read docEl.dataset.theme here: Astryx <Theme> writes data-theme onto <html> itself,
  // which would latch dark mode after the host removes --color-scheme.
  if (schemeProp === 'dark' || styleScheme === 'dark') {
    return 'dark';
  }
  return 'light';
}

function useHostColorMode(): ColorMode {
  const [mode, setMode] = useState<ColorMode>(() => detectDocumentMode());

  useEffect(() => {
    const sync = () => {
      const next = detectDocumentMode();
      setMode(prev => (prev === next ? prev : next));
    };
    sync();
    const observer = new MutationObserver(sync);
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['style'],
    });
    return () => observer.disconnect();
  }, []);

  return mode;
}

function useNativeInputSync(
  ref: React.RefObject<HTMLInputElement | HTMLTextAreaElement | null>,
  onSync: (value: string) => void,
  active = true,
) {
  const syncRef = useRef(onSync);
  syncRef.current = onSync;

  useEffect(() => {
    if (!active) return;
    const el = ref.current;
    if (!el) return;
    const handleNativeInput = () => {
      syncRef.current(el.value);
    };
    el.addEventListener('input', handleNativeInput);
    return () => el.removeEventListener('input', handleNativeInput);
  });
}

/* ── Todo Peek ─────────────────────────────────────────────────────────────── */

function TodoPeekApp() {
  const mode = useHostColorMode();
  const t = useCallback(
    (key: string, values?: Record<string, unknown>) =>
      window.MarginTodoI18n?.t(key, values) ?? key,
    [],
  );

  const [snapshot, setSnapshot] = useState<PeekSnapshot | null>(null);
  const [notice, setNotice] = useState<{text: string; error: boolean}>({
    text: '',
    error: false,
  });
  const [progressText, setProgressText] = useState('·');
  const [busyId, setBusyId] = useState<string | null>(null);
  const [confirmingId, setConfirmingId] = useState<string | null>(null);
  const [adding, setAdding] = useState(false);

  const clientRef = useRef<TodoBridgeClient | null>(null);
  const latestRevisionRef = useRef(-1);
  const closedRef = useRef(false);
  const titleInputRef = useRef<HTMLInputElement | null>(null);
  const confirmCancelRef = useRef<HTMLButtonElement | null>(null);

  const showStatus = useCallback((text: string, error = false) => {
    setNotice({text, error});
  }, []);

  const refresh = useCallback(async () => {
    const client = clientRef.current;
    if (!client) return;
    try {
      const next = await client.request<PeekSnapshot>('getPeekSnapshot');
      if (closedRef.current || next.revision < latestRevisionRef.current) return;
      latestRevisionRef.current = next.revision;
      setSnapshot(next);
      setProgressText(`· ${next.tasks.length}`);
      showStatus('');
    } catch {
      setSnapshot({revision: latestRevisionRef.current, tasks: []});
      showStatus(t('todo.readFailed'), true);
      setProgressText(t('todo.readFailed'));
    }
  }, [showStatus, t]);

  const refreshRef = useRef(refresh);
  refreshRef.current = refresh;

  useEffect(() => {
    const factory = window.FgoPetTodoBridge;
    if (!factory) return;
    const client = factory.create('todo', message => {
      if (
        message.type === 'todo.changed' &&
        (message.revision ?? -1) > latestRevisionRef.current
      ) {
        showStatus(t('todo.updated'));
        void refreshRef.current();
      }
    });
    clientRef.current = client;

    const handlePageHide = () => {
      closedRef.current = true;
    };
    window.addEventListener('pagehide', handlePageHide);

    if (!client.available) {
      showStatus(t('todo.openInApp'), true);
      return () => {
        window.removeEventListener('pagehide', handlePageHide);
      };
    }

    client.ready();
    void refreshRef.current();

    return () => {
      window.removeEventListener('pagehide', handlePageHide);
      client.close();
      clientRef.current = null;
    };
  }, [showStatus, t]);

  const handleOpenWorkspace = async () => {
    const client = clientRef.current;
    if (!client) return;
    try {
      await client.request('openWorkspace');
    } catch {
      showStatus(t('todo.workspaceUnavailable'), true);
    }
  };

  const handleToggleComplete = async (item: TodoPeekItem) => {
    const client = clientRef.current;
    if (!client) return;
    setBusyId(item.id);
    try {
      await client.request('setCompletion', {
        id: item.id,
        etag: item.etag,
        completed: true,
      });
      setConfirmingId(null);
      await refresh();
    } catch (error) {
      const msg = error instanceof Error ? error.message : '';
      if (msg === 'TODO_CONFIRM_INCOMPLETE_STEPS') {
        flushSync(() => setConfirmingId(item.id));
        confirmCancelRef.current?.focus();
      } else {
        showStatus(t('todo.completeFailed'), true);
      }
    } finally {
      setBusyId(null);
    }
  };

  const handleConfirmComplete = async (item: TodoPeekItem) => {
    const client = clientRef.current;
    if (!client) return;
    setBusyId(item.id);
    try {
      await client.request('setCompletion', {
        id: item.id,
        etag: item.etag,
        completed: true,
        confirmIncompleteSteps: true,
      });
      flushSync(() => setConfirmingId(null));
      await refresh();
    } catch {
      showStatus(t('todo.changed'), true);
      flushSync(() => setConfirmingId(null));
    } finally {
      setBusyId(null);
    }
  };

  const handleQuickAdd = async (event: FormEvent) => {
    event.preventDefault();
    const client = clientRef.current;
    if (!client) return;
    const inputEl = titleInputRef.current;
    const value = (inputEl?.value ?? '').trim();
    if (!value) {
      showStatus(t('todo.titleRequired'), true);
      inputEl?.focus();
      return;
    }
    setAdding(true);
    try {
      await client.request('quickAdd', {title: value});
      if (inputEl) inputEl.value = '';
      await refresh();
      inputEl?.focus();
    } catch {
      showStatus(t('todo.addFailed'), true);
    } finally {
      setAdding(false);
    }
  };

  const tasks = snapshot?.tasks ?? [];

  const reasonBadgeVariant = (reason: string) => {
    if (reason === 'overdue') return 'error' as const;
    if (reason === 'inProgress') return 'pink' as const;
    if (reason === 'dueToday') return 'orange' as const;
    return 'neutral' as const;
  };

  return (
    <Theme theme={fgopetBuiltTheme} mode={mode}>
      <main className="peek" aria-labelledby="heading">
        <header className="heading">
          <HStack gap={2} vAlign="center" hAlign="between" wrap="wrap">
            <HStack gap={1.5} vAlign="center">
              <Heading level={2} id="heading">
                {t('todo.today')}
              </Heading>
              <Text id="progress" type="supporting" hasTabularNumbers>
                {progressText}
              </Text>
            </HStack>
            <Badge variant="pink" label="Today ✦" />
          </HStack>
        </header>

        <div
          id="notice"
          className={notice.error ? 'notice error' : 'notice'}
          role="status"
          aria-live="polite"
          hidden={!notice.text}
        >
          {notice.text ? (
            <Banner
              status={notice.error ? 'error' : 'info'}
              title={notice.text}
              container="card"
            />
          ) : null}
        </div>

        <ul id="tasks" className="tasks" aria-label={t('todo.todayTasks')}>
          {snapshot && tasks.length === 0 ? (
            <li>
              <Card padding={3}>
                <EmptyState isCompact title={t('todo.empty')} />
              </Card>
            </li>
          ) : (
            tasks.map(item => (
              <li
                key={item.id}
                data-reason={item.reason}
                className="fgopet-rise"
              >
                <Card
                  padding={3}
                  elevation="low"
                  variant={item.reason === 'inProgress' ? 'pink' : 'default'}
                >
                  <VStack gap={1.5} className="fgopet-lift">
                    <HStack gap={2} vAlign="start">
                      <CheckboxInput
                        size="sm"
                        label={t('todo.complete', {title: item.title})}
                        isLabelHidden
                        value={false}
                        isDisabled={busyId === item.id}
                        onChange={() => void handleToggleComplete(item)}
                      />
                      <VStack gap={1} style={{flex: 1, minWidth: 0}}>
                        <button
                          type="button"
                          className="task-title"
                          onClick={() => void handleOpenWorkspace()}
                        >
                          <Text type="body" weight="semibold">
                            {item.title}
                          </Text>
                        </button>
                        <HStack gap={1} vAlign="center" wrap="wrap">
                          <span className="task-reason">
                            <Badge
                              variant={reasonBadgeVariant(item.reason)}
                              label={t(`todo.reason.${item.reason}`)}
                            />
                          </span>
                          {item.totalSteps ? (
                            <span className="task-meta">
                              <Badge
                                variant="purple"
                                label={t('todo.steps', {
                                  completed: item.completedSteps,
                                  total: item.totalSteps,
                                })}
                              />
                            </span>
                          ) : null}
                        </HStack>
                      </VStack>
                    </HStack>

                    {confirmingId === item.id ? (
                      <div
                        className="confirmation"
                        role="group"
                        aria-label={t('todo.confirm', {title: item.title})}
                        onKeyDown={event => {
                          if (event.key === 'Escape') {
                            event.preventDefault();
                            flushSync(() => setConfirmingId(null));
                          }
                        }}
                      >
                        <Text type="supporting">{t('todo.incomplete')}</Text>
                        <Button
                          {...({ref: confirmCancelRef} as any)}
                          size="sm"
                          variant="secondary"
                          label={t('todo.cancel')}
                          onClick={() =>
                            flushSync(() => setConfirmingId(null))
                          }
                        />
                        <Button
                          size="sm"
                          variant="primary"
                          label={t('todo.completeAnyway')}
                          isDisabled={busyId === item.id}
                          onClick={() => void handleConfirmComplete(item)}
                        />
                      </div>
                    ) : null}
                  </VStack>
                </Card>
              </li>
            ))
          )}
        </ul>

        <form id="quick-add" className="quick-add" onSubmit={handleQuickAdd}>
          <label htmlFor="title" className="visually-hidden">
            {t('todo.remember')}
          </label>
          <div className="input-row">
            <input
              id="title"
              ref={titleInputRef}
              name="title"
              maxLength={500}
              autoComplete="off"
              placeholder={t('todo.remember')}
            />
            <span className="peek-add-slot">
              <Button
                type="submit"
                size="sm"
                variant="primary"
                label={t('todo.add')}
                isDisabled={adding}
              />
            </span>
          </div>
        </form>

        <Button
          {...({id: 'manage-all'} as any)}
          variant="ghost"
          size="sm"
          width="100%"
          label={`${t('todo.viewAll')} ›`}
          onClick={() => void handleOpenWorkspace()}
        />
      </main>
    </Theme>
  );
}

/* ── Todo Workspace ────────────────────────────────────────────────────────── */

function TodoWorkspaceApp() {
  const mode = useHostColorMode();
  const isWide = useMediaQuery('(min-width: 720px)');

  const [snapshot, setSnapshot] = useState<WorkspaceSnapshot>(
    EMPTY_WORKSPACE_SNAPSHOT,
  );
  const [tab, setTab] = useState<TabKey>('active');
  const [expandedId, setExpandedId] = useState<string | null>(null);
  const [focusedItemId, setFocusedItemId] = useState<string | null>(null);
  const [mobileStage, setMobileStage] = useState<'navigation' | 'list' | 'detail'>(
    'list',
  );
  const [searchQuery, setSearchQuery] = useState('');
  const [newTitle, setNewTitle] = useState('');
  const [newDesc, setNewDesc] = useState('');
  const [showNewDesc, setShowNewDesc] = useState(false);
  const [creating, setCreating] = useState(false);

  const [draft, setDraft] = useState<{
    id: string;
    etag: string;
    title: string;
    description: string;
  } | null>(null);
  const [stepDraft, setStepDraft] = useState<{
    taskId: string;
    stepId: string;
    etag: string;
    title: string;
  } | null>(null);
  const [newStepTitle, setNewStepTitle] = useState('');
  const [addingStep, setAddingStep] = useState(false);
  const [savingStep, setSavingStep] = useState(false);

  const [confirmingDeleteStepId, setConfirmingDeleteStepId] = useState<
    string | null
  >(null);
  const [confirmingDeleteTaskId, setConfirmingDeleteTaskId] = useState<
    string | null
  >(null);
  const [confirmingCompleteTaskId, setConfirmingCompleteTaskId] = useState<
    string | null
  >(null);

  const [undoToken, setUndoToken] = useState<string | null>(null);
  const [undoBusy, setUndoBusy] = useState(false);
  const [notice, setNotice] = useState<{text: string; error: boolean}>({
    text: '正在读取待办…',
    error: false,
  });

  const clientRef = useRef<TodoBridgeClient | null>(null);
  const latestRevisionRef = useRef(-1);
  const closedRef = useRef(false);
  const undoTimerRef = useRef<number | null>(null);
  const composingRef = useRef(false);
  const refreshAfterCompositionRef = useRef(false);
  const refreshRequestRef = useRef(0);

  const snapshotRef = useRef(snapshot);
  snapshotRef.current = snapshot;
  const focusedItemIdRef = useRef(focusedItemId);
  focusedItemIdRef.current = focusedItemId;
  const draftRef = useRef(draft);
  draftRef.current = draft;
  const stepDraftRef = useRef(stepDraft);
  stepDraftRef.current = stepDraft;

  const newTitleInputRef = useRef<HTMLInputElement | null>(null);
  const newDescInputRef = useRef<HTMLTextAreaElement | null>(null);
  const taskEditTitleRef = useRef<HTMLInputElement | null>(null);
  const taskEditDescRef = useRef<HTMLTextAreaElement | null>(null);
  const stepEditInputRef = useRef<HTMLInputElement | null>(null);
  const newStepInputRef = useRef<HTMLInputElement | null>(null);

  useLayoutEffect(() => {
    document.body.dataset.mobileStage = mobileStage;
  }, [mobileStage]);

  useNativeInputSync(newTitleInputRef, setNewTitle);
  useNativeInputSync(newDescInputRef, setNewDesc);
  useNativeInputSync(
    taskEditTitleRef,
    val => setDraft(prev => (prev ? {...prev, title: val} : prev)),
    draft !== null,
  );
  useNativeInputSync(
    taskEditDescRef,
    val => setDraft(prev => (prev ? {...prev, description: val} : prev)),
    draft !== null,
  );
  useNativeInputSync(
    stepEditInputRef,
    val => setStepDraft(prev => (prev ? {...prev, title: val} : prev)),
    stepDraft !== null,
  );
  useNativeInputSync(newStepInputRef, setNewStepTitle, expandedId !== null);

  const showStatus = useCallback((text: string, error = false) => {
    setNotice({text, error});
  }, []);

  const offerUndo = useCallback((token: string) => {
    if (undoTimerRef.current !== null) window.clearTimeout(undoTimerRef.current);
    setUndoToken(token);
    setUndoBusy(false);
    undoTimerRef.current = window.setTimeout(() => {
      setUndoToken(null);
      undoTimerRef.current = null;
    }, 8000);
  }, []);

  const refresh = useCallback(async () => {
    if (composingRef.current) {
      refreshAfterCompositionRef.current = true;
      return;
    }
    const client = clientRef.current;
    if (!client) return;
    const requestNumber = ++refreshRequestRef.current;
    try {
      const next = await client.request<WorkspaceSnapshot & {revision: number}>(
        'queryTasks',
      );
      if (
        closedRef.current ||
        requestNumber !== refreshRequestRef.current ||
        next.revision < latestRevisionRef.current
      ) {
        return;
      }
      latestRevisionRef.current = next.revision;
      const nextSnapshot: WorkspaceSnapshot = {
        revision: next.revision,
        active: next.active,
        completed: next.completed,
      };
      const focused = focusedItemIdRef.current;
      let nextTabOverride: TabKey | null = null;
      if (focused) {
        const target = [...nextSnapshot.active, ...nextSnapshot.completed].find(
          item => item.id === focused,
        );
        if (target) {
          nextTabOverride = target.status === 'completed' ? 'completed' : 'active';
        }
      }
      flushSync(() => {
        setSnapshot(nextSnapshot);
        if (nextTabOverride) {
          setTab(nextTabOverride);
          document.body.dataset.mobileStage = 'detail';
          setMobileStage('detail');
        }
      });
      if (focused) {
        document
          .querySelector(`[data-id="${CSS.escape(focused)}"]`)
          ?.scrollIntoView({block: 'nearest'});
      }
      if (!draftRef.current && !stepDraftRef.current) {
        showStatus('');
      }
    } catch {
      if (requestNumber !== refreshRequestRef.current) return;
      setSnapshot(EMPTY_WORKSPACE_SNAPSHOT);
      latestRevisionRef.current = -1;
      showStatus('待办读取失败，请关闭后重试；旧列表已清空。', true);
    }
  }, [showStatus]);

  const refreshRef = useRef(refresh);
  refreshRef.current = refresh;

  const endComposition = useCallback(() => {
    composingRef.current = false;
    if (refreshAfterCompositionRef.current) {
      refreshAfterCompositionRef.current = false;
      void refreshRef.current();
    }
  }, []);

  useEffect(() => {
    const factory = window.FgoPetTodoBridge;
    if (!factory) return;
    const client = factory.create('workspace', message => {
      if (message.type === 'todo.changed') {
        if ((message.revision ?? -1) > latestRevisionRef.current) {
          void refreshRef.current();
        }
      } else if (message.type === 'workspace.navigate') {
        if (message.itemId) {
          const itemId = message.itemId;
          const all = [
            ...snapshotRef.current.active,
            ...snapshotRef.current.completed,
          ];
          const target = all.find(item => item.id === itemId);
          flushSync(() => {
            setFocusedItemId(itemId);
            setExpandedId(itemId);
            if (target) {
              setTab(target.status === 'completed' ? 'completed' : 'active');
              document.body.dataset.mobileStage = 'detail';
              setMobileStage('detail');
            }
          });
          document
            .querySelector(`[data-id="${CSS.escape(itemId)}"]`)
            ?.scrollIntoView({block: 'nearest'});
        } else if (message.kind === 'NewItem') {
          flushSync(() => {
            setTab('active');
            document.body.dataset.mobileStage = 'list';
            setMobileStage('list');
          });
          newTitleInputRef.current?.focus();
        }
      }
    });
    clientRef.current = client;

    const handlePageHide = () => {
      closedRef.current = true;
      if (undoTimerRef.current !== null) {
        window.clearTimeout(undoTimerRef.current);
      }
    };
    window.addEventListener('pagehide', handlePageHide);

    if (!client.available) {
      showStatus('此页面需要在 FGO Pet 中打开。', true);
      return () => {
        window.removeEventListener('pagehide', handlePageHide);
      };
    }

    client.ready();
    void refreshRef.current();

    return () => {
      window.removeEventListener('pagehide', handlePageHide);
      if (undoTimerRef.current !== null) {
        window.clearTimeout(undoTimerRef.current);
      }
      client.close();
      clientRef.current = null;
    };
  }, [showStatus]);

  const orderedSteps = (steps: TodoStepItem[]) =>
    steps.map((step, index) => ({
      id: step.id,
      title: step.title,
      order: index,
      isCompleted: step.isCompleted,
    }));

  const saveSteps = async (
    item: TodoWorkspaceItem,
    steps: TodoStepItem[],
    etag = item.etag,
    onSuccess?: () => void,
  ) => {
    const client = clientRef.current;
    if (!client) return;
    try {
      await client.request('updateTask', {
        id: item.id,
        etag,
        title: item.title,
        description: item.description,
        steps: orderedSteps(steps),
      });
      onSuccess?.();
      await refresh();
    } catch {
      showStatus('步骤保存失败，任务可能已变化；当前输入已保留。', true);
    }
  };

  const handleToggleStep = async (
    item: TodoWorkspaceItem,
    stepId: string,
    checked: boolean,
  ) => {
    await saveSteps(
      item,
      item.steps.map(current =>
        current.id === stepId ? {...current, isCompleted: checked} : current,
      ),
    );
  };

  const handleDeleteStep = async (item: TodoWorkspaceItem, stepId: string) => {
    await saveSteps(
      item,
      item.steps.filter(current => current.id !== stepId),
      item.etag,
      () => flushSync(() => setConfirmingDeleteStepId(null)),
    );
  };

  const handleAddStep = async (event: FormEvent, item: TodoWorkspaceItem) => {
    event.preventDefault();
    const inputEl = newStepInputRef.current;
    const raw = inputEl?.value ?? newStepTitle;
    const stepTitle = raw.trim();
    if (!stepTitle) {
      showStatus('请输入步骤名称。', true);
      inputEl?.focus();
      return;
    }
    setAddingStep(true);
    const id = `step-${crypto.randomUUID().replaceAll('-', '')}`;
    try {
      await saveSteps(
        item,
        [
          ...item.steps,
          {id, title: stepTitle, order: item.steps.length, isCompleted: false},
        ],
        item.etag,
        () => {
          if (inputEl) inputEl.value = '';
          setNewStepTitle('');
        },
      );
    } finally {
      setAddingStep(false);
    }
  };

  const handleSaveStepEdit = async (
    event: FormEvent,
    item: TodoWorkspaceItem,
    step: TodoStepItem,
  ) => {
    event.preventDefault();
    if (!stepDraft) return;
    const nextTitle = stepEditInputRef.current?.value ?? stepDraft.title;
    if (!nextTitle.trim()) {
      showStatus('请输入步骤名称；草稿已保留。', true);
      return;
    }
    setSavingStep(true);
    try {
      await saveSteps(
        item,
        item.steps.map(current =>
          current.id === step.id ? {...current, title: nextTitle} : current,
        ),
        stepDraft.etag,
        () => flushSync(() => setStepDraft(null)),
      );
    } finally {
      setSavingStep(false);
    }
  };

  const handleCreateTask = async (event: FormEvent) => {
    event.preventDefault();
    const client = clientRef.current;
    if (!client) return;
    const titleEl = newTitleInputRef.current;
    const descEl = newDescInputRef.current;
    const titleVal = (titleEl?.value ?? newTitle).trim();
    const descVal = descEl?.value ?? newDesc;
    if (!titleVal) {
      showStatus('请输入标题；草稿已保留。', true);
      titleEl?.focus();
      return;
    }
    setCreating(true);
    try {
      const created = await client.request<{id: string}>('createTask', {
        title: titleVal,
        description: descVal,
      });
      if (titleEl) titleEl.value = '';
      if (descEl) descEl.value = '';
      flushSync(() => {
        setNewTitle('');
        setNewDesc('');
        setShowNewDesc(false);
        setExpandedId(created.id);
        setTab('active');
        document.body.dataset.mobileStage = 'detail';
        setMobileStage('detail');
      });
      await refresh();
      const headingBtn = document.querySelector<HTMLButtonElement>(
        `[data-id="${CSS.escape(created.id)}"] .task-heading button`,
      );
      headingBtn?.focus();
    } catch {
      showStatus('新增失败，输入已保留。', true);
    } finally {
      setCreating(false);
    }
  };

  const handleSaveTaskEdit = async (
    event: FormEvent,
    item: TodoWorkspaceItem,
  ) => {
    event.preventDefault();
    const client = clientRef.current;
    if (!client || !draft) return;
    const titleVal = taskEditTitleRef.current?.value ?? draft.title;
    const descVal = taskEditDescRef.current?.value ?? draft.description;
    if (!titleVal.trim()) {
      showStatus('请输入标题；草稿已保留。', true);
      taskEditTitleRef.current?.focus();
      return;
    }
    flushSync(() => {
      setDraft(prev =>
        prev ? {...prev, title: titleVal, description: descVal} : prev,
      );
    });
    try {
      await client.request('updateTask', {
        id: item.id,
        etag: draft.etag,
        title: titleVal,
        description: descVal,
      });
      flushSync(() => setDraft(null));
      showStatus('已保存');
      await refresh();
    } catch {
      showStatus('保存失败，草稿已保留；任务可能已变化。', true);
    }
  };

  const handleDeleteTask = async (item: TodoWorkspaceItem) => {
    const client = clientRef.current;
    if (!client) return;
    try {
      await client.request('deleteTask', {id: item.id, etag: item.etag});
      flushSync(() => setConfirmingDeleteTaskId(null));
      await refresh();
    } catch {
      showStatus('删除失败，任务可能已变化。', true);
      flushSync(() => setConfirmingDeleteTaskId(null));
    }
  };

  const handleSetCompletion = async (
    item: TodoWorkspaceItem,
    completed: boolean,
    confirmed = false,
  ) => {
    const client = clientRef.current;
    if (!client) return;
    try {
      const result = await client.request<{undoToken?: string}>(
        'setCompletion',
        {
          id: item.id,
          etag: item.etag,
          completed,
          confirmIncompleteSteps: confirmed,
        },
      );
      flushSync(() => setConfirmingCompleteTaskId(null));
      showStatus(completed ? '已完成' : '已恢复');
      if (completed && result.undoToken) offerUndo(result.undoToken);
      await refresh();
    } catch (error) {
      const msg = error instanceof Error ? error.message : '';
      if (completed && !confirmed && msg === 'TODO_CONFIRM_INCOMPLETE_STEPS') {
        flushSync(() => setConfirmingCompleteTaskId(item.id));
      } else {
        showStatus('操作失败，任务可能已变化；请刷新后核对。', true);
      }
    }
  };

  const handleUndo = async () => {
    const client = clientRef.current;
    if (!client || !undoToken) return;
    setUndoBusy(true);
    try {
      await client.request('undoCompletion', {undoToken});
      if (undoTimerRef.current !== null) {
        window.clearTimeout(undoTimerRef.current);
        undoTimerRef.current = null;
      }
      flushSync(() => setUndoToken(null));
      await refresh();
    } catch {
      showStatus('无法撤销：任务可能已变化或 8 秒期限已过。', true);
      setUndoToken(null);
    } finally {
      setUndoBusy(false);
    }
  };

  const term = searchQuery.trim().toLocaleLowerCase();
  const visibleItems = snapshot[tab].filter(
    item =>
      !term ||
      [
        item.title,
        item.description ?? '',
        ...item.steps.map(step => step.title),
      ].some(value => value.toLocaleLowerCase().includes(term)),
  );

  useLayoutEffect(() => {
    if (
      mobileStage === 'detail' &&
      !visibleItems.some(item => item.id === expandedId)
    ) {
      document.body.dataset.mobileStage = 'list';
      setMobileStage('list');
    }
  }, [mobileStage, visibleItems, expandedId]);

  const handleToggleExpand = (itemId: string) => {
    const nextExpanded = expandedId === itemId ? null : itemId;
    const nextStage = nextExpanded ? 'detail' : 'list';
    flushSync(() => {
      document.body.dataset.mobileStage = nextStage;
      setExpandedId(nextExpanded);
      setMobileStage(nextStage);
    });
    document
      .querySelector<HTMLButtonElement>(
        `[data-id="${CSS.escape(itemId)}"] .task-heading button`,
      )
      ?.focus();
  };

  const expandedItem =
    visibleItems.find(item => item.id === expandedId) ?? null;

  const renderTaskDetail = (
    item: TodoWorkspaceItem,
    showStandaloneHeader: boolean,
  ) => {
    const editable =
      item.status !== 'completed' && !item.isProtected && !draft;
    const doneSteps = item.steps.filter(step => step.isCompleted).length;

    return (
      <div className="detail-surface">
        <VStack gap={4}>
          {showStandaloneHeader ? (
            <HStack gap={3} vAlign="start" hAlign="between" wrap="wrap">
              <VStack gap={1} style={{flex: 1, minWidth: 0}}>
                <HStack gap={2} vAlign="center">
                  <StatusDot
                    variant={
                      item.status === 'completed' ? 'success' : 'accent'
                    }
                    label={item.status === 'completed' ? '已完成' : '进行中'}
                  />
                  <Text type="supporting" color="secondary">
                    {item.status === 'completed' ? '已完成' : '进行中'}
                  </Text>
                </HStack>
                <Heading level={2}>{item.title}</Heading>
              </VStack>
            </HStack>
          ) : null}

          {item.description && draft?.id !== item.id ? (
            <p className="task-description">
              <Text type="body" color="secondary">
                {item.description}
              </Text>
            </p>
          ) : null}

          {draft?.id === item.id ? (
            <form
              className="task-editor"
              onSubmit={e => void handleSaveTaskEdit(e, item)}
            >
              <VStack gap={3}>
                <TextInput
                  {...({
                    maxLength: 500,
                    onCompositionStart: () => {
                      composingRef.current = true;
                    },
                    onCompositionEnd: endComposition,
                  } as any)}
                  ref={taskEditTitleRef}
                  label="标题"
                  size="sm"
                  width="100%"
                  value={draft.title}
                  onChange={val =>
                    setDraft(prev => (prev ? {...prev, title: val} : prev))
                  }
                  onKeyDown={event => {
                    if (event.key === 'Escape') {
                      event.preventDefault();
                      flushSync(() => setDraft(null));
                    }
                  }}
                />
                <TextArea
                  ref={taskEditDescRef}
                  label="备注"
                  rows={3}
                  maxLength={4000}
                  width="100%"
                  value={draft.description}
                  onChange={val =>
                    setDraft(prev =>
                      prev ? {...prev, description: val} : prev,
                    )
                  }
                />
                <div className="task-actions">
                  <Button
                    type="submit"
                    size="sm"
                    variant="primary"
                    label="保存"
                  />
                  <Button
                    type="button"
                    size="sm"
                    variant="ghost"
                    label="取消"
                    onClick={() => flushSync(() => setDraft(null))}
                  />
                </div>
              </VStack>
            </form>
          ) : (
            <div className="task-actions">
              {item.status === 'completed' ? (
                <Button
                  size="sm"
                  variant="secondary"
                  icon={<Icon icon={ArrowUturnLeftIcon} size="sm" />}
                  label="恢复"
                  onClick={() => void handleSetCompletion(item, false)}
                />
              ) : (
                <>
                  <Button
                    size="sm"
                    variant="primary"
                    icon={<Icon icon={CheckIcon} size="sm" />}
                    label="完成"
                    isDisabled={Boolean(item.isProtected)}
                    onClick={() => void handleSetCompletion(item, true)}
                  />
                  <Button
                    size="sm"
                    variant="secondary"
                    icon={<Icon icon={PencilIcon} size="sm" />}
                    label="编辑"
                    isDisabled={Boolean(item.isProtected)}
                    onClick={() => {
                      flushSync(() =>
                        setDraft({
                          id: item.id,
                          etag: item.etag,
                          title: item.title,
                          description: item.description ?? '',
                        }),
                      );
                      taskEditTitleRef.current?.focus();
                    }}
                  />
                </>
              )}
              <Button
                size="sm"
                variant="destructive"
                icon={<Icon icon={TrashIcon} size="sm" />}
                label="删除"
                isDisabled={Boolean(item.isProtected)}
                onClick={() =>
                  flushSync(() => setConfirmingDeleteTaskId(item.id))
                }
              />
            </div>
          )}

          {confirmingDeleteTaskId === item.id ? (
            <Section variant="muted" padding={3}>
              <div
                className="inline-confirmation"
                role="group"
                aria-label={`删除 ${item.title}`}
                onKeyDown={event => {
                  if (event.key === 'Escape') {
                    event.preventDefault();
                    flushSync(() => setConfirmingDeleteTaskId(null));
                  }
                }}
              >
                <Text type="supporting">{`确定删除“${item.title}”？`}</Text>
                <Button
                  size="sm"
                  variant="ghost"
                  label="取消"
                  onClick={() =>
                    flushSync(() => setConfirmingDeleteTaskId(null))
                  }
                />
                <Button
                  size="sm"
                  variant="destructive"
                  label="删除"
                  onClick={() => void handleDeleteTask(item)}
                />
              </div>
            </Section>
          ) : null}

          {confirmingCompleteTaskId === item.id ? (
            <Section variant="muted" padding={3}>
              <div className="inline-confirmation">
                <Text type="supporting">还有未完成的步骤，仍要完成吗？</Text>
                <Button
                  size="sm"
                  variant="ghost"
                  label="取消"
                  onClick={() =>
                    flushSync(() => setConfirmingCompleteTaskId(null))
                  }
                />
                <Button
                  size="sm"
                  variant="primary"
                  label="仍要完成"
                  onClick={() => void handleSetCompletion(item, true, true)}
                />
              </div>
            </Section>
          ) : null}

          {item.steps.length > 0 || (editable && item.steps.length < 20) ? (
            <>
              <Divider variant="subtle" />
              <VStack gap={3}>
                <VStack gap={1.5}>
                  <HStack gap={2} vAlign="center" hAlign="between">
                    <Text type="supporting" weight="semibold" color="secondary">
                      子步骤
                    </Text>
                    {item.steps.length > 0 ? (
                      <Text
                        type="supporting"
                        color="secondary"
                        hasTabularNumbers
                      >
                        {`${doneSteps} / ${item.steps.length} 已完成`}
                      </Text>
                    ) : null}
                  </HStack>
                  {item.steps.length > 0 ? (
                    <ProgressBar
                      label="子步骤进度"
                      isLabelHidden
                      value={(doneSteps / item.steps.length) * 100}
                      variant="success"
                    />
                  ) : null}
                </VStack>

                {item.steps.length > 0 ? (
                  <List
                    density="balanced"
                    hasDividers
                    edge="flush"
                    className="step-list"
                  >
                    {item.steps.map(step => {
                      const isEditingStep =
                        stepDraft?.taskId === item.id &&
                        stepDraft.stepId === step.id;

                      if (isEditingStep) {
                        return (
                          <li
                            key={step.id}
                            data-step-id={step.id}
                            className="step-editing-row"
                          >
                            <form
                              className="step-editor"
                              onSubmit={e =>
                                void handleSaveStepEdit(e, item, step)
                              }
                            >
                              <HStack gap={2} vAlign="center">
                                <div style={{flex: 1, minWidth: 0}}>
                                  <TextInput
                                    {...({maxLength: 200} as any)}
                                    ref={stepEditInputRef}
                                    label="步骤名称"
                                    isLabelHidden
                                    size="sm"
                                    width="100%"
                                    value={stepDraft.title}
                                    onChange={val =>
                                      setStepDraft(prev =>
                                        prev ? {...prev, title: val} : prev,
                                      )
                                    }
                                    onKeyDown={event => {
                                      if (event.key === 'Escape') {
                                        event.preventDefault();
                                        flushSync(() => setStepDraft(null));
                                      }
                                    }}
                                  />
                                </div>
                                <Button
                                  type="submit"
                                  size="sm"
                                  variant="primary"
                                  label="保存"
                                  isDisabled={savingStep}
                                />
                                <Button
                                  type="button"
                                  size="sm"
                                  variant="ghost"
                                  label="取消"
                                  onClick={() =>
                                    flushSync(() => setStepDraft(null))
                                  }
                                />
                              </HStack>
                            </form>
                          </li>
                        );
                      }

                      return (
                        <ListItem
                          key={step.id}
                          {...({'data-step-id': step.id} as any)}
                          align="center"
                          startContent={
                            <CheckboxInput
                              size="sm"
                              label={step.title}
                              isLabelHidden
                              value={step.isCompleted}
                              isDisabled={!editable}
                              onChange={checked =>
                                void handleToggleStep(item, step.id, checked)
                              }
                            />
                          }
                          label={
                            <Text
                              type="body"
                              color={step.isCompleted ? 'secondary' : 'primary'}
                              className={
                                step.isCompleted
                                  ? 'step-label is-done'
                                  : 'step-label'
                              }
                            >
                              {step.title}
                            </Text>
                          }
                          endContent={
                            editable ? (
                              <span
                                className="step-actions"
                                role="toolbar"
                                aria-label="步骤操作"
                              >
                                {confirmingDeleteStepId === step.id ? (
                                  <>
                                    <Button
                                      size="sm"
                                      variant="ghost"
                                      label="取消"
                                      onClick={() =>
                                        flushSync(() =>
                                          setConfirmingDeleteStepId(null),
                                        )
                                      }
                                    />
                                    <Button
                                      size="sm"
                                      variant="destructive"
                                      label="确认删除"
                                      onClick={() =>
                                        void handleDeleteStep(item, step.id)
                                      }
                                    />
                                  </>
                                ) : (
                                  <>
                                    <IconButton
                                      size="sm"
                                      variant="ghost"
                                      label="编辑步骤"
                                      {...({title: '编辑步骤'} as any)}
                                      icon={<Icon icon={PencilIcon} size="sm" />}
                                      onClick={() => {
                                        flushSync(() =>
                                          setStepDraft({
                                            taskId: item.id,
                                            stepId: step.id,
                                            etag: item.etag,
                                            title: step.title,
                                          }),
                                        );
                                        stepEditInputRef.current?.focus();
                                      }}
                                    />
                                    <IconButton
                                      size="sm"
                                      variant="ghost"
                                      label="删除步骤"
                                      {...({title: '删除步骤'} as any)}
                                      icon={<Icon icon={TrashIcon} size="sm" />}
                                      onClick={() =>
                                        flushSync(() =>
                                          setConfirmingDeleteStepId(step.id),
                                        )
                                      }
                                    />
                                  </>
                                )}
                              </span>
                            ) : undefined
                          }
                        />
                      );
                    })}
                  </List>
                ) : null}

                {editable && item.steps.length < 20 && !stepDraft ? (
                  <form
                    className="step-editor step-add-form"
                    onSubmit={e => void handleAddStep(e, item)}
                  >
                    <HStack gap={2} vAlign="center">
                      <div style={{flex: 1, minWidth: 0}}>
                        <TextInput
                          {...({maxLength: 200} as any)}
                          ref={newStepInputRef}
                          label="新增步骤"
                          isLabelHidden
                          placeholder="添加下一步骤…"
                          size="sm"
                          width="100%"
                          value={newStepTitle}
                          onChange={setNewStepTitle}
                        />
                      </div>
                      <Button
                        type="submit"
                        size="sm"
                        variant="secondary"
                        icon={<Icon icon={PlusIcon} size="sm" />}
                        label="添加"
                        isDisabled={addingStep}
                      />
                    </HStack>
                  </form>
                ) : null}
              </VStack>
            </>
          ) : null}
        </VStack>
      </div>
    );
  };

  const masterListRegion = (
    <VStack gap={3}>
      <div className="workspace-search">
        <TextInput
          {...({id: 'task-search'} as any)}
          type="search"
          size="sm"
          label="搜索待办"
          isLabelHidden
          placeholder="搜索标题、备注或步骤…"
          hasClear
          value={searchQuery}
          onChange={setSearchQuery}
          width="100%"
        />
      </div>

      <form
        id="new-task"
        className="workspace-new"
        hidden={tab === 'completed'}
        onSubmit={handleCreateTask}
      >
        <VStack gap={2}>
          <HStack gap={1.5} vAlign="center">
            <div style={{flex: 1, minWidth: 0}}>
              <TextInput
                {...({id: 'new-title', maxLength: 500} as any)}
                ref={newTitleInputRef}
                label="待办标题"
                isLabelHidden
                size="sm"
                placeholder="写下要做的事…"
                value={newTitle}
                onChange={setNewTitle}
                width="100%"
              />
            </div>
            <IconButton
              size="sm"
              variant={showNewDesc ? 'secondary' : 'ghost'}
              label="添加备注"
              {...({
                title: '添加备注',
                'aria-expanded': String(showNewDesc),
              } as any)}
              icon={<Icon icon={DocumentTextIcon} size="sm" />}
              onClick={() => setShowNewDesc(prev => !prev)}
            />
            <Button
              type="submit"
              variant="primary"
              size="sm"
              label="新增"
              isDisabled={creating}
            />
          </HStack>
          <div hidden={!showNewDesc}>
            <TextArea
              {...({id: 'new-description'} as any)}
              ref={newDescInputRef}
              label="备注（可选）"
              isLabelHidden
              placeholder="补充说明（可选）…"
              rows={2}
              maxLength={4000}
              value={newDesc}
              onChange={setNewDesc}
              width="100%"
            />
          </div>
        </VStack>
      </form>

      <Divider variant="subtle" />

      <ul
        id="workspace-tasks"
        className="workspace-tasks"
        aria-label="待办列表"
      >
        {visibleItems.length === 0 ? (
          <li className="empty-state">
            <EmptyState
              isCompact
              title={
                term
                  ? '没有匹配的待办。'
                  : tab === 'completed'
                    ? '还没有已完成的待办。'
                    : '这里还没有待办。'
              }
              description="在上方输入标题即可快速添加。"
            />
          </li>
        ) : (
          visibleItems.map(item => {
            const isExpanded = expandedId === item.id;
            const isHighlighted = focusedItemId === item.id;
            const doneCount = item.steps.filter(step => step.isCompleted).length;

            return (
              <li
                key={item.id}
                data-id={item.id}
                className={[
                  isExpanded ? 'is-expanded' : '',
                  isHighlighted ? 'is-highlighted' : '',
                ]
                  .filter(Boolean)
                  .join(' ')}
              >
                <div
                  className={isWide ? 'task-heading is-wide-row' : 'task-heading'}
                  onClick={
                    isWide ? () => handleToggleExpand(item.id) : undefined
                  }
                >
                  <HStack gap={2} vAlign="center" hAlign="between">
                    <HStack gap={2} vAlign="center" style={{flex: 1, minWidth: 0}}>
                      <StatusDot
                        variant={
                          item.status === 'completed' ? 'success' : 'accent'
                        }
                        label={item.status === 'completed' ? '已完成' : '进行中'}
                      />
                      <VStack gap={0.5} style={{flex: 1, minWidth: 0}}>
                        <Text
                          type="body"
                          weight={isExpanded ? 'semibold' : 'normal'}
                          className="task-row-title"
                        >
                          {item.title}
                        </Text>
                        {item.steps.length > 0 ? (
                          <Text
                            type="supporting"
                            color="secondary"
                            hasTabularNumbers
                          >
                            {`${doneCount}/${item.steps.length} 步`}
                          </Text>
                        ) : null}
                      </VStack>
                    </HStack>
                    <Button
                      size="sm"
                      variant={isExpanded ? 'secondary' : 'ghost'}
                      icon={
                        <Icon
                          icon={
                            isWide
                              ? ChevronRightIcon
                              : isExpanded
                                ? ChevronDownIcon
                                : ChevronRightIcon
                          }
                          size="sm"
                        />
                      }
                      iconPosition="end"
                      label={
                        isWide
                          ? isExpanded
                            ? '已选'
                            : '查看'
                          : isExpanded
                            ? '收起'
                            : '详情'
                      }
                      {...({'aria-expanded': String(isExpanded)} as any)}
                      onClick={event => {
                        event.stopPropagation();
                        handleToggleExpand(item.id);
                      }}
                    />
                  </HStack>
                </div>

                {!isWide && isExpanded ? (
                  <div className="narrow-detail-panel">
                    {renderTaskDetail(item, false)}
                  </div>
                ) : null}
              </li>
            );
          })
        )}
      </ul>
    </VStack>
  );

  const feedbackBanners = (
    <>
      <div
        id="notice"
        className={notice.error ? 'notice error' : 'notice'}
        role="status"
        aria-live="polite"
        hidden={!notice.text}
      >
        {notice.text ? (
          <Banner
            status={notice.error ? 'error' : 'info'}
            title={notice.text}
            container="card"
          />
        ) : null}
      </div>

      <div id="undo-zone" role="status" aria-live="polite" hidden={!undoToken}>
        {undoToken ? (
          <Section variant="muted" padding={3}>
            <HStack gap={2} vAlign="center" hAlign="between">
              <HStack gap={2} vAlign="center">
                <StatusDot variant="success" label="已完成" />
                <Text type="body">已完成任务。</Text>
              </HStack>
              <Button
                size="sm"
                variant="secondary"
                label="撤销完成"
                isDisabled={undoBusy}
                onClick={() => void handleUndo()}
              />
            </HStack>
          </Section>
        ) : null}
      </div>
    </>
  );

  return (
    <Theme theme={fgopetBuiltTheme} mode={mode}>
      <main
        className={isWide ? 'workspace is-wide' : 'workspace is-narrow'}
        aria-labelledby="workspace-heading"
      >
        <Layout
          height={isWide ? 'fill' : 'auto'}
          contentWidth={isWide ? 1120 : 680}
          header={
            <LayoutHeader padding={isWide ? 4 : 3} hasDivider>
              <VStack gap={2}>
                <HStack gap={2} vAlign="center" wrap="wrap">
                  <Heading level={2} id="workspace-heading">
                    待办工作区
                  </Heading>
                  <Text
                    id="summary"
                    type="supporting"
                    color="secondary"
                    hasTabularNumbers
                  >
                    {`${snapshot.active.length} 项进行中 · ${snapshot.completed.length} 项已完成`}
                  </Text>
                </HStack>

                <div className="workspace-tabs">
                  <TabList
                    value={tab}
                    onChange={key => {
                      flushSync(() => {
                        document.body.dataset.mobileStage = 'list';
                        setFocusedItemId(null);
                        setTab(key as TabKey);
                        setMobileStage('list');
                      });
                    }}
                    size="sm"
                  >
                    <Tab
                      {...({id: 'active-tab'} as any)}
                      value="active"
                      label="待处理"
                      endContent={
                        <Badge
                          variant={tab === 'active' ? 'pink' : 'neutral'}
                          label={String(snapshot.active.length)}
                        />
                      }
                    />
                    <Tab
                      {...({id: 'completed-tab'} as any)}
                      value="completed"
                      label="已完成"
                      endContent={
                        <Badge
                          variant={tab === 'completed' ? 'pink' : 'neutral'}
                          label={String(snapshot.completed.length)}
                        />
                      }
                    />
                  </TabList>
                </div>

                <div className="mobile-list-bar">
                  <Button
                    {...({id: 'back-to-navigation'} as any)}
                    size="sm"
                    variant="secondary"
                    label="切换视图"
                    onClick={() => {
                      flushSync(() => {
                        document.body.dataset.mobileStage = 'navigation';
                        setMobileStage('navigation');
                      });
                      document.getElementById(`${tab}-tab`)?.focus();
                    }}
                  />
                  <Badge
                    variant="pink"
                    label={<span id="current-view">{VIEW_NAMES[tab]}</span>}
                  />
                </div>

                <div className="mobile-detail-bar">
                  <Button
                    {...({id: 'back-to-list'} as any)}
                    size="sm"
                    variant="secondary"
                    label="‹ 返回列表"
                    onClick={() => {
                      flushSync(() => {
                        document.body.dataset.mobileStage = 'list';
                        setMobileStage('list');
                      });
                      document
                        .querySelector<HTMLButtonElement>(
                          `[data-id="${CSS.escape(expandedId ?? '')}"] .task-heading button`,
                        )
                        ?.focus();
                    }}
                  />
                </div>
              </VStack>
            </LayoutHeader>
          }
          start={
            isWide ? (
              <LayoutPanel
                width={360}
                padding={4}
                hasDivider
                isScrollable
                role="region"
                label="待办列表"
              >
                {masterListRegion}
              </LayoutPanel>
            ) : undefined
          }
          content={
            isWide ? (
              <LayoutContent padding={6} isScrollable role="main" label="待办详情">
                <div className="detail-pane-shell">
                  <VStack gap={4}>
                    {feedbackBanners}
                    {expandedItem ? (
                      renderTaskDetail(expandedItem, true)
                    ) : (
                      <div className="detail-empty-shell">
                        <EmptyState
                          title="选择一个待办"
                          description="点击左侧列表中的待办事项，在这里查看备注、拆解并管理子步骤。"
                        />
                      </div>
                    )}
                  </VStack>
                </div>
              </LayoutContent>
            ) : (
              <LayoutContent padding={3} role="main" label="待办工作区">
                <VStack gap={3}>
                  {feedbackBanners}
                  {masterListRegion}
                </VStack>
              </LayoutContent>
            )
          }
        />
      </main>
    </Theme>
  );
}

/* ── Entrypoint Mounts ─────────────────────────────────────────────────────── */

export function mountTodoPeek(element: HTMLElement) {
  const root = createRoot(element);
  root.render(<TodoPeekApp />);
  return () => root.unmount();
}

export function mountTodoWorkspace(element: HTMLElement) {
  const root = createRoot(element);
  root.render(<TodoWorkspaceApp />);
  return () => root.unmount();
}
