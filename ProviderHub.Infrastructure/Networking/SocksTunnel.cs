using System.Net;
using System.Net.Sockets;
using ProviderHub.Core.Domain.Entities;
using ProviderHub.Core.Domain.Enums;
using ProviderHub.Core.Domain.Exceptions;

namespace ProviderHub.Infrastructure.Networking;

/// <summary>
/// SOCKS4/4a and SOCKS5 connect handler implementing just enough of RFC 1928 / the SOCKS4
/// protocol to tunnel an HTTPS CONNECT through the proxy. Used via a custom SocketsHttpHandler
/// ConnectCallback so HttpClient can speak TLS end-to-end through the tunnel.
/// </summary>
public static class SocksTunnel
{
    public static async Task<Stream> ConnectAsync(Proxy proxy, string host, int port, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
        {
            NoDelay = true
        };
        try
        {
            await socket.ConnectAsync(proxy.Host, proxy.Port, ct).ConfigureAwait(false);

            Stream target;
            bool useAuth = proxy.AuthMethod == ProxyAuthenticationMethod.Basic
                && (!string.IsNullOrEmpty(proxy.Username) || proxy.Password != null);

            if (proxy.Type == ProxyType.Socks4)
                target = await HandshakeSocks4Async(socket, proxy, host, port, useAuth, ct).ConfigureAwait(false);
            else
                target = await HandshakeSocks5Async(socket, proxy, host, port, useAuth, ct).ConfigureAwait(false);

            return target;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task<Stream> HandshakeSocks4Async(Socket socket, Proxy proxy, string host, int port, bool useAuth, CancellationToken ct)
    {
        string? userId = useAuth ? proxy.Username : null;
        byte[] hostBytes = System.Text.Encoding.ASCII.GetBytes(host);

        // SOCKS4a: put a fake non-resolvable IP (0.0.0.x) in the DSTIP field, then the real hostname.
        List<byte> request = new() { 4, 1 };
        request.Add((byte)(port >> 8));
        request.Add((byte)port);
        request.AddRange(new byte[] { 0, 0, 0, 0xFF }); // SOCKS4a marker
        if (!string.IsNullOrEmpty(userId))
            request.AddRange(System.Text.Encoding.ASCII.GetBytes(userId));
        request.Add(0);
        request.AddRange(hostBytes);
        request.Add(0);

        await socket.SendAsync(request.ToArray(), SocketFlags.None, ct).ConfigureAwait(false);

        byte[] response = new byte[8];
        int received = await ReceiveExactlyAsync(socket, response, ct).ConfigureAwait(false);
        if (received < 8 || response[1] != 90)
            throw new ProxyConnectionException(proxy.Id, $"SOCKS4 handshake failed (code {(received >= 2 ? response[1] : 0)}).");

        return new NetworkStream(socket, ownsSocket: true);
    }

    private static async Task<Stream> HandshakeSocks5Async(Socket socket, Proxy proxy, string host, int port, bool useAuth, CancellationToken ct)
    {
        // Greeting: version 5, one or two auth methods.
        byte[] greeting = useAuth ? new byte[] { 5, 2, 0, 2 } : new byte[] { 5, 1, 0 };
        await socket.SendAsync(greeting, SocketFlags.None, ct).ConfigureAwait(false);

        byte[] choice = new byte[2];
        int received = await ReceiveExactlyAsync(socket, choice, ct).ConfigureAwait(false);
        if (received < 2 || choice[0] != 5)
            throw new ProxyConnectionException(proxy.Id, "Invalid SOCKS5 greeting response.");

        if (choice[1] == 2) // username/password auth (RFC 1929)
        {
            if (!useAuth || string.IsNullOrEmpty(proxy.Username) || proxy.Password == null)
                throw new ProxyConnectionException(proxy.Id, "SOCKS5 proxy requires username/password authentication but none is configured.");

            string password = proxy.Password.RevealCopy();
            byte[] user = System.Text.Encoding.UTF8.GetBytes(proxy.Username);
            byte[] pass = System.Text.Encoding.UTF8.GetBytes(password);
            List<byte> auth = new() { 1 };
            auth.Add((byte)user.Length);
            auth.AddRange(user);
            auth.Add((byte)pass.Length);
            auth.AddRange(pass);
            await socket.SendAsync(auth.ToArray(), SocketFlags.None, ct).ConfigureAwait(false);

            byte[] authResponse = new byte[2];
            received = await ReceiveExactlyAsync(socket, authResponse, ct).ConfigureAwait(false);
            if (received < 2 || authResponse[1] != 0)
                throw new ProxyConnectionException(proxy.Id, "SOCKS5 username/password authentication failed.");
        }
        else if (choice[1] != 0)
        {
            throw new ProxyConnectionException(proxy.Id, $"SOCKS5 proxy offered unsupported auth method {choice[1]}.");
        }

        // Connect request: version 5, command 1 (CONNECT), reserved 0, address type 3 (domain).
        byte[] hostBytes = System.Text.Encoding.ASCII.GetBytes(host);
        List<byte> connect = new() { 5, 1, 0, 3 };
        connect.Add((byte)hostBytes.Length);
        connect.AddRange(hostBytes);
        connect.Add((byte)(port >> 8));
        connect.Add((byte)port);
        await socket.SendAsync(connect.ToArray(), SocketFlags.None, ct).ConfigureAwait(false);

        // Response: VER REP RSV ATYP BND.ADDR BND.PORT
        byte[] head = new byte[5];
        received = await ReceiveExactlyAsync(socket, head, ct).ConfigureAwait(false);
        if (received < 5 || head[1] != 0)
            throw new ProxyConnectionException(proxy.Id, $"SOCKS5 CONNECT failed (code {(received >= 2 ? head[1] : 0)}).");

        int remaining = head[3] switch
        {
            1 => 5, // IPv4 (4) + port (2) − already-read length byte (1)
            4 => 17, // IPv6 (16) + port (2) − already-read length byte (1)
            3 => head[4] + 2, // domain + port (the length byte was already consumed as head[4])
            _ => 2 // unknown ATYP: still drain the port so the stream stays aligned
        };
        if (remaining > 0)
        {
            byte[] tail = new byte[remaining];
            await ReceiveExactlyAsync(socket, tail, ct).ConfigureAwait(false);
        }

        return new NetworkStream(socket, ownsSocket: true);
    }

    private static async Task<int> ReceiveExactlyAsync(Socket socket, byte[] buffer, CancellationToken ct)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = await socket.ReceiveAsync(new Memory<byte>(buffer, total, buffer.Length - total), SocketFlags.None, ct).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }
        return total;
    }
}
