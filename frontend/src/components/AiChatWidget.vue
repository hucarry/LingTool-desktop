<script setup lang="ts">
import { computed, ref, reactive, onMounted, nextTick } from 'vue';
import { storeToRefs } from 'pinia';
import { useAiSettingsStore } from '../stores/aiSettings';
import { useQuikChat } from '../composables/useQuikChat';
import { useI18n } from '../composables/useI18n';
import type { AiChatMessage } from '../types';
import type { AiProviderView, AiApiKeyView } from '../types/models';

const isOpen = ref(false);
const position = reactive({ x: 100, y: 100 });
const isDragging = ref(false);
const snapState = ref<'none' | 'left' | 'right'>('none');
const isEdgeCollapsed = ref(false);

const dragStart = { x: 0, y: 0, origX: 0, origY: 0 };

// ------------------------
// 悬浮球拖拽贴边与位置持久化保存
// ------------------------
const BUBBLE_SIZE = 38;
const MARGIN = 16;
const BUBBLE_STORAGE_KEY = 'toolhub.ai_chat_bubble_position';

const bubblePos = reactive({ x: 0, y: 0 });
const isBubbleDragging = ref(false);
const bubbleDragStart = { x: 0, y: 0, origX: 0, origY: 0, moveDist: 0 };

function loadBubblePosition() {
  const defaultX = window.innerWidth - BUBBLE_SIZE - MARGIN;
  const defaultY = window.innerHeight - BUBBLE_SIZE - MARGIN;

  try {
    const raw = localStorage.getItem(BUBBLE_STORAGE_KEY);
    if (raw) {
      const parsed = JSON.parse(raw);
      if (typeof parsed.x === 'number' && typeof parsed.y === 'number') {
        const maxX = Math.max(MARGIN, window.innerWidth - BUBBLE_SIZE - MARGIN);
        const maxY = Math.max(MARGIN, window.innerHeight - BUBBLE_SIZE - MARGIN);
        bubblePos.x = Math.max(MARGIN, Math.min(parsed.x, maxX));
        bubblePos.y = Math.max(MARGIN, Math.min(parsed.y, maxY));
        return;
      }
    }
  } catch (e) {
    console.warn('Failed to parse saved bubble position:', e);
  }

  bubblePos.x = defaultX;
  bubblePos.y = defaultY;
}

function saveBubblePosition() {
  try {
    localStorage.setItem(BUBBLE_STORAGE_KEY, JSON.stringify({ x: bubblePos.x, y: bubblePos.y }));
  } catch (e) {
    console.warn('Failed to save bubble position:', e);
  }
}

function snapBubbleToEdge() {
  const maxX = window.innerWidth - BUBBLE_SIZE - MARGIN;
  const maxY = window.innerHeight - BUBBLE_SIZE - MARGIN;

  const distLeft = bubblePos.x - MARGIN;
  const distRight = maxX - bubblePos.x;

  if (distLeft < distRight) {
    bubblePos.x = MARGIN;
  } else {
    bubblePos.x = maxX;
  }

  bubblePos.y = Math.max(MARGIN, Math.min(bubblePos.y, maxY));
  saveBubblePosition();
}

function onBubbleMouseDown(e: MouseEvent) {
  if (e.button !== 0) return;
  isBubbleDragging.value = false;
  bubbleDragStart.x = e.clientX;
  bubbleDragStart.y = e.clientY;
  bubbleDragStart.origX = bubblePos.x;
  bubbleDragStart.origY = bubblePos.y;
  bubbleDragStart.moveDist = 0;

  window.addEventListener('mousemove', onBubbleMouseMove);
  window.addEventListener('mouseup', onBubbleMouseUp);
}

function onBubbleMouseMove(e: MouseEvent) {
  const dx = e.clientX - bubbleDragStart.x;
  const dy = e.clientY - bubbleDragStart.y;
  const dist = Math.hypot(dx, dy);
  bubbleDragStart.moveDist = dist;

  if (dist > 4) {
    isBubbleDragging.value = true;
  }

  const maxX = window.innerWidth - BUBBLE_SIZE;
  const maxY = window.innerHeight - BUBBLE_SIZE;

  bubblePos.x = Math.max(0, Math.min(bubbleDragStart.origX + dx, maxX));
  bubblePos.y = Math.max(0, Math.min(bubbleDragStart.origY + dy, maxY));
}

function onBubbleMouseUp() {
  window.removeEventListener('mousemove', onBubbleMouseMove);
  window.removeEventListener('mouseup', onBubbleMouseUp);

  if (bubbleDragStart.moveDist < 5) {
    toggleOpen();
  } else {
    snapBubbleToEdge();
  }

  setTimeout(() => {
    isBubbleDragging.value = false;
  }, 50);
}

function handleWindowResize() {
  const maxX = Math.max(MARGIN, window.innerWidth - BUBBLE_SIZE - MARGIN);
  const maxY = Math.max(MARGIN, window.innerHeight - BUBBLE_SIZE - MARGIN);
  if (bubblePos.x > maxX / 2) {
    bubblePos.x = maxX;
  } else {
    bubblePos.x = MARGIN;
  }
  bubblePos.y = Math.max(MARGIN, Math.min(bubblePos.y, maxY));
}

