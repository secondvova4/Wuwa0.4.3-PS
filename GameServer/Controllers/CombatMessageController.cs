using GameServer.Controllers.Attributes;
using GameServer.Controllers.Combat;
using GameServer.Network;
using Protocol;

namespace GameServer.Controllers;

internal class CombatMessageController : Controller
{
    private readonly CombatManager _combatManager;

    public CombatMessageController(PlayerSession session, CombatManager combatManager) : base(session)
    {
        _combatManager = combatManager;
    }

    [NetEvent(MessageId.CombatSendPackRequest)]
    public async Task<RpcResult> OnCombatSendPackRequest(CombatSendPackRequest request)
    {
        CombatReceivePackNotify notify = new();

        foreach (CombatSendData sendData in request.Data)
        {
            if (sendData.Request != null)
            {
                CombatRequestContext context = new(sendData.Request);
                CombatResponseData? responseData = await _combatManager.HandleRequest(context);

                foreach (CombatNotifyData notifyData in context.Notifies)
                {
                    notify.Data.Add(new CombatReceiveData
                    {
                        CombatNotifyData = notifyData
                    });
                }

                if (responseData != null)
                {
                    notify.Data.Add(new CombatReceiveData
                    {
                        CombatResponseData = responseData
                    });
                }
            }
        }

        if (notify.Data.Count > 0)
        {
            await Session.Push(MessageId.CombatReceivePackNotify, notify);
        }

        return Response(MessageId.CombatSendPackResponse, new CombatSendPackResponse { ErrorCode = 0 });
    }
}