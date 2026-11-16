import {defineTheme} from '@astryxdesign/core/theme';
import {neutralTheme} from '@astryxdesign/theme-neutral/built';
// Built modules need their paired stylesheet + fonts imported beside them.
import '@astryxdesign/theme-neutral/theme.css';
import '@astryxdesign/theme-neutral/fonts.css';

/**
 * FGO Pet — 桌宠品牌主题。
 *
 * 参考 [Kawaii UI](https://trends.daisyui.com/trend/kawaii-ui) 与
 * [Kawaii 设计语言](https://designmd.app/library/kawaii)：柔和的糖果色、
 * 大圆角、圆润字体、弹性动效。
 *
 * - 底色用奶油白/蜜桃，accent 用柔和草莓粉（桌宠的"亲近感"）而不是冷紫。
 * - 圆角放大到 20/14，控件呈胶囊感。
 * - motion.character = 'expressive'：入场和位移带轻微 overshoot（弹性），
 *   这正是 "gentle bounce, not jitter" 的要求；Exits 仍不 overshoot。
 * - tempo 1.15 稍慢，弹跳更从容，符合"可爱但不急躁"。
 *
 * 继承 neutral，亮暗切换、间距、字号阶梯、对比度仍由 Astryx 维护。
 */
export const fgopetTheme = defineTheme({
  name: 'fgopet',
  extends: neutralTheme,
  motion: {tempo: 1.15, character: 'expressive'},
  tokens: {
    // 草莓粉 accent
    '--color-accent': ['#F58FB0', '#FF9EC0'],
    '--color-accent-muted': ['#FFE3EC', '#4A2634'],
    '--color-text-accent': ['#C7567E', '#FFB3CE'],
    '--color-icon-accent': ['#F58FB0', '#FF9EC0'],
    '--color-on-accent': ['#FFFFFF', '#2A1620'],
    // 奶油底 + 蜜桃表面，避免纯白的冷感
    '--color-background-body': ['#FFF8F3', '#1F171A'],
    '--color-background-surface': ['#FFFFFF', '#2A1F23'],
    '--color-background-card': ['#FFF5F8', '#2A1F23'],
    '--color-border': ['#F7DDE6', '#453038'],
    '--color-border-emphasized': ['#EFC6D4', '#5C404A'],
    // 大圆角 = 可爱的主要视觉信号
    '--radius-container': '20px',
    '--radius-element': '14px',
    '--radius-page': '28px',
    // 焦点环跟随 accent
    '--focus-outline-color': ['#F58FB0', '#FF9EC0'],
    '--focus-outline-offset': '3px',
  },
});
