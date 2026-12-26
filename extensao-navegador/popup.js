const api = globalThis.browser ?? globalThis.chrome;
const content = document.getElementById("content");
const send = (msg) => api.runtime.sendMessage(msg);

function el(tag, props = {}, ...kids) {
  const e = Object.assign(document.createElement(tag), props);
  e.append(...kids);
  return e;
}
const note = (text, cls = "") => el("p", { className: cls, textContent: text });
function show(...nodes) { content.replaceChildren(...nodes); }

async function render() {
  const s = await send({ type: "state" });
  document.getElementById("host").textContent = s.host || "";
  switch (s.state) {
    case "ready": return showLogins(s.logins);
    case "pairing": return showPairing(s.code);
    case "unpaired":
      return show(note("Esta extensão ainda não foi aprovada no Kavra."),
        el("button", { textContent: "Parear com o Kavra", onclick: startPairing }),
        note("Antes, abra o Kavra e ligue Configurações › Navegador.", "muted"));
    case "locked": return show(note("Desbloqueie um banco no Kavra para usar as contas."));
    case "app-closed": return show(note("O Kavra não está aberto (ou a integração com o navegador está desligada)."),
        note("Abra o Kavra e ligue Configurações › Navegador.", "muted"),
        el("button", { className: "tonal", textContent: "Tentar de novo", onclick: render }));
    case "host-missing": return show(note("O Kavra ainda não registrou a ponte com este navegador."),
        note("Abra o Kavra, ligue Configurações › Navegador (desligue e ligue de novo se já estava ligado) e reinicie o navegador.", "muted"));
    case "no-page": return show(note("Abra uma página de site (http ou https) para usar o Kavra."));
    default: return show(note("Não foi possível falar com o Kavra (" + s.state + ")."),
        el("button", { className: "tonal", textContent: "Tentar de novo", onclick: render }));
  }
}

function saveButton() {
  const status = el("p", { className: "muted" });
  return el("div", { className: "login" },
    el("button", { className: "tonal", textContent: "Salvar login desta página", onclick: async () => {
      const r = await send({ type: "save-login" });
      if (r.ok) { status.textContent = "Confirme no Kavra para salvar."; return; }
      status.textContent = { "no-fields": "Digite o usuário e a senha na página antes.", busy: "O Kavra está ocupado com outra edição.",
        locked: "Desbloqueie um banco no Kavra." }[r.error] || "Não foi possível enviar ao Kavra.";
    } }), status);
}

function showLogins(logins) {
  if (!logins.length) return show(note("Nenhuma conta do Kavra combina com este site."), saveButton());
  show(...logins.map((l) => {
    const status = el("p", { className: "muted" });
    return el("div", { className: "login" },
      el("div", { className: "title", textContent: l.title || "(sem título)" }),
      el("div", { className: "muted", textContent: [l.userName, l.vault].filter(Boolean).join(" · ") }),
      el("div", { className: "row" },
        el("button", { textContent: "Preencher", onclick: async () => {
          const r = await send({ type: "fill", id: l.id });
          if (r.ok) window.close(); else status.textContent = r.error === "locked" ? "O banco foi bloqueado." : "Não encontrei os campos de login nesta página.";
        } }),
        el("button", { className: "tonal", textContent: "Código 2FA", onclick: async () => {
          const r = await send({ type: "fill-totp", id: l.id });
          if (!r.ok) status.textContent = r.error === "no-totp" ? "Esta conta não tem código de verificação." : "Não foi possível obter o código.";
          else if (r.filled) window.close();
          else {
            try { await navigator.clipboard.writeText(r.code); status.textContent = `Campo de código não encontrado: copiei ${r.code} (vale ${r.secondsLeft}s).`; }
            catch { status.textContent = `Código: ${r.code} (vale ${r.secondsLeft}s).`; }
          }
        } })),
      status);
  }), saveButton());
}

// O pareamento roda no fundo (o popup fecha quando você troca para o Kavra); ao reabrir, este painel reaparece.
function showPairing(code) {
  show(note("Confira no Kavra se o código é este e toque em Permitir:"),
    el("div", { className: "code", id: "code", textContent: code || "······" }), note("Aguardando aprovação…", "muted"));
  const timer = setInterval(async () => {
    const s = await send({ type: "state" });
    if (s.state === "pairing") { const c = document.getElementById("code"); if (c && s.code) c.textContent = s.code; return; }
    clearInterval(timer);
    render();
  }, 500);
}

async function startPairing() {
  const result = send({ type: "pair" });
  setTimeout(render, 100); // mostra o painel de espera assim que o pedido começar
  const r = await result;
  if (r.ok || r.error === "busy") return;
  show(note(r.error === "denied" ? "O pareamento foi recusado no Kavra." : "O pareamento não foi concluído (" + r.error + ")."),
    el("button", { className: "tonal", textContent: "Voltar", onclick: render }));
}

render();
