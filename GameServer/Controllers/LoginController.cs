using GameServer.Controllers.Attributes;
using GameServer.Network;
using GameServer.Systems.Event;
using Google.Protobuf;
using Protocol;

namespace GameServer.Controllers;

internal class LoginController : Controller
{
    public LoginController(PlayerSession session) : base(session)
    {
        // LoginController.
    }

    [NetEvent(MessageId.ProtoKeyRequest)]
    public RpcResult OnProtoKeyRequest()
    {
        return Response(MessageId.ProtoKeyResponse, new ProtoKeyResponse
        {
            Code = (int)ErrorCode.Success,
            Type = 0,
            Key = ByteString.Empty
        });
    }

    [NetEvent(MessageId.LoginRequest)]
    public async Task<RpcResult> OnLoginRequest(EventSystem eventSystem)
    {
        await eventSystem.Emit(GameEventType.Login);

        // Debug
        await eventSystem.Emit(GameEventType.DebugUnlockAllRoles);
        await eventSystem.Emit(GameEventType.DebugUnlockAllItems);

        return Response(MessageId.LoginResponse, new LoginResponse
        {
            Code = 0,
            Platform = "CBT3_EU",
            Timestamp = DateTimeOffset.Now.ToUnixTimeSeconds()
        });
    }

    [NetEvent(MessageId.CreateCharacterRequest)]
    public RpcResult OnCreateCharacterRequest(CreateCharacterRequest request)
    {
        return Response(MessageId.CreateCharacterResponse, new CreateCharacterResponse
        {
            Code = (int)ErrorCode.Success,
            CreateTime = (int)DateTimeOffset.Now.ToUnixTimeSeconds(),
            PlayerId = 10001
        });
    }

    [NetEvent(MessageId.ReconnectRequest)]
    public RpcResult OnReconnectRequest()
    {
        return Response(MessageId.ReconnectResponse, new ReconnectResponse());
    }

    [NetEvent(MessageId.EnterGameRequest)]
    public RpcResult OnEnterGameRequest()
    {
        return Response(MessageId.EnterGameResponse, new EnterGameResponse())
                .AddPostEvent(GameEventType.EnterGame)
                .AddPostEvent(GameEventType.PushDataDone);
    }

    [GameEvent(GameEventType.PushDataDone)]
    public async Task OnPushDataDone()
    {
        await Session.Push(MessageId.PushDataCompleteNotify, new PushDataCompleteNotify());
    }

    [NetEvent(MessageId.HeartbeatRequest)]
    public async Task<RpcResult> OnHeartbeatRequest(CreatureController creatureController)
    {
        await creatureController.PushMonstersAiControlAsync();
        return Response(MessageId.HeartbeatResponse, new HeartbeatResponse());
    }
}