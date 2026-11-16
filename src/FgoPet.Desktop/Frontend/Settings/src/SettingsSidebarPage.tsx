// FGO Pet settings — adapted from Astryx `settings-sidebar` template.
// Frame (Layout / LayoutPanel / LayoutContent, master→detail on narrow) is the
// template's; IA is ours: 5 entries instead of 9, because most modules hold
// only a few controls and their own page made them hard to find.

'use client';

import {useState, type CSSProperties, type JSX} from 'react';
import {useMediaQuery} from '@astryxdesign/core/hooks';
import {
  VStack,
  Layout,
  LayoutContent,
  LayoutPanel,
} from '@astryxdesign/core/Layout';
import {List, ListItem} from '@astryxdesign/core/List';
import {Toolbar} from '@astryxdesign/core/Toolbar';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Button} from '@astryxdesign/core/Button';
import {Divider} from '@astryxdesign/core/Divider';
import {Icon} from '@astryxdesign/core/Icon';
import {
  AdjustmentsHorizontalIcon,
  UserIcon,
  ChatBubbleLeftRightIcon,
  CpuChipIcon,
  ShieldCheckIcon,
  ArrowLeftIcon,
  ChevronRightIcon,
} from '@heroicons/react/24/outline';
import {
  GeneralPage,
  RolePackagesPage,
  ModelPage,
  MemoryPage,
  PrivacyPage,
} from './pages';

const fillViewport: CSSProperties = {minHeight: '100dvh'};
const sideNavPadding: CSSProperties = {
  paddingBlock: 'var(--spacing-4)',
  paddingInline: 'var(--spacing-3)',
};
const groupLabel: CSSProperties = {marginInline: 'var(--spacing-4)'};

interface NavEntry {
  label: string;
  icon: typeof UserIcon;
  disabled?: boolean;
}

/**
 * 5 entries. Small settings (name, appearance, speech, web, QQ = 11 controls
 * total) share 通用 as one scrolling page with search; only modules that need
 * real space keep a page of their own.
 */
const NAV_GROUPS: {title: string; items: NavEntry[]}[] = [
  {
    title: '日常',
    items: [
      {label: '通用', icon: AdjustmentsHorizontalIcon},
      {label: '角色包', icon: UserIcon},
    ],
  },
  {
    title: '能力',
    items: [
      {label: '对话与模型', icon: ChatBubbleLeftRightIcon},
      {label: '记忆与理解', icon: CpuChipIcon},
    ],
  },
  {
    title: '数据',
    items: [{label: '隐私与数据', icon: ShieldCheckIcon}],
  },
];

const CONTENT: Record<string, () => JSX.Element> = {
  通用: GeneralPage,
  角色包: RolePackagesPage,
  '对话与模型': ModelPage,
  '记忆与理解': MemoryPage,
  隐私与数据: PrivacyPage,
};

export default function SettingsSidebarPage() {
  const isNarrow = useMediaQuery('(max-width: 768px)');
  const [mobileView, setMobileView] = useState<'nav' | 'detail'>('nav');
  // Deep link: #通用 / #记忆与理解 … opens that page (handy for review).
  const [activeNav, setActiveNav] = useState(() => {
    const fromHash = decodeURIComponent(window.location.hash.slice(1));
    return fromHash && CONTENT[fromHash] ? fromHash : '通用';
  });

  const selectNav = (label: string) => {
    setActiveNav(label);
    setMobileView('detail');
  };

  const navList = (
    <VStack gap={4} style={sideNavPadding}>
      <Heading level={2} style={groupLabel}>
        设置
      </Heading>
      {NAV_GROUPS.map((group, index) => (
        <VStack key={group.title} gap={2}>
          {index > 0 && <Divider />}
          <Text type="supporting" color="secondary" style={groupLabel}>
            {group.title}
          </Text>
          <List density="spacious">
            {group.items.map(item => (
              <ListItem
                key={item.label}
                label={item.label}
                startContent={<Icon icon={item.icon} />}
                endContent={
                  isNarrow ? <Icon icon={ChevronRightIcon} size="sm" color="secondary" /> : undefined
                }
                isSelected={!isNarrow && activeNav === item.label}
                isDisabled={item.disabled}
                onClick={() => selectNav(item.label)}
              />
            ))}
          </List>
        </VStack>
      ))}
    </VStack>
  );

  if (isNarrow && mobileView === 'nav') {
    return (
      <Layout
        height="fill"
        style={fillViewport}
        content={<LayoutContent padding={2}>{navList}</LayoutContent>}
      />
    );
  }

  const Page = CONTENT[activeNav] ?? GeneralPage;

  return (
    <Layout
      height="fill"
      contentWidth={900}
      style={fillViewport}
      start={
        isNarrow ? undefined : (
          <LayoutPanel hasDivider padding={0}>
            {navList}
          </LayoutPanel>
        )
      }
      content={
        <LayoutContent padding={4}>
          <VStack gap={4}>
            {isNarrow && (
              <Toolbar
                label={`返回设置 — ${activeNav}`}
                gap={2}
                startContent={
                  <>
                    <Button
                      label="返回设置"
                      variant="ghost"
                      size="sm"
                      isIconOnly
                      icon={<Icon icon={ArrowLeftIcon} size="sm" />}
                      onClick={() => setMobileView('nav')}
                    />
                    <Heading level={2}>{activeNav}</Heading>
                  </>
                }
              />
            )}
            <Page />
          </VStack>
        </LayoutContent>
      }
    />
  );
}
