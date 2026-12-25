using GameServer.Controllers.Attributes;
using GameServer.Network;
using GameServer.Systems.Event;
using Protocol;

namespace GameServer.Controllers;

internal class FunctionalController : Controller
{
    public FunctionalController(PlayerSession session) : base(session) { }

    [GameEvent(GameEventType.Login)]
    public async Task OnLogin()
    {
        FuncOpenNotify notify = new();

        for (int id = 10001; id <= 10051; id++)
        {
            notify.Func.Add(new FuncOpenInfo
            {
                Id = id,
                IsShow = true,
                IsOpen = true
            });
        }

        await Session.Push(MessageId.FuncOpenNotify, notify);
    }
}
