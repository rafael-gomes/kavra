using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vault.Core;
using Vault.Core.AutoType;

namespace Kavra.Services.AutoType;

/// <summary>Envia teclas para a janela em foco no sistema. Cada plataforma tem a sua (portal no Linux, SendInput no Windows).</summary>
public interface IKeyInjector : IDisposable
{
    /// <summary>Prepara o envio (no Linux, pode pedir permissão ao usuário na primeira vez). Lança se não for possível.</summary>
    Task EnsureReadyAsync(CancellationToken ct);

    /// <summary>Digita um caractere (inclusive Unicode), pressionando antes os modificadores.</summary>
    Task SendCharAsync(int codePoint, AutoTypeModifiers modifiers, CancellationToken ct);

    Task SendKeyAsync(AutoTypeKey key, AutoTypeModifiers modifiers, CancellationToken ct);
}

/// <summary>Título da janela em foco, quando o sistema deixa descobrir (Windows e X11; no Wayland não existe).</summary>
public interface IActiveWindowProvider
{
    string? GetActiveWindowTitle();
}

/// <summary>Atalho global ("Ctrl+Alt+A" com o app em segundo plano).</summary>
public interface IGlobalHotkey : IDisposable
{
    /// <summary>Descrição legível do atalho registrado (ex.: "Ctrl+Alt+A"), ou null se não foi possível registrar.</summary>
    string? Description { get; }

    event Action? Pressed;

    Task<bool> StartAsync(CancellationToken ct);
}

/// <summary>O que a plataforma desktop oferece para o auto-type. Null no <see cref="PlatformHooks"/> = sem suporte (Android).</summary>
public sealed record AutoTypePlatform(IKeyInjector Injector, IActiveWindowProvider? ActiveWindow, IGlobalHotkey? Hotkey);

public sealed class AutoTypeUnavailableException(string message) : Exception(message);

/// <summary>
/// Digita uma entrada na janela em foco: monta e valida a sequência (nada é digitado se houver erro), espera a
/// contagem para o usuário focar o destino e só então envia as teclas.
/// </summary>
public sealed class AutoTypeService(VaultManager vaults, IKeyInjector injector, TimeProvider time)
{
    public const int DefaultKeyDelayMs = 8;

    private int _running;

    public bool IsRunning => Volatile.Read(ref _running) != 0;

    public async Task TypeAsync(EntryRef entry, string? windowTitle, TimeSpan initialDelay, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _running, 1) != 0)
            throw new InvalidOperationException("Já há uma digitação em andamento.");
        try
        {
            // Primeiro valida e resolve: erro de sequência aparece antes de qualquer espera ou digitação.
            var steps = vaults.BuildAutoType(entry, windowTitle, time.GetUtcNow());
            await injector.EnsureReadyAsync(ct).ConfigureAwait(false);
            if (initialDelay > TimeSpan.Zero) await Task.Delay(initialDelay, time, ct).ConfigureAwait(false);
            await RunAsync(steps, ct).ConfigureAwait(false);
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    private async Task RunAsync(IReadOnlyList<AutoTypeStep> steps, CancellationToken ct)
    {
        int keyDelay = DefaultKeyDelayMs;

        async Task Gap()
        {
            if (keyDelay > 0) await Task.Delay(TimeSpan.FromMilliseconds(keyDelay), time, ct).ConfigureAwait(false);
        }

        foreach (var step in steps)
        {
            ct.ThrowIfCancellationRequested();
            switch (step)
            {
                case TypeText t:
                    foreach (var rune in t.Text.EnumerateRunes())
                    {
                        await injector.SendCharAsync(rune.Value, AutoTypeModifiers.None, ct).ConfigureAwait(false);
                        await Gap().ConfigureAwait(false);
                    }
                    break;
                case PressChar c:
                    await injector.SendCharAsync(c.Character, c.Modifiers, ct).ConfigureAwait(false);
                    await Gap().ConfigureAwait(false);
                    break;
                case PressKey k:
                    await injector.SendKeyAsync(k.Key, k.Modifiers, ct).ConfigureAwait(false);
                    await Gap().ConfigureAwait(false);
                    break;
                case Pause p:
                    await Task.Delay(TimeSpan.FromMilliseconds(p.Milliseconds), time, ct).ConfigureAwait(false);
                    break;
                case SetKeyDelay d:
                    keyDelay = d.Milliseconds;
                    break;
            }
        }
    }
}
