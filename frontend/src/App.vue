<script setup lang="ts">
import { onBeforeUnmount, onMounted } from 'vue';
import { storeToRefs } from 'pinia';

import ErrorBoundary from './components/ErrorBoundary.vue';
import NotificationViewport from './components/NotificationViewport.vue';
import AiChatWidget from './components/AiChatWidget.vue';
import ToolSearch from './components/ToolSearch.vue';
import WorkbenchLayout from './components/layout/WorkbenchLayout.vue';
import { defineAsyncComponent } from 'vue';

const ToolRunner = defineAsyncComponent(() => import('./components/ToolRunner.vue'));
import { useBridgeBootstrap } from './composables/useBridgeBootstrap';
import { useSettingsStore } from './stores/settings';
import { useToolsStore } from './stores/tools';
import { useAiSettingsStore } from './stores/aiSettings';

const bootstrap = useBridgeBootstrap();
const toolsStore = useToolsStore();
const settingsStore = useSettingsStore();
const aiSettingsStore = useAiSettingsStore();
const { runnerVisible, runtimeOverride, activeTool } = storeToRefs(toolsStore);
const { defaultPythonPath, defaultNodePath } = storeToRefs(settingsStore);
const { isCloudModelEnabled } = storeToRefs(aiSettingsStore);

onMounted(() => {
  bootstrap.init();
});

onBeforeUnmount(() => {
  bootstrap.dispose();
});
</script>

<template>
  <ErrorBoundary>
    <WorkbenchLayout />
    <ToolSearch />

    <ToolRunner
      v-model:visible="runnerVisible"
      v-model:runtime-override="runtimeOverride"
      :tool="activeTool"
      :default-python-path="defaultPythonPath"
      :default-node-path="defaultNodePath"
      @pick-runtime="toolsStore.pickRuntimePath"
      @run="toolsStore.runToolInTerminal"
      @open-url="toolsStore.openUrlTool"
    />

    <NotificationViewport />

    <AiChatWidget v-if="isCloudModelEnabled" />
  </ErrorBoundary>
</template>
