import '@astryxdesign/core/reset.css';
import '@astryxdesign/core/astryx.css';
import './cute.css';
import {createRoot} from 'react-dom/client';
import {Theme} from '@astryxdesign/core/theme';
import {fgopetTheme} from './fgopetTheme';
import SettingsSidebarPage from './SettingsSidebarPage';
import ComparePage from './ComparePage';

const root = document.getElementById('root');
if (!root) throw new Error('Missing #root');

// #compare 打开视觉方向对比页（评审用），否则进正常设置界面。
const isCompare = window.location.hash === '#compare';

createRoot(root).render(
  <Theme theme={fgopetTheme}>
    {isCompare ? <ComparePage /> : <SettingsSidebarPage />}
  </Theme>,
);
