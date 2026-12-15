import { reactive, ref, onMounted, onBeforeUnmount } from 'vue';
export function useAiChatPosition(scrollToBottom: () => void) {
  let bubbleTimer: number | undefined;
  let panelTimer: number | undefined;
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

    clearTimeout(bubbleTimer);
    bubbleTimer = window.setTimeout(() => {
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

  onMounted(() => {
    loadBubblePosition();

    position.x = window.innerWidth - 360 - 20;
    position.y = window.innerHeight - 560;
    snapState.value = 'right';

    window.addEventListener('resize', handleWindowResize);
  });
  onBeforeUnmount(() => {
    window.removeEventListener('resize', handleWindowResize);
    window.removeEventListener('mousemove', onMouseMove);
    window.removeEventListener('mouseup', onMouseUp);
    window.removeEventListener('mousemove', onBubbleMouseMove);
    window.removeEventListener('mouseup', onBubbleMouseUp);
    clearTimeout(bubbleTimer);
    clearTimeout(panelTimer);
  });
  function toggleOpen() {
    isOpen.value = !isOpen.value;
    if (isOpen.value) {
      isEdgeCollapsed.value = false;
      const panelWidth = isExpandedWidth.value ? 780 : 360;
      const panelHeight = 520;

      const targetX =
        bubblePos.x < window.innerWidth / 2
          ? Math.max(MARGIN, bubblePos.x)
          : Math.min(
              window.innerWidth - panelWidth - MARGIN,
              bubblePos.x + BUBBLE_SIZE - panelWidth
            );

      const targetY = Math.min(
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

    clearTimeout(panelTimer);
    panelTimer = window.setTimeout(() => {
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

  return {
    isOpen,
    position,
    isDragging,
    snapState,
    isEdgeCollapsed,
    bubblePos,
    isBubbleDragging,
    onBubbleMouseDown,
    toggleOpen,
    isExpandedWidth,
    toggleExpandedWidth,
    toggleEdgeCollapse,
    onMouseDown,
  };
}
