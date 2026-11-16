// FGO Pet settings — content pages (prototype).
// IA rationale: most modules hold 1–3 controls. Giving each its own page is what
// made entries hard to find and the UI jump between near-empty screens. Small
// settings are gathered on one scrolling page with search; only modules that
// need real space (catalog, form, review, destructive) keep their own page.

'use client';

import {useState, type ReactNode} from 'react';
import {VStack, HStack} from '@astryxdesign/core/Layout';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Button} from '@astryxdesign/core/Button';
import {TextInput} from '@astryxdesign/core/TextInput';
import {Switch} from '@astryxdesign/core/Switch';
import {Selector} from '@astryxdesign/core/Selector';
import {Section} from '@astryxdesign/core/Section';
import {Divider} from '@astryxdesign/core/Divider';
import {TabList, Tab} from '@astryxdesign/core/TabList';
import {Badge} from '@astryxdesign/core/Badge';
import {Icon} from '@astryxdesign/core/Icon';
import {
  MagnifyingGlassIcon,
  CheckCircleIcon,
  ExclamationTriangleIcon,
} from '@heroicons/react/24/outline';
import {CompanionCard, PageHead} from './companion';


function Block({title, lead, children}: {title: string; lead?: string; children: ReactNode}) {
  return (
    <Section variant="section">
      <VStack gap={3} className="fgopet-lift">
        <VStack gap={0}>
          <Heading level={3}>{title}</Heading>
          {lead ? (
            <Text type="supporting" color="secondary">
              {lead}
            </Text>
          ) : null}
        </VStack>
        {children}
      </VStack>
    </Section>
  );
}

/* ── 通用：把所有小设置收在一页滚动 ─────────────────────── */

function NameSetting() {
  const [saved, setSaved] = useState('御主');
  const [name, setName] = useState('御主');
  const [savedNotice, setSavedNotice] = useState(false);
  const dirty = name !== saved;
  return (
    <VStack gap={3}>
      <TextInput
        label="称呼"
        value={name}
        onChange={v => {
          setName(v);
          setSavedNotice(false);
        }}
        placeholder="输入称呼…"
        labelTooltip="每个角色可在各自角色设置中单独配置"
        hasClear
        width="100%"
      />
      <HStack gap={2} hAlign="end" vAlign="center">
        {savedNotice ? <Text type="supporting">已保存</Text> : null}
        <Button
          label="取消"
          variant="ghost"
          size="sm"
          isDisabled={!dirty}
          onClick={() => setName(saved)}
        />
        <Button
          label="保存"
          variant="primary"
          size="sm"
          isDisabled={!dirty}
          onClick={() => {
            setSaved(name);
            setSavedNotice(true);
          }}
        />
      </HStack>
    </VStack>
  );
}

function AppearanceSetting() {
  const [portrait, setPortrait] = useState(true);
  const [mode, setMode] = useState('system');
  const [compact, setCompact] = useState(false);
  return (
    <VStack gap={3}>
      <Switch label="显示角色立绘" value={portrait} onChange={setPortrait} labelPosition="start" labelSpacing="spread" />
      <Selector
        label="主题"
        value={mode}
        onChange={setMode}
        width="100%"
        options={[
          {label: '跟随系统', value: 'system'},
          {label: '浅色', value: 'light'},
          {label: '深色', value: 'dark'},
        ]}
      />
      <Switch
        label="紧凑布局"
        description="减少间距，窄窗口里显示更多内容"
        value={compact}
        onChange={setCompact}
        labelPosition="start"
        labelSpacing="spread"
      />
    </VStack>
  );
}

function SpeechSetting() {
  const [on, setOn] = useState(true);
  const [voice, setVoice] = useState('zh-female-1');
  return (
    <VStack gap={3}>
      <Switch label="启用语音朗读" value={on} onChange={setOn} labelPosition="start" labelSpacing="spread" />
      <Selector
        label="声音"
        value={voice}
        onChange={setVoice}
        isDisabled={!on}
        width="100%"
        options={[
          {label: '中文 · 女声 1', value: 'zh-female-1'},
          {label: '中文 · 女声 2', value: 'zh-female-2'},
          {label: '中文 · 男声 1', value: 'zh-male-1'},
        ]}
      />
    </VStack>
  );
}

