import assert from "node:assert/strict";
import { test } from "node:test";
import { matchPath } from "./matchPath.ts";

test("matches static and parameterised paths", () => {
  assert.deepEqual(matchPath("/", "/"), {});
  assert.deepEqual(matchPath("/documents", "/documents/"), {});
  assert.deepEqual(matchPath("/chat/:sessionId", "/chat/42"), { sessionId: "42" });
  assert.deepEqual(matchPath("/chat/:sessionId", "/chat/a%20b"), { sessionId: "a b" });
});

test("rejects paths that differ in segments or length", () => {
  assert.equal(matchPath("/", "/documents"), null);
  assert.equal(matchPath("/chat/:sessionId", "/chat"), null);
  assert.equal(matchPath("/chat/:sessionId", "/chat/42/extra"), null);
  assert.equal(matchPath("/logs", "/health"), null);
});
