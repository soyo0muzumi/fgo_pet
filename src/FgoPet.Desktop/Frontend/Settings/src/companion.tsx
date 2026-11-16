// FGO Pet settings — 角色存在感组件。
// 桌宠产品里设置页不该只有表单：顶部留一个角色位，让界面有"她在这里"的感觉。

'use client';

import type {CSSProperties, ReactNode} from 'react';
import {VStack, HStack} from '@astryxdesign/core/Layout';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Card} from '@astryxdesign/core/Card';
import {Icon} from '@astryxdesign/core/Icon';
import {SparklesIcon} from '@heroicons/react/24/outline';

const bob: CSSProperties = {animation: 'fgopet-bob 3.2s ease-in-out infinite'};

/**
 * 角色位：目前用 token 画一个占位剪影。
 * 真实立绘由 WebView2 宿主的 Live2D/静态 provider 提供，届时替换 illustration 内容即可，
 * 外层布局与动效不变。
 */
export function CompanionCard({
  name = '玛修',
  line = '有什么想调整的，慢慢看就好。',
  illustration,
}: {
  name?: string;
  line?: string;
  illustration?: ReactNode;
}) {
  return (
    <Card variant="muted">
      <HStack gap={4} vAlign="center">
        <div style={bob} aria-hidden="true">
          <div
            style={{
              width: 64,
              height: 64,
              borderRadius: 'var(--radius-full)',
              background: 'var(--color-accent-muted)',
              display: 'grid',
              placeItems: 'center',
            }}>
            <Icon icon={SparklesIcon} size="lg" color="accent" />
          </div>
        </div>
        <VStack gap={0}>
          <HStack gap={2} vAlign="center">
            <Text type="body" weight="semibold">
              {name}
            </Text>
            <span aria-hidden="true">✨</span>
          </HStack>
          <Text type="supporting" color="secondary">
            {line}
          </Text>
        </VStack>
      </HStack>
      {illustration}
    </Card>
  );
}

/**
 * 页面标题 + 一句引导语。表情符号只做装饰，不影响朗读。
 */
export function PageHead({
  title,
  lead,
  emoji,
}: {
  title: string;
  lead: string;
  emoji?: string;
}) {
  return (
    <VStack gap={0} className="fgopet-rise">
      <Heading level={2}>
        {title}
        {emoji ? (
          <>
            {' '}
            <span aria-hidden="true">{emoji}</span>
          </>
        ) : null}
      </Heading>
      <Text type="supporting" color="secondary">
        {lead}
      </Text>
    </VStack>
  );
}