function WebSetting() {
  const [search, setSearch] = useState(true);
  const [chrome, setChrome] = useState(false);
  return (
    <VStack gap={3}>
      <Switch label="允许联网搜索" value={search} onChange={setSearch} labelPosition="start" labelSpacing="spread" />
      <Switch
        label="连接 Chrome 浏览器"
        description="只读取你明确允许的页面"
        value={chrome}
        onChange={setChrome}
        labelPosition="start"
        labelSpacing="spread"
      />
    </VStack>
  );
}

function QqSetting() {
  const [on, setOn] = useState(false);
  return (
    <VStack gap={3}>
      <Switch label="启用 QQ 连接" value={on} onChange={setOn} labelPosition="start" labelSpacing="spread" />
      <HStack hAlign="between" vAlign="center">
        <Text type="supporting" color="secondary">
          已配对账号：未配对
        </Text>
        <Button label="配对" variant="secondary" size="sm" isDisabled={!on} />
      </HStack>
    </VStack>
  );
}

const GENERAL: {key: string; title: string; lead: string; keywords: string; body: () => ReactNode}[] = [
  {key: 'name', title: '你的称呼', lead: '玛修在日常对话里怎么称呼你。', keywords: '称呼 名字 昵称 玩家 我', body: () => <NameSetting />},
  {key: 'appearance', title: '外观', lead: '角色形象与界面主题。', keywords: '外观 主题 深色 浅色 立绘 布局 个性化', body: () => <AppearanceSetting />},
  {key: 'speech', title: '语音', lead: '角色的声音与朗读。', keywords: '语音 朗读 声音 音色', body: () => <SpeechSetting />},
  {key: 'web', title: '联网与搜索', lead: '联网搜索与浏览器连接。', keywords: '联网 搜索 web chrome 浏览器', body: () => <WebSetting />},
  {key: 'qq', title: 'QQ 连接', lead: '在私聊里继续对话。', keywords: 'qq 私聊 配对', body: () => <QqSetting />},
];

export function GeneralPage() {
  const [query, setQuery] = useState('');
  const q = query.trim().toLowerCase();
  const matched = q
    ? GENERAL.filter(
        s =>
          s.title.toLowerCase().includes(q) ||
          s.lead.toLowerCase().includes(q) ||
          s.keywords.toLowerCase().includes(q),
      )
    : GENERAL;

  return (
    <VStack gap={5}>
      <PageHead title="通用" lead="称呼、外观、语音与连接，都在这一页。" emoji="🌷" />
      <CompanionCard />
      <TextInput
        label="搜索设置"
        isLabelHidden
        type="search"
        value={query}
        onChange={setQuery}
        placeholder="搜索设置…"
        startIcon={MagnifyingGlassIcon}
        hasClear
        width="100%"
      />
      {matched.length === 0 ? (
        <Text type="supporting" color="secondary">
          没有匹配「{query}」的设置。
        </Text>
      ) : (
        matched.map(section => (
          <Block key={section.key} title={section.title} lead={section.lead}>
            {section.body()}
          </Block>
        ))
      )}
    </VStack>
  );
}

/* ── 需要独立空间的页面 ─────────────────────────────── */

const PACKAGES = [
  {name: '玛修 · 基础包', version: '1.2.0', installed: true},
  {name: '阿尔托莉雅 · 夏季', version: '0.9.1', installed: true},
  {name: '自制角色模板', version: '—', installed: false},
];

export function RolePackagesPage() {
  return (
    <VStack gap={5}>
      <PageHead title="角色包" lead="安装和管理角色包。角色包是纯数据，不会执行代码。" emoji="🎀" />
      <Section variant="section">
        <VStack gap={4}>
          {PACKAGES.map(pkg => (
            <HStack key={pkg.name} hAlign="between" vAlign="center">
              <VStack gap={0}>
                <HStack gap={2} vAlign="center">
                  <Text type="body" weight="semibold">
                    {pkg.name}
                  </Text>
                  {pkg.installed ? <Badge label={pkg.version} /> : null}
                </HStack>
                <Text type="supporting" color="secondary">
                  {pkg.installed ? '已安装' : '未安装'}
                </Text>
              </VStack>
              <Button
                label={pkg.installed ? '卸载' : '安装'}
                variant={pkg.installed ? 'ghost' : 'primary'}
                size="sm"
              />
            </HStack>
          ))}
        </VStack>
      </Section>
    </VStack>
  );
}

