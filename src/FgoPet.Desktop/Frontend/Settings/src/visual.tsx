// 图形化设置页 —— 依据以下参考重做：
// · Chooser（选项磁贴：icon / description / badge / recommended）
//   https://dommajs.org/showcase/elements/chooser
// · Icon Select Tile（等比例图片磁贴网格）
//   https://buildorado.io/docs/fields/icon-select
// · Headlamp 主题选择器：下拉 → 双行卡片 + 即时预览
//   https://blog.gitcode.com/2bd1c4966deb62dc56bfded236f7f023.html
// · Apple HIG Controls：符号 + 标题 + 值，on/off 各配一个符号
//   https://developer.apple.com/design/human-interface-guidelines/controls
//
// 实现约束：不用裸 div 拼图形（Astryx 规则），改用 Card 语义变体 /
// AspectRatio / Icon / Badge / StatusDot 组合出"图"。

'use client';

import {useState} from 'react';
import {VStack, HStack, StackItem} from '@astryxdesign/core/Layout';
import {Grid} from '@astryxdesign/core/Grid';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Button} from '@astryxdesign/core/Button';
import {TextInput} from '@astryxdesign/core/TextInput';
import {Switch} from '@astryxdesign/core/Switch';
import {SelectableCard} from '@astryxdesign/core/SelectableCard';
import {Card} from '@astryxdesign/core/Card';
import {Section} from '@astryxdesign/core/Section';
import {Badge} from '@astryxdesign/core/Badge';
import {ProgressBar} from '@astryxdesign/core/ProgressBar';
import {StatusDot} from '@astryxdesign/core/StatusDot';
import {Divider} from '@astryxdesign/core/Divider';
import {Icon} from '@astryxdesign/core/Icon';
import {
  SunIcon,
  MoonIcon,
  ComputerDesktopIcon,
  SpeakerWaveIcon,
  GlobeAltIcon,
  ChatBubbleOvalLeftIcon,
  SparklesIcon,
  CheckIcon,
} from '@heroicons/react/24/outline';

/* ── 主题选择：用真实配色预览卡（Headlamp 模式） ────────── */

const THEMES = [
  {
    id: 'light',
    label: '浅色',
    icon: SunIcon,
    cardVariant: 'default' as const,
    hint: '白天使用',
  },
  {
    id: 'dark',
    label: '深色',
    icon: MoonIcon,
    cardVariant: 'gray' as const,
    hint: '夜里不刺眼',
  },
  {
    id: 'system',
    label: '跟随系统',
    icon: ComputerDesktopIcon,
    cardVariant: 'muted' as const,
    hint: '自动切换',
  },
];

export function ThemePicker() {
  const [selected, setSelected] = useState<string[]>(['system']);

  return (
    <VStack gap={3}>
      <VStack gap={0}>
        <Text type="body" weight="semibold">
          界面主题
        </Text>
        <Text type="supporting" color="secondary">
          每种都直接给出配色预览。
        </Text>
      </VStack>
      <Grid columns={3} gap={3}>
        {THEMES.map(theme => {
          const active = selected.includes(theme.id);
          return (
            <SelectableCard
              key={theme.id}
              label={`${theme.label}主题`}
              isSelected={active}
              onChange={() => setSelected([theme.id])}>
              <VStack gap={3}>
                {/* 预览区：Card 语义变体本身就在展示该主题的表面色 */}
                <Card variant={theme.cardVariant} padding={3} elevation={active ? 'low' : 'none'}>
                  <HStack gap={2} vAlign="center">
                    <Icon icon={theme.icon} size="md" />
                    <StackItem size="fill">
                      <VStack gap={0}>
                        <Text type="supporting" weight="semibold">
                          {theme.label}
                        </Text>
                      </VStack>
                    </StackItem>
                    {active ? <Icon icon={CheckIcon} size="sm" color="accent" /> : null}
                  </HStack>
                </Card>
                <Text type="supporting" color="secondary">
                  {theme.hint}
                </Text>
              </VStack>
            </SelectableCard>
          );
        })}
      </Grid>
    </VStack>
  );
}

/* ── 能力：图标磁贴（Chooser 的 icon + description 模式） ─── */

const CAPABILITIES = [
  {id: 'speech', label: '语音', icon: SpeakerWaveIcon, hint: '可以出声说话'},
  {id: 'web', label: '联网', icon: GlobeAltIcon, hint: '能查最新信息'},
  {id: 'qq', label: 'QQ', icon: ChatBubbleOvalLeftIcon, hint: '私聊里继续聊'},
  {id: 'memory', label: '记忆', icon: SparklesIcon, hint: '记得说过的事'},
];

