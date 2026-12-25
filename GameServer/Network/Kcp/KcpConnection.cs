using GameServer.Extensions;
using System.Buffers;
using KcpSharp;
using GameServer.Network.Messages;

namespace GameServer.Network.Kcp;

internal class KcpConnection : IConnection
{
    private readonly byte[] _recvBuffer;
    private readonly KcpConversation _conv;
    private readonly ManualResetEvent _sendEvent;
    private uint _upStreamSeqNo;
    private uint _downStreamSeqNo;

    public KcpConnection(KcpConversation conv)
    {
        _conv = conv;
        _recvBuffer = GC.AllocateUninitializedArray<byte>(8192);
        _sendEvent = new ManualResetEvent(true);
    }

    public bool Active => !_conv.TransportClosed;

    public async ValueTask<BaseMessage?> ReceiveMessageAsync()
    {
        KcpConversationReceiveResult result = await _conv.ReceiveAsync(_recvBuffer.AsMemory(), CancellationToken.None);
        if (result.TransportClosed) return null;

        ReadOnlyMemory<byte> buffer = _recvBuffer.AsMemory(0, result.BytesReceived);
        Console.WriteLine($"[KCP RECV] {result.BytesReceived} bytes: {Convert.ToHexString(buffer.Span)}");

        try
        {
            int payloadLength = buffer.Span.ReadInt24LittleEndian();
            Console.WriteLine($"[KCP FRAME] LengthFieldSize={BaseMessage.LengthFieldSize}, PayloadLength={payloadLength}, TotalBytes={result.BytesReceived}");

            BaseMessage message = MessageManager.DecodeMessage(buffer.Slice(BaseMessage.LengthFieldSize, payloadLength));
            Console.WriteLine($"[KCP DECODED] Type={message.GetType().Name}, SeqNo={message.SeqNo}");

            if (message.SeqNo > _downStreamSeqNo)
            {
                _downStreamSeqNo = message.SeqNo;
            }

            return message;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[KCP DECODE ERROR] {ex}");
            return null;
        }
    }

    public Task OnServerMessageAvailable(BaseMessage message)
    {
        message.SeqNo = NextUpStreamSeqNo();
        return SendAsyncImpl(message);
    }

    private async Task SendAsyncImpl(BaseMessage message)
    {
        int networkSize = message.NetworkSize;

        using IMemoryOwner<byte> memoryOwner = MemoryPool<byte>.Shared.Rent(networkSize);
        Memory<byte> memory = memoryOwner.Memory;

        memory.Span.WriteInt24LittleEndian(networkSize - BaseMessage.LengthFieldSize);

        MessageManager.EncodeMessage(memory[BaseMessage.LengthFieldSize..], message);

        Console.WriteLine($"[KCP SEND] {networkSize} bytes ({message.GetType().Name}, SeqNo={message.SeqNo}): {Convert.ToHexString(memory.Span[..networkSize])}");

        if (_conv == null) throw new InvalidOperationException("Trying to send message when conv is null");

        if (!_sendEvent.WaitOne(0))
        {
            await Task.Yield();
            _ = _sendEvent.WaitOne();
        }

        _sendEvent.Reset();
        await _conv.SendAsync(memoryOwner.Memory[..networkSize]);
        _sendEvent.Set();
    }

    private uint NextUpStreamSeqNo()
    {
        return Interlocked.Increment(ref _upStreamSeqNo);
    }
}
