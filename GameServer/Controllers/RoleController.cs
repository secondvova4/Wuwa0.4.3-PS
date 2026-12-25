using Core.Config;
using GameServer.Controllers.Attributes;
using GameServer.Extensions.Logic;
using GameServer.Models;
using GameServer.Network;
using GameServer.Systems.Event;
using GameServer.Systems.Notify;
using GameServer.Systems.Entity;
using GameServer.Systems.Entity.Component;
using Protocol;

namespace GameServer.Controllers;
internal class RoleController : Controller
{
    private readonly ModelManager _modelManager;
    private readonly IGameActionListener _listener;

    public RoleController(PlayerSession session, ModelManager modelManager, IGameActionListener listener) : base(session)
    {
        _modelManager = modelManager;
        _listener = listener;
    }

    public void ApplyWeaponPropertiesToRole(int roleId, WeaponConfig weaponConfiguration)
    {
        roleInfo? role = _modelManager.Roles.GetRoleById(roleId) ?? throw new ArgumentException($"Role with id {roleId} doesn't exist");

        role.ApplyWeaponProperties(weaponConfiguration);
        _ = _listener.OnRolePropertiesUpdated(roleId, role.BaseProp, role.AddProp);
    }

    private static readonly Dictionary<int, int> CustomWeapons040 = new()
    {
        // Двуручные мечи (WeaponType: 1 -> 21010011)
        { 1601, 21010011 },
        { 1404, 21010011 },
        { 1301, 21010011 },

        // Одноручные мечи (WeaponType: 2 -> 21020011)
        { 1402, 21020011 },
        { 1501, 21020011 },
        { 1102, 21020011 },
        { 1502, 21020011 },
        { 1602, 21020011 },
        { 1603, 21020011 },

        // Пистолеты (WeaponType: 3 -> 21030011)
        { 1202, 21030011 },
        { 1403, 21030011 },
        { 1204, 21030011 },

        // Перчатки (WeaponType: 4 -> 21040011)
        { 1303, 21040011 },

        // Выпрямители (WeaponType: 5 -> 21050011)
        { 1503, 21050011 },
        { 1103, 21050011 },
        { 1203, 21050011 },
        { 1302, 21050011 }
    };

    internal static int GetDefaultWeaponId(RoleInfoConfig? roleConfig)
    {
        if (roleConfig != null && CustomWeapons040.TryGetValue(roleConfig.Id, out int customWeaponId))
        {
            return customWeaponId;
        }

        return (roleConfig?.WeaponType ?? 2) switch
        {
            1 => 21010011,
            2 => 21020011,
            3 => 21030011,
            4 => 21040011,
            5 => 21050011,
            _ => 21020011
        };
    }
    
    private static readonly HashSet<int> ValidRoles040 =
    [
        1402, 1202, 1503, 1501, 1102, 1601, 1502, 1103,
        1203, 1602, 1403, 1404, 1204, 1603, 1301, 1302, 1303
    ];

    [GameEvent(GameEventType.Login)]
    public async Task OnLogin(ModelManager modelManager, ConfigManager configManager)
    {
        foreach (RoleInfoConfig roleConfig in configManager.Enumerate<RoleInfoConfig>())
        {
            if (!ValidRoles040.Contains(roleConfig.Id)) continue;
            if (modelManager.Roles.GetRoleById(roleConfig.Id) != null) continue;

            roleInfo role = modelManager.Roles.Create(roleConfig.Id);
            role.CurModel = roleConfig.UiMeshId > 0 ? roleConfig.UiMeshId : roleConfig.MeshId;
            role.Models.Add((uint)role.CurModel);
            role.BaseProp.AddRange(CreateBasePropList(configManager.GetConfig<BasePropertyConfig>(roleConfig.Id)));
            
            int weaponId = GetDefaultWeaponId(roleConfig);
            WeaponItem weapon = modelManager.Inventory.AddNewWeapon(weaponId);
            weapon.RoleId = role.RoleId;

            WeaponConfig? weaponCfg = configManager.GetConfig<WeaponConfig>(weapon.Id);
            if (weaponCfg != null)
            {
                role.ApplyWeaponProperties(weaponCfg);
            }
        }

        PbGetRoleListNotify notify = new();
        notify.RoleList.AddRange(modelManager.Roles.Roles);
        await Session.Push(MessageId.PbGetRoleListNotify, notify);

        WeaponItemAddNotify weaponNotify = new();
        weaponNotify.WeaponItemList.AddRange(modelManager.Inventory.WeaponList);
        await Session.Push(MessageId.WeaponItemAddNotify, weaponNotify);
        RoleFavorListNotify favorNotify = new();
        favorNotify.FavorList.AddRange(BuildRoleFavorList(modelManager));
        await Session.Push(MessageId.RoleFavorListNotify, favorNotify);
    }

    [NetEvent(MessageId.PbGetRoleListRequest)]
    public RpcResult OnGetRoleListRequest(ModelManager modelManager)
    {
        PbGetRoleListResponse response = new()
        {
            Code = (int)ErrorCode.Success
        };
        response.RoleList.AddRange(modelManager.Roles.Roles);

        return Response(MessageId.PbGetRoleListResponse, response);
    }