const aiSettingsStore = useAiSettingsStore();
const { t } = useI18n();
const {
  apiBase,
  hasApiKey,
  model: aiModel,
  activeProvider,
  activeKey,
} = storeToRefs(aiSettingsStore);
const currentApiBase = computed(() => activeProvider.value?.apiBase || apiBase.value);
const currentHasApiKey = computed(() => activeKey.value?.hasValue || hasApiKey.value);
const currentProviderName = computed(() => activeProvider.value?.name || t('aiChat.subtitle'));

// 供应商 & 模型弹出框选单控制
const isModelSelectorOpen = ref(false);
const isActivatedProviderDropdownOpen = ref(false);
const collapsedProvidersMap = ref<Record<string, boolean>>({});

const activatedProviders = computed(() => {
  return aiSettingsStore.providers.filter((p) => p.isEnabled !== false);
});

const displayProviders = computed(() => {
  if (activeProvider.value && activeProvider.value.isEnabled !== false) {
    return [activeProvider.value];
  }
  const firstActive = aiSettingsStore.providers.find((p) => p.isEnabled !== false);
  return firstActive ? [firstActive] : [];
});

function selectActivatedProvider(providerId: string): void {
  aiSettingsStore.selectProvider(providerId);
  const prov = aiSettingsStore.providers.find((p) => p.id === providerId);
  if (prov && prov.models && prov.models.length > 0 && prov.models[0]) {
    aiSettingsStore.selectModel(prov.models[0]);
  }
  isActivatedProviderDropdownOpen.value = false;
  aiSettingsStore.saveSettings();
}

function toggleProviderCollapse(providerId: string) {
  collapsedProvidersMap.value[providerId] = !collapsedProvidersMap.value[providerId];
}

function isProviderCollapsed(providerId: string): boolean {
  return Boolean(collapsedProvidersMap.value[providerId]);
}

function getActivatedKeysForProvider(prov: AiProviderView): AiApiKeyView[] {
  if (!prov.apiKeys) return [];
  return prov.apiKeys.filter((k) => k.isEnabled !== false);
}

function getKeyModels(prov: AiProviderView, key: AiApiKeyView): string[] {
  if (key.models && key.models.length > 0) {
    return key.models;
  }
  return prov.models ?? [];
}

function activateKeyAndModel(providerId: string, keyId: string, modelName: string): void {
  aiSettingsStore.selectProvider(providerId);
  aiSettingsStore.activeKeyId = keyId;
  aiSettingsStore.selectModel(modelName);
  isModelSelectorOpen.value = false;
  aiSettingsStore.saveSettings();
}

function getContextWindowBadge(modelName: string): string {
  const lower = modelName.toLowerCase();
  if (
    lower.includes('glm-5.2') ||
    lower.includes('glm-5.5') ||
    lower.includes('gemini-1.5') ||
    lower.includes('gemini-2')
  ) {
    return '1M';
  }
  if (
    lower.includes('glm-5-turbo') ||
    lower.includes('claude-3') ||
    lower.includes('claude-3-5') ||
    lower.includes('deepseek-r1')
  ) {
    return '204.8K';
  }
  if (
    lower.includes('gpt-4o') ||
    lower.includes('gpt-4-turbo') ||
    lower.includes('gpt-4') ||
    lower.includes('o1') ||
    lower.includes('o3')
  ) {
    return '128K';
  }
  if (lower.includes('deepseek') || lower.includes('qwen') || lower.includes('llama-3')) {
    return '128K';
  }
  if (lower.includes('gpt-3.5')) {
    return '16K';
  }
  return '128K';
}

const { messages, addMessage, appendMessage, clearMessages } = useQuikChat();

const copiedMessageId = ref<number | null>(null);

function copyMessageContent(content: string, msgId?: number): void {
  if (!content) return;
  navigator.clipboard.writeText(content);
  if (msgId !== undefined) {
    copiedMessageId.value = msgId;
    setTimeout(() => {
      if (copiedMessageId.value === msgId) {
        copiedMessageId.value = null;
      }
    }, 2000);
  }
}

function handleClearChat(): void {
  clearMessages();
  addMessage({
    content: t('aiChat.welcome'),
    userString: 'ai',
    align: 'left',
  });
}

function regenerateLastResponse(): void {
  if (isTyping.value || messages.value.length < 2) return;
  const lastUserMsg = [...messages.value].reverse().find((m) => m.align === 'right');
  if (!lastUserMsg) return;

  const lastMsg = messages.value[messages.value.length - 1];
  if (lastMsg && lastMsg.align === 'left') {
    messages.value.pop();
  }

  inputMessage.value = lastUserMsg.content;
  handleSendFromInput();
}

