import {defineTheme} from '@astryxdesign/core/theme';
import {neutralTheme} from '@astryxdesign/theme-neutral/built';
import '@astryxdesign/theme-neutral/theme.css';
import '@astryxdesign/theme-neutral/fonts.css';

/**
 * 方向 B — 可爱极简（Kawaii Minimal）。
 *
 * 参考 [Soft. Warm. Delightful.](https://www.stylekit.top/zh/styles/kawaii-minimal/showcase)：
 * 暖白底 `#FFF7ED`、粉 `#F9A8D4`、淡紫 `#A78BFA`，圆角 24px 起，
 * 弹性曲线 cubic-bezier(0.34,1.56,0.64,1) + 按压挤压形变。
 * 哲学：靠比例与温度制造可爱，不靠堆装饰。
 */
export const kawaiiMinimalTheme = defineTheme({
  name: 'kawaii-minimal',
  extends: neutralTheme,
  motion: {tempo: 1.05, character: 'expressive'},
  tokens: {
    '--color-accent': ['#F9A8D4', '#F472B6'],
    '--color-accent-muted': ['#FCE7F3', '#4A1D33'],
    '--color-text-accent': ['#BE185D', '#F9A8D4'],
    '--color-icon-accent': ['#EC4899', '#F9A8D4'],
    '--color-on-accent': ['#5B2C42', '#2A1420'],
    // 暖白，带橙调，比纯白有体温
    '--color-background-body': ['#FFF7ED', '#1C1917'],
    '--color-background-surface': ['#FFFFFF', '#292524'],
    '--color-background-card': ['#FFFBF5', '#292524'],
    '--color-border': ['#FED7AA', '#44403C'],
    '--color-text-primary': ['#3F3A36', '#FAF5EF'],
    '--color-text-secondary': ['#78716C', '#D6D0C9'],
    '--radius-container': '24px',
    '--radius-element': '18px',
    '--radius-page': '32px',
    '--focus-outline-color': ['#EC4899', '#F9A8D4'],
  },
});