    [GameEvent(GameEventType.EnterGame)]
    public async Task OnEnterGame(ModelManager modelManager)
    {
        PbGetRoleListNotify notify = new();
        notify.RoleList.AddRange(modelManager.Roles.Roles);

        await Session.Push(MessageId.PbGetRoleListNotify, notify);
    }

    [NetEvent(MessageId.SwitchRoleRequest)]
    public async Task<RpcResult> OnSwitchRoleRequest(SwitchRoleRequest request, CreatureController creatureController)
    {
        PlayerEntity? target = creatureController.GetPlayerEntities().FirstOrDefault(p => p.ConfigId == request.RoleId);
        if (target != null && target.ComponentSystem.Get<EntityAttributeComponent>().GetAttribute(EAttributeType.Life) <= 0)
        {
            return Response(MessageId.SwitchRoleResponse, new SwitchRoleResponse
            {
                ErrorCode = (int)ErrorCode.ErrSwitchRoleIsDead,
                RoleId = request.RoleId
            });
        }

        await creatureController.SwitchPlayerEntity(request.RoleId);
        return Response(MessageId.SwitchRoleResponse, new SwitchRoleResponse
        {
            RoleId = request.RoleId
        });
    }

    private static List<RoleFavor> BuildRoleFavorList(ModelManager modelManager)
    {
        List<RoleFavor> list = [];
        foreach (roleInfo role in modelManager.Roles.Roles)
        {
            RoleFavor favor = new()
            {
                RoleId = role.RoleId,
                Level = 10,
                Exp = 0
            };
            favor.GoodsIds.Add(new FavorItem
            {
                Id = role.RoleId * 100 + 1,
                Status = 2
            });
            list.Add(favor);
        }
        return list;
    }

    [NetEvent(MessageId.RoleFavorListRequest)]
    public RpcResult OnRoleFavorListRequest(ModelManager modelManager)
    {
        RoleFavorListResponse response = new()
        {
            ErrCode = 0
        };
        response.FavorList.AddRange(BuildRoleFavorList(modelManager));

        return Response(MessageId.RoleFavorListResponse, response);
    }

    [NetEvent(MessageId.ResonantChainUnlockRequest)]
    public RpcResult OnResonantChainUnlockRequest(ResonantChainUnlockRequest request)
    {
        return Response(MessageId.ResonantChainUnlockResponse, new ResonantChainUnlockResponse());
    }

