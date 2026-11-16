import {defineTheme} from '@astryxdesign/core/theme';
import {neutralTheme} from '@astryxdesign/theme-neutral/built';
import '@astryxdesign/theme-neutral/theme.css';
import '@astryxdesign/theme-neutral/fonts.css';

/**
 * 方向 D — Editorial Ink 温暖文学感。
 *
 * 参考 [Editorial Ink](https://lobehub.com/pt-BR/skills/alissonsteffens-alisson-skills-design-system)：
 * 羊皮纸底 `#F5F0E8`、赤陶 accent `#C05B2E`、低对比边框 `#D4C9B5`。
 * 与 Chat 已有的 DM Serif Display + 暖黑 `#221f1b` 同源，兼容度最高。
 * 规则：禁纯黑、禁冷灰、禁蓝紫；靠排版与留白而非装饰。
 */
export const editorialTheme = defineTheme({
  name: 'editorial-ink',
  extends: neutralTheme,
  motion: {tempo: 1.1, character: 'standard'},
  tokens: {
    '--color-accent': ['#C05B2E', '#D97B4F'],
    '--color-accent-muted': ['#F5E6DC', '#3D2418'],
    '--color-text-accent': ['#9A4520', '#E29A72'],
    '--color-icon-accent': ['#C05B2E', '#D97B4F'],
    '--color-on-accent': ['#F5F0E8', '#1E1810'],
    // 羊皮纸而非纯白
    '--color-background-body': ['#F5F0E8', '#1A1714'],
    '--color-background-surface': ['#FBF7F0', '#24201C'],
    '--color-background-card': ['#EDE7DA', '#2A2521'],
    '--color-border': ['#D4C9B5', '#443C33'],
    '--color-border-emphasized': ['#B9A88F', '#5A4E42'],
    '--color-text-primary': ['#1E1810', '#F2EDE4'],
    '--color-text-secondary': ['#6B5E52', '#B5A99C'],
    // 圆角克制，接近印刷品
    '--radius-container': '8px',
    '--radius-element': '6px',
    '--radius-page': '12px',
    '--focus-outline-color': ['#C05B2E', '#D97B4F'],
  },
});
