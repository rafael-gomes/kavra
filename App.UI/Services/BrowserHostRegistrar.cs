using System;

namespace Kavra.Services;

/// <summary>
/// Registra (ou remove) o host nativo da extensão nos navegadores deste usuário. Por plataforma: no desktop grava
/// os manifestos de Native Messaging; no Android não existe.
/// </summary>
public sealed record BrowserHostRegistrar(Action Register, Action Unregister);