onMounted(() => {
  loadBubblePosition();

  position.x = window.innerWidth - 360 - 20;
  position.y = window.innerHeight - 560;
  snapState.value = 'right';

  window.addEventListener('resize', handleWindowResize);

  // 欢迎语
  setTimeout(() => {
    addMessage({
      content: t('aiChat.welcome'),
      userString: 'ai',
      align: 'left',
    });
    scrollToBottom();
  }, 300);
});

function toggleOpen() {
  isOpen.value = !isOpen.value;
  if (isOpen.value) {
    isEdgeCollapsed.value = false;
    const panelWidth = isExpandedWidth.value ? 780 : 360;
    const panelHeight = 520;

    let targetX =
      bubblePos.x < window.innerWidth / 2
        ? Math.max(MARGIN, bubblePos.x)
        : Math.min(window.innerWidth - panelWidth - MARGIN, bubblePos.x + BUBBLE_SIZE - panelWidth);

    let targetY = Math.min(
      window.innerHeight - panelHeight - MARGIN,
      Math.max(MARGIN, bubblePos.y + BUBBLE_SIZE - panelHeight)
    );

    position.x = Math.max(MARGIN, targetX);
    position.y = Math.max(MARGIN, targetY);

    if (bubblePos.x < window.innerWidth / 2) {
      snapState.value = 'left';
    } else {
      snapState.value = 'right';
    }

    scrollToBottom();
  }
}

const isExpandedWidth = ref(false);

function toggleExpandedWidth(): void {
  const oldWidth = isExpandedWidth.value ? 780 : 360;
  const rightEdge = position.x + oldWidth;

  isExpandedWidth.value = !isExpandedWidth.value;
  const newWidth = isExpandedWidth.value ? 780 : 360;

  // 如果靠右吸附或在屏幕右半侧，收起/展开时保持右边缘与右边框贴合
  if (snapState.value === 'right' || rightEdge >= window.innerWidth - 60) {
    position.x = window.innerWidth - newWidth - 20;
    snapState.value = 'right';
  } else if (rightEdge > window.innerWidth / 2) {
    let newX = rightEdge - newWidth;
    if (newX + newWidth > window.innerWidth - 20) {
      newX = window.innerWidth - newWidth - 20;
    }
    position.x = Math.max(20, newX);
  } else {
    let newX = position.x;
    if (newX + newWidth > window.innerWidth - 20) {
      newX = Math.max(20, window.innerWidth - newWidth - 20);
    }
    position.x = newX;
  }
}

function toggleEdgeCollapse() {
  isEdgeCollapsed.value = !isEdgeCollapsed.value;
}

function onMouseDown(e: MouseEvent) {
  isDragging.value = false;
  dragStart.x = e.clientX;
  dragStart.y = e.clientY;
  dragStart.origX = position.x;
  dragStart.origY = position.y;
  window.addEventListener('mousemove', onMouseMove);
  window.addEventListener('mouseup', onMouseUp);
}

function onMouseMove(e: MouseEvent) {
  isDragging.value = true;
  isEdgeCollapsed.value = false;

  const width = isExpandedWidth.value ? 780 : 360;
  const height = 520;
  const maxX = window.innerWidth - width;
  const maxY = window.innerHeight - height;

  const rawX = dragStart.origX + (e.clientX - dragStart.x);
  const rawY = dragStart.origY + (e.clientY - dragStart.y);

  position.x = Math.max(0, Math.min(rawX, maxX));
  position.y = Math.max(0, Math.min(rawY, maxY));
}

function onMouseUp() {
  window.removeEventListener('mousemove', onMouseMove);
  window.removeEventListener('mouseup', onMouseUp);

  setTimeout(() => {
    isDragging.value = false;
  }, 0);

  const width = isExpandedWidth.value ? 780 : 360;
  const maxX = window.innerWidth - width;
  const snapDist = 50;

  if (position.x < snapDist) {
    position.x = 0;
    snapState.value = 'left';
    isEdgeCollapsed.value = true;
  } else if (position.x > maxX - snapDist) {
    position.x = maxX;
    snapState.value = 'right';
    isEdgeCollapsed.value = true;
  } else {
    snapState.value = 'none';
    isEdgeCollapsed.value = false;
  }
}

// ------------------------
// Chat 通信模块 (接入 QuikChat Headless)
// ------------------------
const inputMessage = ref('');
const isTyping = ref(false);
const messageListRef = ref<HTMLElement | null>(null);

function scrollToBottom() {
  nextTick(() => {
    if (messageListRef.value) {
      messageListRef.value.scrollTop = messageListRef.value.scrollHeight + 100;
    }
  });
}

// 原生系统 Prompt
const systemContext: AiChatMessage = { role: 'system', content: 'You are a helpful assistant.' };

