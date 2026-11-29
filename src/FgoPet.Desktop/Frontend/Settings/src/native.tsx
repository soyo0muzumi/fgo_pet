import '@astryxdesign/core/astryx.css';
import './native-fgopet.css';
import {createRoot, type Root} from 'react-dom/client';
import {useState} from 'react';
import {Button} from '@astryxdesign/core/Button';
import {HStack} from '@astryxdesign/core/HStack';
import {Icon} from '@astryxdesign/core/Icon';
import {List, ListItem} from '@astryxdesign/core/List';
import {SideNav, SideNavItem} from '@astryxdesign/core/SideNav';
import {Text} from '@astryxdesign/core/Text';
import {TextInput} from '@astryxdesign/core/TextInput';
import {Theme} from '@astryxdesign/core/theme';
import {useMediaQuery} from '@astryxdesign/core/hooks';
import {ArchiveBoxIcon, ChatBubbleLeftRightIcon, LinkIcon, SparklesIcon, UserCircleIcon} from '@heroicons/react/24/outline';
import {fgopetTheme} from './fgopetTheme';

const fgopetBuiltTheme = {
  ...fgopetTheme,
  __built: true,
} as typeof fgopetTheme;

const icons = {
  companion: UserCircleIcon, dialogue: ChatBubbleLeftRightIcon, connections: LinkIcon,
  knowledge: SparklesIcon, app: ArchiveBoxIcon,
};

type Link = {id: string; label: string; description?: string; itemId?: string; dirty?: boolean; keywords?: string[]};
type Group = Link & {key: keyof typeof icons; selected: boolean};
type Navigate = (id: string, itemId?: string) => void;
type Mode = 'light' | 'dark';

function Navigation({groups, searchable, navigate}: {groups: Group[]; searchable: Link[]; navigate: Navigate}) {
  const [query, setQuery] = useState('');
  const narrow = useMediaQuery('(max-width: 640px)');
  const normalized = query.trim().toLowerCase();
  const matches = searchable.filter(entry =>
    normalized && [entry.label, entry.id, ...(entry.keywords ?? [])].some(word => word.toLowerCase().includes(normalized)));
  const open = (entry: Link) => {setQuery(''); navigate(entry.id, entry.itemId);};
  const search = <TextInput label="搜索设置" isLabelHidden placeholder="搜索设置" size="sm" type="search"
    width="100%" startIcon="search" hasClear value={query} onChange={setQuery}
    onEnter={() => {if (matches[0]) open(matches[0]);}}
    onKeyDown={event => {if (event.key === 'Escape' && query) {event.stopPropagation(); setQuery('');}}} />;
  const results = matches.length ? <List>
    {matches.map(entry => <ListItem key={entry.id + (entry.itemId ?? '')} label={entry.label} description={entry.description}
      data-settings-result={entry.itemId ?? entry.id}
      endContent={<Icon icon="chevronRight" size="sm" />} onClick={() => open(entry)} />)}
  </List> : <Text as="p" type="supporting">没有匹配的设置</Text>;

  return narrow ? <>
    {search}
    {normalized ? results : <HStack gap={1} wrap="wrap" as="nav" aria-label="设置分类">
      {groups.map(group => <Button key={group.key} label={group.label} size="sm" variant={group.selected ? 'secondary' : 'ghost'}
        data-settings-section={group.key} aria-current={group.selected ? 'page' : undefined} onClick={() => open(group)} />)}
    </HStack>}
  </> : <SideNav aria-label="设置分类" topContent={search}>
    {normalized ? results : groups.map(group => <SideNavItem key={group.key} label={group.label} data-settings-section={group.key}
      icon={<Icon icon={icons[group.key]} size="sm" />}
      endContent={group.dirty ? <Text type="supporting" aria-label="有未保存草稿">•</Text> : undefined}
      isSelected={group.selected} onClick={() => open(group)} />)}
  </SideNav>;
}

function mount<T extends {mode: Mode}>(element: HTMLElement, render: (props: T) => React.ReactNode) {
  const root: Root = createRoot(element);
  return (props: T) => root.render(<Theme theme={fgopetBuiltTheme} mode={props.mode}>{render(props)}</Theme>);
}

export const mountNavigation = (element: HTMLElement, navigate: Navigate) =>
  mount(element, (props: {groups: Group[]; searchable: Link[]; mode: Mode}) => <Navigation {...props} navigate={navigate} />);

export const mountShortcuts = (element: HTMLElement, navigate: Navigate) =>
  mount(element, ({links}: {links: Link[]; mode: Mode}) => <List hasDividers>
    {links.map(link => <ListItem key={link.id} label={link.label} description={link.description} data-settings-page={link.id}
      endContent={link.dirty ? <Text type="supporting">有未保存草稿</Text> : <Icon icon="chevronRight" size="sm" />}
      onClick={() => navigate(link.id, link.itemId)} />)}
  </List>);