export function CapabilityTiles() {
  const [on, setOn] = useState<string[]>(['speech', 'memory']);
  const toggle = (id: string) =>
    setOn(prev => (prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id]));

  return (
    <VStack gap={3}>
      <VStack gap={0}>
        <Text type="body" weight="semibold">
          她的能力
        </Text>
        <Text type="supporting" color="secondary">
          点一下开关，选中会亮起。
        </Text>
      </VStack>
      <Grid columns={2} gap={3}>
        {CAPABILITIES.map(cap => {
          const active = on.includes(cap.id);
          return (
            <SelectableCard
              key={cap.id}
              label={`${cap.label}：${active ? '已开启' : '已关闭'}`}
              isSelected={active}
              onChange={() => toggle(cap.id)}>
              <HStack gap={3} vAlign="center">
                <Icon icon={cap.icon} size="lg" color={active ? 'accent' : 'secondary'} />
                <StackItem size="fill">
                  <VStack gap={0}>
                    <HStack gap={2} vAlign="center">
                      <Text type="body" weight="semibold">
                        {cap.label}
                      </Text>
                      <StatusDot
                        variant={active ? 'success' : 'neutral'}
                        label={active ? '已开启' : '已关闭'}
                      />
                    </HStack>
                    <Text type="supporting" color="secondary">
                      {cap.hint}
                    </Text>
                  </VStack>
                </StackItem>
              </HStack>
            </SelectableCard>
          );
        })}
      </Grid>
    </VStack>
  );
}

/* ── 音色：用 Icon 尺寸/颜色差异表达，而不是手画柱子 ─────── */

const VOICES = [
  {id: 'soft', label: '柔和', hint: '低而平缓', icon: SpeakerWaveIcon},
  {id: 'bright', label: '明亮', hint: '清亮有活力', icon: SpeakerWaveIcon},
  {id: 'calm', label: '平静', hint: '接近耳语', icon: SpeakerWaveIcon},
];

export function VoicePicker() {
  const [voice, setVoice] = useState('soft');

  return (
    <VStack gap={3}>
      <VStack gap={0}>
        <Text type="body" weight="semibold">
          音色
        </Text>
        <Text type="supporting" color="secondary">
          选中后按「试听」听听看。
        </Text>
      </VStack>
      <Grid columns={3} gap={3}>
        {VOICES.map(v => {
          const active = voice === v.id;
          return (
            <SelectableCard
              key={v.id}
              label={`${v.label}音色`}
              isSelected={active}
              onChange={() => setVoice(v.id)}>
              <VStack gap={2} hAlign="center">
                <Icon icon={v.icon} size="lg" color={active ? 'accent' : 'secondary'} />
                <VStack gap={0} hAlign="center">
                  <Text type="supporting" weight="semibold">
                    {v.label}
                  </Text>
                  <Text type="supporting" color="secondary">
                    {v.hint}
                  </Text>
                </VStack>
              </VStack>
            </SelectableCard>
          );
        })}
      </Grid>
      <Button label="试听" variant="secondary" size="sm" />
    </VStack>
  );
}

/* ── 角色包：状态点 + 进度条（替代文字表格） ──────────────── */

const PACKAGES = [
  {name: '玛修 · 基础包', version: '1.2.0', progress: 100, state: 'ok' as const},
  {name: '阿尔托莉雅 · 夏季', version: '0.9.1', progress: 100, state: 'ok' as const},
  {name: '自制角色模板', version: null, progress: 0, state: 'idle' as const},
  {name: '远坂凛 · 学习中', version: '0.3.2', progress: 62, state: 'busy' as const},
];

export function PackageList() {
  return (
    <VStack gap={0}>
      {PACKAGES.map((pkg, index) => (
        <VStack key={pkg.name} gap={0}>
          {index > 0 ? <Divider /> : null}
          <HStack gap={3} vAlign="center" style={{paddingBlock: 'var(--spacing-3)'}}>
            <StackItem size="fill">
              <VStack gap={1}>
                <HStack gap={2} vAlign="center">
                  <Text type="body" weight="semibold">
                    {pkg.name}
                  </Text>
                  {pkg.version ? <Badge label={pkg.version} /> : null}
                </HStack>
                {pkg.state === 'busy' ? (
                  <ProgressBar value={pkg.progress} label="安装中" />
                ) : (
                  <HStack gap={2} vAlign="center">
                    <StatusDot
                      variant={pkg.state === 'ok' ? 'success' : 'neutral'}
                      label={pkg.state === 'ok' ? '已安装' : '未安装'}
                    />
                    <Text type="supporting" color="secondary">
                      {pkg.state === 'ok' ? '已安装' : '未安装'}
                    </Text>
                  </HStack>
                )}
              </VStack>
            </StackItem>
            <Button
              label={pkg.version ? '卸载' : '安装'}
              variant={pkg.version ? 'ghost' : 'primary'}
              size="sm"
            />
          </HStack>
        </VStack>
      ))}
    </VStack>
  );
}

/* ── 组合 ─────────────────────────────────────────────── */

export function VisualSettingsPage() {
  const [name, setName] = useState('御主');
  const [showPortrait, setShowPortrait] = useState(true);

  return (
    <VStack gap={6}>
      <VStack gap={0}>
        <Heading level={2}>通用</Heading>
        <Text type="supporting" color="secondary">
          看图选就好，不用一项项读。
        </Text>
      </VStack>

      <Section variant="section">
        <VStack gap={4}>
          <TextInput
            label="她怎么称呼你"
            value={name}
            onChange={setName}
            placeholder="输入称呼…"
            hasClear
            width="100%"
          />
          <Switch
            label="显示角色立绘"
            value={showPortrait}
            onChange={setShowPortrait}
            labelPosition="start"
            labelSpacing="spread"
          />
        </VStack>
      </Section>

      <ThemePicker />
      <CapabilityTiles />
      <VoicePicker />
      <PackageList />

      <HStack gap={2} hAlign="end">
        <Button label="取消" variant="ghost" />
        <Button label="保存" variant="primary" />
      </HStack>
    </VStack>
  );
}
