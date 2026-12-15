import { onBeforeUnmount, ref } from 'vue';

export function useAiClipboard() {
  const copied = ref<number>();
  const failed = ref<number>();
  let timer: number | undefined;
  let version = 0;
  function reset() {
    version++;
    clearTimeout(timer);
    copied.value = failed.value = undefined;
  }
  onBeforeUnmount(reset);
  async function copy(text: string, id = 1) {
    if (!text) return;
    reset();
    const request = version;
    try {
      await navigator.clipboard.writeText(text);
      if (request !== version) return;
      copied.value = id;
      timer = window.setTimeout(reset, 2000);
    } catch {
      if (request === version) failed.value = id;
    }
  }
  return { copied, failed, copy, reset };
}
