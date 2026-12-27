using System;
using System.Collections.Generic;

namespace Kavra.Services;

/// <summary>
/// Navegador em Flatpak: não enxerga o Kavra nem o socket dele, só a própria pasta (<c>~/.var/app/ID</c>). O app atende em
/// <paramref name="SocketPath"/>, dentro dela, e deixa ali uma cópia da extensão.
/// </summary>
public sealed record SandboxedBrowser(string Name, string ExtensionFolder, string SocketPath);

/// <summary>
/// Registra (ou remove) o host nativo da extensão nos navegadores deste usuário. Por plataforma: no desktop grava
/// os manifestos de Native Messaging; no Android não existe.
/// </summary>
public sealed record BrowserHostRegistrar(Action Register, Action Unregister, Func<IReadOnlyList<SandboxedBrowser>>? Sandboxed = null);
