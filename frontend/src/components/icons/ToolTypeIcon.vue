<script setup lang="ts">
import type { ToolType } from '../../types';

defineProps<{
  type: ToolType | string;
}>();
</script>

<template>
  <!-- 1. Python: 官方经典双色精准 Logo -->
  <svg v-if="type === 'python'" viewBox="0 0 24 24" class="h-3.5 w-3.5" aria-hidden="true">
    <path
      fill="#3776AB"
      d="M11.914 1c-5.82 0-5.714 2.52-5.714 5.25v2.73h5.82v.82H3.87S0 9.38 0 15.12c0 5.74 3.38 5.53 3.38 5.53h2.01v-2.66s-.11-3.15 3.38-3.15h5.71s3.26.08 3.26-2.95V6.25S18.12 1 11.91 1zm-3.08 1.71a.97.97 0 1 1 0 1.95.97.97 0 0 1 0-1.95z"
    />
    <path
      fill="#FFD43B"
      d="M12.09 23c5.82 0 5.71-2.52 5.71-5.25v-2.73h-5.82v-.82h8.15S24 14.62 24 8.88c0-5.74-3.38-5.53-3.38-5.53h-2.01v2.66s.11 3.15-3.38 3.15h-5.71s-3.26-.08-3.26 2.95v5.25S5.88 23 12.09 23zm3.08-1.71a.97.97 0 1 1 0-1.95.97.97 0 0 1 0 1.95z"
    />
  </svg>

  <!-- 2. Node.js: 官方 Node 3D 六边形 Logo -->
  <svg v-else-if="type === 'node'" viewBox="0 0 24 24" class="h-3.5 w-3.5" aria-hidden="true">
    <path
      fill="#5FA04E"
      d="M12 1.75L2.5 7.23v10.54L12 23.25l9.5-5.48V7.23L12 1.75zm-1.5 13.5l-3.5-2.02v-3.96l3.5 2.02v3.96zm.75-5.19L7.75 8.16l4.25-2.45 4.25 2.45-4.25 2.45zm4.25 5.19l-3.5 2.02v-3.96l3.5-2.02v3.96z"
    />
  </svg>

  <!-- 3. Command: 极客命令行窗口徽章 -->
  <svg
    v-else-if="type === 'command'"
    viewBox="0 0 24 24"
    class="h-3.5 w-3.5"
    fill="none"
    aria-hidden="true"
  >
    <rect
      x="2"
      y="3"
      width="20"
      height="18"
      rx="3"
      fill="#1E293B"
      stroke="#475569"
      stroke-width="1.2"
    />
    <path d="M2 7h20" stroke="#334155" stroke-width="1" />
    <circle cx="5" cy="5" r="0.75" fill="#EF4444" />
    <circle cx="7.5" cy="5" r="0.75" fill="#F59E0B" />
    <circle cx="10" cy="5" r="0.75" fill="#10B981" />
    <path
      d="M6.5 11.5l2.5 2.5-2.5 2.5"
      stroke="#10B981"
      stroke-width="1.8"
      stroke-linecap="round"
      stroke-linejoin="round"
    />
    <path d="M12 16.5h4.5" stroke="#94A3B8" stroke-width="1.8" stroke-linecap="round" />
  </svg>

  <!-- 4. Executable: 纯圆润大写 "EXE" 字符图标（精准尺寸与 Python 对齐） -->
  <svg
    v-else-if="type === 'executable'"
    viewBox="0 0 24 24"
    class="h-3.5 w-3.5"
    fill="none"
    aria-hidden="true"
  >
    <!-- 第一个圆润大写字母 'E' -->
    <path
      d="M7.8 4.2H2.5v15.6h5.3"
      stroke="#38BDF8"
      stroke-width="2.4"
      stroke-linecap="round"
      stroke-linejoin="round"
    />
    <path d="M2.5 12.0h4.3" stroke="#38BDF8" stroke-width="2.4" stroke-linecap="round" />

    <!-- 中间圆润大写字母 'X' -->
    <path d="M9.8 4.2L14.2 19.8" stroke="#60A5FA" stroke-width="2.4" stroke-linecap="round" />
    <path d="M14.2 4.2L9.8 19.8" stroke="#60A5FA" stroke-width="2.4" stroke-linecap="round" />

    <!-- 第二个圆润大写字母 'E' -->
    <path
      d="M21.5 4.2h-5.3v15.6h5.3"
      stroke="#38BDF8"
      stroke-width="2.4"
      stroke-linecap="round"
      stroke-linejoin="round"
    />
    <path d="M16.2 12.0h4.3" stroke="#38BDF8" stroke-width="2.4" stroke-linecap="round" />
  </svg>

  <!-- 5. URL: 全球全域 Web 网页链接球体 -->
  <svg
    v-else-if="type === 'url'"
    viewBox="0 0 24 24"
    class="h-3.5 w-3.5 text-sky-400"
    fill="none"
    stroke="currentColor"
    stroke-linecap="round"
    stroke-linejoin="round"
    stroke-width="1.8"
    aria-hidden="true"
  >
    <circle cx="12" cy="12" r="9" />
    <path d="M3.6 9h16.8M3.6 15h16.8" />
    <path d="M11.5 3a17 17 0 0 0 0 18M12.5 3a17 17 0 0 1 0 18" />
  </svg>

  <!-- Fallback: 默认兜底图标 -->
  <svg
    v-else
    viewBox="0 0 24 24"
    class="h-3.5 w-3.5 text-muted"
    fill="none"
    stroke="currentColor"
    stroke-linecap="round"
    stroke-linejoin="round"
    stroke-width="1.8"
    aria-hidden="true"
  >
    <rect x="4" y="5" width="16" height="14" rx="2" />
    <path d="M8 10l2 2-2 2M13 14h3" />
  </svg>
</template>