async function handleSendFromInput() {
  if (!inputMessage.value.trim() || isTyping.value) return;

  const question = inputMessage.value.trim();
  inputMessage.value = '';

  addMessage({
    content: question,
    userString: 'user',
    align: 'right',
  });
  scrollToBottom();

  if (!currentApiBase.value || !aiModel.value || !currentHasApiKey.value) {
    addMessage({
      content: t('aiChat.configError'),
      userString: 'system',
      align: 'left',
    });
    scrollToBottom();
    return;
  }

  isTyping.value = true;

  const aiMsg = addMessage({
    content: '',
    userString: 'ai',
    align: 'left',
  });

  const aiId = aiMsg?.msgid;

  if (aiId === undefined) {
    isTyping.value = false;
    return;
  }
  scrollToBottom();

  try {
    const apiMessages: AiChatMessage[] = [systemContext];
    // 聚合 messages
    for (const msg of messages.value) {
      // 不包含刚发出的自己为空的消息
      if (msg.msgid !== aiId && msg.userString !== 'system' && msg.content) {
        apiMessages.push({
          role: msg.align === 'right' ? 'user' : 'assistant',
          content: msg.content,
        });
      }
    }

    aiSettingsStore.sendChat(
      apiMessages,
      (content) => {
        appendMessage(aiId, content);
        scrollToBottom();
      },
      (result) => {
        if (!result.success) {
          appendMessage(
            aiId,
            t('aiChat.errorFormat', { error: result.message ?? t('aiChat.requestFailed') })
          );
          scrollToBottom();
        }

        isTyping.value = false;
      }
    );
  } catch (err: unknown) {
    const errorMessage = err instanceof Error ? err.message : String(err);
    appendMessage(aiId, t('aiChat.errorFormat', { error: errorMessage }));
    scrollToBottom();
    isTyping.value = false;
  }
}
</script>

