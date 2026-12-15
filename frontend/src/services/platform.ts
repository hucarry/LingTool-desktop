import { bridge } from './bridge';

// Subscribe before sending: Photino and the browser test transport may reply synchronously.
export function platform<T>(
  domain:
    'studio' | 'repository' | 'ai' | 'dialog' | 'catalog' | 'plugins' | 'workflows' | 'runtimes',
  action: string,
  input: object = {}
): Promise<T> {
  const requestId = crypto.randomUUID();
  return new Promise<T>((resolve, reject) => {
    const stop = bridge.onMessage((message) => {
      if (message.requestId !== requestId) return;
      if (message.type === 'platformResult') {
        cleanup();
        if (message.error) reject(new Error(message.error));
        else resolve(message.result as T);
      } else if (message.type === 'error') {
        cleanup();
        reject(new Error(String(message.details || message.message)));
      }
    });
    const timeout = window.setTimeout(
      () => {
        cleanup();
        reject(new Error(`${domain}.${action}: request timed out`));
      },
      domain === 'runtimes' || domain === 'dialog' ? 900000 : 120000
    );
    function cleanup() {
      window.clearTimeout(timeout);
      stop();
    }
    try {
      bridge.send({ type: 'platformRequest', domain, action, input, requestId });
    } catch (error) {
      cleanup();
      reject(error);
    }
  });
}
