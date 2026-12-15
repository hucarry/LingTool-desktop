import { computed } from 'vue';
import { useI18n } from '../../composables/useI18n';
import type { ToolItem } from '../../types';

const en = {
  favorites: 'Favorites',
  recent: 'Recently used',
  popular: 'Most used',
  cards: 'Cards',
  list: 'List',
  star: 'Add to favorites',
  unstar: 'Remove from favorites',
  select: 'Select',
  emptyFavorites: 'No favorites yet',
  starHint: 'Select the star on a tool to keep it here.',
  emptyRecent: 'No launches yet',
  recentHint: 'Run a tool or open a link to see it here.',
  launches: 'Launch requests',
  last: 'Last used',
  loading: 'Loading tools…',
  refresh: 'Refreshing tools…',
  search: 'Search tools by name, ID, tag, type, description or path',
  global: 'Find a tool',
  keys: '↑ ↓ Navigate · Enter Open · Esc Close',
  close: 'Close',
  empty: 'Add your first tool or refresh the catalog.',
  clear: 'Try another keyword or clear the filters.',
};
const zh: typeof en = {
  favorites: '收藏',
  recent: '最近使用',
  popular: '最常使用',
  cards: '卡片',
  list: '列表',
  star: '加入收藏',
  unstar: '取消收藏',
  select: '选择',
  emptyFavorites: '还没有收藏',
  starHint: '点击工具旁的星标，将它添加到这里。',
  emptyRecent: '暂无使用记录',
  recentHint: '运行工具或打开链接后，会在这里显示。',
  launches: '启动请求',
  last: '上次使用',
  loading: '正在加载工具…',
  refresh: '正在刷新工具…',
  search: '按名称、ID、标签、类型、描述或路径搜索工具',
  global: '搜索工具',
  keys: '↑ ↓ 选择 · Enter 打开 · Esc 关闭',
  close: '关闭',
  empty: '添加第一个工具，或刷新工具目录。',
  clear: '换个关键词，或清除筛选条件。',
};
export function useCatalogText() {
  const { locale } = useI18n();
  return computed(() => (locale.value === 'zh-CN' ? zh : en));
}

export function searchTools(tools: ToolItem[], query: string) {
  const words = query.trim().toLowerCase().split(/\s+/);
  if (!words[0]) return tools;
  return tools.filter((tool) => {
    const fields = [tool.name, tool.id, tool.type, tool.description, tool.path, ...tool.tags]
      .join(' ')
      .toLowerCase();
    return words.every((word) => fields.includes(word));
  });
}
