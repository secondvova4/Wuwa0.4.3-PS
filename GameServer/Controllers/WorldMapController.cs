using GameServer.Controllers.Attributes;
using GameServer.Network;
using Protocol;

namespace GameServer.Controllers;
internal class WorldMapController : Controller
{
    public WorldMapController(PlayerSession session) : base(session) { }

    [NetEvent(MessageId.MapUnlockFieldInfoRequest)]
    public RpcResult OnMapUnlockFieldInfoRequest()
    {
        return Response(MessageId.MapUnlockFieldInfoResponse, new MapUnlockFieldInfoResponse
        {
            ErrorCode = (int)ErrorCode.Success
        });
    }
}
