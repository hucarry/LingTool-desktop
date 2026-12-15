<script setup lang="ts">
import { computed } from 'vue';
import { latestResult } from '../../utils/pluginResult';
const props = defineProps<{ chunks: string[] }>();
const result = computed(() => latestResult(props.chunks));
</script>
<template>
  <details
    v-if="result"
    class="max-h-52 shrink-0 overflow-auto border-b border-border bg-accent-soft px-3 py-2 text-sm text-foreground"
  >
    <summary class="cursor-pointer truncate font-semibold text-accent">
      {{ result.title }} <span class="ml-2 font-normal text-foreground">{{ result.summary }}</span>
    </summary>
    <div class="mt-2 space-y-1 break-all">
      <p class="whitespace-pre-wrap">{{ result.summary }}</p>
      <code v-for="(file, index) in result.files" :key="index" class="block select-text">{{
        file
      }}</code>
      <pre v-if="Object.keys(result.data).length" class="select-text whitespace-pre-wrap">{{
        JSON.stringify(result.data, null, 2)
      }}</pre>
    </div>
  </details>
</template>