export function ModelPage() {
  const [endpoint, setEndpoint] = useState('https://api.example.com/v1');
  const [model, setModel] = useState('deepseek-chat');
  const [result, setResult] = useState<'idle' | 'ok' | 'fail'>('idle');
  return (
    <VStack gap={5}>
      <PageHead title="对话与模型" lead="连接聊天服务并选择默认模型。API Key 保存在 Windows 凭据管理器。" emoji="💬" />
      <Section variant="section">
        <VStack gap={4}>
          <TextInput label="服务地址" value={endpoint} onChange={setEndpoint} placeholder="https://…" width="100%" />
          <TextInput
            label="API Key"
            type="password"
            value=""
            onChange={() => {}}
            placeholder="已保存，留空则不修改"
            width="100%"
          />
          <Selector
            label="模型"
            value={model}
            onChange={setModel}
            width="100%"
            options={[
              {label: 'deepseek-chat', value: 'deepseek-chat'},
              {label: 'gpt-4o', value: 'gpt-4o'},
              {label: 'claude-sonnet', value: 'claude-sonnet'},
            ]}
          />
          <HStack gap={2} vAlign="center">
            <Button
              label="测试连接"
              variant="secondary"
              onClick={() => setResult(result === 'ok' ? 'fail' : 'ok')}
            />
            {result === 'ok' ? (
              <HStack gap={1} vAlign="center">
                <Icon icon={CheckCircleIcon} size="sm" />
                <Text type="supporting">连接成功</Text>
              </HStack>
            ) : null}
            {result === 'fail' ? (
              <HStack gap={1} vAlign="center">
                <Icon icon={ExclamationTriangleIcon} size="sm" />
                <Text type="supporting">连接失败，请检查地址与密钥</Text>
              </HStack>
            ) : null}
          </HStack>
        </VStack>
      </Section>
    </VStack>
  );
}

export function MemoryPage() {
  const [tab, setTab] = useState('memory');
  const [auto, setAuto] = useState(false);
  return (
    <VStack gap={5}>
      <PageHead title="记忆与理解" lead="她记得的事，与她慢慢形成的想法。" emoji="💭" />
      <TabList value={tab} onChange={setTab} hasDivider>
        <Tab value="memory" label="记忆" />
        <Tab value="understanding" label="理解" />
      </TabList>
      <Section variant="section">
        {tab === 'memory' ? (
          <VStack gap={4}>
            <Switch
              label="自动记录"
              description="从对话中自动整理记忆，默认关闭"
              value={auto}
              onChange={setAuto}
              labelPosition="start"
              labelSpacing="spread"
            />
            <Divider />
            <HStack hAlign="between" vAlign="center">
              <VStack gap={0}>
                <Text type="body" weight="semibold">
                  待复核的记忆
                </Text>
                <Text type="supporting" color="secondary">
                  3 条候选等待确认
                </Text>
              </VStack>
              <Button label="复核" variant="secondary" size="sm" />
            </HStack>
          </VStack>
        ) : (
          <HStack hAlign="between" vAlign="center">
            <VStack gap={0}>
              <Text type="body" weight="semibold">
                待复核的理解
              </Text>
              <Text type="supporting" color="secondary">
                1 条理解等待批准
              </Text>
            </VStack>
            <Button label="查看" variant="secondary" size="sm" />
          </HStack>
        )}
      </Section>
    </VStack>
  );
}

export function PrivacyPage() {
  return (
    <VStack gap={5}>
      <PageHead title="隐私与数据" lead="导出或清理本地用户数据。清理前会再次确认。" emoji="🔒" />
      <Section variant="section">
        <VStack gap={4}>
          {[
            {title: '导出用户数据', description: '把配置、记忆与对话导出为压缩包。', action: '导出'},
            {title: '备份与恢复', description: '创建本地备份，或从备份恢复。', action: '管理'},
            {title: '清除全部用户数据', description: '删除配置、记忆与对话，不可撤销。', action: '清除'},
          ].map(row => (
            <HStack key={row.title} hAlign="between" vAlign="center">
              <VStack gap={0}>
                <Text type="body" weight="semibold">
                  {row.title}
                </Text>
                <Text type="supporting" color="secondary">
                  {row.description}
                </Text>
              </VStack>
              <Button
                label={row.action}
                variant={row.action === '清除' ? 'destructive' : 'secondary'}
                size="sm"
              />
            </HStack>
          ))}
        </VStack>
      </Section>
    </VStack>
  );
}
