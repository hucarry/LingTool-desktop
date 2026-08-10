import { ref } from 'vue';

export interface QuikChatMessage {
  msgid: number;
  content: string;
  userString: string;
  align: 'left' | 'right';
}

let nextMessageId = 1;

export function useQuikChat() {
  const messages = ref<QuikChatMessage[]>([]);

  function addMessage(message: Omit<QuikChatMessage, 'msgid'>): QuikChatMessage {
    const nextMessage = {
      ...message,
      msgid: nextMessageId++,
    };

    messages.value.push(nextMessage);
    return nextMessage;
  }

  function appendMessage(messageId: number, content: string): void {
    const message = messages.value.find((item) => item.msgid === messageId);
    if (!message) {
      return;
    }

    message.content += content;
  }

  function clearMessages(): void {
    messages.value = [];
  }

  return {
    messages,
    addMessage,
    appendMessage,
    clearMessages,
  };
}
