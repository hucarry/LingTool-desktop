<script setup lang="ts">
import { computed, watch } from 'vue';
import { storeToRefs } from 'pinia';

import UiButton from '../components/ui/UiButton.vue';
import UiField from '../components/ui/UiField.vue';
import UiInput from '../components/ui/UiInput.vue';
import UiPanel from '../components/ui/UiPanel.vue';
import UiSelect from '../components/ui/UiSelect.vue';
import UiTextarea from '../components/ui/UiTextarea.vue';
import ToolArgsEditor from '../components/tools/ToolArgsEditor.vue';
import ToolPathField from '../components/tools/ToolPathField.vue';
import { useI18n } from '../composables/useI18n';
import { useNotify } from '../composables/useNotify';
import { useToolForm } from '../composables/useToolForm';
import { useSettingsStore } from '../stores/settings';
import { useToolsStore } from '../stores/tools';
import { supportsPathBrowse } from '../utils/toolTypes';

const toolsStore = useToolsStore();
const settingsStore = useSettingsStore();
const { addToolPathSelection, addToolRuntimeSelection, lastAddedToolId, addingTool } =
  storeToRefs(toolsStore);
const { appRootPath, desktopPath } = storeToRefs(settingsStore);
const { t } = useI18n();
const notify = useNotify();
const {
  form,
  submitAttempted,
  isScriptTool,
  needsRuntimePath,
  isUrlTool,
  validationErrors,
  firstValidationMessage,
  pathHint,
  runtimeHint,
  resetForm,
  applyPathSuggestion,
  applyRuntimeSuggestion,
  createPayload,
  markTouched,
  shouldShowError,
} = useToolForm('python');

const toolPathLabel = computed(() => {
  if (form.type === 'command') {
    return t('addTool.commandPath');
  }

  if (form.type === 'url') {
    return t('addTool.urlPath');
  }

  return t('addTool.toolPath');
});

const runtimeLabel = computed(() => {
  return form.type === 'python' ? t('addTool.pythonPath') : t('addTool.nodeRuntimePath');
});

watch(addToolPathSelection, (path) => {
  if (path?.trim()) {
    applyPathSuggestion(path, true);
  }
});

watch(addToolRuntimeSelection, (path) => {
  if (path?.trim()) {
    applyRuntimeSuggestion(path);
  }
});

watch(lastAddedToolId, (toolId) => {
  if (toolId) {
    resetForm();
  }
});

watch(
  () => form.type,
  (nextType) => {
    if (!needsRuntimePath.value) {
      form.runtimePath = '';
    }

    if (nextType === 'url') {
      form.cwd = '';
      form.argsTemplate = '';
      form.argsSpec = null;
      form.argsMode = 'legacy';
    }
  }
);

function browseToolPath(): void {
  if (!supportsPathBrowse(form.type)) {
    return;
  }

  const defaultPath = form.path.trim() || form.cwd.trim() || undefined;
  toolsStore.pickAddToolPath(defaultPath, form.type);
}

function browseRuntimePath(): void {
  const defaultPath = form.runtimePath.trim() || form.cwd.trim() || form.path.trim() || undefined;
  toolsStore.pickAddToolRuntime(defaultPath, form.type);
}

function submit(): void {
  submitAttempted.value = true;
  markTouched('id');
  markTouched('name');
  markTouched('path');
  markTouched('runtimePath');

  if (firstValidationMessage.value) {
    notify.warning(firstValidationMessage.value, {
      groupKey: 'addTool.validation',
      mergeMode: 'replace',
    });
    return;
  }

  toolsStore.addTool(createPayload());
}

function clearForm(): void {
  resetForm();
  notify.info(t('addTool.resetDone'), {
    groupKey: 'addTool.reset',
    mergeMode: 'replace',
  });
}
</script>

