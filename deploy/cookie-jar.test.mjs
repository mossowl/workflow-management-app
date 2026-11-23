// node --test deploy/cookie-jar.test.mjs (scripts/ci.sh runs it in the pinned Node container).
import assert from "node:assert/strict";
import { test } from "node:test";
import { CookieJar } from "./cookie-jar.mjs";

const secure = (name) => `${name}=v; path=/; secure; samesite=lax; httponly`;
const plain = (name) => `${name}=v; path=/; samesite=lax; httponly`;

test("one user's Secure cookie does not satisfy another user's check", () => {
  const ada = new CookieJar();
  const ben = new CookieJar();
  ada.record([secure("wma_session"), secure("XSRF-TOKEN")]);
  ben.record([plain("wma_session"), secure("XSRF-TOKEN")]);

  assert.deepEqual(ada.notSecure(["wma_session", "XSRF-TOKEN"]), []);
  assert.deepEqual(ben.notSecure(["wma_session", "XSRF-TOKEN"]), ["wma_session"]);
});

test("a cookie missing from the jar is not Secure", () => {
  const ben = new CookieJar();
  ben.record([secure("XSRF-TOKEN")]);

  assert.deepEqual(ben.notSecure(["wma_session", "XSRF-TOKEN"]), ["wma_session"]);
});

test("a cookie reset without Secure stops counting as Secure", () => {
  const ada = new CookieJar();
  ada.record([secure("wma_session")]);
  ada.record([plain("wma_session")]);

  assert.deepEqual(ada.notSecure(["wma_session"]), ["wma_session"]);
});

test("an expired cookie is removed and sent no more", () => {
  const ada = new CookieJar();
  ada.record([secure("wma_session"), secure("XSRF-TOKEN")]);
  ada.record(["wma_session=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/; secure"]);

  assert.equal(ada.get("wma_session"), undefined);
  assert.equal(ada.header(), "XSRF-TOKEN=v");
  assert.deepEqual(ada.notSecure(["wma_session"]), ["wma_session"]);
});
