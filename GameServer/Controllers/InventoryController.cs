using Core.Config;
using GameServer.Controllers.Attributes;
using GameServer.Models;
using GameServer.Network;
using Protocol;

namespace GameServer.Controllers;

internal class InventoryController : Controller
{
    public InventoryController(PlayerSession session) : base(session) { }

    [NetEvent(MessageId.NormalItemRequest)]
    public RpcResult OnNormalItemRequest() => Response(MessageId.NormalItemResponse, new NormalItemResponse());

    [NetEvent(MessageId.PhantomItemRequest)]
    public RpcResult OnPhantomItemRequest() => Response(MessageId.PhantomItemResponse, new PhantomItemResponse());

    [NetEvent(MessageId.WeaponItemRequest)]
    public RpcResult OnWeaponItemRequest(ModelManager modelManager, ConfigManager configManager)
    {
        if (modelManager.Inventory.WeaponList.Count == 0)
        {
            foreach (roleInfo role in modelManager.Roles.Roles)
            {
                RoleInfoConfig? cfg = configManager.GetConfig<RoleInfoConfig>(role.RoleId);
                int weaponId = RoleController.GetDefaultWeaponId(cfg);
                WeaponItem weapon = modelManager.Inventory.AddNewWeapon(weaponId);
                weapon.RoleId = role.RoleId;
            }
        }

        WeaponItemResponse response = new();
        response.WeaponItemList.AddRange(modelManager.Inventory.WeaponList);

        return Response(MessageId.WeaponItemResponse, response);
    }
}
