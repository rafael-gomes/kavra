using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Vault.Core.Browser;

/// <summary>
/// Canal entre o host nativo da extensão e o app: quadros com tamanho (4 bytes) sobre qualquer <see cref="Stream"/>.
/// Handshake em claro (chaves públicas ECDH P-256 efêmeras), depois AES-GCM com nonce por contador, uma chave por
/// direção (HKDF-SHA256). Só usa primitivas do .NET para transporte; nada disso toca o formato KDBX.
/// O canal sozinho não prova quem está do outro lado: isso é o <c>auth</c> com a chave de pareamento
/// (<see cref="BrowserProtocol.Proof"/>), que amarra o handshake.
/// </summary>
public sealed class SecureChannel : IDisposable
{
    public const int MaxFrameBytes = 1024 * 1024;
    private static readonly byte[] Info = Encoding.ASCII.GetBytes("kavra-browser-v1");

    private readonly Stream _stream;
    private AesGcm? _send, _receive;
    private ulong _sendCounter, _receiveCounter;
    private readonly byte _sendDir, _receiveDir;

    private SecureChannel(Stream stream, bool isServer)
    {
        _stream = stream;
        _sendDir = (byte)(isServer ? 1 : 0);
        _receiveDir = (byte)(isServer ? 0 : 1);
    }

    /// <summary>Transcrição do handshake (chave pública do cliente + do servidor + nonce do servidor).</summary>
    public byte[] Transcript { get; private set; } = [];

    public static async Task<SecureChannel> ConnectAsync(Stream stream, CancellationToken ct = default)
    {
        var ch = new SecureChannel(stream, isServer: false);
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var clientPub = ecdh.ExportSubjectPublicKeyInfo();
        await WriteRawAsync(stream, clientPub, ct).ConfigureAwait(false);
        var serverPub = await ReadRawAsync(stream, ct).ConfigureAwait(false);
        var nonce = await ReadRawAsync(stream, ct).ConfigureAwait(false);
        ch.Finish(ecdh, serverPub, clientPub, serverPub, nonce);
        return ch;
    }

    public static async Task<SecureChannel> AcceptAsync(Stream stream, CancellationToken ct = default)
    {
        var ch = new SecureChannel(stream, isServer: true);
        var clientPub = await ReadRawAsync(stream, ct).ConfigureAwait(false);
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var serverPub = ecdh.ExportSubjectPublicKeyInfo();
        var nonce = RandomNumberGenerator.GetBytes(32);
        await WriteRawAsync(stream, serverPub, ct).ConfigureAwait(false);
        await WriteRawAsync(stream, nonce, ct).ConfigureAwait(false);
        ch.Finish(ecdh, clientPub, clientPub, serverPub, nonce);
        return ch;
    }

    private void Finish(ECDiffieHellman mine, byte[] peerSpki, byte[] clientPub, byte[] serverPub, byte[] nonce)
    {
        using var peer = ECDiffieHellman.Create();
        peer.ImportSubjectPublicKeyInfo(peerSpki, out _);
        var secret = mine.DeriveRawSecretAgreement(peer.PublicKey);
        Transcript = [.. clientPub, .. serverPub, .. nonce];
        try
        {
            var salt = SHA256.HashData(Transcript);
            var c2s = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, [.. Info, (byte)'c']);
            var s2c = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, [.. Info, (byte)'s']);
            bool server = _sendDir == 1;
            _send = new AesGcm(server ? s2c : c2s, 16);
            _receive = new AesGcm(server ? c2s : s2c, 16);
            Array.Clear(c2s);
            Array.Clear(s2c);
        }
        finally { Array.Clear(secret); }
    }

    private static byte[] Nonce(byte dir, ulong counter)
    {
        var n = new byte[12];
        n[0] = dir;
        BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), counter);
        return n;
    }

    public async Task SendAsync(byte[] plaintext, CancellationToken ct = default)
    {
        var nonce = Nonce(_sendDir, _sendCounter++);
        var buf = new byte[plaintext.Length + 16];
        _send!.Encrypt(nonce, plaintext, buf.AsSpan(0, plaintext.Length), buf.AsSpan(plaintext.Length), null);
        await WriteRawAsync(_stream, buf, ct).ConfigureAwait(false);
    }

    /// <summary>Lê e decifra o próximo quadro; null no fim do fluxo. Quadro adulterado ou repetido lança <see cref="CryptographicException"/>.</summary>
    public async Task<byte[]?> ReceiveAsync(CancellationToken ct = default)
    {
        var frame = await ReadRawAsync(_stream, ct, allowEof: true).ConfigureAwait(false);
        if (frame is null) return null;
        if (frame.Length < 16) throw new CryptographicException("Quadro curto demais.");
        var nonce = Nonce(_receiveDir, _receiveCounter++);
        var plain = new byte[frame.Length - 16];
        _receive!.Decrypt(nonce, frame.AsSpan(0, plain.Length), frame.AsSpan(plain.Length), plain, null);
        return plain;
    }

    internal static async Task WriteRawAsync(Stream s, byte[] data, CancellationToken ct)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)data.Length);
        await s.WriteAsync(header, ct).ConfigureAwait(false);
        await s.WriteAsync(data, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }

    internal static async Task<byte[]> ReadRawAsync(Stream s, CancellationToken ct) =>
        (await ReadRawAsync(s, ct, allowEof: false).ConfigureAwait(false))!;

    private static async Task<byte[]?> ReadRawAsync(Stream s, CancellationToken ct, bool allowEof)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(s, header, ct, allowEof).ConfigureAwait(false)) return null;
        var len = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (len > MaxFrameBytes) throw new InvalidDataException("Quadro grande demais.");
        var data = new byte[len];
        await ReadExactAsync(s, data, ct, false).ConfigureAwait(false);
        return data;
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct, bool allowEofAtStart)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                if (read == 0 && allowEofAtStart) return false;
                throw new EndOfStreamException();
            }
            read += n;
        }
        return true;
    }

    public void Dispose()
    {
        _send?.Dispose();
        _receive?.Dispose();
    }
}
