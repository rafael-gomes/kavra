// Testa as funções de preenchimento (fill.js) num DOM de mentira (jsdom). Rodar: npm install && npm test
import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { JSDOM } from "jsdom";

const code = readFileSync(new URL("../fill.js", import.meta.url), "utf8");

function page(html) {
  const dom = new JSDOM(`<!doctype html><body>${html}</body>`, { runScripts: "outside-only", pretendToBeVisual: true });
  const w = dom.window;
  // jsdom não tem layout: tudo que não está escondido ganha tamanho.
  w.Element.prototype.getBoundingClientRect = function () {
    const hidden = w.getComputedStyle(this).display === "none";
    return { width: hidden ? 0 : 100, height: hidden ? 0 : 20 };
  };
  w.eval(code);
  const events = [];
  w.document.addEventListener("input", (e) => events.push(`${e.target.id}:${e.target.value}`));
  return { w, events, $: (id) => w.document.getElementById(id) };
}

test("preenche usuário e senha do mesmo formulário e ignora a busca e o campo escondido", () => {
  const { w, $, events } = page(`
    <input id="busca" type="text">
    <form><input id="u" name="email" type="email"><input id="p" type="password"></form>
    <input id="hid" type="password" style="display:none">`);
  const r = JSON.parse(JSON.stringify(w.kavraFillLogin("rafael@example.com", "senha-falsa")));
  assert.deepEqual(r, { user: true, password: true });
  assert.equal($("u").value, "rafael@example.com");
  assert.equal($("p").value, "senha-falsa");
  assert.equal($("busca").value, "");
  assert.equal($("hid").value, "");
  assert.ok(events.includes("p:senha-falsa")); // dispara 'input' para os frameworks notarem
});

test("campo de usuário é o último texto antes da senha, mesmo sem <form>", () => {
  const { w, $ } = page(`<input id="a" type="text"><input id="b" type="text"><input id="p" type="password">`);
  w.kavraFillLogin("quem", "x");
  assert.equal($("a").value, "");
  assert.equal($("b").value, "quem");
});

test("login em duas etapas: só o usuário aparece", () => {
  const { w, $ } = page(`<input id="e" name="email" type="text">`);
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraFillLogin("a@b.c", "s"))), { user: true, password: false });
  assert.equal($("e").value, "a@b.c");
});

test("sem campos de login não preenche nada", () => {
  const { w } = page(`<input id="q" name="q" type="text">`);
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraFillLogin("u", "s"))), { user: false, password: false });
});

test("campo somente leitura ou desabilitado é ignorado", () => {
  const { w, $ } = page(`<input id="p" type="password" readonly>`);
  assert.equal(w.kavraFillLogin("", "s").password, false);
  assert.equal($("p").value, "");
});

test("código TOTP vai para o campo de código, nunca para a senha", () => {
  const { w, $ } = page(`<input id="p" type="password"><input id="o" name="otp" autocomplete="one-time-code" maxlength="6">`);
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraFillTotp("123456"))), { filled: true });
  assert.equal($("o").value, "123456");
  assert.equal($("p").value, "");
});

test("sem campo de código reconhecível devolve filled=false", () => {
  const { w } = page(`<input id="n" name="nome" type="text">`);
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraFillTotp("123456"))), { filled: false });
});

test("kavraReadLogin lê o que foi digitado (usuário e senha) e ignora senha vazia", () => {
  const { w, $ } = page(`<form><input id="u" type="text" value="rafael"><input id="p" type="password" value="digitada"></form>`);
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraReadLogin())), { found: true, userName: "rafael", password: "digitada" });
  $("p").value = "";
  assert.deepEqual(JSON.parse(JSON.stringify(w.kavraReadLogin())), { found: false });
});