    private static List<ArrayIntInt> CreateBasePropList(BasePropertyConfig? config)
    {
        List<ArrayIntInt> baseProp = [];
        if (config == null) return baseProp;

        baseProp.Add(new() { Key = (int)EAttributeType.Lv, Value = config.Lv });
        baseProp.Add(new() { Key = (int)EAttributeType.LifeMax, Value = config.LifeMax });
        baseProp.Add(new() { Key = (int)EAttributeType.Life, Value = config.Life });
        baseProp.Add(new() { Key = (int)EAttributeType.Sheild, Value = config.Sheild });
        baseProp.Add(new() { Key = (int)EAttributeType.SheildDamageChange, Value = config.SheildDamageChange });
        baseProp.Add(new() { Key = (int)EAttributeType.SheildDamageReduce, Value = config.SheildDamageReduce });
        baseProp.Add(new() { Key = (int)EAttributeType.Atk, Value = config.Atk });
        baseProp.Add(new() { Key = (int)EAttributeType.AttackSpeed, Value = 10000 });
        baseProp.Add(new() { Key = (int)EAttributeType.Crit, Value = config.Crit });
        baseProp.Add(new() { Key = (int)EAttributeType.CritDamage, Value = config.CritDamage });
        baseProp.Add(new() { Key = (int)EAttributeType.Def, Value = config.Def });
        baseProp.Add(new() { Key = (int)EAttributeType.EnergyEfficiency, Value = config.EnergyEfficiency });

        baseProp.Add(new() { Key = (int)EAttributeType.ReactionEfficiency, Value = config.ReactionEfficiency });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChange, Value = config.DamageChange });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduce, Value = config.DamageReduce });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeAuto, Value = config.DamageChangeAuto });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeCast, Value = config.DamageChangeCast });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeUltra, Value = config.DamageChangeUltra });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeQte, Value = config.DamageChangeQte });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangePhys, Value = config.DamageChangePhys });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement1, Value = config.DamageChangeElement1 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement2, Value = config.DamageChangeElement2 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement3, Value = config.DamageChangeElement3 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement4, Value = config.DamageChangeElement4 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement5, Value = config.DamageChangeElement5 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageChangeElement6, Value = config.DamageChangeElement6 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistancePhys, Value = config.DamageResistancePhys });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement1, Value = config.DamageResistanceElement1 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement2, Value = config.DamageResistanceElement2 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement3, Value = config.DamageResistanceElement3 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement4, Value = config.DamageResistanceElement4 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement5, Value = config.DamageResistanceElement5 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageResistanceElement6, Value = config.DamageResistanceElement6 });
        baseProp.Add(new() { Key = (int)EAttributeType.HealChange, Value = config.HealChange });
        baseProp.Add(new() { Key = (int)EAttributeType.HealedChange, Value = config.HealedChange });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReducePhys, Value = config.DamageReducePhys });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement1, Value = config.DamageReduceElement1 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement2, Value = config.DamageReduceElement2 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement3, Value = config.DamageReduceElement3 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement4, Value = config.DamageReduceElement4 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement5, Value = config.DamageReduceElement5 });
        baseProp.Add(new() { Key = (int)EAttributeType.DamageReduceElement6, Value = config.DamageReduceElement6 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange1, Value = config.ReactionChange1 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange2, Value = config.ReactionChange2 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange3, Value = config.ReactionChange3 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange4, Value = config.ReactionChange4 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange5, Value = config.ReactionChange5 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange6, Value = config.ReactionChange6 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange7, Value = config.ReactionChange7 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange8, Value = config.ReactionChange8 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange9, Value = config.ReactionChange9 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange10, Value = config.ReactionChange10 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange11, Value = config.ReactionChange11 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange12, Value = config.ReactionChange12 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange13, Value = config.ReactionChange13 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange14, Value = config.ReactionChange14 });
        baseProp.Add(new() { Key = (int)EAttributeType.ReactionChange15, Value = config.ReactionChange15 });
        baseProp.Add(new() { Key = (int)EAttributeType.EnergyMax, Value = config.EnergyMax });
        baseProp.Add(new() { Key = (int)EAttributeType.Energy, Value = config.Energy });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy1Max, Value = config.SpecialEnergy1Max });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy1, Value = config.SpecialEnergy1 });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy2Max, Value = config.SpecialEnergy2Max });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy2, Value = config.SpecialEnergy2 });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy3Max, Value = config.SpecialEnergy3Max });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy3, Value = config.SpecialEnergy3 });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy4Max, Value = config.SpecialEnergy4Max });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialEnergy4, Value = config.SpecialEnergy4 });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthMax, Value = config.StrengthMax });
        baseProp.Add(new() { Key = (int)EAttributeType.Strength, Value = config.Strength });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthRecover, Value = config.StrengthRecover });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthPunishTime, Value = config.StrengthPunishTime });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthRun, Value = config.StrengthRun });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthSwim, Value = config.StrengthSwim });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthFastSwim, Value = config.StrengthFastSwim });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthClimb, Value = config.StrengthClimb });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthFastClimb, Value = config.StrengthFastClimb });
        baseProp.Add(new() { Key = (int)EAttributeType.HardnessMax, Value = config.HardnessMax });
        baseProp.Add(new() { Key = (int)EAttributeType.Hardness, Value = config.Hardness });
        baseProp.Add(new() { Key = (int)EAttributeType.HardnessRecover, Value = config.HardnessRecover });
        baseProp.Add(new() { Key = (int)EAttributeType.HardnessPunishTime, Value = config.HardnessPunishTime });
        baseProp.Add(new() { Key = (int)EAttributeType.HardnessChange, Value = config.HardnessChange });
        baseProp.Add(new() { Key = (int)EAttributeType.HardnessReduce, Value = config.HardnessReduce });
        baseProp.Add(new() { Key = (int)EAttributeType.ToughMax, Value = config.ToughMax });
        baseProp.Add(new() { Key = (int)EAttributeType.Tough, Value = config.Tough });
        baseProp.Add(new() { Key = (int)EAttributeType.ToughRecover, Value = config.ToughRecover });
        baseProp.Add(new() { Key = (int)EAttributeType.ToughChange, Value = config.ToughChange });
        baseProp.Add(new() { Key = (int)EAttributeType.ToughReduce, Value = config.ToughReduce });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower1, Value = config.ElementPower1 });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower2, Value = config.ElementPower2 });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower3, Value = config.ElementPower3 });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower4, Value = config.ElementPower4 });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower5, Value = config.ElementPower5 });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPower6, Value = config.ElementPower6 });
        baseProp.Add(new() { Key = (int)EAttributeType.SpecialDamageChange, Value = config.SpecialDamageChange });
        baseProp.Add(new() { Key = (int)EAttributeType.StrengthFastClimbCost, Value = config.StrengthFastClimbCost });
        baseProp.Add(new() { Key = (int)EAttributeType.ElementPropertyType, Value = config.ElementPropertyType });
        baseProp.Add(new() { Key = (int)EAttributeType.WeakTime, Value = config.WeakTime });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDefRate, Value = config.IgnoreDefRate });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistancePhys, Value = config.IgnoreDamageResistancePhys });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement1, Value = config.IgnoreDamageResistanceElement1 });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement2, Value = config.IgnoreDamageResistanceElement2 });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement3, Value = config.IgnoreDamageResistanceElement3 });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement4, Value = config.IgnoreDamageResistanceElement4 });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement5, Value = config.IgnoreDamageResistanceElement5 });
        baseProp.Add(new() { Key = (int)EAttributeType.IgnoreDamageResistanceElement6, Value = config.IgnoreDamageResistanceElement6 });

        return baseProp;
    }
}



