// One user's cookies for the smoke client (deploy/smoke.mjs), with the Secure attribute tracked per cookie. Each
// user has their own jar: a check of one user's cookies must never be satisfied by another user's.
export class CookieJar {
  #values = new Map();
  #secure = new Set();

  /** Applies a response's Set-Cookie headers: stores, replaces or (when expired or emptied) removes each cookie. */
  record(setCookieHeaders = []) {
    for (const line of setCookieHeaders) {
      const [pair, ...attributes] = line.split(";");
      const separator = pair.indexOf("=");
      const name = pair.slice(0, separator);
      const value = pair.slice(separator + 1);
      const expired = attributes.some((a) => /^\s*expires=Thu, 01 Jan 1970/i.test(a)) || value === "";
      if (expired) {
        this.#values.delete(name);
        this.#secure.delete(name);
        continue;
      }
      this.#values.set(name, value);
      if (attributes.some((a) => a.trim().toLowerCase() === "secure")) this.#secure.add(name);
      else this.#secure.delete(name);
    }
  }

  get(name) {
    return this.#values.get(name);
  }

  /** The Cookie request header, or undefined when the jar is empty. */
  header() {
    return this.#values.size ? [...this.#values].map(([name, value]) => `${name}=${value}`).join("; ") : undefined;
  }

  /** The names among `names` that this jar does not hold as Secure cookies. */
  notSecure(names) {
    return names.filter((name) => !this.#values.has(name) || !this.#secure.has(name));
  }
}
