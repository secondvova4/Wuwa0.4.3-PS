using GameServer.Controllers.Attributes;
using GameServer.Models;
using GameServer.Network;
using GameServer.Systems.Event;
using Protocol;

namespace GameServer.Controllers;
internal class FormationController : Controller
{
    private readonly ModelManager _modelManager;
    private readonly EventSystem _eventSystem;

    public FormationController(PlayerSession session, ModelManager modelManager, EventSystem eventSystem) : base(session)
    {
        _modelManager = modelManager;
        _eventSystem = eventSystem;
    }

    [NetEvent(MessageId.GetFormationDataRequest)]
    public RpcResult OnGetFormationDataRequest() => Response(MessageId.GetFormationDataResponse, new GetFormationDataResponse
    {
        Formations =
        {
            new FightFormation
            {
                CurRole = 1,
                FormationId = 1,
                IsCurrent = true,
                RoleIds = { _modelManager.Formation.RoleIds.Select(id => (uint)id) },
            }
        },
    });

    [NetEvent(MessageId.UpdateFormationRequest)]
    public async Task<RpcResult> OnUpdateFormationRequest(UpdateFormationRequest request)
    {
        if (request.Formation != null && request.Formation.RoleIds.Count > 0)
        {
            _modelManager.Formation.Set(request.Formation.RoleIds.Select(id => (int)id).ToArray());
            await _eventSystem.Emit(GameEventType.FormationUpdated);
        }

        int curSlot = request.Formation?.CurRole is >= 1 and <= 3 ? request.Formation.CurRole : 1;

        FightFormation updatedFormation = new()
        {
            FormationId = request.Formation?.FormationId ?? 1,
            IsCurrent = true,
            CurRole = curSlot,
            RoleIds = { _modelManager.Formation.RoleIds.Select(id => (uint)id) }
        };

        return Response(MessageId.UpdateFormationResponse, new UpdateFormationResponse
        {
            ErrorCode = (int)ErrorCode.Success,
            Formation = updatedFormation
        });
    }
}