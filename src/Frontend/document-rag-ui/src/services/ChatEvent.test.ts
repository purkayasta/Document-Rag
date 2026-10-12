import assert from "node:assert/strict";
import { test } from "node:test";
import { getFinalAnswerContent, parseChatEvents } from "./ChatEvent.ts";

const frame = (event: object) => `data: ${JSON.stringify(event)}\n\n`;

test("parses one complete frame and leaves nothing behind", () => {
  const { events, rest } = parseChatEvents(frame({ type: "token", content: "Hi" }));
  assert.deepEqual(events, [{ type: "token", content: "Hi" }]);
  assert.equal(rest, "");
});

test("parses several frames in order", () => {
  const { events } = parseChatEvents(frame({ type: "progress", checked: 1, total: 3 }) + frame({ type: "token", content: "a" }));
  assert.deepEqual(events.map((e) => e.type), ["progress", "token"]);
});

test("keeps an unfinished tail and completes it on the next read", () => {
  const whole = frame({ type: "token", content: "split" });
  const cut = whole.indexOf("lit");
  const first = parseChatEvents(whole.slice(0, cut));
  assert.deepEqual(first.events, []);

  const second = parseChatEvents(first.rest + whole.slice(cut));
  assert.deepEqual(second.events, [{ type: "token", content: "split" }]);
  assert.equal(second.rest, "");
});

test("a frame is held back until its blank-line terminator arrives", () => {
  const { events, rest } = parseChatEvents(frame({ type: "token", content: "a" }) + 'data: {"type":"token"');
  assert.equal(events.length, 1);
  assert.equal(rest, 'data: {"type":"token"');
});

test("skips a malformed frame but keeps the valid ones around it", () => {
  const { events } = parseChatEvents(
    frame({ type: "token", content: "a" }) + "data: {not json\n\n" + frame({ type: "token", content: "b" }),
  );
  assert.deepEqual(events.map((e) => e.content), ["a", "b"]);
});

test("ignores frames without the data prefix", () => {
  const { events } = parseChatEvents(": keep-alive\n\n" + frame({ type: "done", messageId: 7 }));
  assert.deepEqual(events, [{ type: "done", messageId: 7 }]);
});

test("empty buffer yields nothing", () => {
  assert.deepEqual(parseChatEvents(""), { events: [], rest: "" });
});

test("round-trips done and error events with all fields", () => {
  const done = {
    type: "done",
    messageId: 9,
    noContext: false,
    promptTokens: 10,
    completionTokens: null,
    citations: [{ documentId: 1, fileName: "a.pdf", relevance: 0.8 }],
  };
  const error = { type: "error", message: "boom" };
  const { events } = parseChatEvents(frame(done) + frame(error));
  assert.deepEqual(events, [done, error]);
});

test("keeps streamed content as the final answer", () => {
  assert.equal(getFinalAnswerContent("Hello", { type: "done" }), "Hello");
});

test("falls back to the no-context reply when nothing streamed", () => {
  assert.match(getFinalAnswerContent("", { type: "done", noContext: true }), /couldn't find relevant information/);
});

test("falls back to an empty-response notice when the model returned nothing", () => {
  assert.equal(getFinalAnswerContent("", { type: "done" }), "The model returned an empty response.");
});
