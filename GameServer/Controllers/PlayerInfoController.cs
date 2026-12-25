using GameServer.Controllers.Attributes;
using GameServer.Models;
using GameServer.Network;
using GameServer.Systems.Event;
using Protocol;

namespace GameServer.Controllers;
internal class PlayerInfoController : Controller
{
    private readonly ModelManager _modelManager;

    public PlayerInfoController(PlayerSession session, ModelManager modelManager) : base(session)
    {
        _modelManager = modelManager;
    }

    [GameEvent(GameEventType.Login)]
    public async Task OnLogin()
    {
        BasicInfoNotify basicInfo = new()
        {
            Id = _modelManager.Player.Id
        };
        basicInfo.Attributes.AddRange(_modelManager.Player.Attributes);

        await Session.Push(MessageId.BasicInfoNotify, basicInfo);
    }
}
