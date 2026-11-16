// 双样张对比页：同一份图形化设置内容，切换 B / D 两种视觉方向。
// 用途：让用户并排看出差别后再决定，而不是靠文字描述。

'use client';

import {useState, type CSSProperties} from 'react';
import {VStack, HStack} from '@astryxdesign/core/Layout';
import {Text, Heading} from '@astryxdesign/core/Text';
import {Button} from '@astryxdesign/core/Button';
import {Theme} from '@astryxdesign/core/theme';
import {kawaiiMinimalTheme} from './themeKawaiiMinimal';
import {editorialTheme} from './themeEditorial';
import {VisualSettingsPage} from './visual';

const STYLES: {id: 'b' | 'd'; name: string; note: string; theme: typeof kawaiiMinimalTheme}[] = [
  {
    id: 'b',
    name: 'B · 可爱极简',
    note: '粉彩 + 大圆角 + 弹性',
    theme: kawaiiMinimalTheme,
  },
  {
    id: 'd',
    name: 'D · Editorial Ink',
    note: '羊皮纸 + 赤陶 + 克制圆角',
    theme: editorialTheme,
  },
];

const frame: CSSProperties = {
  flex: 1,
  minWidth: 0,
  borderRadius: 'var(--radius-page)',
  overflow: 'hidden',
  border: '1px solid var(--color-border)',
};

export default function ComparePage() {
  const [active, setActive] = useState<'b' | 'd' | 'both'>('both');

  const visible = active === 'both' ? STYLES : STYLES.filter(s => s.id === active);

  return (
    <VStack gap={4} style={{padding: 'var(--spacing-4)'}}>
      <HStack gap={3} vAlign="center">
        <Heading level={2}>视觉方向对比</Heading>
        <HStack gap={2}>
          <Button
            label="并排"
            size="sm"
            variant={active === 'both' ? 'primary' : 'ghost'}
            onClick={() => setActive('both')}
          />
          <Button
            label="只看 B"
            size="sm"
            variant={active === 'b' ? 'primary' : 'ghost'}
            onClick={() => setActive('b')}
          />
          <Button
            label="只看 D"
            size="sm"
            variant={active === 'd' ? 'primary' : 'ghost'}
            onClick={() => setActive('d')}
          />
        </HStack>
      </HStack>
      <Text type="supporting" color="secondary">
        同一份图形化设置内容（主题选择 / 能力磁贴 / 音色 / 角色包进度），只换视觉语言。
      </Text>

      <HStack gap={4} vAlign="start" style={{alignItems: 'flex-start'}}>
        {visible.map(style => (
          <div key={style.id} style={frame}>
            <Theme theme={style.theme}>
              <VStack gap={2} style={{padding: 'var(--spacing-4)'}}>
                <VStack gap={0}>
                  <Text type="body" weight="semibold">
                    {style.name}
                  </Text>
                  <Text type="supporting" color="secondary">
                    {style.note}
                  </Text>
                </VStack>
              </VStack>
              <VStack gap={2} style={{padding: 'var(--spacing-4)', paddingTop: 0}}>
                <VisualSettingsPage />
              </VStack>
            </Theme>
          </div>
        ))}
      </HStack>
    </VStack>
  );
}
