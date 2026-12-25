using GameServer.Network;

namespace GameServer.Controllers;
internal class ChatController : Controller
{
    public ChatController(PlayerSession session) : base(session) { }
}