<template>
  <section class="h-full overflow-auto p-3">
    <UiPanel class="space-y-3">
      <header class="space-y-1 border-b border-border pb-2">
        <h2 class="text-lg font-semibold text-foreground">{{ t('addTool.title') }}</h2>
        <p class="text-sm text-muted">{{ t('addTool.subtitle') }}</p>
      </header>

      <form class="space-y-3" @submit.prevent="submit">
        <div class="ui-panel space-y-1 bg-soft p-2.5">
          <strong class="text-xs font-semibold text-foreground">{{
            t('addTool.summaryTitle')
          }}</strong>
          <span class="text-xs text-muted">
            {{ form.path.trim() ? t('addTool.summaryReady') : t('addTool.summaryEmpty') }}
          </span>
        </div>

        <div class="grid gap-x-4 gap-y-3 sm:grid-cols-2 lg:grid-cols-4">
          <UiField :label="t('addTool.toolType')" class="col-span-1">
            <UiSelect v-model="form.type">
              <option value="python">Python</option>
              <option value="node">Node.js</option>
              <option value="command">Command</option>
              <option value="executable">Executable</option>
              <option value="url">URL</option>
            </UiSelect>
          </UiField>

          <UiField
            :label="t('addTool.toolId')"
            :hint="shouldShowError('id') ? undefined : t('addTool.idHint')"
            :error="shouldShowError('id') ? validationErrors.id : ''"
            class="col-span-1"
          >
            <UiInput v-model="form.id" :invalid="shouldShowError('id')" @blur="markTouched('id')" />
          </UiField>

          <UiField
            :label="t('addTool.toolName')"
            :hint="shouldShowError('name') ? undefined : t('addTool.nameInlineHint')"
            :error="shouldShowError('name') ? validationErrors.name : ''"
            class="col-span-1"
          >
            <UiInput
              v-model="form.name"
              :invalid="shouldShowError('name')"
              @blur="markTouched('name')"
            />
          </UiField>

          <UiField :label="t('addTool.tags')" class="col-span-1">
            <UiInput v-model="form.tagsText" :placeholder="t('addTool.tagsHint')" />
          </UiField>

          <div class="sm:col-span-2 lg:col-span-2">
            <ToolPathField
              v-if="supportsPathBrowse(form.type)"
              v-model="form.path"
              :label="toolPathLabel"
              :hint="pathHint"
              :error="shouldShowError('path') ? validationErrors.path : ''"
              :invalid="shouldShowError('path')"
              :placeholder="pathHint"
              :browse-label="t('tools.browse')"
              :desktop-path="desktopPath"
              :app-root-path="appRootPath"
              :desktop-label="t('tools.pathPresetDesktop')"
              :app-root-label="t('tools.pathPresetAppRoot')"
              :custom-label="t('tools.pathPresetCustom')"
              :browse-visible="true"
              @blur="markTouched('path')"
              @browse="browseToolPath"
            />
            <UiField
              v-else
              :label="toolPathLabel"
              :error="shouldShowError('path') ? validationErrors.path : ''"
              :hint="pathHint"
            >
              <UiInput
                v-model="form.path"
                :invalid="shouldShowError('path')"
                :placeholder="pathHint"
                @blur="markTouched('path')"
              />
            </UiField>
          </div>

          <div v-if="needsRuntimePath" class="sm:col-span-2 lg:col-span-2">
            <UiField :label="runtimeLabel" :hint="runtimeHint">
              <div class="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto]">
                <UiInput v-model="form.runtimePath" @blur="markTouched('runtimePath')" />
                <UiButton @click="browseRuntimePath">{{ t('tools.browse') }}</UiButton>
              </div>
            </UiField>
          </div>

          <UiField
            v-if="!isUrlTool"
            :label="t('addTool.cwd')"
            :hint="t('addTool.cwdInlineHint')"
            class="sm:col-span-2 lg:col-span-2"
          >
            <UiInput v-model="form.cwd" />
          </UiField>

          <div v-if="!isUrlTool" class="sm:col-span-2 lg:col-span-2">
            <ToolArgsEditor
              v-model:mode="form.argsMode"
              v-model:args-template="form.argsTemplate"
              v-model:args-spec="form.argsSpec"
              :label="t('addTool.argsTemplate')"
              :hint="t('tools.argsModeHint')"
              :placeholder="isScriptTool ? t('addTool.argsScriptHint') : t('addTool.argsHint')"
            />
          </div>

          <div class="col-span-full">
            <UiField :label="t('addTool.description')">
              <UiTextarea v-model="form.description" rows="2" />
            </UiField>
          </div>
        </div>

        <div class="flex justify-end gap-2 border-t border-border pt-3">
          <UiButton @click="clearForm">{{ t('addTool.clear') }}</UiButton>
          <UiButton type="submit" variant="primary" :disabled="addingTool">{{
            t('addTool.submit')
          }}</UiButton>
        </div>
      </form>
    </UiPanel>
  </section>
</template>
