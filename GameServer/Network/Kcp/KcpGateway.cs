using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using GameServer.Settings;
using KcpSharp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GameServer.Network.Kcp;

internal class KcpGateway
{
    private const int KcpSynPacketSize = 1;
    private const int KcpAckPacketSize = 5;

    private const byte NetFlagSyn = 0x01;
    private const byte NetFlagAck = 0x02;

    private readonly ILogger _logger;
    private readonly IOptions<GatewaySettings> _options;
    private readonly SessionManager _sessionManager;

    private IKcpTransport<IKcpMultiplexConnection>? _kcpTransport;
    private int _convCounter;

    public KcpGateway(ILogger<KcpGateway> logger, IOptions<GatewaySettings> options, SessionManager sessionManager)
    {
        _logger = logger;
        _options = options;
        _sessionManager = sessionManager;
    }

    public void Start()
    {
        IPEndPoint endPoint = _options.Value.EndPoint;
        _kcpTransport = KcpSocketTransport.CreateMultiplexConnection(new(endPoint), 470);
        _kcpTransport.SetHandshakeHandler(KcpSynPacketSize, HandleKcpSynPacket);
        _kcpTransport.Start();

        _logger.LogInformation("Listening for incoming connections at {endPoint} (MTU: 470)", endPoint);
    }

    private async ValueTask HandleKcpSynPacket(UdpReceiveResult recvResult)
    {
        _logger.LogInformation("UDP Handshake ({len} bytes) from {ep}: {hex}",
            recvResult.Buffer.Length,
            recvResult.RemoteEndPoint,
            Convert.ToHexString(recvResult.Buffer));

        if (recvResult.Buffer.Length == 0 || recvResult.Buffer[0] != NetFlagSyn)
        {
            return;
        }

        int conv = Interlocked.Increment(ref _convCounter);
        _logger.LogInformation("Accepted SYN from {remoteEndPoint}, assigned convID: {conv}", recvResult.RemoteEndPoint, conv);

        // StreamMode отключен (false по умолчанию), чтобы KcpConnection читал полные сообщения
        KcpConversationOptions kcpOptions = new()
        {
            Mtu = 470,
            SendWindow = 256,
            ReceiveWindow = 256,
            NoDelay = true,
            UpdateInterval = 10
        };

        _ = Task.Run(async () =>
        {
            try
            {
                await _sessionManager.RunSessionAsync(_kcpTransport!.Connection.CreateConversation(conv, recvResult.RemoteEndPoint, kcpOptions));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Session error for convID {conv}", conv);
            }
        });

        await SendAckAsync(conv, recvResult.RemoteEndPoint);
    }

    private async ValueTask SendAckAsync(int conv, IPEndPoint remoteEndPoint)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(KcpAckPacketSize);
        try
        {
            buffer[0] = NetFlagAck;
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(1), conv);

            _logger.LogInformation("Sending ACK (5 bytes) to {ep}: {hex}",
                remoteEndPoint,
                Convert.ToHexString(buffer.AsSpan(0, KcpAckPacketSize)));

            await _kcpTransport!.SendPacketAsync(buffer.AsMemory(0, KcpAckPacketSize), remoteEndPoint, CancellationToken.None);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
