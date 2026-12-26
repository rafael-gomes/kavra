// Fala com o host nativo (Native Messaging) e guarda só o pareamento (id + chave) em storage.local.
// Nunca guarda senhas nem códigos: eles passam daqui direto para a página, no momento do pedido.
const api = globalThis.browser ?? globalThis.chrome;
const HOST = "dev.rafael.kavra";

let port = null;
let nextId = 1;
const pending = new Map(); // reqId -> {resolve}
let pairingCode = null; // código de conferência do pareamento em andamento

function failAll(error) {
  for (const { resolve } of pending.values()) resolve({ ok: false, error });
  pending.clear();
}

function connect() {
  if (port) return port;
  port = api.runtime.connectNative(HOST);
  port.onMessage.addListener((msg) => {
    if (msg.event === "pairing-code") { pairingCode = msg.code; return; }
    const p = pending.get(msg.reqId);
    if (p) { pending.delete(msg.reqId); p.resolve(msg); }
  });
  port.onDisconnect.addListener(() => {
    const err = api.runtime.lastError?.message || "";
    port = null;
    authenticated = false;
    failAll(/not found|no such|forbidden|access/i.test(err) ? "host-missing" : "app-closed");
  });
  return port;
}

function call(message, timeoutMs = 100000) {
  return new Promise((resolve) => {
    let p;
    try { p = connect(); } catch { return resolve({ ok: false, error: "host-missing" }); }
    const reqId = nextId++;
    const timer = setTimeout(() => { pending.delete(reqId); resolve({ ok: false, error: "timeout" }); }, timeoutMs);
    pending.set(reqId, { resolve: (m) => { clearTimeout(timer); resolve(m); } });
    try { p.postMessage({ ...message, reqId }); } catch { pending.delete(reqId); resolve({ ok: false, error: "app-closed" }); }
  });
}

async function credentials() {
  const { pairing } = await api.storage.local.get("pairing");
  return pairing || null;
}

// Autentica a conexão atual (o host refaz sozinho se o app reabrir).
var authenticated = false;
async function ensureAuth() {
  if (authenticated && port) return { ok: true };
  authenticated = false;
  const c = await credentials();
  if (!c) return { ok: false, error: "unpaired" };
  const r = await call({ action: "auth", clientId: c.clientId, key: c.key });
  if (r.ok) { authenticated = true; return r; }
  if (r.error === "denied") { await api.storage.local.remove("pairing"); return { ok: false, error: "unpaired" }; }
  return r;
}

async function activeTab() {
  const [tab] = await api.tabs.query({ active: true, currentWindow: true });
  return tab || null;
}

function pageUrl(tab) {
  try {
    const u = new URL(tab.url);
    return u.protocol === "http:" || u.protocol === "https:" ? u.href : null;
  } catch { return null; }
}

async function state() {
  if (pairingInProgress) return { state: "pairing", code: pairingCode };
  const tab = await activeTab();
  const url = tab && pageUrl(tab);
  const auth = await ensureAuth();
  if (!auth.ok) return { state: auth.error === "denied" ? "unpaired" : auth.error };
  if (!url) return { state: "no-page" };
  const r = await call({ action: "get-logins", url });
  if (!r.ok) return { state: r.error === "not-authenticated" ? "unpaired" : r.error };
  return { state: "ready", logins: r.logins, host: new URL(url).host };
}

let pairingInProgress = false; // o popup fecha quando o usuário vai aprovar no Kavra: o pedido segue aqui no fundo

async function pair() {
  if (pairingInProgress) return { ok: false, error: "busy" };
  pairingInProgress = true;
  pairingCode = null;
  let r;
  try { r = await call({ action: "pair", name: /Firefox/.test(navigator.userAgent) ? "Firefox" : "Chrome/Chromium" }); }
  finally { pairingInProgress = false; }
  if (!r.ok) return r;
  await api.storage.local.set({ pairing: { clientId: r.clientId, key: r.key } });
  authenticated = false;
  return { ok: true };
}

async function inject(tab, func, args) {
  await api.scripting.executeScript({ target: { tabId: tab.id }, files: ["fill.js"] });
  const [res] = await api.scripting.executeScript({
    target: { tabId: tab.id }, func: (n, a) => globalThis[n](...a), args: [func, args],
  });
  return res?.result;
}

async function fill(id) {
  const tab = await activeTab();
  const url = tab && pageUrl(tab);
  if (!url) return { ok: false, error: "no-page" };
  const auth = await ensureAuth();
  if (!auth.ok) return auth;
  const r = await call({ action: "get-credentials", id, url });
  if (!r.ok) return r;
  const result = await inject(tab, "kavraFillLogin", [r.userName, r.password]);
  return { ok: !!result && (result.user || result.password), result };
}

async function saveLogin() {
  const tab = await activeTab();
  const url = tab && pageUrl(tab);
  if (!url) return { ok: false, error: "no-page" };
  const auth = await ensureAuth();
  if (!auth.ok) return auth;
  const login = await inject(tab, "kavraReadLogin", []);
  if (!login?.found) return { ok: false, error: "no-fields" };
  return call({ action: "save-login", url, userName: login.userName, password: login.password });
}

async function fillTotp(id) {
  const tab = await activeTab();
  const url = tab && pageUrl(tab);
  if (!url) return { ok: false, error: "no-page" };
  const auth = await ensureAuth();
  if (!auth.ok) return auth;
  const r = await call({ action: "get-totp", id, url });
  if (!r.ok) return r;
  const result = await inject(tab, "kavraFillTotp", [r.code]);
  return { ok: true, filled: !!result?.filled, code: result?.filled ? null : r.code, secondsLeft: r.secondsLeft };
}

api.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (sender.id !== api.runtime.id) return false; // só a própria extensão (popup) fala com o fundo
  const run = { state, pair, fill: () => fill(msg.id), "fill-totp": () => fillTotp(msg.id), "save-login": saveLogin, "pairing-code": async () => ({ code: pairingCode }) }[msg.type];
  if (!run) return false;
  run().then(sendResponse, () => sendResponse({ ok: false, error: "internal" }));
  return true; // resposta assíncrona
});
