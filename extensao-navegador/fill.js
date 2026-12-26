// Funções injetadas na página só no momento em que o usuário pede (chrome.scripting.executeScript).
// Nada aqui roda sozinho nem fica instalado na página: não há botão nem iframe para uma página hostil imitar ou clicar.
// Recebem os valores como argumento e devolvem só um resumo (nunca a senha).

// Acha os campos de login da página: { user, pass } (elementos ou null).
function kavraFindLogin(requireValue) {
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 0 && r.height > 0 && s.visibility !== "hidden" && s.display !== "none" && !el.disabled && !el.readOnly;
  };
  const all = [...document.querySelectorAll("input")].filter(visible);
  const passwords = all.filter((i) => i.type === "password");
  const textual = (i) => ["text", "email", "tel", ""].includes((i.getAttribute("type") || "").toLowerCase());

  let pass = passwords.find((p) => document.activeElement === p) || passwords.find((p) => !requireValue || p.value) || null;
  let user = null;
  if (pass) {
    // O campo de usuário é o último campo de texto antes da senha, preferindo o mesmo formulário.
    const before = all.filter((i) => textual(i) && (i.compareDocumentPosition(pass) & Node.DOCUMENT_POSITION_FOLLOWING));
    const sameForm = before.filter((i) => i.form && i.form === pass.form);
    user = (sameForm.length ? sameForm : before).at(-1) || null;
  } else {
    // Login em duas etapas: só o usuário aparece primeiro.
    user = all.find((i) => textual(i) && /user|login|email|e-mail|mail|cpf|conta/i.test(`${i.name} ${i.id} ${i.autocomplete} ${i.type}`)) || null;
  }
  return { user, pass };
}

function kavraFillLogin(userName, password) {
  const set = (el, value) => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(el, value); // frameworks (React etc.) só notam assim
    el.dispatchEvent(new Event("input", { bubbles: true }));
    el.dispatchEvent(new Event("change", { bubbles: true }));
  };
  const { user, pass } = kavraFindLogin(false);
  if (user && userName) set(user, userName);
  if (pass) set(pass, password);
  return { user: !!(user && userName), password: !!pass };
}

// Lê o que o usuário digitou (para "Salvar login"). Só roda quando ele clica no botão da extensão.
function kavraReadLogin() {
  const { user, pass } = kavraFindLogin(true);
  if (!pass || !pass.value) return { found: false };
  return { found: true, userName: user ? user.value : "", password: pass.value };
}

function kavraFillTotp(code) {
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    return r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== "hidden" && !el.disabled && !el.readOnly;
  };
  const inputs = [...document.querySelectorAll("input")].filter(visible);
  const score = (i) => {
    const hay = `${i.name} ${i.id} ${i.autocomplete} ${i.placeholder} ${i.getAttribute("aria-label") || ""}`.toLowerCase();
    let s = 0;
    if (i.autocomplete === "one-time-code") s += 10;
    if (/otp|totp|2fa|mfa|token|verif|codigo|código|code|authenticator/.test(hay)) s += 5;
    if (i.inputMode === "numeric" || i.type === "tel" || i.type === "number") s += 2;
    if (i.maxLength > 0 && i.maxLength <= 8) s += 2;
    if (i.type === "password") s -= 20;
    return s;
  };
  const best = inputs.map((i) => [score(i), i]).filter(([s]) => s >= 5).sort((a, b) => b[0] - a[0])[0];
  if (!best) return { filled: false };
  const el = best[1];
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value").set.call(el, code);
  el.dispatchEvent(new Event("input", { bubbles: true }));
  el.dispatchEvent(new Event("change", { bubbles: true }));
  return { filled: true };
}
