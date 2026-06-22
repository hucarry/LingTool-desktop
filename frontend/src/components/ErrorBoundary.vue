<template>
  <div v-if="hasError" class="error-boundary">
    <div class="error-container">
      <div class="error-icon">⚠️</div>
      <h2 class="error-title">{{ t('error.boundary.title') }}</h2>
      <p class="error-message">{{ t('error.boundary.message') }}</p>

      <details v-if="errorInfo" class="error-details">
        <summary>{{ t('error.boundary.details') }}</summary>
        <pre class="error-stack">{{ errorInfo }}</pre>
      </details>

      <div class="error-actions">
        <button @click="handleReload" class="btn-primary">
          {{ t('error.boundary.reload') }}
        </button>
        <button @click="handleReset" class="btn-secondary">
          {{ t('error.boundary.reset') }}
        </button>
      </div>
    </div>
  </div>
  <slot v-else></slot>
</template>

<script setup lang="ts">
import { ref, onErrorCaptured } from 'vue';
import { useI18n } from '../composables/useI18n';

const { t } = useI18n();

const hasError = ref(false);
const errorInfo = ref<string>('');

onErrorCaptured((err: Error, instance, info) => {
  console.error('[ErrorBoundary] Caught error:', err);
  console.error('[ErrorBoundary] Component:', instance);
  console.error('[ErrorBoundary] Error info:', info);

  hasError.value = true;
  errorInfo.value = `${err.name}: ${err.message}\n\nStack:\n${err.stack || 'No stack trace available'}\n\nComponent Info: ${info}`;

  // Return false to prevent error propagation
  return false;
});

function handleReload(): void {
  window.location.reload();
}

function handleReset(): void {
  hasError.value = false;
  errorInfo.value = '';
}
</script>

<style scoped>
.error-boundary {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  padding: 2rem;
  background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
}

.error-container {
  max-width: 600px;
  padding: 2rem;
  background: white;
  border-radius: 12px;
  box-shadow: 0 20px 60px rgba(0, 0, 0, 0.3);
  text-align: center;
}

.error-icon {
  font-size: 4rem;
  margin-bottom: 1rem;
}

.error-title {
  font-size: 1.5rem;
  font-weight: 600;
  margin-bottom: 0.5rem;
  color: #1a202c;
}

.error-message {
  color: #718096;
  margin-bottom: 1.5rem;
  line-height: 1.6;
}

.error-details {
  text-align: left;
  margin-bottom: 1.5rem;
  padding: 1rem;
  background: #f7fafc;
  border-radius: 8px;
  border: 1px solid #e2e8f0;
}

.error-details summary {
  cursor: pointer;
  font-weight: 500;
  color: #4a5568;
  user-select: none;
}

.error-details summary:hover {
  color: #2d3748;
}

.error-stack {
  margin-top: 1rem;
  padding: 1rem;
  background: #2d3748;
  color: #e2e8f0;
  border-radius: 4px;
  overflow-x: auto;
  font-size: 0.875rem;
  line-height: 1.5;
  white-space: pre-wrap;
  word-break: break-word;
}

.error-actions {
  display: flex;
  gap: 1rem;
  justify-content: center;
}

.btn-primary,
.btn-secondary {
  padding: 0.75rem 1.5rem;
  border: none;
  border-radius: 6px;
  font-weight: 500;
  cursor: pointer;
  transition: all 0.2s;
}

.btn-primary {
  background: #667eea;
  color: white;
}

.btn-primary:hover {
  background: #5568d3;
  transform: translateY(-1px);
}

.btn-secondary {
  background: #e2e8f0;
  color: #4a5568;
}

.btn-secondary:hover {
  background: #cbd5e0;
}
</style>
