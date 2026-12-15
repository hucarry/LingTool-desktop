export interface PluginResult {
  title: string;
  summary: string;
  files: string[];
  data: Record<string, unknown>;
}

// A PTY can split a record across chunks and insert cursor and color sequences.
export function latestResult(chunks: readonly string[]): PluginResult | undefined {
  let remaining = 65536;
  const tail: string[] = [];
  for (let i = chunks.length - 1; i >= 0 && remaining > 0; i--) {
    const chunk = chunks[i]!.slice(-remaining);
    remaining -= chunk.length;
    tail.push(chunk);
  }
  const prefix = 'TOOLHUB_RESULT:';
  const output = tail.reverse().join('');
  if (!output.includes(prefix)) return;
  const lines = output
    .replaceAll(new RegExp(`${String.fromCharCode(27)}\\[[0-?]*[ -/]*[@-~]`, 'g'), '')
    .split(/\r?\n/);
  for (const line of lines.reverse()) {
    if (!line.startsWith(prefix)) continue;
    try {
      const value = JSON.parse(line.slice(prefix.length));
      if (
        typeof value?.title === 'string' &&
        typeof value.summary === 'string' &&
        Array.isArray(value.files) &&
        value.files.every((file: unknown) => typeof file === 'string') &&
        value.data &&
        typeof value.data === 'object' &&
        !Array.isArray(value.data)
      )
        return value;
    } catch {
      /* An incomplete record may finish in the next output chunk. */
    }
  }
}
