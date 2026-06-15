# Phase 5 — Frontend (React 19 + Vite)

## Goal
A clean chat interface with a session sidebar (ChatGPT-like), a document upload panel, and real-time streaming of assistant responses.

---

## Setup

Run from the repo root:
```
npm create vite@latest src/Frontend/document-rag-ui -- --template react-ts
cd src/Frontend/document-rag-ui
npm install
```

Key dependencies:
- `react-markdown` — render assistant markdown responses
- `react-dropzone` — drag-and-drop document upload
- No state management library needed at this scale — React `useState` + `useReducer` is sufficient

---

## Layout

```
┌──────────────────────────────────────────────────────────┐
│  [Document-Rag]                                            │
├─────────────────────┬────────────────────────────────────┤
│  Sidebar            │  Chat Area                         │
│                     │                                    │
│  [+ New Chat]       │  ┌──────────────────────────────┐  │
│                     │  │  Messages                    │  │
│  Sessions:          │  │  (scrollable)                │  │
│  ─────────          │  │                              │  │
│  > Q3 Revenue...    │  │  user: What is the Q3...     │  │
│    Guide Summary    │  │  assistant: The revenue...   │  │
│    Product Specs    │  │                              │  │
│                     │  └──────────────────────────────┘  │
│  ─────────          │                                    │
│  [Documents]        │  [────────────────────] [Send]     │
│  ─────────          │                                    │
│  report.pdf    [x]  │                                    │
│  guide.md      [x]  │                                    │
│  [Upload file...]   │                                    │
└─────────────────────┴────────────────────────────────────┘
```

---

## Component Tree

```
App
├── Sidebar
│   ├── NewChatButton
│   ├── SessionList
│   │   └── SessionItem (× N)
│   └── DocumentPanel
│       ├── DocumentList
│       │   └── DocumentItem (× N)
│       └── DocumentUpload (drag-drop zone)
└── ChatArea
    ├── MessageList
    │   └── MessageBubble (× N)
    │       └── ReactMarkdown (for assistant messages)
    └── MessageInput
        ├── Textarea (auto-resize)
        └── SendButton
```

---

## Tasks

### 5.1 — API client layer

Create `src/api/client.ts` with typed functions:
```typescript
// Sessions
export const getSessions = (): Promise<Session[]>
export const createSession = (): Promise<Session>
export const getSession = (id: string): Promise<SessionWithMessages>
export const renameSession = (id: string, title: string): Promise<Session>
export const deleteSession = (id: string): Promise<void>

// Messages (streaming)
export const sendMessage = (
  sessionId: string,
  content: string,
  onToken: (token: string) => void,
  onDone: (messageId: string) => void
): Promise<void>

// Documents
export const getDocuments = (): Promise<Document[]>
export const uploadDocument = (file: File, onProgress: (pct: number) => void): Promise<Document>
export const deleteDocument = (id: string): Promise<void>
```

For streaming: use `fetch` + `ReadableStream` to parse SSE events from the chat endpoint. Do NOT use `EventSource` (it doesn't support POST or custom headers).

### 5.2 — Session sidebar

- Loads sessions on mount via `GET /sessions`
- Shows session title + truncated last message preview
- Clicking a session loads it into the chat area
- "New Chat" button calls `POST /sessions` and switches to the new empty session
- Rename: double-click session title → inline edit → `PATCH /sessions/{id}` on blur/Enter
- Delete: hover shows trash icon → confirm delete → `DELETE /sessions/{id}`
- Active session highlighted

### 5.3 — Chat area

- When a session is selected, load messages via `GET /sessions/{id}`
- Display messages in order, user on right / assistant on left (or differentiated by background color)
- Assistant messages rendered with `ReactMarkdown` (handles code blocks, lists, etc.)
- Auto-scroll to bottom on new message
- Input: `<textarea>` that auto-resizes; submit on Enter (Shift+Enter for newline)
- While assistant is responding: show typing indicator / streaming tokens in real-time
- Send button disabled while streaming

### 5.4 — Document panel

Located in the sidebar below sessions.

- Shows list of uploaded documents with filename and delete button
- Drag-and-drop zone (or click to browse) for uploading
- Shows upload progress bar per file
- On upload complete: file appears in list
- Upload error: show inline error message
- Supported types shown as hint: "PDF, DOCX, TXT, MD"

### 5.5 — SSE streaming implementation

```typescript
async function sendMessage(sessionId, content, onToken, onDone) {
  const response = await fetch(`/api/sessions/${sessionId}/messages`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ content }),
  });

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = '';

  while (true) {
    const { done, value } = await reader.read();
    if (done) break;

    buffer += decoder.decode(value, { stream: true });
    const lines = buffer.split('\n\n');
    buffer = lines.pop() ?? '';

    for (const line of lines) {
      if (line.startsWith('data: ')) {
        const event = JSON.parse(line.slice(6));
        if (event.type === 'token') onToken(event.content);
        if (event.type === 'done') onDone(event.messageId);
      }
    }
  }
}
```

### 5.6 — Vite proxy configuration

In `vite.config.ts`, proxy `/api/*` to the backend and rewrite to strip the `/api` prefix — backend routes start with `/sessions`, `/documents`, `/health`, not `/api/...`:
```typescript
server: {
  proxy: {
    '/api': {
      target: 'http://localhost:5000',
      rewrite: (path) => path.replace(/^\/api/, '')
    }
  }
}
```

---

## UX Details

- **Empty state**: when no session is selected, show centered "Select or start a new conversation" placeholder
- **Loading state**: show skeleton loaders while fetching sessions/messages
- **Document upload in progress**: disable send button and show "Indexing document..." status
- **Error toast**: show a dismissable error bar for failed requests

---

## Verify Phase 5 Complete
- [ ] App loads in browser at localhost:5173
- [ ] Can upload a PDF — appears in document list
- [ ] Can create a new chat session
- [ ] Can type a question and see streamed response appear token-by-token
- [ ] Can start a second session — both appear in sidebar
- [ ] Can delete a session — it disappears from sidebar
- [ ] Session titles auto-update from "New Conversation" after first exchange
- [ ] Refreshing the page restores sessions (they're persisted in DB)