<template>
  <div class="ai-chat-widget">
    <!-- 悬浮收缩球（支持沿屏幕边缘自由拖动与位置记忆） -->
    <Transition name="fade-scale">
      <div
        v-show="!isOpen"
        :style="{ left: bubblePos.x + 'px', top: bubblePos.y + 'px' }"
        class="fixed z-90 flex h-9.5 w-9.5 cursor-move select-none items-center justify-center rounded-full bg-linear-to-tr from-accent to-blue-500 text-white shadow-2xl hover:scale-110 hover:shadow-accent/40 active:scale-95 touch-none"
        :class="
          isBubbleDragging
            ? 'transition-none scale-105 shadow-accent/50'
            : 'transition-[left,top,transform] duration-300 ease-out'
        "
        @mousedown="onBubbleMouseDown"
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          class="h-4.5 w-4.5 pointer-events-none"
          fill="none"
          viewBox="0 0 24 24"
          stroke="currentColor"
          stroke-width="1.8"
        >
          <path
            stroke-linecap="round"
            stroke-linejoin="round"
            d="M8 10h.01M12 10h.01M16 10h.01M9 16H5a2 2 0 01-2-2V6a2 2 0 012-2h14a2 2 0 012 2v8a2 2 0 01-2 2h-5l-5 5v-5z"
          />
        </svg>
      </div>
    </Transition>

    <!-- 弹出的可拖动面板 -->
    <Transition name="chat-panel">
      <div
        v-if="isOpen"
        :style="{ left: position.x + 'px', top: position.y + 'px' }"
        class="fixed z-100 flex flex-col overflow-visible rounded-md shadow-[0_20px_60px_-15px_rgba(0,0,0,0.4)]"
        :class="[
          isDragging ? 'transition-none' : 'transition-all duration-300 ease-out',
          isExpandedWidth ? 'h-[520px] w-[780px] max-w-[calc(100vw-60px)]' : 'h-[520px] w-[360px]',
          {
            '-translate-x-full': isEdgeCollapsed && snapState === 'left',
            'translate-x-full': isEdgeCollapsed && snapState === 'right',
          }
        ]"
      >
        <!-- 主内容包裹层 -->
        <div
          class="flex h-full w-full flex-col overflow-hidden rounded-md border border-border/60 bg-editor/80 backdrop-blur-3xl"
        >
          <!-- Header (可拖拽区：高度减半 px-3 py-1.5) -->
          <div
            class="flex cursor-move select-none items-center justify-between border-b border-border/40 bg-white/5 px-3 py-1.5"
            @mousedown="onMouseDown"
          >
            <div class="flex items-center gap-2">
              <div
                class="flex h-5 w-5 items-center justify-center rounded-md bg-linear-to-br from-accent to-blue-600 text-white shadow-xs"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  class="h-3.5 w-3.5"
                  viewBox="0 0 20 20"
                  fill="currentColor"
                >
                  <path
                    fill-rule="evenodd"
                    d="M10 2a1 1 0 00-1 1v1a1 1 0 002 0V3a1 1 0 00-1-1zM4 4h3a3 3 0 006 0h3a2 2 0 012 2v9a2 2 0 01-2 2H4a2 2 0 01-2-2V6a2 2 0 012-2zm2.5 7a1.5 1.5 0 100-3 1.5 1.5 0 000 3zm2.45 4a2.5 2.5 0 10-4.9 0h4.9zM12 9.5a1.5 1.5 0 100-3 1.5 1.5 0 000 3zm-1.05 5.5a2.5 2.5 0 104.9 0h-4.9z"
                    clip-rule="evenodd"
                  />
                </svg>
              </div>
              <div class="flex items-center gap-1.5 min-w-0">
                <span class="text-xs font-semibold tracking-wide text-foreground leading-tight truncate">
                  {{ t('aiChat.title') }}
                </span>
                <span class="max-w-28 truncate text-[10px] text-muted leading-tight">
                  {{ currentProviderName }}
                </span>
              </div>
            </div>
            <div class="flex items-center gap-0.5">
              <!-- 清空对话按钮 -->
              <button
                type="button"
                class="rounded p-1 text-muted transition-colors hover:bg-hovered/80 hover:text-danger active:scale-95 cursor-pointer"
                title="清空当前对话记录"
                @click.stop="handleClearChat"
              >
                <svg class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                  <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M19 7l-.867 12.142A2 2 0 0116.138 21H7.862a2 2 0 01-1.995-1.858L5 7m5 4v6m4-6v6m1-10V4a1 1 0 00-1-1h-4a1 1 0 00-1 1v3M4 7h16" />
                </svg>
              </button>
              <!-- 宽屏展开/恢复模式切换按钮 -->
              <button
                type="button"
                class="rounded p-1 text-muted transition-colors hover:bg-hovered/80 hover:text-foreground active:scale-95 cursor-pointer"
                :title="isExpandedWidth ? '恢复标准宽度 (360px)' : '展开宽屏模式 (820px 红框宽度)'"
                @click.stop="toggleExpandedWidth"
              >
                <svg v-if="!isExpandedWidth" class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                  <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M4 8V4m0 0h4M4 4l5 5m11-1V4m0 0h-4m4 0l-5 5M4 16v4m0 0h4m-4 0l5-5m11 5l-5-5m5 5v-4m0 4h-4" />
                </svg>
                <svg v-else class="h-3.5 w-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                  <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M9 15L4 20m0 0h4m-4 0v-4m11 4l5-5m-5 5v-4m5 4h-4M9 9L4 4m0 0h4m-4 0v4m11-4l5 5m-5-5v4m5-4h-4" />
                </svg>
              </button>
              <!-- 关闭按钮 -->
              <button
                class="rounded p-1 text-muted transition-colors hover:bg-hovered/80 hover:text-foreground active:scale-95 cursor-pointer"
                @click.stop="toggleOpen"
              >
                <svg
                  xmlns="http://www.w3.org/2000/svg"
                  class="h-4 w-4"
                  fill="none"
                  viewBox="0 0 24 24"
                  stroke="currentColor"
                  stroke-width="2"
                >
                  <path stroke-linecap="round" stroke-linejoin="round" d="M6 18L18 6M6 6l12 12" />
                </svg>
              </button>
            </div>
          </div>

          <!-- 聊天流 -->
          <div
            ref="messageListRef"
            class="scrollbar-thin scrollbar-thumb-border/60 scrollbar-track-transparent flex-1 scroll-smooth overflow-y-auto p-4 space-y-4"
          >
            <template v-for="msg in messages" :key="msg.msgid">
              <!-- AI Message -->
              <div v-if="msg.align === 'left'" class="group relative flex items-start gap-2.5 pr-8">
                <div
                  class="mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-md bg-accent/10 text-[9px] font-bold text-accent"
                >
                  AI
                </div>
                <div class="flex flex-col gap-1 min-w-0 flex-1">
                  <div
                    class="rounded-md rounded-tl-xs border border-border/30 bg-sidebar/80 px-2.5 py-1.5 text-xs leading-relaxed text-foreground shadow-xs whitespace-pre-wrap break-words"
                  >
                    {{ msg.content }}
                  </div>
                  <!-- Message Action Buttons (Copy / Regenerate) -->
                  <div class="flex items-center gap-2.5 px-1 text-[11px] text-muted opacity-0 group-hover:opacity-100 transition-opacity">
                    <button
                      type="button"
                      class="flex items-center gap-1 hover:text-foreground cursor-pointer transition-colors"
                      title="复制回答"
                      @click="copyMessageContent(msg.content, msg.msgid)"
                    >
                      <svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                        <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M8 16H6a2 2 0 01-2-2V6a2 2 0 012-2h8a2 2 0 012 2v2m-6 12h8a2 2 0 002-2v-8a2 2 0 00-2-2h-8a2 2 0 00-2 2v8a2 2 0 002 2z" />
                      </svg>
                      <span>{{ copiedMessageId === msg.msgid ? '已复制' : '复制' }}</span>
                    </button>

                    <button
                      v-if="messages.indexOf(msg) === messages.length - 1"
                      type="button"
                      class="flex items-center gap-1 hover:text-accent cursor-pointer transition-colors"
                      title="重新生成"
                      @click="regenerateLastResponse"
                    >
                      <svg class="h-3 w-3" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                        <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M4 4v5h.582m15.356 2A8.001 8.001 0 004.582 9m0 0H9m11 11v-5h-.581m0 0a8.003 8.003 0 01-15.357-2m15.357 2H15" />
                      </svg>
                      <span>重新生成</span>
                    </button>
                  </div>
                </div>
              </div>

              <!-- User Message -->
              <div v-else class="flex items-end justify-end gap-2.5 pl-8">
                <div
                  class="rounded-md rounded-tr-xs bg-accent px-2.5 py-1.5 text-xs leading-relaxed text-white shadow-xs whitespace-pre-wrap break-words"
                >
                  {{ msg.content }}
                </div>
              </div>
            </template>

            <!-- Typing indicator -->
            <div v-if="isTyping" class="flex items-start gap-2.5 pr-8 opacity-70">
              <div
                class="mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-md bg-accent/10 text-[9px] font-bold text-accent"
              >
                AI
              </div>
              <div
                class="flex items-center gap-1.5 rounded-md rounded-tl-xs border border-border/30 bg-sidebar/80 px-2.5 py-1.5 text-xs text-foreground shadow-xs"
              >
                <span class="h-1.5 w-1.5 animate-bounce rounded-full bg-current"></span>
                <span
                  class="h-1.5 w-1.5 animate-bounce rounded-full bg-current"
                  style="animation-delay: 0.15s"
                ></span>
                <span
                  class="h-1.5 w-1.5 animate-bounce rounded-full bg-current"
                  style="animation-delay: 0.3s"
                ></span>
              </div>
            </div>
          </div>

          <!-- 供应商与激活 Key/模型选择弹窗 Popover -->
          <Transition name="fade-scale">
            <div
              v-if="isModelSelectorOpen"
              class="absolute bottom-16 right-3 left-3 z-120 flex flex-col max-h-80 overflow-hidden rounded-md border border-border/80 bg-sidebar/95 p-2.5 shadow-2xl backdrop-blur-2xl space-y-2 text-xs"
            >
              <div class="flex items-center justify-between border-b border-border/40 pb-1.5 px-1">
                <div class="flex items-center gap-1.5 font-semibold text-foreground">
                  <svg class="h-3.5 w-3.5 text-accent shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                    <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M19 11H5m14 0a2 2 0 012 2v6a2 2 0 01-2 2H5a2 2 0 01-2-2v-6a2 2 0 01-2-2m14 0V9a2 2 0 00-2-2M5 11V9a2 2 0 012-2m0 0V5a2 2 0 012-2h6a2 2 0 012 2v2M7 7h10" />
                  </svg>
                  <span>选择激活 Key 与模型</span>
                </div>
                <button
                  type="button"
                  class="text-muted hover:text-foreground p-0.5 rounded hover:bg-hovered transition-colors"
                  @click="isModelSelectorOpen = false"
                >
                  &times;
                </button>
              </div>

              <!-- 选中的供应商及激活 Key 折叠分类 -->
              <div class="flex-1 overflow-y-auto space-y-2 pr-1">
                <div
                  v-for="prov in displayProviders"
                  :key="prov.id"
                  class="rounded-md border border-border/50 bg-editor/50 overflow-hidden"
                >
                  <!-- 供应商 Header -->
                  <div
                    class="flex items-center justify-between px-2.5 py-1.5 bg-sidebar/60 border-b border-border/30 cursor-pointer select-none"
                    @click="toggleProviderCollapse(prov.id)"
                  >
                    <div class="flex items-center gap-2 min-w-0">
                      <span class="font-semibold text-foreground truncate">{{ prov.name }}</span>
                    </div>

                    <div class="flex items-center gap-2 shrink-0">
                      <span class="h-2 w-2 rounded-full bg-emerald-500 shadow-[0_0_6px_rgba(16,185,129,0.5)]" />
                      <svg
                        class="h-3.5 w-3.5 text-muted transition-transform duration-200"
                        :class="isProviderCollapsed(prov.id) ? '' : 'rotate-180'"
                        fill="none"
                        viewBox="0 0 24 24"
                        stroke="currentColor"
                      >
                        <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M19 9l-7 7-7-7" />
                      </svg>
                    </div>
                  </div>

                  <!-- 供应商下属已激活的 Key 列表及模型 -->
                  <div v-show="!isProviderCollapsed(prov.id)" class="p-1.5 space-y-1.5">
                    <div
                      v-for="key in getActivatedKeysForProvider(prov)"
                      :key="key.id"
                      class="rounded border border-border/40 bg-sidebar/30 p-1.5 space-y-1"
                    >
                      <!-- Key 标识与掩码 -->
                      <div class="flex items-center justify-between px-1 text-[11px] text-muted">
                        <span class="font-medium text-accent truncate">🔑 {{ key.name }}</span>
                        <span class="font-mono text-[10px] text-muted/70">{{ key.maskedValue }}</span>
                      </div>

                      <!-- Key 关联模型列表 -->
                      <div class="space-y-0.5">
                        <div
                          v-for="mName in getKeyModels(prov, key)"
                          :key="mName"
                          class="flex items-center justify-between px-2 py-1 rounded text-xs cursor-pointer transition-colors"
                          :class="prov.id === activeProvider?.id && key.id === activeKey?.id && mName === aiModel ? 'bg-accent/20 border border-accent/50 text-accent font-semibold' : 'hover:bg-hovered/50 text-foreground'"
                          @click="activateKeyAndModel(prov.id, key.id, mName)"
                        >
                          <span class="font-mono text-xs truncate">{{ mName }}</span>
                          <div class="flex items-center gap-1.5 shrink-0">
                            <span class="rounded bg-border/60 px-1 py-0.5 text-[9px] text-muted font-mono">
                              {{ getContextWindowBadge(mName) }}
                            </span>
                            <input
                              type="radio"
                              :name="`key-model-${prov.id}-${key.id}`"
                              :checked="prov.id === activeProvider?.id && key.id === activeKey?.id && mName === aiModel"
                              class="h-3 w-3 text-accent border-border focus:ring-accent cursor-pointer"
                              @change="activateKeyAndModel(prov.id, key.id, mName)"
                            />
                          </div>
                        </div>

                        <p v-if="getKeyModels(prov, key).length === 0" class="p-1 text-center text-[10px] text-muted">
                          该 Key 暂无已关联模型
                        </p>
                      </div>
                    </div>

                    <p v-if="getActivatedKeysForProvider(prov).length === 0" class="p-2 text-center text-[10px] text-muted">
                      该供应商暂无已激活的 Key
                    </p>
                  </div>
                </div>

                <div v-if="activatedProviders.length === 0" class="p-4 text-center text-xs text-muted">
                  暂无已激活的供应商
                </div>
              </div>
            </div>
          </Transition>

          <!-- 输入控制栏 -->
          <div class="border-t border-border/40 bg-sidebar/50 p-2.5">
            <div
              class="flex flex-col rounded-md border border-border/80 bg-editor/80 shadow-inner transition-colors focus-within:border-accent/60 p-2 space-y-1.5"
            >
              <textarea
                v-model="inputMessage"
                rows="2"
                class="w-full resize-none bg-transparent px-1 py-1 text-xs text-foreground outline-none placeholder:text-muted/60"
                :placeholder="t('aiChat.placeholder')"
                @keyup.enter.exact.prevent="handleSendFromInput"
              ></textarea>

              <div class="flex items-center justify-between gap-2 border-t border-border/30 pt-1.5">
                <!-- 已激活供应商单选下拉选单 -->
                <div class="relative shrink-0">
                  <button
                    type="button"
                    class="flex h-6 items-center gap-1.5 rounded border border-border/60 bg-sidebar/90 px-2 py-0.5 text-[11px] text-foreground hover:border-accent/60 transition-colors cursor-pointer max-w-36 truncate"
                    title="切换已激活的供应商"
                    @click="isActivatedProviderDropdownOpen = !isActivatedProviderDropdownOpen"
                  >
                    <span class="h-1.5 w-1.5 rounded-full bg-emerald-500 shadow-[0_0_4px_rgba(16,185,129,0.6)] shrink-0" />
                    <span class="truncate font-medium text-xs">{{ currentProviderName }}</span>
                    <svg class="h-3 w-3 text-muted shrink-0 ml-0.5" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="M19 9l-7 7-7-7" />
                    </svg>
                  </button>

                  <!-- 已激活供应商单选弹窗 -->
                  <Transition name="fade-scale">
                    <div
                      v-if="isActivatedProviderDropdownOpen"
                      class="absolute bottom-8 left-0 z-130 w-44 rounded-md border border-border bg-sidebar/95 p-1 shadow-xl backdrop-blur-xl space-y-0.5 text-xs"
                    >
                      <div class="px-2 py-1 border-b border-border/40 text-[10px] text-muted font-medium flex items-center justify-between">
                        <span>已激活供应商</span>
                        <span class="text-[9px] bg-emerald-500/10 text-emerald-400 px-1 rounded font-mono">单选</span>
                      </div>

                      <div
                        v-for="prov in activatedProviders"
                        :key="prov.id"
                        class="flex items-center justify-between px-2 py-1.5 rounded text-xs cursor-pointer transition-colors"
                        :class="prov.id === activeProvider?.id ? 'bg-accent/15 text-accent font-medium border border-accent/30' : 'hover:bg-hovered/60 text-foreground'"
                        @click="selectActivatedProvider(prov.id)"
                      >
                        <span class="truncate">{{ prov.name }}</span>
                        <!-- Radio dot -->
                        <input
                          type="radio"
                          name="activated-provider-radio"
                          :checked="prov.id === activeProvider?.id"
                          class="h-3 w-3 text-accent border-border focus:ring-accent cursor-pointer"
                          @change="selectActivatedProvider(prov.id)"
                        />
                      </div>

                      <div v-if="activatedProviders.length === 0" class="p-2 text-center text-[11px] text-muted">
                        暂无已激活供应商
                      </div>
                    </div>
                  </Transition>
                </div>

                <!-- 右侧：模型选择按钮 + 发送按钮 -->
                <div class="flex items-center gap-1.5 min-w-0">
                  <button
                    type="button"
                    class="flex h-6.5 items-center gap-1.5 rounded-md border border-border/60 bg-sidebar/90 px-2 py-0.5 text-xs text-foreground hover:border-accent/60 transition-colors cursor-pointer max-w-44 truncate"
                    @click="isModelSelectorOpen = !isModelSelectorOpen"
                  >
                    <svg class="h-3.5 w-3.5 text-accent shrink-0" fill="none" viewBox="0 0 24 24" stroke="currentColor">
                      <path stroke-linecap="round" stroke-linejoin="round" stroke-width="1.8" d="M20 7l-8-4-8 4m16 0l-8 4m8-4v10l-8 4m0-10L4 7m8 4v10M4 7v10l8 4" />
                    </svg>
                    <span class="truncate font-mono text-[11px]">
                      {{ aiModel || '未选择模型' }}
                    </span>
                  </button>

                  <button
                    type="button"
                    class="flex h-6.5 w-6.5 shrink-0 items-center justify-center rounded-md bg-accent text-white shadow-xs transition hover:bg-accent/90 active:scale-95 disabled:opacity-40"
                    :disabled="!inputMessage.trim() || isTyping"
                    @click="handleSendFromInput"
                  >
                    <svg
                      xmlns="http://www.w3.org/2000/svg"
                      class="h-4 w-4"
                      fill="none"
                      viewBox="0 0 24 24"
                      stroke="currentColor"
                      stroke-width="2.2"
                    >
                      <path
                        stroke-linecap="round"
                        stroke-linejoin="round"
                        d="M5 10l7-7m0 0l7 7m-7-7v18"
                      />
                    </svg>
                  </button>
                </div>
              </div>
            </div>
          </div>
        </div>

        <!-- 左侧展开/收起宽屏模式把手 -->
        <div
          v-if="!isEdgeCollapsed"
          class="absolute -left-5 top-1/2 z-10 flex h-20 w-5 -translate-y-1/2 cursor-pointer items-center justify-center rounded-l-md border border-r-0 border-border/60 bg-editor/90 text-muted shadow-lg backdrop-blur transition-all duration-300 hover:bg-accent hover:text-white"
          :title="isExpandedWidth ? '收起为标准宽度 (360px)' : '展开宽屏模式 (820px 红框宽度)'"
          @click.stop="toggleExpandedWidth"
        >
          <svg
            xmlns="http://www.w3.org/2000/svg"
            class="h-4 w-4 transition-transform duration-300"
            :class="isExpandedWidth ? 'rotate-180' : ''"
            fill="none"
            viewBox="0 0 24 24"
            stroke="currentColor"
            stroke-width="2.5"
          >
            <path stroke-linecap="round" stroke-linejoin="round" d="M15 19l-7-7 7-7" />
          </svg>
        </div>

        <!-- 边缘贴边折叠/展开标签 (红框标签) -->
        <div
          v-if="snapState === 'left' || snapState === 'right'"
          class="absolute top-1/2 z-10 flex h-20 w-5 -translate-y-1/2 cursor-pointer items-center justify-center border border-border/60 bg-editor/90 text-muted shadow-lg backdrop-blur transition-all duration-300 hover:bg-accent hover:text-white"
          :class="
            snapState === 'left'
              ? '-right-[19px] rounded-r-lg border-l-0'
              : '-left-[19px] rounded-l-lg border-r-0'
          "
          :title="isEdgeCollapsed ? '展开 AI 引擎助手' : '收起至边缘标签'"
          @click.stop="toggleEdgeCollapse"
        >
          <!-- SVG 箭头 -->
          <svg
            v-if="snapState === 'left'"
            xmlns="http://www.w3.org/2000/svg"
            class="h-4 w-4 transition-transform duration-300"
            fill="none"
            viewBox="0 0 24 24"
            stroke="currentColor"
            stroke-width="2.5"
          >
            <path
              stroke-linecap="round"
              stroke-linejoin="round"
              :d="isEdgeCollapsed ? 'M9 5l7 7-7 7' : 'M15 19l-7-7 7-7'"
            />
          </svg>
          <svg
            v-else
            xmlns="http://www.w3.org/2000/svg"
            class="h-4 w-4 transition-transform duration-300"
            fill="none"
            viewBox="0 0 24 24"
            stroke="currentColor"
            stroke-width="2.5"
          >
            <path
              stroke-linecap="round"
              stroke-linejoin="round"
              :d="isEdgeCollapsed ? 'M15 19l-7-7 7-7' : 'M9 5l7 7-7 7'"
            />
          </svg>
        </div>
      </div>
    </Transition>
  </div>
</template>

<style scoped>
.fade-scale-enter-active,
.fade-scale-leave-active {
  transition: all 0.3s cubic-bezier(0.4, 0, 0.2, 1);
}
.fade-scale-enter-from,
.fade-scale-leave-to {
  opacity: 0;
  transform: scale(0.8);
}

.chat-panel-enter-active,
.chat-panel-leave-active {
  transition: all 0.35s cubic-bezier(0.16, 1, 0.3, 1);
}
.chat-panel-enter-from,
.chat-panel-leave-to {
  opacity: 0;
  transform: translateY(20px) scale(0.95);
}
</style>
